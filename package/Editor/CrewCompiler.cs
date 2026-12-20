using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using UnityEditor;
using UnityEngine;
#if CREW_PIPELINE_ROSLYN
using UnityPipeline.Microsoft.CodeAnalysis;
using UnityPipeline.Microsoft.CodeAnalysis.CSharp;
using UnityPipeline.Microsoft.CodeAnalysis.Emit;
#endif

namespace Crew
{
    /// Turns an agent's C# into an in-memory assembly with Unity's own compiler. Runs off the main
    /// thread and never triggers a domain reload.
    public static class Compiler
    {
        const string Usings = "using System; using System.Collections.Generic; using System.IO; using System.Linq; using UnityEngine; using UnityEngine.Rendering; using UnityEditor; using UnityEditor.SceneManagement; using UnityEngine.SceneManagement; using Object = UnityEngine.Object; using Random = UnityEngine.Random;";
        static readonly Regex Destroy = new Regex(@"(?:\b(?:UnityEngine\s*\.\s*)?(?:Object|GameObject|Component|ScriptableObject)\s*\.\s*|(?<![\w.]))Destroy(?:Immediate)?\s*\(");
        static readonly Regex Error = new Regex(@"\((\d+),\d+\): error (CS\d+: .*)$", RegexOptions.Multiline);

        static string dir, dotnet, csc, refs;
        static int pid, counter;

        /// Main thread, once per domain.
        public static void Prepare()
        {
            dir = Path.GetFullPath("Library/Crew").Replace('\\', '/');
            Directory.CreateDirectory(dir);
            foreach (var f in Directory.GetFiles(dir, "run-*")) try { File.Delete(f); } catch { }
            pid = Process.GetCurrentProcess().Id;
            var data = EditorApplication.applicationContentsPath;
            var windows = Application.platform == RuntimePlatform.WindowsEditor;
            var mac = Application.platform == RuntimePlatform.OSXEditor;
            var exe = windows ? ".exe" : "";
            // Unity 6.7 moved the compiler from NetCoreRuntime + DotNetSdkRoslyn into DotNetSdk.
            dotnet = new[] { data + "/NetCoreRuntime/dotnet" + exe, data + "/DotNetSdk/dotnet" + exe }.FirstOrDefault(File.Exists);
            csc = File.Exists(data + "/DotNetSdkRoslyn/csc.dll") ? data + "/DotNetSdkRoslyn/csc.dll"
                : Directory.Exists(data + "/DotNetSdk/sdk")
                    ? Directory.GetDirectories(data + "/DotNetSdk/sdk").Select(d => d.Replace('\\', '/') + "/Roslyn/bincore/csc.dll").Where(File.Exists).OrderByDescending(f => f).FirstOrDefault()
                    : null;
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var sb = new StringBuilder("-nologo -nostdlib+ -target:library -langversion:9.0 -debug:portable -utf8output\n");
            var defines = EditorUserBuildSettings.activeScriptCompilationDefines.Append("UNITY_EDITOR").Distinct().ToArray();
            foreach (var d in defines) sb.Append("-d:" + d + "\n");
            var paths = new List<string>();
            void Ref(string path)
            {
                if (!seen.Add(Path.GetFileNameWithoutExtension(path))) return;
                paths.Add(path);
                sb.Append("-r:\"" + path + "\"\n");
            }
            foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (a.IsDynamic) continue;
                string loc;
                try { loc = a.Location; } catch { continue; }
                if (!string.IsNullOrEmpty(loc) && File.Exists(loc)) Ref(loc);
            }
            Ref(data + $"/MonoBleedingEdge/lib/mono/unityjit-{(windows ? "win32" : mac ? "macos" : "linux")}/Facades/netstandard.dll");
#if CREW_PIPELINE_ROSLYN
            // Resolve assembly paths on the main thread. Reuse immutable metadata on worker threads.
            references = new Lazy<MetadataReference[]>(() => paths.Select(p => (MetadataReference)MetadataReference.CreateFromFile(p)).ToArray());
            parseOptions = new CSharpParseOptions(LanguageVersion.CSharp9, preprocessorSymbols: defines);
#endif
            refs = dir + "/refs.rsp";
            File.WriteAllText(refs, sb.ToString());
        }

        static readonly Regex NotFloat = new Regex(@"CS(?:1503|0664|0266): .*'?double'? to '?float|CS0664");
        static readonly Regex Decimal = new Regex(@"(\$?@?""(?:\\.|""""|[^""\\])*"")|(?<![\w.])(\d+\.\d+)(?![\w.])");

        /// Any thread. Returns an error message, or null.
        public static string Build(string code, out byte[] dll, out byte[] pdb)
        {
            var error = Try(code, out dll, out pdb);
            if (error == null || !NotFloat.IsMatch(error)) return error;
            // 0.5 where Unity wants 0.5f: the commonest slip there is, and not worth a trip back to the agent.
            return Try(Decimal.Replace(code, m => m.Groups[1].Success ? m.Value : m.Value + "f"), out dll, out pdb) == null ? null : error;
        }

        static string Try(string code, out byte[] dll, out byte[] pdb)
        {
            dll = pdb = null;
            code = Destroy.Replace(code.Replace("\r\n", "\n"), "global::Crew.Guard.Destroy(");
            var lines = code.Split('\n');
            var first = 0;
            var own = new StringBuilder();
            for (; first < lines.Length; first++)
            {
                var l = lines[first].Trim();
                if (l == "" || l.StartsWith("//")) continue;
                if (!Regex.IsMatch(l, @"^using\s+(static\s+)?[\w.]+\s*;$")) break;
                if (!Usings.Contains(l)) own.Append(l + "\n");
            }
            var n = Interlocked.Increment(ref counter);
            var stem = $"{dir}/run-{pid}-{n}-{Guid.NewGuid():N}";
            var live = Live.LiveDll;
            var source = Usings + "\n" + own + "#pragma warning disable\npublic static class CrewRun" + n + " { public static object Go() {\n#line " + (first + 1) + " \"agent.cs\"\n" +
                string.Join("\n", lines.Skip(first)) + "\n#line hidden\nreturn null; } }\n";
#if CREW_PIPELINE_ROSLYN
            try { return Emit(source, n, live, out dll, out pdb); }
            catch (Exception) { /* Missing metadata or incompatible plugins. Fall back to Unity's csc. */ }
#endif
            File.WriteAllText(stem + ".cs", source);
            try
            {
                var error = Csc($"{(live == null ? "" : $"-r:\"{live}\" ")}-out:\"{stem}.dll\" \"{stem}.cs\"");
                if (error != null) return "The code doesn't compile, so nothing ran.\n" + error;
                dll = File.ReadAllBytes(stem + ".dll");
                pdb = File.ReadAllBytes(stem + ".pdb");
                return null;
            }
            finally { foreach (var ext in new[] { ".cs", ".dll", ".pdb" }) try { File.Delete(stem + ext); } catch { } }
        }

#if CREW_PIPELINE_ROSLYN
        static Lazy<MetadataReference[]> references;
        static CSharpParseOptions parseOptions;

        // Pipeline ships Roslyn in the Editor. Avoid launching dotnet and writing
        // temporary files for every command. Keep the exact same guarded source.
        static string Emit(string source, int n, string live, out byte[] dll, out byte[] pdb)
        {
            dll = pdb = null;
            var tree = CSharpSyntaxTree.ParseText(source, parseOptions, "agent.cs", Encoding.UTF8);
            IEnumerable<MetadataReference> metadata = references.Value;
            if (live != null) metadata = metadata.Append(MetadataReference.CreateFromFile(live));
            var compilation = CSharpCompilation.Create("CrewRun" + n, new[] { tree }, metadata,
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
            using var image = new MemoryStream();
            using var symbols = new MemoryStream();
            var result = compilation.Emit(image, symbols, options: new EmitOptions(debugInformationFormat: DebugInformationFormat.PortablePdb));
            if (!result.Success)
            {
                var errors = result.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).Take(12)
                    .Select(d => $"line {d.Location.GetMappedLineSpan().StartLinePosition.Line + 1}: {d.Id}: {d.GetMessage()}");
                return "The code doesn't compile, so nothing ran.\n" + string.Join("\n", errors);
            }
            dll = image.ToArray();
            pdb = symbols.ToArray();
            return null;
        }
#endif

        /// Any thread. Builds whole script files for a running game. Returns an error message, or null.
        public static string BuildScripts(string[] files, out string dll)
        {
            dll = $"{dir}/run-live-{pid}-{Interlocked.Increment(ref counter)}-{Guid.NewGuid():N}.dll";
            return Csc($"-out:\"{dll}\" " + string.Join(" ", files.Select(f => "\"" + f + "\"")));
        }

        static string Csc(string args)
        {
            if (dotnet == null || csc == null) return "Crew can't find Unity's C# compiler under " + EditorApplication.applicationContentsPath + ".";
            var p = new Process { StartInfo = new ProcessStartInfo(dotnet, $"\"{csc}\" -shared -noconfig @\"{refs}\" {args}")
                { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, StandardOutputEncoding = Encoding.UTF8 } };
            p.StartInfo.EnvironmentVariables["DOTNET_HOST_PATH"] = dotnet;
            p.StartInfo.EnvironmentVariables["DOTNET_ROOT"] = Path.GetDirectoryName(dotnet);
            p.StartInfo.EnvironmentVariables["DOTNET_MULTILEVEL_LOOKUP"] = "0";
            p.Start();
            var output = p.StandardOutput.ReadToEnd();
            p.WaitForExit();
            if (p.ExitCode == 0) return null;
            var errors = Error.Matches(output).Cast<Match>().Select(m => $"line {m.Groups[1].Value}: {m.Groups[2].Value.Trim()}").Take(12).ToList();
            return errors.Count > 0 ? string.Join("\n", errors) : output.Trim();
        }
    }
}
