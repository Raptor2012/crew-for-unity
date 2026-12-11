using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Crew
{
    public class CrewWindow : EditorWindow
    {
        Vector2 scroll;

        [MenuItem("Window/Crew")]
        public static void Open() => GetWindow<CrewWindow>("Crew", true, typeof(Editor).Assembly.GetType("UnityEditor.InspectorWindow")).Show();

        public static void RepaintOpen()
        {
            if (!HasOpenInstances<CrewWindow>()) return;
            foreach (var w in Resources.FindObjectsOfTypeAll<CrewWindow>()) w.Repaint();
        }

        void OnGUI()
        {
            Ask.OnGUI();
            var agents = State.Agents.Where(a => !a.Human).ToList();
            var busy = CompileQueue.Label ?? Tools.PlayLabel;
            if (busy != null) EditorGUILayout.HelpBox(busy, MessageType.None);

            if (EditorApplication.isPlaying && Live.Count > 0)
            {
                EditorGUILayout.BeginHorizontal();
                EditorGUILayout.LabelField(Live.Count == 1 ? "1 change to keep when you stop" : Live.Count + " changes to keep when you stop");
                if (GUILayout.Button("Don't keep", EditorStyles.miniButton, GUILayout.Width(80))) Live.Discard();
                EditorGUILayout.EndHorizontal();
            }

            scroll = EditorGUILayout.BeginScrollView(scroll);
            if (agents.Count == 0) Setup.OnGUI();
            foreach (var a in agents) Row(a);

            var locks = State.Claims.Where(c => c.agent == State.You).ToList();
            if (locks.Count > 0)
            {
                EditorGUILayout.Space(6);
                EditorGUILayout.BeginHorizontal();
                EditorGUILayout.LabelField("Locked by your edits", EditorStyles.boldLabel);
                if (GUILayout.Button("Unlock all", EditorStyles.miniButton, GUILayout.Width(70))) State.ReleaseAll(State.You);
                EditorGUILayout.EndHorizontal();
                foreach (var c in locks)
                {
                    EditorGUILayout.BeginHorizontal();
                    if (GUILayout.Button(State.Label(c), EditorStyles.label)) Select(c);
                    if (GUILayout.Button("Unlock", EditorStyles.miniButton, GUILayout.Width(70))) State.Release(c);
                    EditorGUILayout.EndHorizontal();
                }
            }

            if (State.Feed.Count > 0)
            {
                EditorGUILayout.Space(6);
                EditorGUILayout.LabelField("Activity", EditorStyles.boldLabel);
                foreach (var f in State.Feed.Take(60))
                {
                    var r = EditorGUILayout.GetControlRect(false, 17);
                    if (f.color >= 0) EditorGUI.DrawRect(new Rect(r.x, r.y + 2, 3, 13), State.Palette[f.color % State.Palette.Length]);
                    var old = GUI.color;
                    if (f.conflict) GUI.color = new Color(1f, 0.55f, 0.45f);
                    var who = f.name == null ? "" : f.name + ": ";
                    GUI.Label(new Rect(r.x + 8, r.y, r.width - 70, r.height), new GUIContent(who + f.text, f.text), EditorStyles.miniLabel);
                    GUI.color = old;
                    GUI.Label(new Rect(r.xMax - 60, r.y, 60, r.height), Presence.Ago(f.t), EditorStyles.miniLabel);
                }
            }
            EditorGUILayout.EndScrollView();
        }

        static void Row(Agent a)
        {
            var mine = State.Claims.Where(c => c.agent == a.id).ToList();
            var r = EditorGUILayout.GetControlRect(false, 38);
            if (a.Busy) EditorGUI.DrawRect(r, new Color(a.Tint.r, a.Tint.g, a.Tint.b, 0.12f));
            Presence.Badge(new Rect(r.x + 4, r.y + 9, 20, 20), a);
            var waiting = Bridge.Waiting.Any(j => j.agent == a.id);
            var state = waiting ? "waiting" : a.Busy ? "editing" : Presence.Ago(a.acted);
            GUI.Label(new Rect(r.x + 32, r.y + 2, r.width - 120, 18), a.name, EditorStyles.boldLabel);
            GUI.Label(new Rect(r.xMax - 80, r.y + 2, 80, 18), state, EditorStyles.miniLabel);
            GUI.Label(new Rect(r.x + 32, r.y + 18, r.width - 36, 18), new GUIContent(a.status, a.task), EditorStyles.miniLabel);
            EditorGUIUtility.AddCursorRect(r, MouseCursor.Link);
            if (Event.current.type == EventType.MouseDown && r.Contains(Event.current.mousePosition) && mine.Count > 0) Select(mine.OrderByDescending(c => c.touched).First());
            if (mine.Count == 0) return;
            var text = string.Join(", ", mine.Take(5).Select(c => State.Label(c).Split('/').Last())) + (mine.Count > 5 ? $" and {mine.Count - 5} more" : "");
            var counts = $"{a.edits} {(a.edits == 1 ? "edit" : "edits")}" + (a.conflicts > 0 ? $", {a.conflicts} blocked" : "");
            EditorGUI.indentLevel += 2;
            EditorGUILayout.LabelField($"Holds {text}. {counts}", EditorStyles.wordWrappedMiniLabel);
            EditorGUI.indentLevel -= 2;
        }

        static void Select(Claim c)
        {
            var o = c.path != null ? AssetDatabase.LoadMainAssetAtPath(c.path) : EditorUtility.InstanceIDToObject(c.obj);
            if (o == null) return;
            EditorGUIUtility.PingObject(o);
            if (o is GameObject go && go.scene.IsValid() && SceneView.lastActiveSceneView != null) SceneView.lastActiveSceneView.Frame(Tools.BoundsOf(go), false);
        }
    }
}
