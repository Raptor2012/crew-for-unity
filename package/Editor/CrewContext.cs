using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace Crew
{
    /// The scene in a page of text, so an agent can start without looking around first.
    [InitializeOnLoad]
    public static class Context
    {
        const int MaxLines = 140;
        static readonly List<string> errors = new List<string>();

        static Context()
        {
            Application.logMessageReceived += (m, st, t) =>
            {
                if (t != LogType.Exception && t != LogType.Error) return;
                var at = (st ?? "").Split('\n').FirstOrDefault(l => l.Contains("(at Assets/"));
                var line = m.Split('\n')[0] + (at == null ? "" : " " + at.Trim());
                errors.Remove(line);
                errors.Add(line);
                if (errors.Count > 6) errors.RemoveAt(0);
            };
        }

        static string N(float f) => System.Math.Round(f, 2).ToString(CultureInfo.InvariantCulture);
        static string N(Vector3 v) => $"({N(v.x)}, {N(v.y)}, {N(v.z)})";

        public static JObject Read()
        {
            var sb = new StringBuilder();
            var scene = SceneManager.GetActiveScene();
            sb.Append($"Scene \"{(scene.name == "" ? "untitled" : scene.name)}\", Unity {Application.unityVersion}. The game is {(EditorApplication.isPlaying ? "running" : "stopped")}.\n");
            if (EditorUtility.scriptCompilationFailed) sb.Append("The scripts don't compile at the moment.\n");
            var cam = Camera.main;
            if (cam != null) sb.Append($"Game camera at {N(cam.transform.position)}, looking along {N(cam.transform.forward)}, {N(cam.fieldOfView)} degrees high. {Framing(cam)}\n");
            sb.Append($"Sky {(RenderSettings.skybox == null ? "none" : RenderSettings.skybox.name)}, fog {(RenderSettings.fog ? "on" : "off")}, ambient {RenderSettings.ambientMode}.\n");
            var picked = Selection.gameObjects.Where(g => g.scene.IsValid()).Select(State.PathOf).Take(5).ToList();
            if (picked.Count > 0) sb.Append($"The user has selected {string.Join(", ", picked)}.\n");
            if (errors.Count > 0) sb.Append("Recent errors in the Console:\n" + string.Join("\n", errors.Select(e => "- " + e)) + "\n");
            sb.Append("\nObjects, with world position and size:\n");

            var roots = new List<GameObject>();
            for (var i = 0; i < SceneManager.sceneCount; i++) if (SceneManager.GetSceneAt(i).isLoaded) roots.AddRange(SceneManager.GetSceneAt(i).GetRootGameObjects());
            // Everything at the top gets a line before anything deeper does.
            var lines = Lines(roots, 0, 1);
            for (var d = 2; d <= 5; d++)
            {
                var more = Lines(roots, 0, d);
                if (more.Count > MaxLines) break;
                lines = more;
            }
            sb.Append(string.Join("\n", lines.Take(MaxLines)));
            if (lines.Count > MaxLines) sb.Append($"\nand {lines.Count - MaxLines} more");

            var used = new HashSet<string>(Object.FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Include, FindObjectsSortMode.None).Where(m => m != null)
                .Select(m => AssetDatabase.GetAssetPath(MonoScript.FromMonoBehaviour(m))).Where(p => p.StartsWith("Assets/")));
            var scripts = AssetDatabase.FindAssets("t:MonoScript", new[] { "Assets" }).Select(AssetDatabase.GUIDToAssetPath).Where(p => p.EndsWith(".cs")).Distinct().ToList();
            if (scripts.Count > 0) sb.Append("\n\nScripts: " + string.Join(", ", scripts.OrderByDescending(used.Contains).Take(60)) + (scripts.Count > 60 ? $" and {scripts.Count - 60} more" : ""));

            return new JObject
            {
                ["text"] = sb.ToString(), ["playing"] = EditorApplication.isPlaying, ["material"] = Material(),
                ["scripts"] = new JArray(scripts.Select(p => new JObject { ["path"] = p, ["used"] = used.Contains(p) })),
            };
        }

        /// How tall something can be and still be in the picture, which models are bad at working out.
        static string Framing(Camera cam)
        {
            var t = cam.transform;
            var flat = Vector3.ProjectOnPlane(t.forward, Vector3.up);
            if (cam.orthographic || flat.magnitude < 0.2f) return "";
            flat.Normalize();
            var up = -Mathf.Asin(Mathf.Clamp(t.forward.y, -1, 1)) * Mathf.Rad2Deg;
            var top = Mathf.Tan((cam.fieldOfView / 2 - up) * Mathf.Deg2Rad);
            var bottom = Mathf.Tan((-cam.fieldOfView / 2 - up) * Mathf.Deg2Rad);
            return "The picture's top and bottom edges, by distance: " + string.Join(", ", new[] { 10f, 20f, 30f, 50f }.Select(d =>
            {
                var p = t.position + flat * d;
                return $"{N(d)} m away at ({N(p.x)}, {N(p.z)}) y from {System.Math.Round(p.y + bottom * d, 1).ToString(CultureInfo.InvariantCulture)} to {System.Math.Round(p.y + top * d, 1).ToString(CultureInfo.InvariantCulture)}";
            })) + ".";
        }

        static string Material()
        {
            var pipe = GraphicsSettings.currentRenderPipeline == null ? "" : GraphicsSettings.currentRenderPipeline.GetType().Name;
            if (pipe.Contains("Universal")) return "Materials: new Material(Shader.Find(\"Universal Render Pipeline/Lit\")) { color = ... }, then SetFloat(\"_Smoothness\", 0.2f). Glow: EnableKeyword(\"_EMISSION\") and SetColor(\"_EmissionColor\", color * 2f). See-through: SetFloat(\"_Surface\", 1), SetInt(\"_SrcBlend\", 5), SetInt(\"_DstBlend\", 10), SetInt(\"_ZWrite\", 0), EnableKeyword(\"_SURFACE_TYPE_TRANSPARENT\"), renderQueue = 3000.";
            if (pipe.Contains("HD")) return "This project uses HDRP. Materials: new Material(Shader.Find(\"HDRP/Lit\")), colour in \"_BaseColor\", SetFloat(\"_Smoothness\", 0.3f). Glow: SetColor(\"_EmissiveColor\", color * 500f). Lights use real-world units: a lamp is about 800 lumens, the sun about 100000 lux.";
            return "Materials: new Material(Shader.Find(\"Standard\")) { color = ... }, SetFloat(\"_Glossiness\", 0.2f). Glow: EnableKeyword(\"_EMISSION\") and SetColor(\"_EmissionColor\", color * 2f).";
        }

        static List<string> Lines(List<GameObject> siblings, int indent, int depth)
        {
            var list = new List<string>();
            foreach (var like in siblings.Where(g => (g.hideFlags & HideFlags.HideInHierarchy) == 0).GroupBy(g => Regex.Replace(g.name, @"[\s_(]*\d+\)?$", "")))
            {
                // Forty fence posts are one line.
                var show = like.Count() > 4 ? 1 : like.Count();
                foreach (var go in like.Take(show))
                {
                    var line = new string(' ', indent * 2) + "- " + One(go) + (show < like.Count() ? $", and {like.Count() - 1} more like it" : "");
                    var deeper = depth > 1 && go.transform.childCount > 0;
                    if (!deeper && go.transform.childCount > 0) line += $", {go.GetComponentsInChildren<Transform>(true).Length - 1} objects inside";
                    list.Add(line);
                    if (deeper) list.AddRange(Lines(go.transform.Cast<Transform>().Select(t => t.gameObject).ToList(), indent + 1, depth - 1));
                }
            }
            return list;
        }

        static string One(GameObject go)
        {
            var s = $"{go.name} {N(go.transform.position)}";
            if (!go.activeSelf) s += " hidden";
            var renderers = go.GetComponentsInChildren<Renderer>();
            if (renderers.Length > 0)
            {
                var b = renderers[0].bounds;
                foreach (var r in renderers) b.Encapsulate(r.bounds);
                s += $" size {N(b.size)}";
                if (go.TryGetComponent<Renderer>(out var own) && own.sharedMaterial != null && own.sharedMaterial.HasProperty("_BaseColor")) s += " #" + ColorUtility.ToHtmlStringRGB(own.sharedMaterial.GetColor("_BaseColor"));
            }
            if (go.transform.rotation != Quaternion.identity) s += $" turned {N(go.transform.eulerAngles)}";
            var parts = new List<string>();
            foreach (var c in go.GetComponents<Component>())
            {
                if (c == null || c is Transform || c is MeshFilter || c is MeshRenderer) continue;
                var what = c.GetType().Name;
                if (c is Light l) what += $" {l.type} {N(l.intensity)} #{ColorUtility.ToHtmlStringRGB(l.color)}";
                else if (c is MonoBehaviour && c.GetType().Namespace?.StartsWith("Unity") != true)
                {
                    var values = c.GetType().GetFields(BindingFlags.Instance | BindingFlags.Public).Where(f => f.FieldType == typeof(float) || f.FieldType == typeof(int) || f.FieldType == typeof(bool)).Take(8);
                    what = string.Join(" ", values.Select(f => f.Name + "=" + System.Convert.ToString(f.GetValue(c), CultureInfo.InvariantCulture)).Prepend(what));
                }
                parts.Add(what);
            }
            return parts.Count == 0 ? s : s + " [" + string.Join(", ", parts) + "]";
        }
    }
}
