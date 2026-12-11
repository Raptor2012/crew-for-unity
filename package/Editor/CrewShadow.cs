using System.Collections.Generic;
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
        class Comp { public int id; public string type, json; public int dirty; }
        class Node
        {
            public int id, parent, layer;
            public string name, tag;
            public bool active;
            public StaticEditorFlags flags;
            public Vector3 pos, scale;
            public Quaternion rot;
            public List<Comp> comps = new List<Comp>();
        }

        // Component text by instance id, reused while Unity's own dirty counter hasn't moved.
        static readonly Dictionary<int, (int dirty, int refs, string json)> cache = new Dictionary<int, (int, int, string)>();
        static readonly Dictionary<int, (int crc, string json)> materialCache = new Dictionary<int, (int, string)>();
        static readonly List<Component> buffer = new List<Component>();
        static readonly List<Material> slots = new List<Material>();

        readonly Dictionary<int, Node> nodes = new Dictionary<int, Node>();
        readonly Dictionary<int, (int crc, string json)> materials = new Dictionary<int, (int, string)>();
        string scenes = "";

        public int Count => nodes.Count;

        public static Shadow Take()
        {
            var sh = new Shadow();
            for (var i = 0; i < SceneManager.sceneCount; i++)
            {
                var scene = SceneManager.GetSceneAt(i);
                if (!scene.isLoaded) continue;
                sh.scenes += scene.handle + ";";
                foreach (var root in scene.GetRootGameObjects()) sh.Walk(root.transform, 0);
            }
            return sh;
        }

        void Walk(Transform t, int parent)
        {
            var go = t.gameObject;
            if ((go.hideFlags & HideFlags.DontSaveInEditor) != 0) return;
            var n = new Node
            {
                id = go.GetInstanceID(), parent = parent, name = go.name, tag = go.tag, layer = go.layer, active = go.activeSelf,
                flags = GameObjectUtility.GetStaticEditorFlags(go), pos = t.localPosition, rot = t.localRotation, scale = t.localScale,
            };
            nodes[n.id] = n;
            go.GetComponents(buffer);
            foreach (var c in buffer)
            {
                if (c == null || c is Transform) continue;
                var id = c.GetInstanceID();
                var dirty = EditorUtility.GetDirtyCount(id);
                var refs = Refs(c);
                // Scripts can change their fields without Unity noticing, so those are always re-read.
                if (c is MonoBehaviour || !cache.TryGetValue(id, out var e) || e.dirty != dirty || e.refs != refs)
                    cache[id] = e = (dirty, refs, EditorJsonUtility.ToJson(c));
                n.comps.Add(new Comp { id = id, type = c.GetType().Name, json = e.json, dirty = dirty });
            }
            for (var i = 0; i < t.childCount; i++) Walk(t.GetChild(i), n.id);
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
                if (id == 0 || materials.ContainsKey(id) || EditorUtility.IsPersistent(m) && !AssetDatabase.GetAssetPath(m).StartsWith("Assets/")) continue;
                var crc = m.ComputeCRC();
                if (!materialCache.TryGetValue(id, out var e) || e.crc != crc) materialCache[id] = e = (crc, EditorJsonUtility.ToJson(m));
                materials[id] = e;
            }
            if (c is SkinnedMeshRenderer s && s.sharedMesh != null) h = h * 31 + s.sharedMesh.GetInstanceID();
            return h;
        }

        // Unity fills in parts of a material lazily, which moves the checksum but isn't an edit.
        static bool Edited(Material m, (int crc, string json) old) => m != null && m.ComputeCRC() != old.crc && EditorJsonUtility.ToJson(m) != old.json;

        string PathOf(Node n)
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
                if (a.name != b.name) Add("changed", $"name, was {b.name}");
                if (a.active != b.active) Add("changed", a.active ? "shown" : "hidden");
                if (a.tag != b.tag || a.layer != b.layer || a.flags != b.flags) Add("changed", "tag, layer or static flags");
                foreach (var c in b.comps)
                {
                    var m = a.comps.Find(x => x.id == c.id);
                    if (m == null) Add("removed", c.type);
                    else if (m.json != c.json) Add("changed", c.type);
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
                    if (m == null || m.json == c.json) continue;
                    var comp = EditorUtility.InstanceIDToObject(c.id);
                    if (comp == null) continue;
                    EditorJsonUtility.FromJsonOverwrite(c.json, comp);
                    EditorUtility.SetDirty(comp);
                }
            }
            foreach (var b in materials)
                if (EditorUtility.InstanceIDToObject(b.Key) is Material m && Edited(m, b.Value))
                {
                    EditorJsonUtility.FromJsonOverwrite(b.Value.json, m);
                    if (EditorUtility.IsPersistent(m)) EditorUtility.SetDirty(m);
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
