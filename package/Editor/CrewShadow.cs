using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Crew
{
    public class Change
    {
        public string kind;      // created, deleted, moved, reparented, changed, added, removed
        public int go, parent;   // parent: what it was under before, for deleted and reparented
        public string path, what;
        public string file;      // asset path, when this is a saved material
        public GameObject Object => EditorUtility.InstanceIDToObject(go) as GameObject;
        public override string ToString() => what == null ? $"{kind} {path}" : $"{kind} {path} ({what})";
    }

    /// A picture of every open scene, cheap enough to take around each command. Comparing two of them
    /// shows what a command really did, whatever API it used and whether or not it used Undo.
    public class Shadow
    {
        internal class Comp { public int id; public string type, full, json; public int dirty; public List<Link> links; }
        /// What a component points to. Unity's JSON leaves out anything that isn't saved as a file.
        internal struct Link { public string path; public int id; }
        internal class Node
        {
            public int id, parent, layer;
            public string name, tag, scene;
            public bool active;
            public StaticEditorFlags flags;
            public Vector3 pos, scale;
            public Quaternion rot;
            public float[] rect;   // where a UI element sits in its parent
            public List<Comp> comps = new List<Comp>();
        }

        // Component text by instance id, reused while Unity's own dirty counter hasn't moved.
        static readonly Dictionary<int, (int dirty, int refs, string json)> cache = new Dictionary<int, (int, int, string)>();
        static readonly Dictionary<int, (int crc, string json)> materialCache = new Dictionary<int, (int, string)>();
        static readonly List<Component> buffer = new List<Component>();
        static readonly List<Material> slots = new List<Material>();

        internal readonly Dictionary<int, Node> nodes = new Dictionary<int, Node>();
        readonly Dictionary<int, (int crc, string json)> materials = new Dictionary<int, (int, string)>();
        readonly HashSet<int> seen = new HashSet<int>();
        static readonly Dictionary<System.Type, (string, string)> names = new Dictionary<System.Type, (string, string)>();
        internal readonly List<Comp> settings = new List<Comp>();
        string scenes = "";

        static Object[] globals;
        static readonly MethodInfo sceneSettings = typeof(RenderSettings).GetMethod("GetRenderSettings", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);

        /// Fog, ambient light, gravity, time: what no object in the scene holds.
        internal static IEnumerable<Object> Settings()
        {
            if (sceneSettings?.Invoke(null, null) is Object light && light != null) yield return light;
            if (globals == null || globals.Any(g => g == null))
                globals = new[] { "DynamicsManager", "Physics2DSettings", "TimeManager" }.Select(n => AssetDatabase.LoadAllAssetsAtPath($"ProjectSettings/{n}.asset").FirstOrDefault()).Where(o => o != null).ToArray();
            foreach (var g in globals) yield return g;
        }

        static string Label(Comp c) => c.type == "RenderSettings" ? "fog and ambient light" : c.type == "TimeManager" ? "time settings" : "physics settings";

        public int Count => nodes.Count;
        public bool Has(int id) => nodes.ContainsKey(id);

        public static Shadow Take()
        {
            var sh = new Shadow();
            for (var i = 0; i < SceneManager.sceneCount; i++)
            {
                var scene = SceneManager.GetSceneAt(i);
                if (!scene.isLoaded) continue;
                sh.scenes += scene.handle + ";";
                foreach (var root in scene.GetRootGameObjects()) sh.Walk(root.transform, 0, scene.path);
            }
            if (Live.Lasting is Scene lasting) foreach (var root in lasting.GetRootGameObjects()) sh.Walk(root.transform, 0, lasting.path);
            foreach (var o in Settings())
            {
                var c = new Comp { id = o.GetInstanceID(), type = o.GetType().Name, json = EditorJsonUtility.ToJson(o), links = new List<Link>() };
                if (o is RenderSettings)
                {
                    if (RenderSettings.skybox is Material sky && sky != null) c.links.Add(new Link { path = "m_SkyboxMaterial", id = sky.GetInstanceID() });
                    if (RenderSettings.sun is Light sun && sun != null) c.links.Add(new Link { path = "m_Sun", id = sun.GetInstanceID() });
                    if (RenderSettings.customReflectionTexture is Texture cube && cube != null) c.links.Add(new Link { path = "m_CustomReflection", id = cube.GetInstanceID() });
                }
                // Some of these share one C# type, so go by the name in their JSON.
                c.full = c.json.Length > 2 ? c.json.Substring(2, c.json.IndexOf('"', 2) - 2) : c.type;
                c.type = c.full;
                sh.settings.Add(c);
            }
            return sh;
        }

        void Walk(Transform t, int parent, string scene)
        {
            var go = t.gameObject;
            if ((go.hideFlags & HideFlags.DontSaveInEditor) != 0) return;
            var n = new Node
            {
                id = go.GetInstanceID(), parent = parent, scene = scene, name = go.name, tag = go.tag, layer = go.layer, active = go.activeSelf,
                flags = GameObjectUtility.GetStaticEditorFlags(go), pos = t.localPosition, rot = t.localRotation, scale = t.localScale,
            };
            if (t is RectTransform r) n.rect = new[] { r.anchorMin.x, r.anchorMin.y, r.anchorMax.x, r.anchorMax.y, r.anchoredPosition.x, r.anchoredPosition.y, r.sizeDelta.x, r.sizeDelta.y, r.pivot.x, r.pivot.y };
            nodes[n.id] = n;
            go.GetComponents(buffer);
            foreach (var c in buffer)
            {
                if (c == null || c is Transform) continue;
                var id = c.GetInstanceID();
                var dirty = EditorUtility.GetDirtyCount(id);
                var links = LinksOf(c);
                var refs = Refs(c);
                if (links != null) foreach (var l in links) refs = refs * 31 + l.id;
                // Scripts can change their fields without Unity noticing, so those are always re-read.
                if (c is MonoBehaviour || !cache.TryGetValue(id, out var e) || e.dirty != dirty || e.refs != refs)
                    cache[id] = e = (dirty, refs, EditorJsonUtility.ToJson(c));
                var type = c.GetType();
                if (!names.TryGetValue(type, out var name)) names[type] = name = (type.Name, type.FullName);
                n.comps.Add(new Comp { id = id, type = name.Item1, full = name.Item2, json = e.json, dirty = dirty, links = links });
            }
            for (var i = 0; i < t.childCount; i++) Walk(t.GetChild(i), n.id, scene);
        }

        static readonly Dictionary<System.Type, FieldInfo[]> fields = new Dictionary<System.Type, FieldInfo[]>();

        static FieldInfo[] FieldsOf(System.Type type)
        {
            if (fields.TryGetValue(type, out var f)) return f;
            var list = new List<FieldInfo>();
            for (var t = type; t != null && t != typeof(MonoBehaviour); t = t.BaseType)
                foreach (var x in t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                {
                    if (x.IsNotSerialized || !x.IsPublic && x.GetCustomAttribute<SerializeField>() == null) continue;
                    var item = x.FieldType.IsArray ? x.FieldType.GetElementType() : x.FieldType.IsGenericType && x.FieldType.GetGenericTypeDefinition() == typeof(List<>) ? x.FieldType.GetGenericArguments()[0] : x.FieldType;
                    if (typeof(Object).IsAssignableFrom(item)) list.Add(x);
                }
            return fields[type] = list.ToArray();
        }

        internal static List<Link> LinksOf(Component c)
        {
            List<Link> list = null;
            void Add(string path, Object o) { if (o != null) (list ??= new List<Link>()).Add(new Link { path = path, id = o.GetInstanceID() }); }
            if (c is MeshFilter f) Add("m_Mesh", f.sharedMesh);
            else if (c is MeshCollider mc) Add("m_Mesh", mc.sharedMesh);
            else if (c is Renderer r)
            {
                r.GetSharedMaterials(slots);
                for (var i = 0; i < slots.Count; i++) Add($"m_Materials.Array.data[{i}]", slots[i]);
                if (c is SkinnedMeshRenderer s) Add("m_Mesh", s.sharedMesh);
            }
            else if (c is MonoBehaviour)
                foreach (var x in FieldsOf(c.GetType()))
                {
                    var v = x.GetValue(c);
                    if (v is Object o) Add(x.Name, o);
                    else if (v is System.Collections.IList items)
                        for (var i = 0; i < items.Count; i++) Add($"{x.Name}.Array.data[{i}]", items[i] as Object);
                }
            return list;
        }

        internal static bool Same(Comp a, Comp b)
        {
            if (a.json != b.json || (a.links?.Count ?? 0) != (b.links?.Count ?? 0)) return false;
            if (a.links != null) for (var i = 0; i < a.links.Count; i++) if (a.links[i].id != b.links[i].id || a.links[i].path != b.links[i].path) return false;
            return true;
        }

        /// The links that changed on the way from one to the other. id 0 means it was cleared.
        internal static IEnumerable<Link> Relinked(Comp from, Comp to)
        {
            if (to.links != null) foreach (var l in to.links) if (from.links == null || !from.links.Any(x => x.path == l.path && x.id == l.id)) yield return l;
            if (from.links != null) foreach (var l in from.links) if (to.links == null || !to.links.Any(x => x.path == l.path)) yield return new Link { path = l.path };
        }

        static void SetLinks(Object target, IEnumerable<Link> links)
        {
            var so = new SerializedObject(target);
            foreach (var l in links) if (so.FindProperty(l.path) is SerializedProperty sp && sp.propertyType == SerializedPropertyType.ObjectReference) sp.objectReferenceValue = EditorUtility.InstanceIDToObject(l.id);
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        // Swapping a mesh or a material doesn't move Unity's dirty counter, so watch those directly.
        int Refs(Component c)
        {
            if (c is MeshFilter f) return f.sharedMesh == null ? 0 : f.sharedMesh.GetInstanceID();
            if (!(c is Renderer r)) return 0;
            r.GetSharedMaterials(slots);
            var h = slots.Count;
            foreach (var m in slots)
            {
                var id = m == null ? 0 : m.GetInstanceID();
                h = h * 31 + id;
                if (id == 0 || !seen.Add(id) || EditorUtility.IsPersistent(m) && !AssetDatabase.GetAssetPath(m).StartsWith("Assets/")) continue;
                var crc = m.ComputeCRC();
                if (!materialCache.TryGetValue(id, out var e) || e.crc != crc) materialCache[id] = e = (crc, EditorJsonUtility.ToJson(m));
                materials[id] = e;
            }
            if (c is SkinnedMeshRenderer s && s.sharedMesh != null) h = h * 31 + s.sharedMesh.GetInstanceID();
            return h;
        }

        // Unity fills in parts of a material lazily, which moves the checksum but isn't an edit.
        static bool Edited(Material m, (int crc, string json) old) => m != null && m.ComputeCRC() != old.crc && EditorJsonUtility.ToJson(m) != old.json;

        /// URP turns the glow off again on materials made in code, unless they also say it lights things.
        internal void KeepGlow()
        {
            foreach (var id in materials.Keys)
                if (EditorUtility.InstanceIDToObject(id) is Material m && !EditorUtility.IsPersistent(m) && m.IsKeywordEnabled("_EMISSION") && (m.globalIlluminationFlags & MaterialGlobalIlluminationFlags.AnyEmissive) == 0 && m.HasProperty("_EmissionColor") && m.GetColor("_EmissionColor").maxColorComponent > 0)
                {
                    m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
                    materialCache.Remove(id);
                }
        }

        internal IEnumerable<Material> EditedMaterials()
        {
            foreach (var b in materials) if (EditorUtility.InstanceIDToObject(b.Key) is Material m && Edited(m, b.Value)) yield return m;
        }

        internal string PathOf(Node n)
        {
            var p = n.name;
            while (n.parent != 0 && nodes.TryGetValue(n.parent, out n)) p = n.name + "/" + p;
            return p;
        }

        public bool SameScenes(Shadow other) => scenes == other.scenes;

        public List<Change> Diff(Shadow after)
        {
            var list = new List<Change>();
            foreach (var b in nodes.Values)
            {
                if (!after.nodes.TryGetValue(b.id, out var a))
                {
                    if (b.parent == 0 || after.nodes.ContainsKey(b.parent)) list.Add(new Change { kind = "deleted", go = b.id, parent = b.parent, path = PathOf(b) });
                    continue;
                }
                void Add(string kind, string what = null) => list.Add(new Change { kind = kind, go = b.id, parent = b.parent, path = after.PathOf(a), what = what });
                if (a.parent != b.parent) Add("reparented");
                if (a.pos != b.pos || a.rot != b.rot || a.scale != b.scale)
                    Add("moved", a.pos != b.pos ? null : a.rot != b.rot ? "rotation" : "scale");
                else if (a.rect != null && b.rect != null && !a.rect.SequenceEqual(b.rect)) Add("moved", "layout");
                if (a.name != b.name) Add("changed", $"name, was {b.name}");
                if (a.active != b.active) Add("changed", a.active ? "shown" : "hidden");
                if (a.tag != b.tag || a.layer != b.layer || a.flags != b.flags) Add("changed", "tag, layer or static flags");
                foreach (var c in b.comps)
                {
                    var m = a.comps.Find(x => x.id == c.id);
                    if (m == null) Add("removed", c.type);
                    else if (!Same(m, c)) Add("changed", c.type);
                }
                foreach (var c in a.comps) if (!b.comps.Exists(x => x.id == c.id)) Add("added", c.type);
            }
            foreach (var a in after.nodes.Values)
                if (!nodes.ContainsKey(a.id) && (a.parent == 0 || nodes.ContainsKey(a.parent)))
                    list.Add(new Change { kind = "created", go = a.id, path = after.PathOf(a) });
            foreach (var b in materials)
                if (EditorUtility.InstanceIDToObject(b.Key) is Material m && Edited(m, b.Value))
                {
                    var file = AssetDatabase.GetAssetPath(m);
                    list.Add(new Change { kind = "changed", path = "material " + m.name, file = file == "" ? null : file });
                }
            foreach (var b in settings)
                if (after.settings.Find(x => x.id == b.id) is Comp a && !Same(a, b)) list.Add(new Change { kind = "changed", path = Label(b) });
            return list;
        }

        /// Put the open scenes back to this picture. Returns what could not be put back.
        public List<Change> Restore()
        {
            var now = Take();
            foreach (var a in now.nodes.Values)
                if (!nodes.ContainsKey(a.id) && EditorUtility.InstanceIDToObject(a.id) is GameObject extra && extra != null)
                {
                    // Don't take older objects down with a new parent.
                    foreach (var t in extra.GetComponentsInChildren<Transform>(true))
                        if (t != null && nodes.TryGetValue(t.gameObject.GetInstanceID(), out var old)) Reparent(t, old.parent);
                    Object.DestroyImmediate(extra);
                }
            foreach (var b in nodes.Values)
            {
                if (!now.nodes.TryGetValue(b.id, out var a) || !(EditorUtility.InstanceIDToObject(b.id) is GameObject go) || go == null) continue;
                var t = go.transform;
                if (a.parent != b.parent) Reparent(t, b.parent);
                if (t.localPosition != b.pos) t.localPosition = b.pos;
                if (t.localRotation != b.rot) t.localRotation = b.rot;
                if (t.localScale != b.scale) t.localScale = b.scale;
                if (b.rect != null && t is RectTransform r)
                {
                    r.anchorMin = new Vector2(b.rect[0], b.rect[1]); r.anchorMax = new Vector2(b.rect[2], b.rect[3]); r.pivot = new Vector2(b.rect[8], b.rect[9]);
                    r.sizeDelta = new Vector2(b.rect[6], b.rect[7]); r.anchoredPosition = new Vector2(b.rect[4], b.rect[5]);
                }
                if (go.name != b.name) go.name = b.name;
                if (go.activeSelf != b.active) go.SetActive(b.active);
                if (go.layer != b.layer) go.layer = b.layer;
                if (go.tag != b.tag) go.tag = b.tag;
                if (a.flags != b.flags) GameObjectUtility.SetStaticEditorFlags(go, b.flags);
                foreach (var c in a.comps)
                    if (!b.comps.Exists(x => x.id == c.id) && EditorUtility.InstanceIDToObject(c.id) is Component added && added != null)
                        Object.DestroyImmediate(added);
                foreach (var c in b.comps)
                {
                    var m = a.comps.Find(x => x.id == c.id);
                    if (m == null || Same(m, c)) continue;
                    var comp = EditorUtility.InstanceIDToObject(c.id);
                    if (comp == null) continue;
                    var links = Relinked(m, c).Where(l => l.id == 0).Concat(c.links ?? new List<Link>()).ToList();
                    EditorJsonUtility.FromJsonOverwrite(c.json, comp);
                    if (links.Count > 0) SetLinks(comp, links);
                    EditorUtility.SetDirty(comp);
                }
            }
            foreach (var b in materials)
                if (EditorUtility.InstanceIDToObject(b.Key) is Material m && Edited(m, b.Value))
                {
                    EditorJsonUtility.FromJsonOverwrite(b.Value.json, m);
                    if (EditorUtility.IsPersistent(m)) EditorUtility.SetDirty(m);
                }
            foreach (var b in settings)
                if (now.settings.Find(x => x.id == b.id) is Comp a && !Same(a, b) && EditorUtility.InstanceIDToObject(b.id) is Object o)
                {
                    EditorJsonUtility.FromJsonOverwrite(b.json, o);
                    SetLinks(o, Relinked(a, b).Where(l => l.id == 0).Concat(b.links));
                }
            return Diff(Take());
        }

        static void Reparent(Transform t, int parent)
        {
            var p = parent == 0 ? null : EditorUtility.InstanceIDToObject(parent) as GameObject;
            if (parent == 0 || p != null) t.SetParent(p == null ? null : p.transform, false);
        }

        public static void MarkDirty(IEnumerable<Change> changes)
        {
            if (EditorApplication.isPlaying) return;
            foreach (var c in changes)
            {
                if (c.file != null) continue;
                var go = c.Object;
                if (go != null && go.scene.IsValid()) EditorSceneManager.MarkSceneDirty(go.scene);
                else if (go == null) EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
            }
        }
    }
}
