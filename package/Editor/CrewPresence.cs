using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace Crew
{
    /// Who is doing what, drawn where it happens: toolbar, Hierarchy, Project, Scene view, Inspector.
    [InitializeOnLoad]
    public static class Presence
    {
        const double ShowInScene = 8;

        static int barVersion = -1;
#if !UNITY_6000_3_OR_NEWER
        static VisualElement bar;
#endif
        static double nextTick;
        static Texture2D disc;
        static GUIStyle letter, tag, small;

        static Presence()
        {
            if (Application.isBatchMode) return;
            EditorApplication.update += Tick;
            EditorApplication.hierarchyWindowItemOnGUI += OnHierarchy;
            EditorApplication.projectWindowItemOnGUI += OnProject;
            SceneView.duringSceneGui += OnScene;
            Editor.finishedDefaultHeaderGUI += OnHeader;
        }

        public static void Repaint()
        {
            barVersion = -1;
            UnityEditorInternal.InternalEditorUtility.RepaintAllViews();
        }

        static void Tick()
        {
            if (EditorApplication.timeSinceStartup < nextTick) return;
            nextTick = EditorApplication.timeSinceStartup + 0.25;
            DrawToolbar();
            if (State.AgentCount == 0) return;
            CrewWindow.RepaintOpen();
            // Labels and rings fade on their own, so keep drawing while anything is recent.
            if (State.Claims.Any(c => State.Now - c.touched < ShowInScene + 1)) SceneView.RepaintAll();
        }

        // ---- shared drawing

        public static Texture2D Disc
        {
            get
            {
                if (disc != null) return disc;
                const int n = 64;
                disc = new Texture2D(n, n, TextureFormat.RGBA32, true) { hideFlags = HideFlags.HideAndDontSave, filterMode = FilterMode.Trilinear };
                for (var y = 0; y < n; y++)
                    for (var x = 0; x < n; x++)
                    {
                        var r = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), Vector2.one * n / 2f);
                        disc.SetPixel(x, y, new Color(1, 1, 1, Mathf.Clamp01(n / 2f - 1 - r)));
                    }
                disc.Apply();
                return disc;
            }
        }

        static void Styles()
        {
            if (letter != null) return;
            letter = new GUIStyle(EditorStyles.boldLabel) { alignment = TextAnchor.MiddleCenter, fontSize = 8, padding = new RectOffset(), normal = { textColor = Dark }, hover = { textColor = Dark } };
            tag = new GUIStyle(EditorStyles.boldLabel) { fontSize = 11, padding = new RectOffset(6, 6, 2, 2), normal = { textColor = Dark }, hover = { textColor = Dark } };
            small = new GUIStyle(EditorStyles.miniLabel) { richText = true };
        }

        static readonly Color Dark = new Color(0.08f, 0.08f, 0.08f);

        public static void Badge(Rect r, Agent a)
        {
            Styles();
            var old = GUI.color;
            GUI.color = a.Tint;
            GUI.DrawTexture(r, Disc);
            GUI.color = old;
            GUI.Label(r, a.Letter, letter);
        }

        public static string Ago(double t)
        {
            var s = State.Now - t;
            return s < 3 ? "now" : s < 60 ? $"{(int)s}s ago" : s < 3600 ? $"{(int)(s / 60)}m ago" : $"{(int)(s / 3600)}h ago";
        }

        // ---- toolbar

        static string Summary()
        {
            var agents = State.Agents.Where(a => !a.Human).ToList();
            var working = agents.Count(a => a.Busy);
            var text = agents.Count == 1 ? "1 agent" : agents.Count + " agents";
            if (working > 0) text += $", {working} editing";
            var busy = EditorApplication.isPlaying ? (Live.Count == 0 ? "Playing" : $"Playing, {Live.Count} to keep") : CompileQueue.Label ?? Tools.PlayLabel;
            return busy == null ? text : text + "  |  " + busy;
        }

#if UNITY_6000_3_OR_NEWER
        const string Element = "Crew/Agents";
        static string shown;

        [UnityEditor.Toolbars.MainToolbarElement(Element, defaultDockPosition = UnityEditor.Toolbars.MainToolbarDockPosition.Left)]
        static UnityEditor.Toolbars.MainToolbarElement MakeElement() =>
            new UnityEditor.Toolbars.MainToolbarButton(new UnityEditor.Toolbars.MainToolbarContent(shown ?? "Crew", "Crew: who is working in this Editor"), CrewWindow.Open) { displayed = State.AgentCount > 0 };

        static void DrawToolbar()
        {
            var text = State.AgentCount == 0 ? null : Summary();
            if (text == shown) return;
            shown = text;
            UnityEditor.Toolbars.MainToolbar.Refresh(Element);
        }
#else
        // Before 6.3 there is no public API for this, so find the toolbar by reflection and do
        // without if it isn't where we expect.
        static void DrawToolbar()
        {
            if (bar == null || bar.panel == null)
            {
                var type = typeof(Editor).Assembly.GetType("UnityEditor.Toolbar");
                var toolbar = type?.GetField("get", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(null);
                var root = toolbar == null ? null : type.GetField("m_Root", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(toolbar) as VisualElement;
                var zone = root?.Q("ToolbarZoneLeftAlign");
                if (zone == null) return;
                bar = new VisualElement { name = "crew", tooltip = "Crew: who is working in this Editor" };
                bar.style.flexDirection = FlexDirection.Row;
                bar.style.alignItems = Align.Center;
                bar.style.marginLeft = 10;
                bar.RegisterCallback<ClickEvent>(_ => CrewWindow.Open());
                zone.Add(bar);
                barVersion = -1;
            }
            var key = State.Agents.Aggregate(State.Version * 31 + 7, (h, a) => h * 2 + (a.Busy ? 1 : 0)) * 31 + Live.Count * 2 + (EditorApplication.isPlaying ? 1 : 0);
            if (key == barVersion) return;
            barVersion = key;
            bar.Clear();
            var agents = State.Agents.Where(a => !a.Human).ToList();
            foreach (var a in agents)
            {
                var face = new Label(a.Letter) { tooltip = a.name + (a.status == "" ? "" : ": " + a.status) };
                var st = face.style;
                st.width = st.height = 20;
                st.marginLeft = st.marginRight = 2;
                st.paddingLeft = st.paddingRight = st.paddingTop = st.paddingBottom = 0;
                st.borderTopLeftRadius = st.borderTopRightRadius = st.borderBottomLeftRadius = st.borderBottomRightRadius = 10;
                st.unityTextAlign = TextAnchor.MiddleCenter;
                st.unityFontStyleAndWeight = FontStyle.Bold;
                st.fontSize = 9;
                st.color = Dark;
                st.backgroundColor = a.Busy ? a.Tint : Color.Lerp(a.Tint, Dark, 0.45f);
                st.borderTopWidth = st.borderBottomWidth = st.borderLeftWidth = st.borderRightWidth = a.Busy ? 2 : 0;
                st.borderTopColor = st.borderBottomColor = st.borderLeftColor = st.borderRightColor = Color.white;
                bar.Add(face);
            }
            if (agents.Count == 0) return;
            var label = new Label(Summary());
            label.style.marginLeft = 4;
            bar.Add(label);
        }
#endif

        // ---- Hierarchy and Project

        static void Row(Rect r, Claim c)
        {
            var a = State.Find(c.agent);
            if (a == null) return;
            EditorGUI.DrawRect(new Rect(r.x - 4, r.y + 1, 3, r.height - 2), a.Tint);
            if (State.Now - c.touched < 2.5) EditorGUI.DrawRect(new Rect(r.x, r.y, r.width, r.height), new Color(a.Tint.r, a.Tint.g, a.Tint.b, 0.16f));
            Badge(new Rect(r.xMax - 17, r.y + (r.height - 15) / 2, 15, 15), a);
        }

        static void OnHierarchy(int id, Rect r)
        {
            if (Event.current.type != EventType.Repaint) return;
            var c = State.ClaimOn(id);
            if (c != null) Row(r, c);
            else if (State.IsAncestorOfClaim(id)) EditorGUI.DrawRect(new Rect(r.xMax - 10, r.center.y - 1.5f, 3, 3), new Color(1, 1, 1, 0.45f));
        }

        static void OnProject(string guid, Rect r)
        {
            if (Event.current.type != EventType.Repaint || State.Claims.Count == 0 || r.height > 24) return;
            var c = State.ClaimOn(AssetDatabase.GUIDToAssetPath(guid));
            if (c != null) Row(r, c);
        }

        // ---- Scene view

        static void OnScene(SceneView view)
        {
            if (Event.current.type != EventType.Repaint || State.Claims.Count == 0) return;
            Styles();
            var labels = new List<(Vector3 at, Agent who, string text)>();
            foreach (var mine in State.Claims.Where(c => c.path == null).GroupBy(c => c.agent))
            {
                var a = State.Find(mine.Key);
                if (a == null) continue;
                var latest = mine.OrderByDescending(c => c.touched).First();
                Bounds? tagged = null;
                foreach (var c in mine.OrderByDescending(c => c.touched).Take(40))
                {
                    var age = State.Now - c.touched;
                    // Your own locks stay out of the way once you've moved on.
                    if (age > ShowInScene && (!c.pinned || a.Human)) continue;
                    var go = EditorUtility.InstanceIDToObject(c.obj) as GameObject;
                    if (go == null) continue;
                    var b = Tools.BoundsOf(go);
                    var renderers = go.GetComponentsInChildren<Renderer>();
                    if (renderers.Length > 0) Handles.DrawOutline(renderers, a.Tint, 0.15f * (float)System.Math.Max(0, 1 - age / 3));
                    else
                    {
                        Handles.color = a.Tint;
                        Handles.DrawWireCube(b.center, b.size);
                    }
                    if (latest.touched - c.touched > 1) continue;
                    if (tagged is Bounds all) { all.Encapsulate(b); tagged = all; } else tagged = b;
                }
                // One tag per agent, over what it touched last.
                if (tagged is Bounds at) labels.Add((new Vector3(at.center.x, at.max.y, at.center.z), a, State.Now - latest.touched < ShowInScene ? latest.doing : null));
            }
            Handles.BeginGUI();
            var placed = new List<Rect>();
            foreach (var (at, who, text) in labels)
            {
                if (view.camera.WorldToViewportPoint(at).z <= 0) continue;
                var p = HandleUtility.WorldToGUIPoint(at);
                var content = new GUIContent(string.IsNullOrEmpty(text) ? who.name : who.name + ": " + (text.Length > 48 ? text.Substring(0, 47) + "…" : text));
                var size = tag.CalcSize(content);
                var r = new Rect(p.x - size.x / 2, p.y - size.y - 8, size.x, size.y);
                for (var i = 0; i < 12 && placed.Any(q => q.Overlaps(r)); i++) r.y -= size.y + 2;
                placed.Add(r);
                EditorGUI.DrawRect(r, who.Tint);
                GUI.Label(r, content, tag);
            }
            Handles.EndGUI();
        }

        // ---- Inspector

        static void OnHeader(Editor editor)
        {
            Claim c = null;
            if (editor.target is GameObject go && go.scene.IsValid()) c = State.Covering(go);
            else if (editor.target != null && AssetDatabase.Contains(editor.target)) c = State.ClaimOn(AssetDatabase.GetAssetPath(editor.target));
            var a = c == null ? null : State.Find(c.agent);
            if (a == null) return;
            Styles();
            var r = EditorGUILayout.GetControlRect(false, 22);
            EditorGUI.DrawRect(r, new Color(a.Tint.r, a.Tint.g, a.Tint.b, 0.16f));
            EditorGUI.DrawRect(new Rect(r.x, r.y, 3, r.height), a.Tint);
            Badge(new Rect(r.x + 8, r.y + 4, 14, 14), a);
            var text = a.Human ? "You locked this. Agents can't change it." : $"{a.name} has this: {c.doing}, {Ago(c.touched)}";
            GUI.Label(new Rect(r.x + 28, r.y + 2, r.width - 92, 18), text, small);
            if (a.Human && GUI.Button(new Rect(r.xMax - 62, r.y + 2, 60, 18), "Unlock", EditorStyles.miniButton)) State.Release(c);
        }
    }

    /// Notices the person's own edits. Those always win, and lock the object against agents.
    [InitializeOnLoad]
    public static class HumanWatch
    {
        static HumanWatch() => ObjectChangeEvents.changesPublished += OnChanges;

        static void OnChanges(ref ObjectChangeEventStream stream)
        {
            if (State.AgentCount == 0 || State.Current != null || Bridge.Quiet > 0 || EditorApplication.isPlayingOrWillChangePlaymode) return;
            for (var i = 0; i < stream.length; i++)
            {
                switch (stream.GetEventType(i))
                {
                    case ObjectChangeKind.ChangeGameObjectOrComponentProperties:
                        stream.GetChangeGameObjectOrComponentPropertiesEvent(i, out var p);
                        Took(p.instanceId, null);
                        break;
                    case ObjectChangeKind.ChangeGameObjectParent:
                        stream.GetChangeGameObjectParentEvent(i, out var parent);
                        Took(parent.instanceId, "reparented");
                        break;
                    case ObjectChangeKind.ChangeGameObjectStructure:
                        stream.GetChangeGameObjectStructureEvent(i, out var st);
                        Took(st.instanceId, "changed components on");
                        break;
                    case ObjectChangeKind.CreateGameObjectHierarchy:
                        stream.GetCreateGameObjectHierarchyEvent(i, out var made);
                        Took(made.instanceId, "created");
                        break;
                }
            }
        }

        static void Took(int id, string verb)
        {
            var o = EditorUtility.InstanceIDToObject(id);
            var go = o as GameObject;
            if (go == null && o is Component comp) go = comp.gameObject;
            if (go == null || !go.scene.IsValid()) return;
            // Scripts that run in edit mode dirty things on their own. A person's edit is to what they have selected.
            var selected = false;
            for (var t = go.transform; t != null && !selected; t = t.parent) selected = Selection.Contains(t.gameObject);
            if (!selected) return;
            var doing = $"{verb ?? (o is Transform ? "moved" : "edited")} {go.name}";
            var c = State.ClaimOn(go.GetInstanceID());
            if (c != null && c.agent == State.You && c.doing == doing && State.Now - c.touched < 1) return;
            State.HumanTook(go, doing);
        }
    }

    /// Attributes file changes, and stops an agent's code from deleting or moving someone else's file.
    class AssetWatch : AssetPostprocessor
    {
        static void OnPostprocessAllAssets(string[] imported, string[] deleted, string[] moved, string[] movedFrom)
        {
            if (State.Current == null) return;
            foreach (var p in imported.Concat(moved).Where(p => p.StartsWith("Assets/")).Take(20)) State.TryClaim(State.Current, p, false, "saved");
        }
    }

    class AssetGuard : AssetModificationProcessor
    {
        static bool Foreign(string path) => State.Current != null && State.ClaimOn(path) is Claim c && c.agent != State.Current;

        static AssetDeleteResult OnWillDeleteAsset(string path, RemoveAssetOptions o)
        {
            if (!Foreign(path)) return AssetDeleteResult.DidNotDelete;
            Debug.LogError($"Crew: {path} belongs to {State.NameOf(State.ClaimOn(path).agent)}, so it wasn't deleted.");
            return AssetDeleteResult.FailedDelete;
        }

        static AssetMoveResult OnWillMoveAsset(string from, string to)
        {
            if (!Foreign(from)) return AssetMoveResult.DidNotMove;
            Debug.LogError($"Crew: {from} belongs to {State.NameOf(State.ClaimOn(from).agent)}, so it wasn't moved.");
            return AssetMoveResult.FailedMove;
        }
    }
}
