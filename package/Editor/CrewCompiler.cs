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

namespace Crew
{
    /// Turns an agent's C# into an in-memory assembly with Unity's own compiler. Runs off the main
    /// thread and never triggers a domain reload.
    public static class Compiler
    {
        const string Usings = "using System; using System.Collections.Generic; using System.IO; using System.Linq; using UnityEngine; using UnityEngine.Rendering; using UnityEditor; using UnityEditor.SceneManagement; using UnityEngine.SceneManagement; using Object = UnityEngine.Object;";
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
            dotnet = data + "/NetCoreRuntime/dotnet" + (windows ? ".exe" : "");
            csc = data + "/DotNetSdkRoslyn/csc.dll";
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var sb = new StringBuilder("-nologo -nostdlib+ -target:library -langversion:9.0 -debug:portable -utf8output\n");
            foreach (var d in EditorUserBuildSettings.activeScriptCompilationDefines.Append("UNITY_EDITOR").Distinct()) sb.Append("-d:" + d + "\n");
            void Ref(string path) { if (seen.Add(Path.GetFileNameWithoutExtension(path))) sb.Append("-r:\"" + path + "\"\n"); }
            foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (a.IsDynamic) continue;
                string loc;
                try { loc = a.Location; } catch { continue; }
                if (!string.IsNullOrEmpty(loc) && File.Exists(loc)) Ref(loc);
            }
            Ref(data + $"/MonoBleedingEdge/lib/mono/unityjit-{(windows ? "win32" : mac ? "macos" : "linux")}/Facades/netstandard.dll");
            refs = dir + "/refs.rsp";
            File.WriteAllText(refs, sb.ToString());
        }

        /// Any thread. Returns an error message, or null.
        public static string Build(string code, out byte[] dll, out byte[] pdb)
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
            File.WriteAllText(stem + ".cs",
                Usings + "\n" + own + "#pragma warning disable\npublic static class CrewRun" + n + " { public static object Go() {\n#line " + (first + 1) + " \"agent.cs\"\n" +
                string.Join("\n", lines.Skip(first)) + "\n#line hidden\nreturn null; } }\n");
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

        /// Any thread. Builds whole script files for a running game. Returns an error message, or null.
        public static string BuildScripts(string[] files, out string dll)
        {
            dll = $"{dir}/run-live-{pid}-{Interlocked.Increment(ref counter)}-{Guid.NewGuid():N}.dll";
            return Csc($"-out:\"{dll}\" " + string.Join(" ", files.Select(f => "\"" + f + "\"")));
        }

        static string Csc(string args)
        {
            var p = new Process { StartInfo = new ProcessStartInfo(dotnet, $"\"{csc}\" -shared -noconfig @\"{refs}\" {args}")
                { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, StandardOutputEncoding = Encoding.UTF8 } };
            p.StartInfo.EnvironmentVariables["DOTNET_HOST_PATH"] = dotnet;
            p.Start();
            var output = p.StandardOutput.ReadToEnd();
            p.WaitForExit();
            if (p.ExitCode == 0) return null;
            var errors = Error.Matches(output).Cast<Match>().Select(m => $"line {m.Groups[1].Value}: {m.Groups[2].Value.Trim()}").Take(12).ToList();
            return errors.Count > 0 ? string.Join("\n", errors) : output.Trim();
        }
    }
}
