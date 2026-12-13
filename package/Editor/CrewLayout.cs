using System;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Crew
{
    // Only built-in components under a brand new root. No prefab callbacks,
    // existing parents, arbitrary scripts or writes to existing objects.
    static class Layout
    {
        static float Number(JToken value)
        {
            if (value == null || value.Type != JTokenType.Integer && value.Type != JTokenType.Float)
                throw new ArgumentException("Expected a number.");
            float n = (float)value;
            if (float.IsNaN(n) || float.IsInfinity(n)) throw new ArgumentException("Expected a finite number.");
            return n;
        }

        static int Count(JObject args, string key)
        {
            if (key == "rows" && args[key] == null) return 1;
            if (args[key]?.Type != JTokenType.Integer || (int)args[key] < 1 || (int)args[key] > 1024)
                throw new ArgumentException(key + " must be an integer from 1 to 1024.");
            return (int)args[key];
        }

        static Vector3 Vector(JToken value, Vector3 fallback)
        {
            if (value == null) return fallback;
            if (!(value is JArray v) || v.Count != 3) throw new ArgumentException("Expected [x,y,z].");
            return new Vector3(Number(v[0]), Number(v[1]), Number(v[2]));
        }

        // All mutations belong to one new hierarchy. No need to snapshot unrelated
        // scenes. Play Mode still uses the full diff so Live can persist the result.
        public static JObject Edit(Agent agent, Job job)
        {
            var label = (string)job.args["doing"] ?? "Create layout";
            State.Current = agent.id;
            try
            {
                var root = Create(job.args);
                var id = root.GetInstanceID();
                try
                {
                    if (State.TryClaim(agent.id, root, false, label, created: true) is Claim other)
                        throw new ConflictException(State.Describe(other));
                    State.Made(id, agent.id);
                    EditorSceneManager.MarkSceneDirty(root.scene);
                }
                catch
                {
                    UnityEngine.Object.DestroyImmediate(root);
                    throw;
                }
                agent.edits++;
                State.Log(agent.id, label);
                State.Changed();
                return new JObject { ["result"] = Summary(root), ["changes"] = new JArray($"created {root.name} id:{id}") };
            }
            finally { State.Current = null; }
        }

        public static JObject Summary(GameObject root)
        {
            var t = root.transform;
            return new JObject { ["root"] = root.name, ["count"] = t.childCount,
                ["first"] = t.GetChild(0).name, ["last"] = t.GetChild(t.childCount - 1).name };
        }

        public static GameObject Create(JObject args)
        {
            var rootName = (string)args["root"];
            var prefix = (string)args["prefix"] ?? "Item";
            if (string.IsNullOrWhiteSpace(rootName) || rootName.Contains("/") || string.IsNullOrWhiteSpace(prefix) || prefix.Contains("/"))
                throw new ArgumentException("Use a root name and prefix without slashes.");
            var scene = SceneManager.GetActiveScene();
            foreach (var existing in scene.GetRootGameObjects())
                if (existing.name == rootName) throw new ArgumentException("Root already exists: " + rootName);
            int columns = Count(args, "columns"), rows = Count(args, "rows");
            int count = rows * columns;
            if (count > 1024) throw new ArgumentException("At most 1024 objects per layout.");
            var origin = Vector(args["origin"], Vector3.zero);
            var step = Vector(args["step"], Vector3.right);
            var rowStep = Vector(args["rowStep"], Vector3.forward);
            var scale = Vector(args["scale"], Vector3.one);
            var rotation = Quaternion.Euler(Vector(args["rotation"], Vector3.zero));
            var radius = args["radius"] == null ? 0 : Number(args["radius"]);
            if (radius < 0 || radius > 0 && rows > 1) throw new ArgumentException("A ring needs a positive radius and one row.");
            var kind = (string)args["kind"] ?? "empty";
            PrimitiveType primitive = default;
            if (kind != "empty" && kind != "point" && (!Enum.TryParse(kind, true, out primitive) ||
                !string.Equals(kind, primitive.ToString(), StringComparison.OrdinalIgnoreCase))) throw new ArgumentException("Unknown layout kind: " + kind);
            Undo.IncrementCurrentGroup();
            var root = new GameObject(rootName);
            try
            {
                root.transform.position = origin;
                for (int i = 0; i < count; i++)
                {
                    var child = kind == "empty" || kind == "point" ? new GameObject() : GameObject.CreatePrimitive(primitive);
                    child.transform.SetParent(root.transform, false);
                    child.name = prefix + i.ToString("D2");
                    float angle = i * (2 * Mathf.PI / count);
                    child.transform.localPosition = radius > 0
                        ? radius * new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle))
                        : (i % columns) * step + (i / columns) * rowStep;
                    child.transform.localRotation = rotation;
                    child.transform.localScale = scale;
                    if (kind == "point") child.AddComponent<Light>().type = LightType.Point;
                }
                Undo.RegisterCreatedObjectUndo(root, "Create " + rootName);
                Undo.IncrementCurrentGroup();
                return root;
            }
            catch
            {
                UnityEngine.Object.DestroyImmediate(root);
                throw;
            }
        }
    }
}
