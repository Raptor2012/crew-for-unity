using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Crew
{
    public class Agent
    {
        public string id, name, task = "", status = "", team, role;   // team: agents from one app, which splits the work up itself
        public int color;
        public double joined, seen, acted;
        public int edits, conflicts;
        public string phase, overview;
        public double updated;
        public List<string> responses = new List<string>();
        [JsonIgnore] public bool Thinking => phase == "thinking" && updated >= acted && State.Now - updated < 90;
        [JsonIgnore] public bool Done => phase == "done" && updated >= acted;
        [JsonIgnore] public bool Working => !Done && !Thinking && (Busy || (phase == "working" && State.Now - updated < 90));
        public List<string> notices = new List<string>();
        [JsonIgnore] public bool Human => id == State.You;
        [JsonIgnore] public Color Tint => Human ? Color.white : State.Palette[color % State.Palette.Length];
        [JsonIgnore] public bool Busy => State.Now - acted < 2.5;
        [JsonIgnore] public string Role => role ?? (role = Guess(name + " " + task));

        /// The kinds of work that have a face, in the order of the colours in State.Palette.
        public static readonly string[] Roles = { "builder", "coder", "lighting", "painter", "interface", "effects", "sound", "lead" };
        static readonly string[] Signs = { null, "cod|script|logic|gameplay|bug|fix|program|physic", "light|sun|night|sky|fog|mood|camera", "paint|materi|color|colour|textur|look|art", "ui|hud|menu|score|interface|button|text", "effect|vfx|fx|particle|explo|spark|weather|rain|snow", "sound|audio|music", "lead|boss|main|director|manager|producer|foreman" };

        static string Guess(string from)
        {
            // Whatever the agent called itself says it best, so the earliest word wins.
            var best = 0; var at = int.MaxValue;
            for (var i = 1; i < Signs.Length; i++)
            {
                var m = System.Text.RegularExpressions.Regex.Match(from, @"\b(" + Signs[i] + (Signs[i].StartsWith("ui|") ? @")\b" : ")"), System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                if (m.Success && m.Index < at) { at = m.Index; best = i; }
            }
            return Roles[best];
        }

        [JsonIgnore] public string Letter
        {
            get
            {
                if (Human) return "You";
                var words = name.Split(new[] { ' ', '-', '_' }, StringSplitOptions.RemoveEmptyEntries);
                return words.Length > 1 ? words[0].Substring(0, 1).ToUpperInvariant() + words[1].Substring(0, 1).ToUpperInvariant() : name.Substring(0, Math.Min(2, name.Length));
            }
        }
    }

    public class Claim
    {
        public int obj;          // scene object (0 when this is a file)
        public string gid;       // re-resolves obj after the scene reloads
        public string path;      // asset path, when this is a file
        public string label, agent, doing;
        public bool pinned;      // claimed on purpose, as opposed to by touching it
        public double touched;
    }

    public class FeedItem { public double t; public string agent, name, text; public int color = -1; public bool conflict; }

    /// Who is here, what they hold, what they did. Main thread only. Survives domain reloads.
    [InitializeOnLoad]
    public static class State
    {
        public const string You = "you";
        const double AutoClaimSeconds = 90, IdleSeconds = 600;

        public static readonly Color[] Palette =
        {
            new Color(0.36f, 0.58f, 1f), new Color(0.20f, 0.82f, 0.70f), new Color(1f, 0.72f, 0.20f),
            new Color(0.93f, 0.45f, 0.72f), new Color(0.68f, 0.52f, 1f), new Color(0.98f, 0.52f, 0.36f),
            new Color(0.62f, 0.82f, 0.28f), new Color(0.95f, 0.86f, 0.68f),
        };

        class Saved
        {
            public List<Agent> agents = new List<Agent>();
            public List<Claim> claims = new List<Claim>();
            public List<FeedItem> feed = new List<FeedItem>();
            public Dictionary<int, string> makers = new Dictionary<int, string>();   // scene object -> agent that created it
            public List<Agent> away = new List<Agent>();   // gone quiet, back as soon as they call again
            public bool autoRefreshOff;
        }

        static Saved s = new Saved();
        static readonly Dictionary<int, Claim> byObj = new Dictionary<int, Claim>();
        static readonly Dictionary<string, Claim> byPath = new Dictionary<string, Claim>(StringComparer.OrdinalIgnoreCase);
        static readonly HashSet<int> ancestors = new HashSet<int>();
        static double nextSweep;

        public static int Version { get; private set; }
        /// The agent whose command is running right now, or null.
        public static string Current;

        public static double Now => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0;
        public static IReadOnlyList<Agent> Agents => s.agents;
        public static IReadOnlyList<Claim> Claims => s.claims;
        public static IReadOnlyList<FeedItem> Feed => s.feed;
        public static int AgentCount => s.agents.Count(a => !a.Human);

        static State()
        {
            var json = SessionState.GetString("Crew.State", "");
            if (json != "") try { s = JsonConvert.DeserializeObject<Saved>(json) ?? new Saved(); } catch { s = new Saved(); }
            Reindex();
            AssemblyReloadEvents.beforeAssemblyReload += () =>
            {
                ResolvePendingIds();
                SessionState.SetString("Crew.State", JsonConvert.SerializeObject(s));
            };
            EditorSceneManager.sceneClosing += (_, __) => ResolvePendingIds();
            EditorSceneManager.sceneSaved += _ => ResolvePendingIds();
            EditorApplication.playModeStateChanged += mode =>
            {
                if (mode == PlayModeStateChange.ExitingEditMode) ResolvePendingIds();
            };
            EditorApplication.update += Sweep;
        }

        // Claims use instance IDs immediately. A new unsaved hierarchy only needs
        // a global ID if it survives long enough to cross a scene or domain reload.
        static void ResolvePendingIds()
        {
            var pending = s.claims.Where(c => c.path == null && c.gid == null &&
                EditorUtility.InstanceIDToObject(c.obj) is GameObject).ToArray();
            if (pending.Length == 0) return;
            var objects = pending.Select(c => EditorUtility.InstanceIDToObject(c.obj)).ToArray();
            var ids = new GlobalObjectId[objects.Length];
            GlobalObjectId.GetGlobalObjectIdsSlow(objects, ids);
            for (int i = 0; i < ids.Length; i++) pending[i].gid = ids[i].ToString();
        }

        public static void Changed() { Version++; Reindex(); Presence.Repaint(); }

        static void Reindex()
        {
            byObj.Clear(); byPath.Clear(); ancestors.Clear();
            foreach (var c in s.claims)
            {
                if (c.path != null) { byPath[c.path] = c; continue; }
                byObj[c.obj] = c;
                var go = EditorUtility.InstanceIDToObject(c.obj) as GameObject;
                if (go != null) for (var t = go.transform.parent; t != null; t = t.parent) ancestors.Add(t.gameObject.GetInstanceID());
            }
        }

        // ---- agents

        public static Agent Find(string id) => id == null ? null : s.agents.FirstOrDefault(a => a.id == id);

        public static string NameOf(string id) => id == You ? "You" : Find(id)?.name ?? id ?? "Outside";

        public static Agent Join(string name, string task, string team = null, string role = null)
        {
            name = string.IsNullOrWhiteSpace(name) ? "Agent" : name.Trim();
            if (name.Length > 24) name = name.Substring(0, 24);
            var baseId = new string(name.ToLowerInvariant().Select(ch => char.IsLetterOrDigit(ch) ? ch : '-').ToArray());
            if (baseId == You) baseId = "agent";
            var id = baseId;
            var n = 1;
            while (Find(id) != null) id = baseId + "-" + ++n;
            s.away.RemoveAll(x => x.id == id);
            if (n > 1) name += " " + n;
            var a = new Agent { id = id, name = name, task = task ?? "", team = team, role = Array.IndexOf(Agent.Roles, role) >= 0 ? role : null, joined = Now, seen = Now };
            // The colour of its work, unless someone here has that one.
            var own = Array.IndexOf(Agent.Roles, a.Role);
            bool Taken(int i) => s.agents.Any(x => !x.Human && x.color == i);
            a.color = Taken(own) ? Enumerable.Range(0, 1000).First(i => i >= s.agents.Count || !Taken(i)) : own;
            s.agents.Add(a);
            Log(id, "joined" + (a.task == "" ? "" : ": " + a.task));
            UpdateAutoRefresh();
            Changed();
            return a;
        }

        /// An agent that went quiet long enough to be dropped, and has just called again.
        public static Agent Return(string id)
        {
            var a = s.away.FirstOrDefault(x => x.id == id);
            if (a == null || Find(id) != null) return null;
            s.away.Remove(a);
            a.seen = Now;
            s.agents.Add(a);
            Log(id, "came back");
            UpdateAutoRefresh();
            Changed();
            return a;
        }

        public static Agent Human()
        {
            var a = Find(You);
            if (a == null) { a = new Agent { id = You, name = "You", joined = Now }; s.agents.Add(a); }
            a.seen = a.acted = Now;
            return a;
        }

        public static void Leave(string id)
        {
            if (Find(id) == null) return;
            Log(id, "left");
            s.agents.RemoveAll(a => a.id == id);
            s.claims.RemoveAll(c => c.agent == id);
            UpdateAutoRefresh();
            Changed();
        }

        // Several agents saving half-written scripts would compile each other's mistakes, so while
        // agents are connected only the compile queue refreshes assets.
        static void UpdateAutoRefresh()
        {
            var off = AgentCount > 0;
            if (off == s.autoRefreshOff) return;
            s.autoRefreshOff = off;
            if (off) AssetDatabase.DisallowAutoRefresh(); else AssetDatabase.AllowAutoRefresh();
        }

        public static void Log(string agent, string text, bool conflict = false)
        {
            s.feed.Insert(0, new FeedItem { t = Now, agent = agent, name = agent == null ? null : NameOf(agent), text = text, color = agent == null || agent == You ? -1 : Find(agent)?.color ?? -1, conflict = conflict });
            if (s.feed.Count > 200) s.feed.RemoveRange(200, s.feed.Count - 200);
            var a = Find(agent);
            if (a != null) { a.status = text; a.acted = Now; }
            if (EditorApplication.isPlaying) Playtest.Did(agent, text);
            Version++;
        }

        public static void Notify(string agent, string text)
        {
            var a = Find(agent);
            if (a != null && !a.Human) a.notices.Add(text);
        }

        // ---- claims

        public static Claim ClaimOn(int obj) => byObj.TryGetValue(obj, out var c) ? c : null;
        public static Claim ClaimOn(string path) => path != null && byPath.TryGetValue(path, out var c) ? c : null;
        public static bool IsAncestorOfClaim(int obj) => ancestors.Contains(obj);

        public static void Made(int obj, string agent) => s.makers[obj] = agent;
        /// Their own, or a helper's from the same app that is only held by having touched it. What they
        /// hold on purpose, and files, stay theirs.
        public static bool Together(Claim c, string agent) => c.agent == agent || !c.pinned && c.path == null && Find(c.agent)?.team is string team && Find(agent)?.team == team;

        public static bool MadeBy(int obj, string agent) => s.makers.TryGetValue(obj, out var m) && m == agent;

        /// The claim covering an object: its own, or the nearest claimed ancestor's. An automatic claim
        /// doesn't reach things someone else made underneath, so agents can share a parent object.
        public static Claim Covering(GameObject go)
        {
            if (go == null || byObj.Count == 0) return null;
            string maker = null;
            for (var t = go.transform; t != null; t = t.parent)
            {
                var id = t.gameObject.GetInstanceID();
                if (byObj.TryGetValue(id, out var c) && (c.pinned || maker == null || maker == c.agent)) return c;
                if (maker == null) s.makers.TryGetValue(id, out maker);
            }
            return null;
        }

        /// Someone else's deliberate claim on any ancestor.
        public static Claim LockedAbove(GameObject go, string agent)
        {
            for (var t = go.transform.parent; t != null; t = t.parent)
                if (byObj.TryGetValue(t.gameObject.GetInstanceID(), out var c) && c.pinned && c.agent != agent) return c;
            return null;
        }

        /// What a claim is, and what would end it, for the agent it stopped.
        public static string Describe(Claim c)
        {
            var what = Label(c);
            if (c.agent == You) return $"the user placed {what} by hand, so leave it alone unless they unlock it";
            if (c.pinned) return $"{NameOf(c.agent)} has claimed {what} until they release it";
            return $"{NameOf(c.agent)} is working on {what}, and it frees up in about {FreesIn(c)} s if they leave it alone";
        }

        public static int FreesIn(Claim c) => Math.Max(1, (int)(AutoClaimSeconds - (Now - c.touched)));

        public static string Label(Claim c) => c.path ?? (EditorUtility.InstanceIDToObject(c.obj) is GameObject go && go != null ? PathOf(go) : c.label);

        /// A claim held by someone else at or below this object (moving a parent moves their piece).
        public static Claim ForeignBelow(int obj, string agent)
        {
            if (!ancestors.Contains(obj)) return null;
            foreach (var c in s.claims)
            {
                if (c.path != null || Together(c, agent)) continue;
                var go = EditorUtility.InstanceIDToObject(c.obj) as GameObject;
                if (go == null) continue;
                for (var t = go.transform.parent; t != null; t = t.parent)
                    if (t.gameObject.GetInstanceID() == obj) return c;
            }
            return null;
        }

        /// Null on success, otherwise the claim that is in the way.
        public static Claim TryClaim(string agent, GameObject go, bool pinned, string doing, bool created = false)
        {
            var id = go.GetInstanceID();
            var other = Covering(go);
            if (other == null || Together(other, agent)) other = ForeignBelow(id, agent);
            if (other != null && !Together(other, agent)) return other;
            var c = ClaimOn(id);
            if (c == null)
            {
                c = new Claim { obj = id, agent = agent, label = PathOf(go), gid = created && !EditorApplication.isPlaying ? null : GlobalObjectId.GetGlobalObjectIdSlow(go).ToString() };
                s.claims.Add(c);
                byObj[id] = c;
                for (var t = go.transform.parent; t != null; t = t.parent) ancestors.Add(t.gameObject.GetInstanceID());
            }
            c.pinned |= pinned; c.touched = Now; c.doing = doing ?? c.doing;
            return null;
        }

        public static Claim TryClaim(string agent, string path, bool pinned, string doing)
        {
            var c = ClaimOn(path);
            if (c != null && !Together(c, agent)) return c;
            if (c == null)
            {
                c = new Claim { path = path, agent = agent, label = path };
                s.claims.Add(c);
                byPath[path] = c;
            }
            c.pinned |= pinned; c.touched = Now; c.doing = doing ?? c.doing;
            return null;
        }

        /// Your own edits always win: whoever held the object loses it and is told.
        public static void HumanTook(GameObject go, string doing)
        {
            Human();
            for (Claim c; (c = Covering(go)) != null && c.agent != You || (c = ForeignBelow(go.GetInstanceID(), You)) != null;)
            {
                s.claims.Remove(c);
                Notify(c.agent, $"The user edited {PathOf(go)} by hand, so your claim on {Label(c)} is gone. Leave it as they put it.");
                Reindex();
            }
            TryClaim(You, go, true, doing);
            Log(You, doing);
            Changed();
        }

        public static void Release(Claim c) { s.claims.Remove(c); Changed(); }
        public static int ReleaseAll(string agent) { var n = s.claims.RemoveAll(c => c.agent == agent); Changed(); return n; }

        static void Sweep()
        {
            if (Now < nextSweep) return;
            nextSweep = Now + 2;
            var gone = s.agents.Where(a => !a.Human && Now - a.seen > IdleSeconds).Select(a => a.id).ToList();
            foreach (var id in gone) { s.away.RemoveAll(a => a.id == id); s.away.Add(Find(id)); Leave(id); }
            var remapped = false;
            var removed = s.claims.RemoveAll(c =>
            {
                if (c.path == null && EditorUtility.InstanceIDToObject(c.obj) == null)
                {
                    // Scene reloads and Play Mode give objects new ids.
                    if (c.gid != null && GlobalObjectId.TryParse(c.gid, out var g) && GlobalObjectId.GlobalObjectIdentifierToObjectSlow(g) is GameObject go)
                    {
                        c.obj = go.GetInstanceID();
                        remapped = true;
                    }
                    else return !EditorApplication.isPlayingOrWillChangePlaymode;
                }
                return !c.pinned && Now - c.touched > AutoClaimSeconds;
            });
            if (removed > 0 || remapped) Changed();
        }

        public static string PathOf(GameObject go)
        {
            var p = go.name;
            for (var t = go.transform.parent; t != null; t = t.parent) p = t.name + "/" + p;
            return p;
        }
    }
}
