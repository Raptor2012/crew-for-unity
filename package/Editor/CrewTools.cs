using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Crew
{
    public class ConflictException : Exception { public ConflictException(string m) : base(m) { } }

    /// DestroyImmediate in agent code is rewritten to this: it checks ownership first and can be undone.
    public static class Guard
    {
        // Destroy waits for the end of the frame, after Crew has looked at what changed.
        public static void Destroy(Object o, float delay) => Destroy(o);

        public static void Destroy(Object o, bool allowAssets = false)
        {
            if (o == null) return;
            var go = o as GameObject;
            if (go == null && o is Component comp) go = comp.gameObject;
            if (go == null || EditorUtility.IsPersistent(o) || (go.hideFlags & HideFlags.DontSaveInEditor) != 0) { Object.DestroyImmediate(o, allowAssets); return; }
            // Your own things are yours to delete, wherever they sit.
            var mine = State.MadeBy(go.GetInstanceID(), State.Current) || Tools.Before != null && !Tools.Before.Has(go.GetInstanceID());
            var c = mine ? State.ClaimOn(go.GetInstanceID()) : State.Covering(go);
            if (c == null || State.Together(c, State.Current)) c = State.ForeignBelow(go.GetInstanceID(), State.Current);
            if (c != null && !State.Together(c, State.Current)) throw new ConflictException($"can't delete {State.PathOf(go)}, because {State.Describe(c)}");
            Undo.DestroyObjectImmediate(o);
        }
    }

    public static class Tools
    {
        internal static string PlayOwner
        {
            get => SessionState.GetString("Crew.Play", "");
            set => SessionState.SetString("Crew.Play", value ?? "");
        }

        [InitializeOnLoadMethod]
        static void Init()
        {
            EditorApplication.playModeStateChanged += s =>
            {
                if (s == PlayModeStateChange.ExitingEditMode && PlayOwner == "") { PlayOwner = State.You; State.Human(); State.Log(State.You, "pressed Play"); }
                // With this off, the game stands still whenever Unity isn't the window in front, and an agent waits
                // for nothing. It is on while an agent plays, and back to what the project says after.
                if (s == PlayModeStateChange.EnteredPlayMode && PlayOwner != State.You && !Application.runInBackground) { SessionState.SetBool("Crew.Background", true); Application.runInBackground = true; }
                if (s == PlayModeStateChange.EnteredEditMode && SessionState.GetBool("Crew.Background", false)) { SessionState.EraseBool("Crew.Background"); PlayerSettings.runInBackground = false; }
                if (s == PlayModeStateChange.EnteredEditMode) PlayOwner = "";
                State.Changed();
            };
        }

        /// The scene as it was when the running command started.
        public static Shadow Before;

        public static string PlayLabel => EditorApplication.isPlayingOrWillChangePlaymode ? "Play Mode: " + State.NameOf(PlayOwner) : null;

        public static bool KeepRunning => EditorApplication.isPlaying && !EditorApplication.isPaused && State.AgentCount > 0;

        /// Any thread.
        public static string Forbidden(string code)
        {
            if (Regex.IsMatch(code, @"EnterPlaymode|ExitPlaymode|isPlaying\s*=[^=]")) return "Use the play and stop tools, so other agents' edits aren't lost.";
            if (Regex.IsMatch(code, @"AssetDatabase\s*\.\s*Refresh|RequestScriptCompilation")) return "Use the compile tool. It batches everyone's changes into one refresh.";
            if (Regex.IsMatch(code, @"EditorApplication\s*\.\s*Exit\b")) return "Agents can't close the Editor.";
            return null;
        }

        public static string HoldReason(Job job)
        {
            if (EditorApplication.isCompiling || EditorApplication.isUpdating) return "The Editor is still compiling or importing.";
            if (GUIUtility.hotControl != 0) return "The user is dragging something in the Editor.";
            if (EditorApplication.isPlaying != EditorApplication.isPlayingOrWillChangePlaymode || Live.Settling) return "The game is starting or stopping.";
            if (job.tool == "play" && !EditorApplication.isPlaying)
            {
                var busy = State.Agents.FirstOrDefault(a => !a.Human && a.id != job.agent && a.Busy);
                if (busy != null) return $"{busy.name} is still editing.";
            }
            if (job.tool == "run" && Regex.IsMatch((string)job.args["code"] ?? "", @"\b(OpenScene|NewScene|CloseScene)\s*\("))
            {
                var c = State.Claims.FirstOrDefault(x => x.path == null && !State.Together(x, job.agent));
                if (c != null) return $"Can't change scenes, because {State.Describe(c)}.";
            }
            return null;
        }

        public static JObject Do(Job job)
        {
            if (job.tool == "join")
            {
                var a = State.Join((string)job.args["name"], (string)job.args["task"], (string)job.args["team"], (string)job.args["role"]);
                var r = Status();
                r["agent"] = a.id;
                return r;
            }
            if (job.tool == "status") return Status();
            if (job.tool == "playing") return new JObject { ["playing"] = EditorApplication.isPlaying };
            if (job.tool == "context") return Context.Read();
            if (job.tool == "compile_status") return CompileQueue.Status((int)job.args["ticket"]);

            if ((job.tool == "layout" || job.tool == "run") && job.agent == null && job.args["name"] != null)
            {
                var keep = false;
                var joined = State.Join((string)job.args["name"], (string)job.args["doing"], (string)job.args["team"], (string)job.args["role"]);
                job.agent = joined.id;
                try
                {
                    var result = Do(job);
                    keep = (bool?)job.args["once"] != true;
                    if (keep) result["agent"] = joined.id;
                    return result;
                }
                finally { if (!keep) State.Leave(joined.id); }
            }

            var agent = State.Find(job.agent) ?? State.Return(job.agent);
            if (agent == null || agent.Human) return Err("Unknown agent id. Call join first, and pass the id it returns as agent.");
            switch (job.tool)
            {
                case "report":
                    var phase = (string)job.args["phase"];
                    var overview = ((string)job.args["overview"])?.Trim();
                    var response = ((string)job.args["response"])?.Trim();
                    if (phase != "thinking" && phase != "working" && phase != "done") return Err("Use thinking, working or done.");
                    if (string.IsNullOrEmpty(overview) || overview.Length > 120 || response?.Length > 2000)
                        return Err("Supply a short overview (1-120 characters) and an optional response up to 2000 characters.");
                    agent.phase = phase;
                    agent.overview = overview;
                    agent.updated = State.Now;
                    agent.responses.Insert(0, string.IsNullOrEmpty(response) ? overview : overview + "\n" + response);
                    if (agent.responses.Count > 12) agent.responses.RemoveAt(12);
                    State.Changed();
                    return new JObject { ["reported"] = true };
                case "ping": return new JObject();
                case "leave": State.Leave(agent.id); return new JObject { ["left"] = true };
                case "claim": return Claim(agent, job.args);
                case "release": return Release(agent, job.args);
                case "layout": return EditorApplication.isPlaying ? Run(agent, job) : Layout.Edit(agent, job);
                case "run": return Run(agent, job);
                case "edit_file": return EditFile(agent, job.args);
                case "look": return Look(job.args);
                case "compile":
                    State.Log(agent.id, "asked to compile");
                    State.Changed();
                    var ticket = CompileQueue.Request(agent.id);
                    if (EditorApplication.isPlaying) return new JObject { ["note"] = "The game is running, so this happens when it stops. Scripts written since it started are already live." };
                    return new JObject { ["ticket"] = ticket };
                case "load": return Live.Load(agent.id, (string)job.args["dll"], (string)job.args["path"]);
                case "play":
                    var goal = (string)job.args["goal"];
                    if (EditorApplication.isPlaying)
                    {
                        if (!string.IsNullOrWhiteSpace(goal)) Playtest.Open(agent.id, goal);
                        return new JObject { ["playing"] = true };
                    }
                    if (EditorUtility.scriptCompilationFailed) return Err("The game can't start until the scripts compile. Run compile to see the errors.");
                    PlayOwner = agent.id;
                    State.Log(agent.id, "started Play Mode");
                    Playtest.Open(agent.id, goal);
                    EditorApplication.EnterPlaymode();
                    return new JObject { ["playing"] = true };
                case "stop":
                    if (EditorApplication.isPlaying && PlayOwner == State.You) return Err("The user is playing, so only they can stop it. You can keep working while it runs.");
                    var other = State.Agents.FirstOrDefault(a => !a.Human && a.id != agent.id && State.Now - a.acted < 30);
                    if (EditorApplication.isPlaying && other != null) return Err($"{other.name} is working in the running game, so it wasn't stopped. You can keep working while it runs.");
                    if (EditorApplication.isPlaying) { State.Log(agent.id, "stopped Play Mode"); EditorApplication.ExitPlaymode(); }
                    return new JObject { ["playing"] = false };
            }
            return Err("No such tool: " + job.tool);
        }

        static JObject Err(string m) => new JObject { ["error"] = m };

        /// How the current test of the game is going, or how the last one went.
        static JToken Test()
        {
            var t = Playtest.Last;
            if (t == null) return JValue.CreateNull();
            return new JObject
            {
                ["by"] = t.agent, ["goal"] = t.goal, ["step"] = t.step, ["running"] = Playtest.Running, ["seconds"] = (int)t.Seconds,
                ["passed"] = t.passed, ["failed"] = t.failed, ["errors"] = t.errors,
                ["problems"] = new JArray(t.entries.Where(e => e.kind == Playtest.Kind.Failed || e.kind == Playtest.Kind.Error).Take(8).Select(e => e.text)),
            };
        }

        static JObject Status() => new JObject
        {
            ["project"] = Path.GetFileName(Path.GetFullPath(".")),
            ["scene"] = SceneManager.GetActiveScene().path,
            ["playMode"] = PlayLabel,
            ["compile"] = CompileQueue.Label,
            ["playtest"] = Test(),
            ["agents"] = new JArray(State.Agents.Select(a => new JObject { ["id"] = a.id, ["name"] = a.name, ["role"] = a.Role, ["task"] = a.task, ["last"] = a.status, ["overview"] = a.overview, ["phase"] = a.Thinking ? "thinking" : a.Done ? "done" : a.Working ? "working" : "idle", ["secondsAgo"] = (int)(State.Now - a.acted) })),
            ["claims"] = new JArray(State.Claims.Select(c => new JObject { ["what"] = State.Label(c), ["id"] = c.path == null ? new JValue(c.obj) : JValue.CreateNull(), ["by"] = c.agent, ["frees"] = c.pinned ? "when released" : $"in {State.FreesIn(c)} s" })),
        };

        // ---- claims

        static List<GameObject> FindObjects(string target)
        {
            var m = Regex.Match(target, @"^id:(-?\d+)$");
            if (m.Success)
            {
                var go = EditorUtility.InstanceIDToObject(int.Parse(m.Groups[1].Value)) as GameObject;
                return go != null && go.scene.IsValid() ? new List<GameObject> { go } : new List<GameObject>();
            }
            var level = new List<Transform>();
            for (var i = 0; i < SceneManager.sceneCount; i++)
                if (SceneManager.GetSceneAt(i).isLoaded) level.AddRange(SceneManager.GetSceneAt(i).GetRootGameObjects().Select(g => g.transform));
            var parts = target.Trim('/').Split('/');
            for (var i = 0; i < parts.Length; i++)
            {
                var name = parts[i];
                level = level.Where(t => t.name == name).ToList();
                if (i < parts.Length - 1) level = level.SelectMany(t => t.Cast<Transform>()).ToList();
            }
            return level.Select(t => t.gameObject).ToList();
        }

        static string FilePath(string target)
        {
            if (string.IsNullOrEmpty(target)) return null;
            var full = Path.GetFullPath(target).Replace('\\', '/');
            var root = Path.GetFullPath(".").Replace('\\', '/') + "/";
            return full.StartsWith(root, StringComparison.OrdinalIgnoreCase) ? full.Substring(root.Length) : null;
        }

        static bool IsFile(string target) => Regex.IsMatch(target, @"^(Assets|Packages|ProjectSettings)/");

        static JObject Claim(Agent agent, JObject args)
        {
            var ok = new JArray();
            var refused = new JArray();
            foreach (var t in (args["targets"] as JArray ?? new JArray()).Select(x => (string)x))
            {
                Claim bad;
                if (IsFile(t)) bad = State.TryClaim(agent.id, FilePath(t) ?? t, true, "claimed");
                else
                {
                    var found = FindObjects(t);
                    if (found.Count != 1)
                    {
                        refused.Add(found.Count == 0 ? $"{t}: not found" : $"{t}: {found.Count} objects match. Use one of {string.Join(", ", found.Take(8).Select(g => "id:" + g.GetInstanceID()))}");
                        continue;
                    }
                    bad = State.TryClaim(agent.id, found[0], true, "claimed");
                }
                if (bad == null) ok.Add(t); else refused.Add($"{t}: {State.Describe(bad)}");
            }
            if (ok.Count > 0) State.Log(agent.id, "claimed " + string.Join(", ", ok.Select(x => ((string)x).Split('/').Last())));
            State.Changed();
            return new JObject { ["claimed"] = ok, ["refused"] = refused };
        }

        static JObject Release(Agent agent, JObject args)
        {
            if (!(args["targets"] is JArray targets)) return new JObject { ["released"] = State.ReleaseAll(agent.id) };
            var n = 0;
            foreach (var t in targets.Select(x => (string)x))
            {
                var claims = IsFile(t) ? new[] { State.ClaimOn(FilePath(t) ?? t) } : FindObjects(t).Select(g => State.ClaimOn(g.GetInstanceID())).ToArray();
                foreach (var c in claims.Where(c => c != null && c.agent == agent.id)) { State.Release(c); n++; }
            }
            return new JObject { ["released"] = n };
        }

        // ---- run

        static JObject Run(Agent agent, Job job)
        {
            Func<object> execute;
            string source;
            if (job.tool == "layout")
            {
                source = nameof(Layout);
                execute = () => Layout.Summary(Layout.Create(job.args));
            }
            else
            {
                var type = Assembly.Load(job.dll, job.pdb).GetTypes().First(t => t.Name.StartsWith("CrewRun"));
                source = type.Name;
                var entry = type.GetMethod("Go");
                execute = () => entry.Invoke(null, null);
            }
            var label = (string)job.args["doing"] ?? "ran code";
            var logs = new List<string>();
            void OnLog(string m, string st, LogType t) { if (logs.Count < 40) logs.Add(t + ": " + m); }

            var playing = EditorApplication.isPlaying;
            var clock = Stopwatch.StartNew();
            var before = Before = Shadow.Take();
            var checkMs = clock.Elapsed.TotalMilliseconds;
            Undo.IncrementCurrentGroup();
            Undo.SetCurrentGroupName(agent.name + ": " + label);
            var group = Undo.GetCurrentGroup();

            State.Current = agent.id;
            Live.Busy = true;
            try { return Run(agent, execute, source, label, logs, OnLog, playing, before, checkMs, group, clock); }
            finally { Live.Busy = false; Before = null; }
        }

        static JObject Run(Agent agent, Func<object> execute, string source, string label, List<string> logs, Application.LogCallback OnLog, bool playing, Shadow before, double checkMs, int group, Stopwatch clock)
        {
            object value = null;
            Exception failed = null;
            Application.logMessageReceived += OnLog;
            clock.Restart();
            try { value = execute(); }
            catch (TargetInvocationException e) { failed = e.InnerException ?? e; }
            catch (Exception e) { failed = e; }
            finally { Application.logMessageReceived -= OnLog; State.Current = null; }
            var runMs = clock.Elapsed.TotalMilliseconds;

            var reply = new JObject();
            if (logs.Count > 0) reply["logs"] = new JArray(logs);
            if (failed != null) reply["error"] = failed.GetType().Name + ": " + failed.Message + At(failed, source);
            else if (value != null) reply["result"] = source == nameof(Layout) ? (JObject)value : Show(value, 0);
            clock.Restart();
            Undo.FlushUndoRecordObjects();
            var after = Shadow.Take();
            if (!before.SameScenes(after))
            {
                State.Log(agent.id, label);
                State.Changed();
                reply["note"] = "The open scenes changed, so this run wasn't checked for conflicts.";
                return reply;
            }
            var changes = before.Diff(after);
            var clashes = new List<string>();
            if (failed is ConflictException) clashes.Add(failed.Message);
            foreach (var c in changes)
            {
                var other = c.file != null ? Foreign(State.ClaimOn(c.file), agent.id) : Owner(c, agent.id);
                if (other != null) clashes.Add($"{c}, but {State.Describe(other)}");
            }

            if (failed != null || clashes.Count > 0)
            {
                Undo.RevertAllDownToGroup(group);
                reply.Remove("result");
                var left = before.Restore();
                if (left.Count > 0) reply["couldNotRevert"] = new JArray(left.Select(c => c.ToString()).Take(20));
                if (clashes.Count > 0)
                {
                    agent.conflicts++;
                    reply["error"] = "Conflict, so every scene change in this run was put back: " + string.Join("; ", clashes.Distinct().Take(8)) + ". Leave that part out, or try again later."
                        + (failed == null || failed is ConflictException ? "" : " The code also threw " + reply["error"]);
                    State.Log(agent.id, "blocked: " + clashes[0], true);
                }
                else
                {
                    reply["note"] = "The code threw, so its scene changes were put back.";
                    State.Log(agent.id, label + " failed, changes put back");
                }
                State.Changed();
                return reply;
            }

            after.KeepGlow();
            Shadow.MarkDirty(changes);
            if (playing && changes.Count > 0)
            {
                var brief = Live.Record(before, after, agent.id);
                reply["note"] = "The game is running. This stays in the scene when it stops." + (brief.Count == 0 ? "" : $" Not what you did to {string.Join(", ", brief.Take(4))}{(brief.Count > 4 ? " and others" : "")}: the game made that itself, so it goes when the game stops. To keep it, change its prefab or the script that makes it.");
            }
            foreach (var c in changes) if (c.kind == "created") State.Made(c.go, agent.id);
            foreach (var id in changes.Select(c => c.go).Distinct())
            {
                var g = EditorUtility.InstanceIDToObject(id) as GameObject;
                if (g == null) continue;
                State.TryClaim(agent.id, g, false, label, created: !before.Has(id));
            }
            foreach (var f in changes.Select(c => c.file).Where(f => f != null).Distinct()) State.TryClaim(agent.id, f, false, label);
            agent.edits += changes.Count;
            State.Log(agent.id, changes.Count == 0 ? label + " (no scene changes)" : label);
            State.Changed();
            reply["changes"] = new JArray(changes.Take(40).Select(c => c + (c.kind == "deleted" || c.go == 0 ? "" : " id:" + c.go)));
            if (changes.Count > 40) reply["moreChanges"] = changes.Count - 40;
            reply["ms"] = new JObject { ["run"] = Math.Round(runMs, 1), ["check"] = Math.Round(checkMs + clock.Elapsed.TotalMilliseconds, 1), ["objects"] = after.Count };
            return reply;
        }

        static Claim Foreign(Claim x, string agent) => x != null && !State.Together(x, agent) ? x : null;

        /// The claim of someone else's that this change runs into, or null.
        static Claim Owner(Change c, string agent)
        {
            Claim Foreign(Claim x) => Tools.Foreign(x, agent);
            var go = c.Object;
            var mine = State.MadeBy(c.go, agent) || State.ClaimOn(c.go)?.agent == agent;
            var oldParent = c.parent == 0 ? null : EditorUtility.InstanceIDToObject(c.parent) as GameObject;
            if (c.kind == "deleted")
                return Foreign(State.ClaimOn(c.go))
                    ?? (mine ? null : Foreign(State.Covering(oldParent)))
                    ?? State.Claims.FirstOrDefault(x => x.path == null && !State.Together(x, agent) && EditorUtility.InstanceIDToObject(x.obj) == null);
            if (go == null) return null;
            // Adding under something is fine unless it was claimed on purpose.
            if (c.kind == "created") return State.LockedAbove(go, agent);
            if (c.kind == "reparented")
                return Foreign(State.ClaimOn(c.go)) ?? State.LockedAbove(go, agent) ?? (mine ? null : Foreign(State.Covering(oldParent))) ?? State.ForeignBelow(c.go, agent);
            // Moving or hiding a parent changes the pieces under it too.
            var reachesChildren = c.kind == "moved" || c.what == "shown" || c.what == "hidden";
            return Foreign(State.Covering(go)) ?? (reachesChildren ? State.ForeignBelow(c.go, agent) : null);
        }

        static string At(Exception e, string type)
        {
            var m = Regex.Match(e.StackTrace ?? "", Regex.Escape(type) + @"[^\n]*?\.cs:(\d+)");
            return m.Success ? " (line " + m.Groups[1].Value + ")" : "";
        }

        static JToken Show(object v, int depth)
        {
            if (v == null) return JValue.CreateNull();
            if (v is string || v.GetType().IsPrimitive) return new JValue(v);
            if (v is GameObject g) return g == null ? "(destroyed)" : State.PathOf(g) + " id:" + g.GetInstanceID();
            if (v is Object o) return o == null ? "(destroyed)" : o.name + " (" + o.GetType().Name + ") id:" + o.GetInstanceID();
            if (v is IDictionary d && depth < 4)
            {
                var r = new JObject();
                foreach (DictionaryEntry e in d) r[e.Key.ToString()] = Show(e.Value, depth + 1);
                return r;
            }
            if (v is IEnumerable en && !(v is Transform) && depth < 4) return new JArray(en.Cast<object>().Take(300).Select(x => Show(x, depth + 1)));
            if (depth < 4 && v.GetType().Name.Contains("AnonymousType"))
            {
                var r = new JObject();
                foreach (var p in v.GetType().GetProperties()) r[p.Name] = Show(p.GetValue(v), depth + 1);
                return r;
            }
            return v.ToString();
        }

        // ---- files

        static JObject EditFile(Agent agent, JObject args)
        {
            var path = FilePath((string)args["path"]);
            if (path == null || !IsFile(path)) return Err("path must be under Assets, Packages or ProjectSettings.");
            var other = State.TryClaim(agent.id, path, false, "editing");
            if (other != null)
            {
                agent.conflicts++;
                State.Log(agent.id, "blocked: " + State.Describe(other), true);
                State.Changed();
                return Err($"Nothing was written, because {State.Describe(other)}.");
            }
            if (args["content"] != null)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
                File.WriteAllText(path, (string)args["content"]);
            }
            else
            {
                if (!File.Exists(path)) return Err(path + " doesn't exist. Pass content to create it.");
                var text = File.ReadAllText(path);
                var old = (string)args["old"] ?? "";
                var at = old == "" ? -1 : text.IndexOf(old, StringComparison.Ordinal);
                if (at < 0) return Err("old wasn't found in " + path);
                if (text.IndexOf(old, at + 1, StringComparison.Ordinal) >= 0) return Err("old appears more than once in " + path);
                File.WriteAllText(path, text.Substring(0, at) + (string)args["new"] + text.Substring(at + old.Length));
            }
            CompileQueue.Wrote(path, agent.id);
            var isNew = Live.IsNew(path);
            agent.edits++;
            State.Log(agent.id, "wrote " + path);
            State.Changed();
            if (isNew) return new JObject { ["wrote"] = path, ["build"] = path };
            return new JObject { ["wrote"] = path, ["note"] = EditorApplication.isPlaying ? "The running game keeps the old version until it stops. To try something now, change values with run, or write a new script." : "Unity sees it after the compile tool runs." };
        }

        // ---- look

        static JObject Look(JObject args)
        {
            Vector3 V(JToken t) => new Vector3((float)t[0], (float)t[1], (float)t[2]);
            var target = (string)args["target"];
            Vector3 eye, at;
            var fov = 60f;
            if (target != null)
            {
                var found = FindObjects(target);
                if (found.Count != 1) return Err(found.Count == 0 ? target + ": not found" : target + ": several objects match, use id:<number>");
                var b = BoundsOf(found[0]);
                at = b.center;
                eye = at + new Vector3(1, 0.7f, -1).normalized * (b.extents.magnitude * 2.2f + 0.3f);
            }
            else if ((string)args["through"] == "game" && Camera.main != null)
            {
                eye = Camera.main.transform.position;
                at = eye + Camera.main.transform.forward;
                fov = Camera.main.fieldOfView;
            }
            else if (args["from"] != null && args["to"] != null) { eye = V(args["from"]); at = V(args["to"]); }
            else if (SceneView.lastActiveSceneView != null)
            {
                var sv = SceneView.lastActiveSceneView.camera.transform;
                eye = sv.position;
                at = eye + sv.forward;
            }
            else return Err("Pass target, or from and to.");
            if (args["from"] != null) eye = V(args["from"]);

            const int w = 960, h = 540;
            var cam = new GameObject("Crew camera") { hideFlags = HideFlags.HideAndDontSave };
            var rt = RenderTexture.GetTemporary(w, h, 24);
            var tex = new Texture2D(w, h, TextureFormat.RGB24, false);
            var active = RenderTexture.active;
            try
            {
                var c = cam.AddComponent<Camera>();
                c.enabled = false;
                c.nearClipPlane = 0.05f;
                c.farClipPlane = 500;
                c.fieldOfView = fov;
                cam.transform.position = eye;
                if (at != eye) cam.transform.LookAt(at);
                c.targetTexture = rt;
                // A few frames let auto exposure settle.
                for (var i = 0; i < 4; i++) c.Render();
                RenderTexture.active = rt;
                tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
                c.targetTexture = null;
                return new JObject { ["png"] = Convert.ToBase64String(tex.EncodeToPNG()) };
            }
            finally
            {
                RenderTexture.active = active;
                RenderTexture.ReleaseTemporary(rt);
                Object.DestroyImmediate(tex);
                Object.DestroyImmediate(cam);
            }
        }

        public static Bounds BoundsOf(GameObject go)
        {
            var b = new Bounds(go.transform.position, Vector3.one * 0.3f);
            var any = false;
            foreach (var r in go.GetComponentsInChildren<Renderer>())
                if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds);
            return b;
        }
    }
}
