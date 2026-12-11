using System.IO;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace Crew
{
    /// Connects agents to this project: keeps the server they run in Library/Crew, and writes the
    /// config that points at it. Each app reads its own file from the project folder.
    public static class Setup
    {
        const string Server = "Library/Crew/crew.mjs";
        const int Timeout = 300; // Seconds. A compile can outlast what Codex and Antigravity allow by default.

        abstract class App
        {
            public string name, file;
            bool? connected;

            public virtual bool Here => true;

            /// What is left for the user to do once connected, if anything.
            public virtual void Finish() { }

            public bool Connected
            {
                get
                {
                    if (connected == null)
                        try { connected = File.Exists(file) && Has(File.ReadAllText(file)); }
                        catch { connected = false; }
                    return connected.Value;
                }
            }

            /// Returns what went wrong, or null.
            public string Connect()
            {
                try
                {
                    var text = File.Exists(file) ? File.ReadAllText(file) : "";
                    if (!Has(text))
                    {
                        text = Add(text);
                        var folder = Path.GetDirectoryName(file);
                        if (folder != "") Directory.CreateDirectory(folder);
                        File.WriteAllText(file, text);
                    }
                    connected = true;
                    return null;
                }
                catch (JsonException) { return $"The {file} in this project isn't valid JSON, so it was left alone. Fix it and try again."; }
                catch (System.Exception e) { return $"Couldn't write {file}: {e.Message}"; }
            }

            protected abstract bool Has(string text);
            protected abstract string Add(string text);
        }

        class JsonApp : App
        {
            public int timeout;

            protected static JObject Parse(string text) => string.IsNullOrWhiteSpace(text) ? new JObject() : JObject.Parse(text);

            protected override bool Has(string text) => (Parse(text)["mcpServers"] as JObject)?["crew"] != null;

            protected override string Add(string text)
            {
                var root = Parse(text);
                Add(root);
                return root.ToString(Formatting.Indented) + "\n";
            }

            protected virtual void Add(JObject root)
            {
                if (!(root["mcpServers"] is JObject servers)) root["mcpServers"] = servers = new JObject();
                var entry = Entry(Server);
                if (timeout > 0) entry["timeoutSeconds"] = timeout;
                servers["crew"] = entry;
            }
        }

        /// Unity's own Assistant, when its package is in the project.
        class UnityAi : JsonApp
        {
            bool? here;

            public override bool Here => (here ?? (here = UnityEditor.PackageManager.PackageInfo.FindForAssetPath("Packages/com.unity.ai.assistant") != null)).Value;

            protected override bool Has(string text) => base.Has(text) && (bool?)Parse(text)["enabled"] == true;

            protected override void Add(JObject root)
            {
                base.Add(root);
                root["enabled"] = true;
                root["mcpServers"]["crew"] = Entry(Path.GetFullPath(Server).Replace('\\', '/')); // It may not start in the project folder.
            }

            public override void Finish()
            {
                SettingsService.OpenProjectSettings("Project/AI/Assistant MCP Extensions");
                EditorUtility.DisplayDialog("Crew", "Two more steps, in the Project Settings window: set Tool Call Timeout to 300, and press Refresh File and Servers.", "OK");
            }
        }

        class TomlApp : App
        {
            protected override bool Has(string text) => Regex.IsMatch(text, @"^\s*\[\s*mcp_servers\s*\.\s*[""']?crew[""']?\s*\]", RegexOptions.Multiline);

            // A new table at the end can't disturb what is already there, so the rest is left as it is.
            protected override string Add(string text) => (text == "" ? "" : text.TrimEnd() + "\n\n") +
                $"[mcp_servers.crew]\ncommand = \"node\"\nargs = [\"{Server}\"]\ntool_timeout_sec = {Timeout}\n";
        }

        static readonly App[] apps =
        {
            new JsonApp { name = "Claude Code", file = ".mcp.json" },
            new TomlApp { name = "Codex", file = ".codex/config.toml" },
            new JsonApp { name = "Antigravity", file = ".agents/mcp_config.json", timeout = Timeout },
            new UnityAi { name = "Unity AI", file = "UserSettings/mcp.json" },
        };

        /// Package folders move with every update, so agents run a copy that stays put.
        public static void CopyServer()
        {
            try
            {
                var package = UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(Setup).Assembly);
                foreach (var from in Directory.GetFiles(package.resolvedPath + "/Server~", "*.mjs"))
                {
                    var to = Path.GetDirectoryName(Server) + "/" + Path.GetFileName(from);
                    var text = File.ReadAllText(from);
                    if (!File.Exists(to) || File.ReadAllText(to) != text) File.WriteAllText(to, text);
                }
            }
            catch (System.Exception e) { Debug.LogWarning("Crew couldn't copy its agent server: " + e.Message); }
        }

        static JObject Entry(string script) => new JObject { ["command"] = "node", ["args"] = new JArray(script) };

        /// Connects an app by name, as the buttons do. Returns what went wrong, or null.
        public static string Connect(string name)
        {
            foreach (var app in apps) if (app.name == name) return app.Connect();
            return "Crew doesn't know " + name + ".";
        }

        public static void OnGUI()
        {
            EditorGUILayout.Space(8);
            var any = false;
            foreach (var app in apps) any |= app.Connected;
            EditorGUILayout.LabelField(any
                ? "No agents here yet. Open this project in a connected app and ask it to use Crew."
                : "Let your AI app work in this Editor. Adds Crew to its settings for this project.", EditorStyles.wordWrappedLabel);
            EditorGUILayout.Space(2);
            foreach (var app in apps)
            {
                if (!app.Here) continue;
                using (new EditorGUI.DisabledScope(app.Connected))
                    if (GUILayout.Button(new GUIContent(app.Connected ? app.name + " is connected" : "Connect " + app.name, app.file)))
                    {
                        var error = app.Connect();
                        if (error != null) EditorUtility.DisplayDialog("Crew", error, "OK");
                        else app.Finish();
                        GUIUtility.ExitGUI();
                    }
            }
            if (GUILayout.Button("Copy config for any other agent"))
                EditorGUIUtility.systemCopyBuffer = new JObject { ["mcpServers"] = new JObject { ["crew"] = Entry(Path.GetFullPath(Server).Replace('\\', '/')) } }.ToString(Formatting.Indented);
        }
    }
}
