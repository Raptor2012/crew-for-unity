using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Crew
{
    /// The line around what each agent is working on. Costs nothing while nobody is working, and one
    /// draw per mesh plus one small pass when they are.
    public static class Outline
    {
        public const double Lasts = 8;
        const int MaxRenderers = 1000;
        const double Rise = 0.45, Leave = 1.2;

        public class Item
        {
            public Claim claim;
            public Agent agent;
            public GameObject go;
            public Renderer[] renderers;
            public Renderer[] loose;   // particles, trails and lines: placed, but not outlined
            /// It has no shape of its own, like weather drawn by a script, a sun or a volume, so it is the whole picture that changes.
            public bool Everywhere;
            public Part[][] parts;     // what each is made of
            public double since;       // when it first showed
            public Bounds bounds;
            internal Matrix4x4 place;
            internal double measured = -1;

            public double Age => State.Now - claim.touched;
            /// Pinned claims stay, quietly, until they are released.
            public float Strength
            {
                get
                {
                    var f = Mathf.Clamp01((float)((Lasts - Age) / Leave));
                    return claim.pinned && !agent.Human ? Mathf.Max(f, 0.55f) : f;
                }
            }
        }

        /// A leaf or a fence is mostly holes, so those are cut out by their own texture.
        public struct Part { public Texture holes; public Vector4 fit; public float cut; }

        /// Set by the URP part when it is there to draw.
        public static Func<bool> Handled = () => false;

        static readonly Dictionary<Claim, Item> items = new Dictionary<Claim, Item>();
        static int version = -1;
        static double nextLook;
        static Material mat, sprite, soft, cutout;

        const string InGame = "Crew.ShowInGame";
        public static bool ShowInGame
        {
            get => shown ?? (shown = EditorPrefs.GetBool(InGame, true)).Value;
            set { if (value == (shown ?? EditorPrefs.GetBool(InGame, true))) return; EditorPrefs.SetBool(InGame, value); shown = value; Presence.Repaint(); }
        }
        static bool? shown;

        public static Dictionary<Claim, Item>.ValueCollection Items { get { Refresh(); return items.Values; } }

        /// What each agent touched last: the newest thing, and whatever it touched along with it.
        public static List<List<Item>> Latest { get { Refresh(); return latest; } }
        static readonly List<List<Item>> latest = new List<List<Item>>();

        public static bool Any => items.Count > 0;

        /// Something is being drawn on or is fading, so frames matter.
        public static bool Moving => items.Values.Any(i => State.Now - i.since < Rise + 0.1 || i.Age > Lasts - Leave && i.Age < Lasts + 0.1 && !i.claim.pinned);

        static void Refresh()
        {
            var now = EditorApplication.timeSinceStartup;
            if (version != State.Version || now > nextLook)
            {
                version = State.Version;
                nextLook = now + 0.5;
                var live = new HashSet<Claim>();
                var left = MaxRenderers;
                foreach (var c in State.Claims.Where(c => c.path == null).OrderByDescending(c => c.touched))
                {
                    var a = State.Find(c.agent);
                    if (a == null || left <= 0) continue;
                    if (State.Now - c.touched > Lasts && (!c.pinned || a.Human)) continue;
                    var go = EditorUtility.InstanceIDToObject(c.obj) as GameObject;
                    if (go == null) continue;
                    if (!items.TryGetValue(c, out var item)) items[c] = item = new Item { claim = c, since = State.Now };
                    item.agent = a;
                    item.go = go;
                    item.measured = -1;
                    var all = go.GetComponentsInChildren<Renderer>().Where(r => r.enabled).ToArray();
                    item.loose = all.Where(Loose).ToArray();
                    item.renderers = all.Where(r => !Loose(r)).Take(left).ToArray();
                    item.Everywhere = item.renderers.Length == 0 && item.loose.Length == 0 && !(go.TryGetComponent<Light>(out var light) && light.type != LightType.Directional);
                    item.parts = item.renderers.Select(Parts).ToArray();
                    left -= Mathf.Max(1, item.renderers.Length);
                    live.Add(c);
                }
                foreach (var c in items.Keys.Where(c => !live.Contains(c)).ToList()) items.Remove(c);
                latest.Clear();
                foreach (var mine in items.Values.GroupBy(i => i.agent))
                {
                    var newest = mine.Max(i => i.claim.touched);
                    latest.Add(mine.Where(i => newest - i.claim.touched <= 1).OrderByDescending(i => i.claim.touched).Take(60).ToList());
                }
            }
        }

        static bool Loose(Renderer r) => r is ParticleSystemRenderer || r is TrailRenderer || r is LineRenderer;

        /// The newest thing that changes the whole picture, while it shows.
        public static Item Wide { get { Refresh(); Item w = null; foreach (var i in items.Values) if (i.Everywhere && i.go != null && i.Strength > 0 && (w == null || i.claim.touched > w.claim.touched)) w = i; return w; } }

        static void Measure(Item i)
        {
            // Reading every part's bounds adds up, so only once it has moved, and now and then in case a part did.
            var place = i.go.transform.localToWorldMatrix;
            var now = EditorApplication.timeSinceStartup;
            if (now - i.measured < 0.2 && place == i.place) return;
            i.place = place;
            i.measured = now;
            var any = false;
            foreach (var r in i.renderers.Length > 0 ? i.renderers : i.loose)
            {
                if (r == null || !r.enabled) continue;
                if (!any) { i.bounds = r.bounds; any = true; } else i.bounds.Encapsulate(r.bounds);
            }
            if (!any) i.bounds = new Bounds(i.go.transform.position, Vector3.one * 0.3f);
        }

        /// Where an item is now. Things move while the game runs.
        public static Bounds BoundsOf(Item i) { if (i.go != null) Measure(i); return i.bounds; }

        public static bool Wants(Camera cam)
        {
            if (State.Claims.Count == 0) return false;
            if (cam.cameraType == CameraType.Game)
            {
                // Not pictures an agent takes, mirrors or minimaps: only what the person sees.
                if (cam.targetTexture != null || cam.hideFlags != HideFlags.None || !ShowInGame) return false;
            }
            else if (cam.cameraType != CameraType.SceneView) return false;
            Refresh();
            if (items.Count == 0) return false;
            GeometryUtility.CalculateFrustumPlanes(cam, planes);
            foreach (var i in items.Values)
            {
                if (i.go == null || i.renderers.Length == 0 || i.Strength <= 0) continue;
                Measure(i);
                if (GeometryUtility.TestPlanesAABB(planes, i.bounds)) return true;
            }
            return false;
        }

        static readonly Plane[] planes = new Plane[6];
        static readonly int Mask = Shader.PropertyToID("_CrewMask"), Soft = Shader.PropertyToID("_CrewSoft"), Half = Shader.PropertyToID("_CrewHalf"), From = Shader.PropertyToID("_CrewFrom"),
            VP = Shader.PropertyToID("_CrewVP"), Tint = Shader.PropertyToID("_CrewTint"), RiseId = Shader.PropertyToID("_CrewRise"), Size = Shader.PropertyToID("_CrewSize"),
            RectId = Shader.PropertyToID("_CrewRect"), Step = Shader.PropertyToID("_CrewStep"), Depth = Shader.PropertyToID("_CrewDepth"), Tex = Shader.PropertyToID("_CrewTex"), TexFit = Shader.PropertyToID("_CrewTex_ST"), Cut = Shader.PropertyToID("_CrewCut");

        static bool Ready()
        {
            if (mat != null) return true;
            var shader = AssetDatabase.LoadAssetAtPath<Shader>("Packages/com.raptor2012.crew/Editor/CrewOutline.shader");
            if (shader == null) return false;
            mat = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
            sprite = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
            sprite.EnableKeyword("SPRITE");
            cutout = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
            cutout.EnableKeyword("CUTOUT");
            soft = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
            soft.EnableKeyword("SECOND");
            return true;
        }

        public static void Draw(CommandBuffer cmd, Camera cam, RenderTargetIdentifier color, RenderTargetIdentifier? depth, int w, int h)
        {
            if (!Ready()) return;
            GeometryUtility.CalculateFrustumPlanes(cam, planes);
            var area = new Rect(2, 2, -4, -4);   // inside out until something is added
            drawn.Clear();
            foreach (var i in items.Values)
            {
                if (i.go == null || i.Strength <= 0 || !GeometryUtility.TestPlanesAABB(planes, i.bounds)) continue;
                drawn.Add(i);
                area = Around(cam, i.bounds, area);
            }
            if (drawn.Count == 0) return;
            var line = Mathf.Max(2f, h / 1080f * 2.25f);
            float px = (line * 2 + 2) / w, py = (line * 2 + 2) / h;
            var rect = new Vector4(Mathf.Clamp01(area.xMin - px), Mathf.Clamp01(area.yMin - py), Mathf.Clamp01(area.xMax + px), Mathf.Clamp01(area.yMax + py));
            if (rect.z <= rect.x || rect.w <= rect.y) return;

            cmd.BeginSample("Crew outlines");
            cmd.GetTemporaryRT(Mask, w, h, 0, FilterMode.Bilinear, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear, 4);
            cmd.SetRenderTarget(Mask);
            cmd.ClearRenderTarget(false, true, Color.clear);
            cmd.SetGlobalMatrix(VP, GL.GetGPUProjectionMatrix(cam.nonJitteredProjectionMatrix, true) * cam.worldToCameraMatrix);
            cmd.SetGlobalVector(Size, new Vector4(1f / w, 1f / h, line, depth.HasValue ? 1 : 0));
            if (depth.HasValue) cmd.SetGlobalTexture(Depth, depth.Value);
            foreach (var i in drawn)
            {
                var t = i.agent.Tint;
                if (QualitySettings.activeColorSpace == ColorSpace.Linear) t = t.linear;
                var top = Mathf.Max(t.r, t.g, t.b);
                cmd.SetGlobalVector(Tint, new Vector4(t.r / top, t.g / top, t.b / top, i.Strength));
                var up = Mathf.Clamp01((float)((State.Now - i.since) / Rise));
                cmd.SetGlobalVector(RiseId, new Vector4(i.bounds.min.y, 1 / Mathf.Max(0.001f, i.bounds.size.y), (1 - (1 - up) * (1 - up)) * 1.1f));
                for (var k = 0; k < i.renderers.Length; k++)
                {
                    var r = i.renderers[k];
                    // Not the copies Unity keeps for seeing it from further away.
                    if (r == null || !r.isVisible) continue;
                    var m = r is SpriteRenderer ? sprite : mat;
                    var parts = i.parts[k];
                    for (var s = 0; s < parts.Length; s++)
                    {
                        if (parts[s].holes == null) { cmd.DrawRenderer(r, m, s, 0); continue; }
                        cmd.SetGlobalTexture(Tex, parts[s].holes);
                        cmd.SetGlobalVector(TexFit, parts[s].fit);
                        cmd.SetGlobalFloat(Cut, parts[s].cut);
                        cmd.DrawRenderer(r, cutout, s, 0);
                    }
                }
            }

            cmd.SetGlobalVector(RectId, rect);
            int sw = Mathf.Max(1, w / 4), sh = Mathf.Max(1, h / 4);
            cmd.GetTemporaryRT(Half, sw, sh, 0, FilterMode.Bilinear, RenderTextureFormat.R8, RenderTextureReadWrite.Linear);
            cmd.GetTemporaryRT(Soft, sw, sh, 0, FilterMode.Bilinear, RenderTextureFormat.R8, RenderTextureReadWrite.Linear);
            var reach = h / 1080f;
            cmd.SetGlobalTexture(From, Mask);
            cmd.SetGlobalVector(Step, new Vector4(reach / sw, 0));
            cmd.SetRenderTarget(Half);
            cmd.ClearRenderTarget(false, true, Color.clear);
            cmd.DrawProcedural(Matrix4x4.identity, mat, 1, MeshTopology.Triangles, 6);
            cmd.SetGlobalTexture(From, Half);
            cmd.SetGlobalVector(Step, new Vector4(0, reach / sh));
            cmd.SetRenderTarget(Soft);
            cmd.ClearRenderTarget(false, true, Color.clear);
            cmd.DrawProcedural(Matrix4x4.identity, soft, 1, MeshTopology.Triangles, 6);

            cmd.SetRenderTarget(color);
            cmd.SetGlobalTexture(Mask, Mask);
            cmd.SetGlobalTexture(Soft, Soft);
            cmd.DrawProcedural(Matrix4x4.identity, mat, 2, MeshTopology.Triangles, 6);
            cmd.ReleaseTemporaryRT(Mask);
            cmd.ReleaseTemporaryRT(Half);
            cmd.ReleaseTemporaryRT(Soft);
            cmd.EndSample("Crew outlines");
        }

        static readonly List<Item> drawn = new List<Item>();

        static Part[] Parts(Renderer r)
        {
            var parts = new Part[Subs(r)];
            var mats = r.sharedMaterials;
            for (var s = 0; s < parts.Length && s < mats.Length; s++)
            {
                var m = mats[s];
                if (m == null || m.shader == null || m.renderQueue < 2450 && !m.IsKeywordEnabled("_ALPHATEST_ON")) continue;
                // The colour texture goes by many names, and its alpha is where the holes are.
                var names = m.GetTexturePropertyNames();
                var name = names.FirstOrDefault(n => n == "_BaseMap" || n == "_BaseColorMap" || n == "_MainTex" && m.GetTexture(n) != null)
                    ?? names.FirstOrDefault(n => m.GetTexture(n) != null && System.Text.RegularExpressions.Regex.IsMatch(n, "base|albedo|diffuse|colou?r", System.Text.RegularExpressions.RegexOptions.IgnoreCase));
                if (name == null || m.GetTexture(name) == null) continue;
                var scale = m.GetTextureScale(name);
                var offset = m.GetTextureOffset(name);
                parts[s] = new Part { holes = m.GetTexture(name), fit = new Vector4(scale.x, scale.y, offset.x, offset.y), cut = m.HasProperty("_Cutoff") ? Mathf.Clamp(m.GetFloat("_Cutoff"), 0.05f, 0.95f) : 0.4f };
            }
            return parts;
        }

        static int Subs(Renderer r)
        {
            if (r is SkinnedMeshRenderer s) return s.sharedMesh == null ? 0 : s.sharedMesh.subMeshCount;
            if (r is MeshRenderer && r.TryGetComponent<MeshFilter>(out var f)) return f.sharedMesh == null ? 0 : r.isPartOfStaticBatch ? Mathf.Max(1, r.sharedMaterials.Length) : f.sharedMesh.subMeshCount;
            return 1;
        }

        static Rect Around(Camera cam, Bounds b, Rect so)
        {
            for (var i = 0; i < 8; i++)
            {
                var p = cam.WorldToViewportPoint(b.center + Vector3.Scale(b.extents, new Vector3((i & 1) * 2 - 1, (i & 2) - 1, (i >> 1 & 2) - 1)));
                if (p.z <= cam.nearClipPlane) return Rect.MinMaxRect(0, 0, 1, 1);
                so = Rect.MinMaxRect(Mathf.Min(so.xMin, p.x), Mathf.Min(so.yMin, p.y), Mathf.Max(so.xMax, p.x), Mathf.Max(so.yMax, p.y));
            }
            return so;
        }
    }
}
