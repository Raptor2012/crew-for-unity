using System.IO;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace Crew
{
    /// Connects agents to this project: keeps the server they run in Library/Crew, and writes the
    /// config that points at it.
    public static class Setup
    {
        const string Config = ".mcp.json", Server = "Library/Crew/crew.mjs";

        static bool? connected;

        /// Package folders move with every update, so agents run a copy that stays put.
        public static void CopyServer()
        {
            try
            {
                var package = UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(Setup).Assembly);
                var from = package.resolvedPath + "/Server~/crew.mjs";
                var text = File.ReadAllText(from);
                if (!File.Exists(Server) || File.ReadAllText(Server) != text) File.WriteAllText(Server, text);
            }
            catch (System.Exception e) { Debug.LogWarning("Crew couldn't copy its agent server: " + e.Message); }
        }

        static bool Connected
        {
            get
            {
                if (connected == null)
                    try { connected = File.Exists(Config) && JObject.Parse(File.ReadAllText(Config))["mcpServers"]?["crew"] != null; }
                    catch { connected = false; }
                return connected.Value;
            }
        }

        static JObject Entry(string script) => new JObject { ["command"] = "node", ["args"] = new JArray(script) };

        static void Connect()
        {
            var root = new JObject();
            if (File.Exists(Config))
                try { root = JObject.Parse(File.ReadAllText(Config)); }
                catch { EditorUtility.DisplayDialog("Crew", "The .mcp.json in this project isn't valid JSON, so it was left alone. Fix it and try again.", "OK"); return; }
            if (!(root["mcpServers"] is JObject servers)) root["mcpServers"] = servers = new JObject();
            servers["crew"] = Entry(Server);
            File.WriteAllText(Config, root.ToString(Formatting.Indented) + "\n");
            connected = true;
        }

        public static void OnGUI()
        {
            EditorGUILayout.Space(8);
            if (!Connected)
            {
                EditorGUILayout.LabelField("Let Claude Code work in this Editor. Adds Crew to the project's .mcp.json.", EditorStyles.wordWrappedLabel);
                if (GUILayout.Button("Connect Claude Code")) Connect();
            }
            else EditorGUILayout.LabelField("No agents here yet. Start one in the project folder and ask it to use Crew.", EditorStyles.wordWrappedLabel);
            EditorGUILayout.Space(2);
            if (GUILayout.Button("Copy config for another agent"))
                EditorGUIUtility.systemCopyBuffer = new JObject { ["mcpServers"] = new JObject { ["crew"] = Entry(Path.GetFullPath(Server).Replace('\\', '/')) } }.ToString(Formatting.Indented);
        }
    }
}
