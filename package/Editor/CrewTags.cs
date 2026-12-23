using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace Crew
{
    /// The name tag over what each agent is working on, in the Scene view and Game view.
    [InitializeOnLoad]
    static class Tags
    {
        const float High = 34, Face = 28, Stem = 17, Tall = 64;   // Tall: the character standing at the end of it
        static readonly Color Back = new Color(0.085f, 0.09f, 0.105f, 0.94f), Soft = new Color(0.72f, 0.74f, 0.78f);

        static readonly Type gameView = typeof(Editor).Assembly.GetType("UnityEditor.GameView");
        static readonly Type playView = typeof(Editor).Assembly.GetType("UnityEditor.PlayModeView");
        const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        // Where the picture is inside the Game view. Not public, so without these there are simply no tags there.
        static readonly PropertyInfo inView = gameView?.GetProperty("targetInView", Any), viewIn = gameView?.GetProperty("viewInWindow", Any),
            display = gameView?.GetProperty("targetDisplay", Any) ?? playView?.GetProperty("targetDisplay", Any);

        static readonly Dictionary<EditorWindow, IMGUIContainer> over = new Dictionary<EditorWindow, IMGUIContainer>();
        static double nextLook, nextPaint;
        static bool wasVisible;
        static GUIStyle bold, plain;

        static Tags()
        {
            if (Application.isBatchMode) return;
            SceneView.duringSceneGui += OnScene;
            EditorApplication.update += Attach;
            AssemblyReloadEvents.beforeAssemblyReload += () => { foreach (var c in over.Values) c.RemoveFromHierarchy(); };
        }

        static void Attach()
        {
            // In Edit Mode invalidate the overlay without running the game.
            if (!EditorApplication.isPlaying && EditorApplication.timeSinceStartup >= nextPaint)
            {
                nextPaint = EditorApplication.timeSinceStartup + 1.0 / 30;
                bool visible = Outline.ShowInGame && State.Claims.Count > 0 && Outline.Items.Count > 0;
                if (visible || wasVisible)
                {
                    if (Outline.Moving || visible != wasVisible) EditorApplication.QueuePlayerLoopUpdate();
                    foreach (var pair in over)
                        if (pair.Key && pair.Value.panel != null) pair.Value.MarkDirtyRepaint();
                }
                wasVisible = visible;
            }
            if (inView == null || viewIn == null || EditorApplication.timeSinceStartup < nextLook) return;
            nextLook = EditorApplication.timeSinceStartup + 1;
            if (State.AgentCount == 0) return;
            foreach (var gone in over.Keys.Where(w => w == null).ToList()) over.Remove(gone);
            foreach (EditorWindow w in Resources.FindObjectsOfTypeAll(gameView))
            {
                if (over.TryGetValue(w, out var c) && c.panel != null) continue;
                var box = new IMGUIContainer { pickingMode = PickingMode.Ignore, focusable = false };
                box.StretchToParentSize();
                box.onGUIHandler = () => OnGame(w);
                w.rootVisualElement.Add(box);
                over[w] = box;
            }
        }

        static void OnScene(SceneView view)
        {
            if (Event.current.type != EventType.Repaint || State.Claims.Count == 0) return;
            Handles.BeginGUI();
            var cam = view.camera;
            var size = view.cameraViewport.size;
            Draw(at => cam.WorldToViewportPoint(at).z <= 0 ? (Vector2?)null : HandleUtility.WorldToGUIPoint(at), new Rect(0, 0, view.position.width, view.position.height), new Rect(Vector2.zero, size));
            Handles.EndGUI();
        }

        static void OnGame(EditorWindow w)
        {
            if (Event.current.type != EventType.Repaint || !Outline.ShowInGame) return;
            if (Playtest.Running && EditorApplication.isPlaying) Test(Playtest.Last, (Rect)viewIn.GetValue(w));
            if (State.Claims.Count == 0) return;
            var d = display?.GetValue(w) is int n ? n : 0;
            Camera cam = null;
            foreach (var c in Camera.allCameras)
                if (c.cameraType == CameraType.Game && c.targetTexture == null && c.targetDisplay == d && (cam == null || c == Camera.main || cam != Camera.main && c.depth > cam.depth)) cam = c;
            if (cam == null) return;
            var view = (Rect)viewIn.GetValue(w);
            var target = (Rect)inView.GetValue(w);
            target.position += view.position;
            GUI.BeginClip(view);
            target.position -= view.position;
            Draw(at =>
            {
                var p = cam.WorldToViewportPoint(at);
                return p.z <= 0 ? (Vector2?)null : new Vector2(target.x + p.x * target.width, target.y + (1 - p.y) * target.height);
            }, new Rect(Vector2.zero, view.size), target);
            GUI.EndClip();
        }

        /// The test in progress, in the corner of the Game view, for when the Crew window isn't open.
        static void Test(Playtest.Session t, Rect view)
        {
            Styles();
            var a = State.Find(t.agent);
            var tint = a?.Tint ?? Color.white;
            var input = Playtest.Input;
            var recent = t.entries.Where(e => e.kind != Playtest.Kind.Step || e.text != t.step).Take(3).Reverse().ToList();
            float width = Mathf.Min(390, view.width - 20), height = 51 + (t.step != null ? 19 : 0) + (t.progress >= 0 ? 9 : 0) + (input != null ? 19 : 0) + (t.values.Count > 0 ? 19 : 0) + recent.Count * 18;
            if (width < 180 || height > view.height - 20) return;
            var r = new Rect(view.x + 10, view.yMax - height - 10, width, height);
            Round(r, Back, 0.94f, 10);
            Round(r, tint, 0.5f, 10, 1);
            float x = r.x + 12, y = r.y + 6, w = width - 24;
            var tally = Playtest.Clock(t.Seconds) + (t.passed > 0 ? "   \u2713 " + t.passed : "") + (t.failed > 0 ? "   \u2717 " + t.failed : "") + (t.errors > 0 ? "   ! " + t.errors : "");
            var side = Mathf.Ceil(plain.CalcSize(new GUIContent(tally)).x);
            Words(new Rect(x, y, w - side - 8, 18), t.name + " is testing", Color.Lerp(tint, Color.white, 0.3f), bold);
            Words(new Rect(x + w - side, y, side + 2, 18), tally, t.failed + t.errors > 0 ? new Color(1, 0.77f, 0.43f) : Soft, plain);
            y += 19;
            Words(new Rect(x, y, w, 18), t.goal, Color.white, bold);
            y += 20;
            if (t.step != null) { Words(new Rect(x, y, w, 18), t.step, Color.white, plain); y += 19; }
            if (t.progress >= 0)
            {
                Round(new Rect(x, y + 1, w, 3), Color.white, 0.15f, 1.5f);
                if (t.progress > 0) Round(new Rect(x, y + 1, Mathf.Max(3, w * t.progress), 3), tint, 1, 1.5f);
                y += 9;
            }
            if (input != null) { Words(new Rect(x, y, w, 18), "Pressing: " + input, input == "nothing" ? Soft : new Color(1, 0.77f, 0.43f), plain); y += 19; }
            if (t.values.Count > 0) { Words(new Rect(x, y, w, 18), string.Join("    ", t.values.Select(v => v.Key + " " + v.Value)), new Color(0.41f, 0.89f, 0.72f), plain); y += 19; }
            foreach (var e in recent)
            {
                Words(new Rect(x, y, 14, 18), Playtest.Mark(e.kind), Playtest.Shade(e.kind, tint), bold);
                Words(new Rect(x + 16, y, w - 16, 18), e.text + (e.times > 1 ? "  \u00d7" + e.times : ""), Soft, plain);
                y += 18;
            }
        }

        static void Words(Rect r, string text, Color color, GUIStyle style)
        {
            var old = GUI.contentColor;
            var was = style.normal.textColor;
            var clip = style.clipping;
            style.normal.textColor = color;
            style.clipping = TextClipping.Ellipsis;
            GUI.Label(r, text, style);
            style.normal.textColor = was;
            style.clipping = clip;
            GUI.contentColor = old;
        }

        static void Styles()
        {
            if (bold != null) return;
            bold = new GUIStyle(EditorStyles.boldLabel) { fontSize = 12, alignment = TextAnchor.MiddleLeft, padding = new RectOffset(), margin = new RectOffset(), normal = { textColor = Color.white }, hover = { textColor = Color.white } };
            plain = new GUIStyle(EditorStyles.label) { fontSize = 12, alignment = TextAnchor.MiddleLeft, padding = new RectOffset(), margin = new RectOffset(), normal = { textColor = Soft }, hover = { textColor = Soft } };
        }

        static readonly Dictionary<string, double> came = new Dictionary<string, double>();
        static readonly Dictionary<string, Vector2> last = new Dictionary<string, Vector2>();

        static readonly List<Rect> placed = new List<Rect>();
        static readonly Dictionary<string, (string doing, GUIContent name, GUIContent text, float wName, float wText)> sizes = new Dictionary<string, (string, GUIContent, GUIContent, float, float)>();

        static void Draw(Func<Vector3, Vector2?> project, Rect screen, Rect picture)
        {
            Styles();
            placed.Clear();
            if (Outline.Wide is Outline.Item wide) Frame(wide, picture);
            foreach (var mine in Outline.Latest)
            {
                var latest = mine[0];
                if (latest.go == null) continue;
                var a = latest.agent;
                var age = latest.Age;
                if (age > Outline.Lasts && a.Human) continue;
                Bounds? tagged = null;
                foreach (var i in mine)
                {
                    if (i.go == null || i.Everywhere) continue;
                    var b = Outline.BoundsOf(i);
                    if (tagged is Bounds all) { all.Encapsulate(b); tagged = all; } else tagged = b;
                }
                // Over what it's working on, or over the middle of it when that's out of sight.
                // Something that changes the whole picture gets its tag at the top of it.
                Vector2? p = null;
                if (tagged is Bounds at)
                {
                    p = project(new Vector3(at.center.x, at.max.y, at.center.z));
                    if (p == null || !screen.Contains(p.Value)) p = project(at.center);
                    if (p == null || !screen.Contains(p.Value)) continue;
                }

                if (!came.TryGetValue(a.id, out var t0) || latest.since - t0 > Outline.Lasts) came[a.id] = t0 = latest.since;
                var alpha = latest.Strength;
                var opened = Mathf.Clamp01((float)(State.Now - t0) / 0.22f);
                opened = 1 - (1 - opened) * (1 - opened) * (1 - opened);
                var docked = p == null;
                Tag(a, age < Outline.Lasts ? latest.claim.doing : null, p ?? new Vector2(picture.center.x, picture.y + 14 + Tall + Stem), alpha * opened, (1 - opened) * 8, screen, docked);
            }
        }

        static void Tag(Agent a, string doing, Vector2 at, float alpha, float drop, Rect screen, bool docked = false)
        {
            if (!sizes.TryGetValue(a.id, out var z) || z.doing != doing || z.name.text != a.name)
            {
                z.doing = doing;
                z.name = new GUIContent(a.name);
                z.text = string.IsNullOrEmpty(doing) ? null : new GUIContent(doing.Length > 46 ? doing.Substring(0, 45) + "…" : doing);
                z.wName = Mathf.Ceil(bold.CalcSize(z.name).x);
                z.wText = z.text == null ? 0 : Mathf.Ceil(plain.CalcSize(z.text).x) + 8;
                sizes[a.id] = z;
            }
            var (_, name, text, wName, wText) = z;
            var body = Characters.Of(a);
            var start = body == null ? 3 + Face + 7 : 57;
            var r = new Rect(at.x - 18, at.y - Stem - High + drop, start + wName + wText + 12, High);
            if (docked) r.x = at.x - r.width / 2 + 12;   // the character hangs off the left
            r.x = Mathf.Clamp(r.x, screen.x + 6, Mathf.Max(screen.x + 6, screen.xMax - r.width - 6));
            r.y = Mathf.Max(r.y, screen.y + 6 + (body == null ? 0 : Tall - High));
            var original = r.y;
            float spacing = body == null ? High + 5 : Tall + 3;
            for (var i = 1; i <= 12 && Hit(r); i++)
            {
                float above = original - i * spacing;
                r.y = above >= screen.y + spacing - High ? above : original + i * spacing;
                if (r.yMax > screen.yMax) { r.y = original; break; }
            }
            r.x = Mathf.Round(r.x);
            r.y = Mathf.Round(r.y);
            placed.Add(r);

            // A stem down to the thing itself.
            if (!docked)
            {
                var foot = Mathf.Clamp(at.x, r.x + 18, r.xMax - 10);
                if (at.y > r.yMax) Round(new Rect(foot - 1, r.yMax - 1, 2, at.y - r.yMax), a.Tint, alpha, 1);
                Round(new Rect(foot - 3, at.y - 3, 6, 6), a.Tint, alpha, 3);
            }

            for (var i = 3; i >= 1; i--) Round(new Rect(r.x - i, r.y - i + 2, r.width + i * 2, r.height + i * 2), Color.black, 0.10f * alpha, High / 2 + i);
            Round(r, Back, alpha, High / 2);
            Round(r, new Color(a.Tint.r, a.Tint.g, a.Tint.b, 0.52f), alpha, High / 2, 1);
            var old = GUI.color;
            GUI.color = new Color(1, 1, 1, alpha);
            if (body != null) GUI.DrawTexture(new Rect(r.x - 6, r.yMax - Tall + 1, Tall, Tall), body);
            else Presence.Badge(new Rect(r.x + 3, r.y + 3, Face, Face), a, alpha);
            GUI.Label(new Rect(r.x + start, r.y, wName + 2, High - 1), name, bold);
            if (text != null) GUI.Label(new Rect(r.x + start + wName + 8, r.y, wText, High - 1), text, plain);
            GUI.color = old;
        }

        // ---- the frame round the picture, for what changes all of it

        static GUIStyle frame;
        const int Edge = 56;

        static void Frame(Outline.Item i, Rect picture)
        {
            if (frame == null || frame.normal.background == null)
            {
                // A line with a soft glow inside it, rounded at the corners, drawn nine-sliced at any size.
                const int n = Edge * 2 + 2, radius = 14;
                var t = new Texture2D(n, n, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave, filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
                var px = new Color32[n * n];
                for (var y = 0; y < n; y++)
                    for (var x = 0; x < n; x++)
                    {
                        float dx = Mathf.Min(x + 0.5f, n - x - 0.5f), dy = Mathf.Min(y + 0.5f, n - y - 0.5f);
                        var d = dx < radius && dy < radius ? radius - new Vector2(radius - dx, radius - dy).magnitude : Mathf.Min(dx, dy);
                        var line = Mathf.Clamp01(2.6f - d) * Mathf.Clamp01(d + 0.5f);
                        var glow = d < 0 ? 0 : 0.40f * Mathf.Exp(-d / 15f);
                        px[y * n + x] = new Color32(255, 255, 255, (byte)(255 * Mathf.Max(line, glow)));
                    }
                t.SetPixels32(px);
                t.Apply();
                frame = new GUIStyle { normal = { background = t }, border = new RectOffset(Edge, Edge, Edge, Edge) };
            }
            var rise = Mathf.Clamp01((float)(State.Now - i.since) / 0.45f);
            rise = 1 - (1 - rise) * (1 - rise);
            var old = GUI.color;
            var tint = i.agent.Tint;
            GUI.color = new Color(tint.r, tint.g, tint.b, i.Strength * rise * 0.9f);
            var inset = (1 - rise) * 10;
            frame.Draw(new Rect(picture.x + inset, picture.y + inset, picture.width - inset * 2, picture.height - inset * 2), false, false, false, false);
            GUI.color = old;
        }

        static bool Hit(Rect r)
        {
            foreach (var q in placed) if (q.Overlaps(r)) return true;
            return false;
        }

        static void Round(Rect r, Color c, float alpha, float radius, float border = 0)
        {
            c.a *= alpha;
            GUI.DrawTexture(r, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0, c, border, radius);
        }
    }
}
