using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Crew
{
    /// Working in a running game. Remembers what agents and the person change, but not what the game
    /// does by itself, and puts those changes in the scene once the game stops. New scripts run
    /// straight away; changes to ones the game already uses wait until then.
    [InitializeOnLoad]
    public static class Live
    {
        public class Ref { public string gid, path, scene; public int id, made; }   // made: the nth object made in this game
        public class Part { public string type, json; public int nth; public List<Link> links; }
        public class Link { public string path, type; public Ref to; public int id, nth; }   // to: something in the scene. id: something in memory

        public class Keep
        {
            public string kind, agent, name, tag, prefab, scene;
            public Ref at, parent;
            public int? layer, flags;
            public bool? active;
            public bool inside;          // comes with the prefab above it
            public int sibling;
            public float[] pos, rot, scale, rect;
            public List<Part> parts;
            public int? slot;            // a material in the scene, by renderer slot
        }

        class Saved
        {
            public int made;
            public bool shared;          // an agent has been here during this game
            public List<Keep> keeps = new List<Keep>(), later = new List<Keep>();   // later: needs a script that hasn't compiled
            public Dictionary<int, int> madeIds = new Dictionary<int, int>();
            public List<string> scripts = new List<string>();
            public List<int> start = new List<int>();   // everything in the scene before the game could add to it
        }

        static readonly Saved s;
        static readonly HashSet<Object> held = new HashSet<Object>();
        static readonly Dictionary<int, string> gids = new Dictionary<int, string>(), homes = new Dictionary<int, string>();   // homes: the scene it came from
        static readonly HashSet<int> known = new HashSet<int>();   // from a scene, rather than spawned by the game
        static bool started;
        static readonly List<string> thrown = new List<string>();
        static readonly List<Assembly> liveAssemblies = new List<Assembly>();

        /// An agent's command is running, so nothing that changes now is the person's doing.
        public static bool Busy;
        /// The game has stopped but its changes aren't in the scene yet.
        public static bool Settling { get; private set; }
        public static int Count => s.keeps.Count;
        public static IReadOnlyList<string> Scripts => s.scripts;
        /// The newest build of the scripts written during this game, for later runs to refer to.
        public static string LiveDll { get; private set; }

        static Scene? lasting;

        /// Where things that outlive their level go.
        internal static Scene? Lasting
        {
            get
            {
                if (!EditorApplication.isPlaying || !started) return null;
                if (lasting == null)
                {
                    var probe = new GameObject("Crew") { hideFlags = HideFlags.HideInHierarchy };
                    Object.DontDestroyOnLoad(probe);
                    lasting = probe.scene;
                    Object.DestroyImmediate(probe);
                }
                return lasting.Value.isLoaded ? lasting : null;
            }
        }

        static Live()
        {
            s = JsonConvert.DeserializeObject<Saved>(SessionState.GetString("Crew.Live", "{}")) ?? new Saved();
            AssemblyReloadEvents.beforeAssemblyReload += Save;
            AppDomain.CurrentDomain.AssemblyResolve += (_, e) => liveAssemblies.LastOrDefault(a => a.GetName().Name == new AssemblyName(e.Name).Name);
            EditorApplication.playModeStateChanged += OnPlayMode;
            Undo.postprocessModifications += OnHumanEdit;
            ObjectChangeEvents.changesPublished += OnHumanStructure;
            Application.logMessageReceived += OnLog;
            SceneManager.sceneLoaded += OnScene;
            Selection.selectionChanged += Watch;
            // Not delayCall: if anything else in the Editor throws in there, Unity drops every call after it.
            if (s.later.Count > 0) EditorApplication.update += Later;
        }

        static void Save() => SessionState.SetString("Crew.Live", JsonConvert.SerializeObject(s));

        public static void Discard() { s.keeps.Clear(); s.madeIds.Clear(); Save(); }

        static void OnPlayMode(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.ExitingEditMode || state == PlayModeStateChange.EnteredPlayMode)
            {
                s.keeps.Clear(); s.madeIds.Clear(); s.scripts.Clear(); s.made = 0; s.shared = false;
                gids.Clear(); homes.Clear(); known.Clear(); thrown.Clear(); parts.Clear(); lasting = null;
            }
            if (state == PlayModeStateChange.ExitingEditMode)
                s.start = Object.FindObjectsByType<GameObject>(FindObjectsInactive.Include, FindObjectsSortMode.None).Select(g => g.GetInstanceID()).ToList();
            if (state == PlayModeStateChange.EnteredPlayMode)
            {
                started = true;
                known.UnionWith(s.start);
                Learn(Object.FindObjectsByType<GameObject>(FindObjectsInactive.Include, FindObjectsSortMode.None).Where(g => known.Contains(g.GetInstanceID())).ToArray());
                Watch();
            }
            if (state == PlayModeStateChange.ExitingPlayMode)
            {
                Settling = true; started = false;
                // Meshes and materials made during the game would otherwise go with it.
                // So would the textures inside those materials.
                held.RemoveWhere(o => o == null);
                foreach (var m in held.OfType<Material>().ToList())
                    held.UnionWith(m.GetTexturePropertyNames().Select(m.GetTexture).Where(x => x != null && !EditorUtility.IsPersistent(x)));
                foreach (var o in held) o.hideFlags |= HideFlags.DontSave;
            }
            if (state == PlayModeStateChange.EnteredEditMode)
            {
                try { Settle(); }
                finally { Settling = false; LiveDll = null; s.scripts.Clear(); s.keeps.Clear(); s.madeIds.Clear(); held.Clear(); s.start.Clear(); Save(); }
            }
        }

        /// Notes which object is which while they can still be told apart.
        static void Learn(GameObject[] all)
        {
            var ids = new GlobalObjectId[all.Length];
            GlobalObjectId.GetGlobalObjectIdsSlow(all, ids);
            for (var i = 0; i < all.Length; i++)
            {
                var id = all[i].GetInstanceID();
                known.Add(id);
                if (all[i].scene.path != "DontDestroyOnLoad") { gids[id] = Valid(ids[i]); homes[id] = all[i].scene.path; }
            }
        }

        static string Valid(GlobalObjectId id) => id.targetObjectId == 0 || id.assetGUID.Empty() ? null : id.ToString();

        // The level restarted, or the game moved on to another one.
        static void OnScene(Scene scene, LoadSceneMode mode)
        {
            if (!started || !EditorApplication.isPlaying || !scene.IsValid()) return;
            Learn(Object.FindObjectsByType<GameObject>(FindObjectsInactive.Include, FindObjectsSortMode.None).Where(g => g.scene == scene && !s.madeIds.ContainsKey(g.GetInstanceID())).ToArray());
            if (s.keeps.Count == 0) return;
            remade.Clear(); there.Clear();
            foreach (var m in s.madeIds) if (EditorUtility.InstanceIDToObject(m.Key) is GameObject g && g != null) remade[m.Value] = g;
            var alive = new HashSet<int>(remade.Keys);
            Busy = true;
            try { Apply(s.keeps.Where(k => SceneOf(k) == scene.path && !(k.at != null && alive.Contains(k.at.made))).ToList(), new List<string>()); }
            finally { Busy = false; Bridge.Quiet = 2; }
        }

        static string SceneOf(Keep k)
        {
            if (k.kind == "settings" || k.kind == "created") return k.scene;
            return k.at.made > 0 ? s.keeps.Find(x => x.kind == "created" && x.at.made == k.at.made)?.scene : k.at.scene;
        }

        static void OnLog(string message, string stack, LogType type)
        {
            if (type != LogType.Exception || !EditorApplication.isPlaying || Busy || State.AgentCount == 0 || thrown.Count >= 5 || thrown.Contains(message)) return;
            thrown.Add(message);
            var at = (stack ?? "").Split('\n').FirstOrDefault(l => l.Trim() != "");
            foreach (var a in State.Agents) State.Notify(a.id, "The running game threw: " + message + (at == null ? "" : " at " + at.Trim()));
        }

        // ---- what to remember

        static float[] F(Vector3 v) => new[] { v.x, v.y, v.z };
        static float[] F(Quaternion q) => new[] { q.x, q.y, q.z, q.w };
        static float[] F(RectTransform r) => r == null ? null : new[] { r.anchorMin.x, r.anchorMin.y, r.anchorMax.x, r.anchorMax.y, r.anchoredPosition.x, r.anchoredPosition.y, r.sizeDelta.x, r.sizeDelta.y, r.pivot.x, r.pivot.y };
        static Vector3 V(float[] f) => new Vector3(f[0], f[1], f[2]);

        static Ref RefOf(int id, string path)
        {
            if (id == 0) return null;
            var go = EditorUtility.InstanceIDToObject(id) as GameObject;
            if (!homes.TryGetValue(id, out var home)) home = go == null ? null : go.scene.path;
            if (s.madeIds.TryGetValue(id, out var n)) return new Ref { made = n, id = id, path = path };
            if (!gids.TryGetValue(id, out var gid))
            {
                gids[id] = gid = go == null ? null : Valid(GlobalObjectId.GetGlobalObjectIdSlow(go));
            }
            return new Ref { gid = gid, id = id, path = path, scene = home };
        }

        static Ref RefOf(GameObject go) => go == null ? null : RefOf(go.GetInstanceID(), State.PathOf(go));

        static void Add(Keep k)
        {
            // Ten edits to one thing are one change by the end.
            if (k.kind == "set" || k.kind == "part")
            {
                var i = s.keeps.FindIndex(x => x.kind == k.kind && Same(x.at, k.at) && x.slot == k.slot && (k.kind == "set" || x.parts[0].type == k.parts[0].type && x.parts[0].nth == k.parts[0].nth));
                if (i >= 0)
                {
                    var old = s.keeps[i];
                    s.keeps.RemoveAt(i);
                    if (k.kind == "part")
                    {
                        var merged = JObject.Parse(old.parts[0].json);
                        merged.Merge(JObject.Parse(k.parts[0].json), new JsonMergeSettings { MergeArrayHandling = MergeArrayHandling.Replace });
                        k.parts[0].json = merged.ToString(Formatting.None);
                        k.parts[0].links = (old.parts[0].links ?? new List<Link>()).Where(l => k.parts[0].links == null || !k.parts[0].links.Any(x => x.path == l.path)).Concat(k.parts[0].links ?? new List<Link>()).ToList();
                    }
                    else
                    {
                        k.name ??= old.name; k.tag ??= old.tag; k.layer ??= old.layer; k.flags ??= old.flags; k.active ??= old.active;
                        k.pos ??= old.pos; k.rot ??= old.rot; k.scale ??= old.scale; k.rect ??= old.rect;
                    }
                }
            }
            s.keeps.Add(k);
        }

        /// The game made this itself, so there is nothing to change once it stops.
        static bool Spawned(GameObject go)
        {
            for (var t = go.transform; t != null; t = t.parent) if (!known.Contains(t.gameObject.GetInstanceID()) && !s.madeIds.ContainsKey(t.gameObject.GetInstanceID())) return true;
            return false;
        }

        static void AddSettings(string type, JObject d, List<Link> links, string agent)
        {
            var scene = type == "RenderSettings" ? SceneManager.GetActiveScene().path : null;
            var old = s.keeps.Find(x => x.kind == "settings" && x.parts[0].type == type && x.scene == scene);
            if (old == null) { s.keeps.Add(new Keep { kind = "settings", agent = agent, name = type, scene = scene, parts = new List<Part> { new Part { type = type, json = (d ?? new JObject()).ToString(Formatting.None), links = links } } }); return; }
            var all = JObject.Parse(old.parts[0].json);
            if (d != null) all.Merge(d, new JsonMergeSettings { MergeArrayHandling = MergeArrayHandling.Replace });
            old.agent = agent;
            old.parts[0].json = all.ToString(Formatting.None);
            old.parts[0].links = old.parts[0].links.Where(l => !links.Any(x => x.path == l.path)).Concat(links).ToList();
        }

        static bool Same(Ref a, Ref b) => a.made > 0 || b.made > 0 ? a.made == b.made : a.gid != null && b.gid != null ? a.gid == b.gid : a.id == b.id;

        /// What one agent's command changed. The game can't move while a command runs, so the
        /// difference between the two pictures is all the agent's.
        /// Returns the names of things the game made, whose changes can't be kept.
        public static List<string> Record(Shadow before, Shadow after, string agent)
        {
            s.shared = true;
            var brief = new List<string>();
            var made = after.nodes.Values.Where(a => !before.nodes.ContainsKey(a.id)).ToList();
            Number(made.Select(a => a.id));
            foreach (var a in made)
                if (EditorUtility.InstanceIDToObject(a.id) is GameObject go)
                {
                    if (Spawned(go)) brief.Add(a.name);
                    else Add(Created(go, agent));
                }

            foreach (var b in before.nodes.Values)
            {
                if (!after.nodes.TryGetValue(b.id, out var a))
                {
                    if (!known.Contains(b.id) && !s.madeIds.ContainsKey(b.id)) continue;
                    if (b.parent == 0 || after.nodes.ContainsKey(b.parent)) Add(new Keep { kind = "deleted", agent = agent, at = RefOf(b.id, before.PathOf(b)) });
                    continue;
                }
                if (!known.Contains(b.id) && !s.madeIds.ContainsKey(b.id))
                {
                    var same = a.parent == b.parent && a.name == b.name && a.active == b.active && a.pos == b.pos && a.rot == b.rot && a.scale == b.scale && a.comps.Count == b.comps.Count;
                    for (var i = 0; same && i < a.comps.Count; i++) same = a.comps[i].id == b.comps[i].id && Shadow.Same(a.comps[i], b.comps[i]);
                    if (!same) brief.Add(b.name);
                    continue;
                }
                Ref at = null;
                Ref At() => at ??= RefOf(b.id, before.PathOf(b));
                if (a.parent != b.parent && a.parent != 0 && EditorUtility.InstanceIDToObject(a.parent) is GameObject under && Spawned(under)) brief.Add(b.name);
                else if (a.parent != b.parent) Add(new Keep { kind = "parent", agent = agent, at = At(), parent = a.parent == 0 ? null : RefOf(a.parent, null) });
                var set = new Keep { kind = "set", agent = agent };
                if (a.name != b.name) set.name = a.name;
                if (a.tag != b.tag) set.tag = a.tag;
                if (a.layer != b.layer) set.layer = a.layer;
                if (a.flags != b.flags) set.flags = (int)a.flags;
                if (a.active != b.active) set.active = a.active;
                if (a.pos != b.pos) set.pos = F(a.pos);
                if (a.rot != b.rot) set.rot = F(a.rot);
                if (a.scale != b.scale) set.scale = F(a.scale);
                if (a.rect != null && !a.rect.SequenceEqual(b.rect ?? a.rect)) set.rect = a.rect;
                if (set.name != null || set.tag != null || set.layer != null || set.flags != null || set.active != null || set.pos != null || set.rot != null || set.scale != null || set.rect != null) { set.at = At(); Add(set); }

                for (var i = 0; i < b.comps.Count; i++)
                {
                    var c = b.comps[i];
                    var m = a.comps.Count > i && a.comps[i].id == c.id ? a.comps[i] : a.comps.Find(x => x.id == c.id);
                    if (m != null && Shadow.Same(m, c)) continue;
                    var nth = b.comps.Take(i).Count(x => x.full == c.full);
                    if (m == null) Add(new Keep { kind = "removed", agent = agent, at = At(), parts = new List<Part> { new Part { type = c.full, nth = nth } } });
                    else
                    {
                        var d = m.json == c.json ? null : Difference(JObject.Parse(c.json), JObject.Parse(m.json));
                        var links = Shadow.Relinked(c, m).Select(l => LinkTo(l.path, EditorUtility.InstanceIDToObject(l.id))).Where(l => l != null).ToList();
                        if (d != null || links.Count > 0) Add(new Keep { kind = "part", agent = agent, at = At(), parts = new List<Part> { new Part { type = c.full, nth = nth, json = (d ?? new JObject()).ToString(Formatting.None), links = links } } });
                    }
                }
                for (var i = 0; i < a.comps.Count; i++)
                {
                    var c = a.comps[i];
                    if (b.comps.Count > i && b.comps[i].id == c.id || b.comps.Exists(x => x.id == c.id)) continue;
                    if (EditorUtility.InstanceIDToObject(c.id) is Component comp) Add(new Keep { kind = "added", agent = agent, at = At(), parts = new List<Part> { PartOf(comp, a.comps.Take(i).Count(x => x.full == c.full)) } });
                }
            }

            foreach (var b in before.settings)
            {
                var a = after.settings.Find(x => x.id == b.id);
                if (a == null || Shadow.Same(a, b)) continue;
                AddSettings(b.type, a.json == b.json ? null : Difference(JObject.Parse(b.json), JObject.Parse(a.json)),
                    Shadow.Relinked(b, a).Select(l => LinkTo(l.path, EditorUtility.InstanceIDToObject(l.id))).Where(l => l != null).ToList(), agent);
            }

            foreach (var m in before.EditedMaterials())
            {
                // Materials saved as files keep their changes anyway.
                if (EditorUtility.IsPersistent(m)) continue;
                foreach (var n in after.nodes.Values)
                {
                    if (!(EditorUtility.InstanceIDToObject(n.id) is GameObject go) || go == null || !go.TryGetComponent<Renderer>(out var r) || Spawned(go)) continue;
                    var slot = Array.IndexOf(r.sharedMaterials, m);
                    if (slot < 0) continue;
                    Add(new Keep { kind = "part", agent = agent, at = RefOf(go), slot = slot, parts = new List<Part> { new Part { type = "material", json = EditorJsonUtility.ToJson(m) } } });
                    break;
                }
            }
            Watch();
            return brief.Distinct().ToList();
        }

        static void Number(IEnumerable<int> ids) { foreach (var id in ids) if (!s.madeIds.ContainsKey(id)) s.madeIds[id] = ++s.made; }

        static Keep Created(GameObject go, string agent)
        {
            var t = go.transform;
            var k = new Keep
            {
                kind = "created", agent = agent, at = RefOf(go), parent = t.parent == null ? null : RefOf(t.parent.gameObject), scene = go.scene.path, sibling = t.GetSiblingIndex(),
                name = go.name, tag = go.tag, layer = go.layer, active = go.activeSelf, flags = (int)GameObjectUtility.GetStaticEditorFlags(go),
                pos = F(t.localPosition), rot = F(t.localRotation), scale = F(t.localScale), rect = F(t as RectTransform), parts = new List<Part>(),
            };
            if (PrefabUtility.IsAnyPrefabInstanceRoot(go)) k.prefab = PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(go);
            else k.inside = PrefabUtility.IsPartOfPrefabInstance(go);
            var comps = go.GetComponents<Component>().Where(c => c != null && !(c is Transform)).ToList();
            for (var i = 0; i < comps.Count; i++)
                k.parts.Add(PartOf(comps[i], comps.Take(i).Count(x => x.GetType() == comps[i].GetType())));
            return k;
        }

        /// Everything about a component, for putting back a whole one.
        static Part PartOf(Component c, int nth)
        {
            var part = new Part { type = c.GetType().FullName, nth = nth, json = EditorJsonUtility.ToJson(c), links = new List<Link>() };
            var sp = new SerializedObject(c).GetIterator();
            while (sp.Next(true))
                if (sp.propertyType == SerializedPropertyType.ObjectReference && sp.objectReferenceValue != null && sp.propertyPath != "m_GameObject" && sp.propertyPath != "m_Script" && LinkTo(sp.propertyPath, sp.objectReferenceValue) is Link l) part.links.Add(l);
            return part;
        }

        /// Null for files, which the JSON already covers.
        static Link LinkTo(string path, Object target)
        {
            if (target == null) return new Link { path = path };
            if (EditorUtility.IsPersistent(target)) return null;
            var go = target as GameObject;
            if (go == null && target is Component c) go = c.gameObject;
            if (go == null) { held.Add(target); return new Link { path = path, id = target.GetInstanceID() }; }
            var link = new Link { path = path, to = RefOf(go) };
            if (target is Component part) { link.type = part.GetType().FullName; link.nth = go.GetComponents(part.GetType()).Where(x => x.GetType() == part.GetType()).TakeWhile(x => x != part).Count(); }
            return link;
        }

        static bool IsReference(JToken t) => t is JObject o && (o.ContainsKey("instanceID") || o.ContainsKey("guid"));

        /// The fields of b that aren't the same in a, or null.
        static JObject Difference(JObject a, JObject b)
        {
            var d = new JObject();
            foreach (var p in b.Properties())
            {
                var was = a[p.Name];
                if (was != null && JToken.DeepEquals(was, p.Value)) continue;
                if (was is JObject x && p.Value is JObject y && !IsReference(x) && !IsReference(y)) { if (Difference(x, y) is JObject inner) d[p.Name] = inner; }
                else d[p.Name] = p.Value.DeepClone();
            }
            if (d.Count == 0) return null;
            // Without this, Unity takes it for an old file and converts the numbers.
            if (b["serializedVersion"] != null) d["serializedVersion"] = b["serializedVersion"].DeepClone();
            return d;
        }

        // ---- the person's own edits

        static bool Watching => EditorApplication.isPlaying && !Busy && State.Current == null && (State.AgentCount > 0 || s.shared);

        // Scene view handles and the Inspector go through Undo. The game doesn't.
        static UndoPropertyModification[] OnHumanEdit(UndoPropertyModification[] mods)
        {
            if (!Watching) return mods;
            foreach (var m in mods)
            {
                var target = m.currentValue?.target;
                var go = target as GameObject;
                if (go == null && target is Component c) go = c.gameObject;
                if (go == null && target != null && Shadow.Settings().Contains(target))
                {
                    var full = JObject.Parse(EditorJsonUtility.ToJson(target));
                    var head = full.Properties().First();
                    var field = m.currentValue.propertyPath.Split('.')[0];
                    if (head.Value[field] == null) continue;
                    var only = new JObject { [field] = head.Value[field].DeepClone() };
                    if (head.Value["serializedVersion"] != null) only["serializedVersion"] = head.Value["serializedVersion"].DeepClone();
                    var to = new List<Link>();
                    if (m.currentValue.objectReference != null && LinkTo(m.currentValue.propertyPath, m.currentValue.objectReference) is Link link) to.Add(link);
                    AddSettings(head.Name, new JObject { [head.Name] = only }, to, State.You);
                    continue;
                }
                if (go == null || !go.scene.IsValid() || Spawned(go)) continue;
                var path = m.currentValue.propertyPath;
                var set = new Keep { kind = "set", agent = State.You, at = RefOf(go) };
                if (target is Transform t)
                {
                    if (path.StartsWith("m_LocalPosition")) set.pos = F(t.localPosition);
                    else if (path.StartsWith("m_LocalRotation") || path.StartsWith("m_LocalEuler")) set.rot = F(t.localRotation);
                    else if (path.StartsWith("m_LocalScale")) set.scale = F(t.localScale);
                    if (t is RectTransform r) set.rect = F(r);
                    Add(set);
                }
                else if (target is GameObject)
                {
                    if (path == "m_Name") set.name = go.name;
                    else if (path == "m_IsActive") set.active = go.activeSelf;
                    else if (path == "m_Layer") set.layer = go.layer;
                    else if (path.StartsWith("m_Tag")) set.tag = go.tag;
                    Add(set);
                }
                else
                {
                    var all = JObject.Parse(EditorJsonUtility.ToJson(target));
                    var key = path.Split('.')[0];
                    if (!(all.Properties().FirstOrDefault()?.Value is JObject fields) || fields[key] == null) continue;
                    var one = new JObject { [key] = fields[key].DeepClone() };
                    if (fields["serializedVersion"] != null) one["serializedVersion"] = fields["serializedVersion"].DeepClone();
                    var links = new List<Link>();
                    if (m.currentValue.objectReference != null && LinkTo(path, m.currentValue.objectReference) is Link l) links.Add(l);
                    var same = go.GetComponents<Component>().Where(x => x != null && x.GetType() == target.GetType()).ToList();
                    Add(new Keep { kind = "part", agent = State.You, at = set.at, parts = new List<Part> { new Part { type = target.GetType().FullName, nth = same.IndexOf((Component)target), json = new JObject { [all.Properties().First().Name] = one }.ToString(Formatting.None), links = links } } });
                }
                var doing = (target is Transform ? "moved " : "edited ") + go.name;
                var mine = State.ClaimOn(go.GetInstanceID());
                if (mine == null || mine.agent != State.You || mine.doing != doing || State.Now - mine.touched > 1) State.HumanTook(go, doing);
            }
            return mods;
        }

        static void OnHumanStructure(ref ObjectChangeEventStream stream)
        {
            if (!Watching || Bridge.Quiet > 0) return;
            for (var i = 0; i < stream.length; i++)
            {
                if (stream.GetEventType(i) == ObjectChangeKind.CreateGameObjectHierarchy)
                {
                    stream.GetCreateGameObjectHierarchyEvent(i, out var made);
                    if (!(EditorUtility.InstanceIDToObject(made.instanceId) is GameObject go) || !Selection.Contains(go) || s.madeIds.ContainsKey(made.instanceId)) continue;
                    var all = go.GetComponentsInChildren<Transform>(true).Select(t => t.gameObject).ToList();
                    if (go.transform.parent != null && Spawned(go.transform.parent.gameObject)) continue;
                    Number(all.Select(g => g.GetInstanceID()));
                    foreach (var g in all) Add(Created(g, State.You));
                    State.HumanTook(go, "created " + go.name);
                }
                else if (stream.GetEventType(i) == ObjectChangeKind.DestroyGameObjectHierarchy)
                {
                    stream.GetDestroyGameObjectHierarchyEvent(i, out var gone);
                    if (!known.Contains(gone.instanceId) && !s.madeIds.ContainsKey(gone.instanceId)) continue;
                    Add(new Keep { kind = "deleted", agent = State.You, at = RefOf(gone.instanceId, null) });
                }
                else if (stream.GetEventType(i) == ObjectChangeKind.ChangeGameObjectParent)
                {
                    stream.GetChangeGameObjectParentEvent(i, out var moved);
                    if (!(EditorUtility.InstanceIDToObject(moved.instanceId) is GameObject go) || !Selection.Contains(go) || Spawned(go)) continue;
                    var t = go.transform;
                    Add(new Keep { kind = "parent", agent = State.You, at = RefOf(go), parent = t.parent == null ? null : RefOf(t.parent.gameObject) });
                    Add(new Keep { kind = "set", agent = State.You, at = RefOf(go), pos = F(t.localPosition), rot = F(t.localRotation), scale = F(t.localScale), rect = F(t as RectTransform) });
                    State.HumanTook(go, "moved " + go.name);
                }
                else if (stream.GetEventType(i) == ObjectChangeKind.ChangeGameObjectStructure)
                {
                    stream.GetChangeGameObjectStructureEvent(i, out var changed);
                    if (!(EditorUtility.InstanceIDToObject(changed.instanceId) is GameObject go) || !parts.TryGetValue(changed.instanceId, out var was) || Spawned(go)) continue;
                    var now = Parts(go);
                    for (var j = 0; j < was.Count; j++)
                        if (!now.Exists(x => x.id == was[j].id)) Add(new Keep { kind = "removed", agent = State.You, at = RefOf(go), parts = new List<Part> { new Part { type = was[j].type, nth = was.Take(j).Count(x => x.type == was[j].type) } } });
                    for (var j = 0; j < now.Count; j++)
                        if (!was.Exists(x => x.id == now[j].id) && EditorUtility.InstanceIDToObject(now[j].id) is Component c) Add(new Keep { kind = "added", agent = State.You, at = RefOf(go), parts = new List<Part> { PartOf(c, now.Take(j).Count(x => x.type == now[j].type)) } });
                    parts[changed.instanceId] = now;
                    State.HumanTook(go, "edited " + go.name);
                }
            }
        }

        // What the selected objects are made of, to tell what the person adds to them or takes off.
        static readonly Dictionary<int, List<(int id, string type)>> parts = new Dictionary<int, List<(int, string)>>();

        static List<(int id, string type)> Parts(GameObject go) => go.GetComponents<Component>().Where(c => c != null && !(c is Transform)).Select(c => (c.GetInstanceID(), c.GetType().FullName)).ToList();

        static void Watch()
        {
            if (!EditorApplication.isPlaying) return;
            parts.Clear();
            foreach (var go in Selection.gameObjects.Where(g => g.scene.IsValid()).Take(50)) parts[go.GetInstanceID()] = Parts(go);
        }

        // ---- putting it in the scene

        static readonly HashSet<GameObject> fresh = new HashSet<GameObject>();   // made just now, so undone by removing it
        static readonly Dictionary<int, GameObject> remade = new Dictionary<int, GameObject>();

        // By the id they had in the game, from before any of them are renamed or moved.
        static readonly Dictionary<int, GameObject> there = new Dictionary<int, GameObject>();

        static GameObject Resolve(Ref r)
        {
            if (r == null) return null;
            GameObject g;
            if (r.made > 0) return remade.TryGetValue(r.made, out g) ? g : null;
            if (there.TryGetValue(r.id, out g)) return g;
            if ((g = Look(r)) != null) there[r.id] = g;
            return g;
        }

        static GameObject Look(Ref r)
        {
            if (r.gid != null && GlobalObjectId.TryParse(r.gid, out var gid) && GlobalObjectId.GlobalObjectIdentifierToObjectSlow(gid) is GameObject found && found != null) return found;
            var byId = EditorUtility.InstanceIDToObject(r.id) as GameObject;
            if (byId != null && byId.scene.IsValid() && (r.path == null || State.PathOf(byId) == r.path)) return byId;
            // Last resort: the only thing of that name in that place.
            var scene = SceneManager.GetSceneByPath(r.scene ?? "");
            if (r.path == null || !scene.IsValid() || !scene.isLoaded) return null;
            var at = scene.GetRootGameObjects().ToList();
            var steps = r.path.Split('/');
            for (var i = 0; i < steps.Length; i++)
            {
                at = at.Where(g => g.name == steps[i]).ToList();
                if (i < steps.Length - 1) at = at.SelectMany(g => g.transform.Cast<Transform>()).Select(t => t.gameObject).ToList();
            }
            return at.Count == 1 ? at[0] : null;
        }

        static readonly Dictionary<string, Type> types = new Dictionary<string, Type>();

        static Type TypeOf(string name)
        {
            if (EditorApplication.isPlaying) return Search(name);
            if (!types.TryGetValue(name, out var t)) types[name] = t = Search(name);
            return t;
        }

        static Type Search(string name) => EditorApplication.isPlaying && liveAssemblies.LastOrDefault()?.GetType(name, false) is Type fresh ? fresh : AppDomain.CurrentDomain.GetAssemblies().Where(a => !liveAssemblies.Contains(a)).Select(a => a.GetType(name, false)).FirstOrDefault(t => t != null && typeof(Component).IsAssignableFrom(t));

        static Component Find(GameObject go, Type type, int nth) => go.GetComponents<Component>().Where(c => c != null && c.GetType() == type).Skip(nth).FirstOrDefault();

        static Object Target(Link l)
        {
            if (l.to == null) return l.id == 0 ? null : EditorUtility.InstanceIDToObject(l.id);
            var go = Resolve(l.to);
            if (go == null || l.type == null) return go;
            return TypeOf(l.type) is Type t ? Find(go, t, l.nth) : null;
        }

        /// Links this to what it should point to. False if any of that isn't there yet.
        static bool Connect(Object target, List<Link> links)
        {
            if (links == null || links.Count == 0) return true;
            var ok = true;
            var so = new SerializedObject(target);
            foreach (var l in links)
            {
                var o = Target(l);
                if (o == null && (l.to != null || l.id != 0)) ok = false;
                if (so.FindProperty(l.path) is SerializedProperty sp && sp.propertyType == SerializedPropertyType.ObjectReference) sp.objectReferenceValue = o;
            }
            so.ApplyModifiedPropertiesWithoutUndo();
            return ok;
        }

        static void Settle()
        {
            if (s.keeps.Count == 0) return;
            remade.Clear(); there.Clear();
            var missed = new List<string>();
            var opened = new List<string>();
            foreach (var path in s.keeps.Select(SceneOf).Where(x => !string.IsNullOrEmpty(x) && File.Exists(x)).Distinct().ToList())
                if (!SceneManager.GetSceneByPath(path).isLoaded) { EditorSceneManager.OpenScene(path, OpenSceneMode.Additive); opened.Add(Path.GetFileNameWithoutExtension(path)); }
            Undo.IncrementCurrentGroup();
            Undo.SetCurrentGroupName("Keep changes from Play Mode");
            Apply(s.keeps, missed);
            foreach (var o in held) if (o != null) o.hideFlags &= ~HideFlags.DontSave;
            for (var i = 0; i < SceneManager.sceneCount; i++) if (SceneManager.GetSceneAt(i).isLoaded) EditorSceneManager.MarkSceneDirty(SceneManager.GetSceneAt(i));
            var kept = s.keeps.Count - missed.Count;
            var text2 = $"kept {kept} {(kept == 1 ? "change" : "changes")} from Play Mode" + (missed.Count == 0 ? "" : ", but not " + string.Join(", ", missed.Distinct().Take(6)));
            if (opened.Count > 0) text2 += $". {string.Join(" and ", opened)} {(opened.Count == 1 ? "is" : "are")} open too, because you changed {(opened.Count == 1 ? "it" : "them")} in the game";
            State.Log(null, char.ToUpperInvariant(text2[0]) + text2.Substring(1), missed.Count > 0);
            foreach (var a in State.Agents) State.Notify(a.id, "The game stopped, and Crew " + text2 + ".");
            State.Changed();
        }

        static void Apply(List<Keep> keeps, List<string> missed)
        {
            // Look everything up before any of it is renamed or moved.
            foreach (var k in keeps)
            {
                Resolve(k.at); Resolve(k.parent);
                foreach (var l in (k.parts ?? new List<Part>()).SelectMany(x => x.links ?? new List<Link>())) Resolve(l.to);
            }
            var again = new List<(Object target, List<Link> links)>();
            foreach (var k in keeps)
            {
                try { if (!Apply(k, again)) missed.Add(Name(k)); }
                catch (Exception e) { missed.Add(Name(k) + " (" + e.Message + ")"); }
            }
            foreach (var (target, links) in again) if (target != null) Connect(target, links);
            // One step for each thing made, rather than for every part of it.
            foreach (var go in fresh) if (go != null && (go.transform.parent == null || !fresh.Contains(go.transform.parent.gameObject))) Undo.RegisterCreatedObjectUndo(go, go.name);
            fresh.Clear();
        }

        static string Name(Keep k) => k.kind + " " + (k.name ?? k.at?.path?.Split('/').Last() ?? "something");

        static bool Apply(Keep k, List<(Object, List<Link>)> again)
        {
            var edit = !EditorApplication.isPlaying;   // Undo only makes sense for what stays
            if (k.kind == "created")
            {
                var parent = Resolve(k.parent);
                if (k.parent != null && parent == null) return false;
                GameObject go = null;
                if (k.inside && parent != null) go = parent.transform.Cast<Transform>().OrderBy(t => t.GetSiblingIndex() == k.sibling ? 0 : 1).FirstOrDefault(t => t.name == k.name)?.gameObject;
                else if (k.prefab != null && AssetDatabase.LoadAssetAtPath<GameObject>(k.prefab) is GameObject prefab) go = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
                if (go == null) go = k.rect != null ? new GameObject(k.name, typeof(RectTransform)) : new GameObject(k.name);
                if (!k.inside)
                {
                    var scene = SceneManager.GetSceneByPath(k.scene ?? "");
                    if (parent != null) go.transform.SetParent(parent.transform, false);
                    else if (scene.IsValid() && scene.isLoaded) SceneManager.MoveGameObjectToScene(go, scene);
                }
                if (edit) fresh.Add(go);
                remade[k.at.made] = go;
                if (!edit) s.madeIds[go.GetInstanceID()] = k.at.made;
                // Asleep until every part is in, so scripts that run in edit mode don't see half of it.
                go.SetActive(false);
                Set(go, k, false);
                foreach (var p in k.parts) Put(go, p, k.agent, again);
                go.SetActive(k.active ?? true);
                if (edit && k.agent != State.You) { State.Made(go.GetInstanceID(), k.agent); if (State.Find(k.agent) != null && (k.parent == null || k.parent.made == 0)) State.TryClaim(k.agent, go, false, "built in Play Mode"); }
                return true;
            }

            if (k.kind == "settings")
            {
                var scene = SceneManager.GetSceneByPath(k.scene ?? "");
                var active = SceneManager.GetActiveScene();
                var elsewhere = scene.IsValid() && scene.isLoaded && scene != active;
                if (elsewhere && !edit) return true;
                if (elsewhere) SceneManager.SetActiveScene(scene);
                try
                {
                    var o = Shadow.Settings().FirstOrDefault(x => EditorJsonUtility.ToJson(x).StartsWith("{\"" + k.parts[0].type + "\""));
                    if (o == null) return false;
                    if (edit) Undo.RegisterCompleteObjectUndo(o, "Keep changes");
                    Overwrite(o, k.parts[0], again);
                    return true;
                }
                finally { if (elsewhere) SceneManager.SetActiveScene(active); }
            }

            var at = Resolve(k.at);
            if (at == null) return false;
            edit &= !fresh.Contains(at);
            if (k.kind == "deleted") { if (edit) Undo.DestroyObjectImmediate(at); else Object.DestroyImmediate(at); return true; }
            if (k.kind == "parent")
            {
                var parent = Resolve(k.parent);
                if (k.parent != null && parent == null) return false;
                if (edit) Undo.SetTransformParent(at.transform, parent == null ? null : parent.transform, false, "Keep changes");
                else at.transform.SetParent(parent == null ? null : parent.transform, false);
                return true;
            }
            if (k.kind == "set") { Set(at, k, true); return true; }
            if (k.slot is int slot)
            {
                var mats = at.TryGetComponent<Renderer>(out var r) ? r.sharedMaterials : null;
                if (mats == null || slot >= mats.Length || mats[slot] == null || EditorUtility.IsPersistent(mats[slot])) return false;
                if (edit) Undo.RecordObject(mats[slot], "Keep changes");
                EditorJsonUtility.FromJsonOverwrite(k.parts[0].json, mats[slot]);
                return true;
            }
            var part = k.parts[0];
            if (k.kind == "added") { Put(at, part, k.agent, again); return true; }
            var type = TypeOf(part.type);
            var comp = type == null ? null : Find(at, type, part.nth);
            if (comp == null) return false;
            if (k.kind == "removed") { if (edit) Undo.DestroyObjectImmediate(comp); else Object.DestroyImmediate(comp); return true; }
            if (edit) Undo.RegisterCompleteObjectUndo(comp, "Keep changes");
            Overwrite(comp, part, again);
            return true;
        }

        static void Set(GameObject go, Keep k, bool active)
        {
            if (!EditorApplication.isPlaying && !fresh.Contains(go))
            {
                Undo.RegisterCompleteObjectUndo(go, "Keep changes");
                Undo.RecordObject(go.transform, "Keep changes");
            }
            if (k.name != null) go.name = k.name;
            if (k.tag != null) go.tag = k.tag;
            if (k.layer is int layer) go.layer = layer;
            if (k.flags is int flags) GameObjectUtility.SetStaticEditorFlags(go, (StaticEditorFlags)flags);
            if (active && k.active is bool on) go.SetActive(on);
            var t = go.transform;
            if (k.pos != null) t.localPosition = V(k.pos);
            if (k.rot != null) t.localRotation = new Quaternion(k.rot[0], k.rot[1], k.rot[2], k.rot[3]);
            if (k.scale != null) t.localScale = V(k.scale);
            if (k.rect != null && t is RectTransform r)
            {
                var f = k.rect;
                r.anchorMin = new Vector2(f[0], f[1]); r.anchorMax = new Vector2(f[2], f[3]); r.pivot = new Vector2(f[8], f[9]);
                r.sizeDelta = new Vector2(f[6], f[7]); r.anchoredPosition = new Vector2(f[4], f[5]);
            }
        }

        static void Put(GameObject go, Part p, string agent, List<(Object, List<Link>)> again)
        {
            var type = TypeOf(p.type);
            if (type == null && EditorApplication.isPlaying) return;
            if (type == null)
            {
                // Its links have to be worked out now, while we still know what was made in the game.
                if (p.links != null) p.links = p.links.Select(l => new Link { path = l.path, id = Target(l) is Object o && o != null ? o.GetInstanceID() : 0 }).ToList();
                s.later.Add(new Keep { kind = "added", agent = agent, at = new Ref { id = go.GetInstanceID() }, parts = new List<Part> { p } });
                return;
            }
            var c = Find(go, type, p.nth);
            if (c == null) c = EditorApplication.isPlaying || fresh.Contains(go) ? go.AddComponent(type) : Undo.AddComponent(go, type);
            if (c == null) throw new Exception("can't add " + type.Name);
            Overwrite(c, p, again);
        }

        static void Overwrite(Object target, Part p, List<(Object, List<Link>)> again)
        {
            if (p.json.Length > 2) EditorJsonUtility.FromJsonOverwrite(p.json, target);
            if (!Connect(target, p.links)) again.Add((target, p.links));
            EditorUtility.SetDirty(target);
        }

        /// Adds scripts that were written during the game, now that they have compiled for real.
        static void Later()
        {
            EditorApplication.update -= Later;
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            var waiting = s.later;
            s.later = new List<Keep>();
            foreach (var k in waiting)
            {
                if (!(EditorUtility.InstanceIDToObject(k.at.id) is GameObject go) || go == null) continue;
                if (TypeOf(k.parts[0].type) == null) { s.later.Add(k); continue; }
                Put(go, k.parts[0], k.agent, new List<(Object, List<Link>)>());
                EditorSceneManager.MarkSceneDirty(go.scene);
            }
            Save();
        }

        // ---- scripts written while the game runs

        /// True if this script can run now: nothing in the game uses an older version of it.
        public static bool IsNew(string path) => EditorApplication.isPlaying && path.EndsWith(".cs") && path.StartsWith("Assets/") && !path.Contains("/Editor/") && AssetDatabase.LoadAssetAtPath<MonoScript>(path) == null;

        public static string[] With(string path) => s.scripts.Append(path).Distinct().Select(Path.GetFullPath).ToArray();

        /// Brings in freshly built scripts, and moves anything on an earlier build over to this one.
        public static JObject Load(string agent, string dll, string path)
        {
            if (!s.scripts.Contains(path)) s.scripts.Add(path);
            var old = liveAssemblies.ToList();
            var assembly = Assembly.Load(File.ReadAllBytes(dll));
            liveAssemblies.Add(assembly);
            LiveDll = dll;
            s.shared = true;
            var moved = 0;
            Busy = true;
            try
            {
                foreach (var c in Object.FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Include, FindObjectsSortMode.None).Where(c => c != null && old.Contains(c.GetType().Assembly)).ToList())
                {
                    var type = assembly.GetType(c.GetType().FullName);
                    if (type == null) continue;
                    var go = c.gameObject;
                    var json = EditorJsonUtility.ToJson(c);
                    var links = PartOf(c, 0).links.Where(l => l.id != 0 || l.to != null).Select(l => (l.path, o: new SerializedObject(c).FindProperty(l.path).objectReferenceValue)).ToList();
                    Object.DestroyImmediate(c);
                    var fresh = go.AddComponent(type);
                    EditorJsonUtility.FromJsonOverwrite(json, fresh);
                    var so = new SerializedObject(fresh);
                    foreach (var (field, o) in links) if (so.FindProperty(field) is SerializedProperty sp) sp.objectReferenceValue = o;
                    so.ApplyModifiedPropertiesWithoutUndo();
                    moved++;
                }
            }
            finally { Busy = false; }
            CompileQueue.Request(agent);
            var r = new JObject { ["live"] = new JArray(assembly.GetTypes().Where(t => typeof(MonoBehaviour).IsAssignableFrom(t)).Select(t => t.Name)), ["note"] = "Ready to add in the running game. It becomes a normal script when the game stops." };
            if (moved > 0) r["updated"] = moved;
            return r;
        }
    }
}
