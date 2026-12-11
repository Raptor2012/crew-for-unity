using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using Newtonsoft.Json;
using UnityEditor;
using UnityEngine;

namespace Crew
{
    /// The box in the Crew window. What you type goes to fast.mjs, which does the work through the
    /// same bridge as any other agent. Ask for as many things at once as you like.
    /// How each one is going is kept in a file, because Unity forgets everything when the game starts.
    [InitializeOnLoad]
    public static class Ask
    {
        const string Folder = "Library/Crew/asks";
        const double StaySeconds = 30;

        class Job
        {
            public string id, request, status = "starting", said;
            public int pid;
            public double ended;
            public bool failed;
        }

        static List<Job> jobs = new List<Job>();
        static string draft = "";
        static bool focus;
        static double next;

        static Ask()
        {
            EditorApplication.update += () =>
            {
                if (EditorApplication.timeSinceStartup < next) return;
                next = EditorApplication.timeSinceStartup + 0.3;
                Refresh();
            };
        }

        static string seen = "";

        static void Refresh()
        {
            if (!Directory.Exists(Folder)) return;
            var list = new List<Job>();
            var all = new StringBuilder();
            foreach (var f in Directory.GetFiles(Folder, "*.json"))
            {
                try
                {
                    var text = File.ReadAllText(f);
                    var j = JsonConvert.DeserializeObject<Job>(text);
                    if (j == null) continue;
                    if (j.ended == 0 && j.pid != 0 && !Alive(j.pid)) { j.ended = State.Now; j.failed = true; j.said = "Stopped before it finished."; File.WriteAllText(f, JsonConvert.SerializeObject(j)); }
                    if (j.ended > 0 && State.Now - j.ended > StaySeconds) { File.Delete(f); continue; }
                    list.Add(j);
                    all.Append(text);
                }
                catch (IOException) { return; }
                catch (JsonException) { return; }
            }
            list.Sort((a, b) => string.CompareOrdinal(b.id, a.id));
            jobs = list;
            if (seen == all.ToString()) return;
            seen = all.ToString();
            CrewWindow.RepaintOpen();
        }

        static bool Alive(int pid)
        {
            try { using (var p = Process.GetProcessById(pid)) return !p.HasExited && p.ProcessName.ToLowerInvariant().Contains("node"); }
            catch (System.ArgumentException) { return false; }
            catch (System.InvalidOperationException) { return false; }
        }

        [UnityEditor.ShortcutManagement.Shortcut("Crew/Ask", KeyCode.K, UnityEditor.ShortcutManagement.ShortcutModifiers.Action | UnityEditor.ShortcutManagement.ShortcutModifiers.Shift)]
        static void Open()
        {
            CrewWindow.Open();
            focus = true;
        }

        public static void Start(string request)
        {
            var id = System.DateTime.UtcNow.Ticks.ToString();
            var file = Path.Combine(Folder, id + ".json");
            var job = new Job { id = id, request = request };
            Directory.CreateDirectory(Folder);
            try
            {
                // Nothing is piped back, so the work carries on while Unity reloads.
                using (var p = Process.Start(new ProcessStartInfo("node", $"\"Library/Crew/crew.mjs\" ask {id}") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true }))
                {
                    job.pid = p.Id;
                    File.WriteAllText(file, JsonConvert.SerializeObject(job));
                    var bytes = new UTF8Encoding(false).GetBytes(request);
                    p.StandardInput.BaseStream.Write(bytes, 0, bytes.Length);
                    p.StandardInput.Close();
                }
            }
            catch (System.ComponentModel.Win32Exception)
            {
                job.failed = true; job.said = "This needs Node.js, from nodejs.org."; job.ended = State.Now;
                File.WriteAllText(file, JsonConvert.SerializeObject(job));
            }
            Refresh();
        }

        static void Cancel(Job j)
        {
            try { using (var p = Process.GetProcessById(j.pid)) if (p.ProcessName.ToLowerInvariant().Contains("node")) p.Kill(); } catch { }
            j.said = "Cancelled."; j.ended = State.Now;
            File.WriteAllText(Path.Combine(Folder, j.id + ".json"), JsonConvert.SerializeObject(j));
            Refresh();
        }

        public static void OnGUI()
        {
            EditorGUILayout.Space(4);
            var send = Event.current.type == EventType.KeyDown && (Event.current.keyCode == KeyCode.Return || Event.current.keyCode == KeyCode.KeypadEnter) && GUI.GetNameOfFocusedControl() == "Crew ask";
            GUI.SetNextControlName("Crew ask");
            draft = EditorGUILayout.TextField(draft, GUILayout.Height(22));
            if (draft == "" && GUI.GetNameOfFocusedControl() != "Crew ask")
            {
                var r = GUILayoutUtility.GetLastRect();
                var old = GUI.color;
                GUI.color = new Color(old.r, old.g, old.b, 0.5f);
                GUI.Label(new Rect(r.x + 4, r.y + 2, r.width, r.height), "What should change?");
                GUI.color = old;
            }
            if (focus && Event.current.type == EventType.Repaint) { EditorGUI.FocusTextInControl("Crew ask"); focus = false; }
            if (send && draft.Trim() != "")
            {
                Start(draft.Trim());
                draft = "";
                GUI.FocusControl(null);
                focus = true;
                Event.current.Use();
            }
            foreach (var j in jobs.ToArray())
            {
                EditorGUILayout.BeginHorizontal();
                var old = GUI.color;
                if (j.failed) GUI.color = new Color(1f, 0.55f, 0.45f);
                EditorGUILayout.LabelField(new GUIContent(j.said ?? j.request + ": " + j.status, j.request), EditorStyles.wordWrappedMiniLabel);
                GUI.color = old;
                if (j.ended == 0 && GUILayout.Button("Cancel", EditorStyles.miniButton, GUILayout.Width(60))) Cancel(j);
                EditorGUILayout.EndHorizontal();
            }
            EditorGUILayout.Space(4);
        }
    }
}
