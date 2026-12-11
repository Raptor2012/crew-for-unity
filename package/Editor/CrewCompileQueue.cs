using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEditor.Compilation;

namespace Crew
{
    /// One asset refresh and compile for everyone's changes, once everyone with changes is ready.
    [InitializeOnLoad]
    public static class CompileQueue
    {
        const double WaitForOthers = 45, QuietAuthor = 20;

        class Saved
        {
            public int ticket, done;
            public string phase = "idle";      // idle, queued, compiling
            public double asked;
            public List<string> ready = new List<string>(), next = new List<string>(), errors = new List<string>();
            public Dictionary<string, string> writers = new Dictionary<string, string>();
        }

        static readonly Saved s;
        static int settle;

        static CompileQueue()
        {
            s = JsonConvert.DeserializeObject<Saved>(SessionState.GetString("Crew.Compile", "{}")) ?? new Saved();
            CompilationPipeline.assemblyCompilationFinished += (_, messages) =>
            {
                foreach (var m in messages.Where(m => m.type == CompilerMessageType.Error)) s.errors.Add(m.message);
                Save();
            };
            // Auto Refresh is off while agents are connected, so coming back to Unity asks the queue instead.
            EditorApplication.focusChanged += focused => { if (focused && State.AgentCount > 0 && s.phase == "idle") Request(State.You); };
        }

        static void Save() => SessionState.SetString("Crew.Compile", JsonConvert.SerializeObject(s));

        public static string Label
        {
            get
            {
                if (s.phase == "compiling") return "Compiling";
                if (s.phase != "queued") return null;
                var who = Blockers().Select(State.NameOf).ToList();
                return who.Count == 0 ? "Compile queued" : "Compile queued, waiting for " + string.Join(", ", who);
            }
        }

        public static void Wrote(string path, string agent) { s.writers[path] = agent; s.ready.Remove(agent); Save(); }

        static IEnumerable<string> Blockers() => s.writers.Values.Distinct().Where(id =>
        {
            var a = State.Find(id);
            return a != null && !s.ready.Contains(id) && State.Now - a.acted < QuietAuthor;
        });

        public static int Request(string agent)
        {
            int ticket;
            if (s.phase == "compiling") { s.next.Add(agent); ticket = s.ticket + 1; }
            else
            {
                if (s.phase == "idle") { s.ticket++; s.phase = "queued"; s.asked = State.Now; }
                if (!s.ready.Contains(agent)) s.ready.Add(agent);
                ticket = s.ticket;
            }
            Save();
            return ticket;
        }

        public static void Tick()
        {
            if (s.phase == "queued")
            {
                if (EditorApplication.isPlayingOrWillChangePlaymode || Live.Settling) return;
                if (Blockers().Any() && State.Now - s.asked < WaitForOthers) return;
                s.phase = "compiling";
                s.errors.Clear();
                settle = 0;
                Save();
                State.Changed();
                AssetDatabase.Refresh();
            }
            else if (s.phase == "compiling")
            {
                if (EditorApplication.isCompiling || EditorApplication.isUpdating) { settle = 0; return; }
                if (++settle < 5) return;
                s.phase = "idle";
                s.done = s.ticket;
                s.ready.Clear();
                s.writers.Clear();
                State.Log(null, s.errors.Count > 0 ? $"Compile failed, {s.errors.Count} error{(s.errors.Count == 1 ? "" : "s")}" : "Compile finished", s.errors.Count > 0);
                var next = s.next;
                s.next = new List<string>();
                foreach (var a in next) Request(a);
                Save();
                State.Changed();
            }
        }

        public static JObject Status(int ticket)
        {
            if (s.done < ticket) return new JObject { ["pending"] = Label ?? "queued" };
            var r = new JObject { ["compiled"] = s.errors.Count == 0 && !EditorUtility.scriptCompilationFailed, ["errors"] = new JArray(s.errors.Distinct().Take(30)) };
            if (s.errors.Count == 0 && EditorUtility.scriptCompilationFailed) r["note"] = "Scripts were already failing to compile before this.";
            return r;
        }
    }
}
