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

        bool connections, showAll;
        string expanded;
        bool allOfTest;
        static Playtest.Session dismissed;
        static readonly Color Ink = new Color32(20,23,30,255), Panel = new Color32(33,38,48,255),
            White = new Color32(242,245,252,255), Soft = new Color32(166,179,200,255),
            Mint = new Color32(105,226,184,255), Gold = new Color32(255,196,109,255);
        static GUIStyle label;

        static Rect Line(float height) => EditorGUILayout.GetControlRect(false, height);
        static void Box(Rect r, Color color, float radius, float border = 0)
        {
            if (Event.current.type == EventType.Repaint)
                GUI.DrawTexture(r, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0, color, border, radius);
        }

        static void Text(Rect r, string value, Color color, int size = 12, bool bold = false, string hint = null)
        {
            if (r.width <= 0 || string.IsNullOrEmpty(value)) return;
            label ??= new GUIStyle { alignment = TextAnchor.MiddleLeft, clipping = TextClipping.Clip };
            label.fontSize = size;
            label.fontStyle = bold ? FontStyle.Bold : FontStyle.Normal;
            label.normal.textColor = label.hover.textColor = color;
            var content = new GUIContent(value.Replace('\n', ' '), hint ?? value);
            if (label.CalcSize(content).x > r.width)
            {
                var full = content.text;
                int lo = 0, hi = full.Length;
                while (lo < hi)
                {
                    int n = (lo + hi + 1) / 2;
                    content.text = full.Substring(0, n) + "\u2026";
                    if (label.CalcSize(content).x <= r.width) lo = n;
                    else hi = n - 1;
                }
                content.text = full.Substring(0, lo) + "\u2026";
            }
            GUI.Label(r, content, label);
        }

        Texture2D mark;
        void OnEnable()
        {
            mark = AssetDatabase.LoadAssetAtPath<Texture2D>("Packages/com.raptor2012.crew/Editor/CrewMark.png");
            titleContent = new GUIContent("Crew", mark);
            minSize = new Vector2(255, 180);
            wantsMouseMove = true;
        }

        void OnGUI()
        {
            if (Event.current.type == EventType.MouseMove) Repaint();
            var agents = State.Agents.Where(a => !a.Human).ToList();
            EditorGUI.DrawRect(new Rect(0, 0, position.width, position.height), Ink);
            var header = Line(53);
            float x = header.x + 10, y = header.y;
            if (mark) GUI.DrawTexture(new Rect(x,y+6,41,41),mark,ScaleMode.ScaleToFit);
            Text(new Rect(x+48,y-1,78,53), "Crew", White, 19, true);
            var right = header.xMax - 10;
            var online = agents.Count > 0;
            var team = agents.FirstOrDefault()?.team;
            if (team != null && agents.All(a => a.team == team))
                Text(new Rect(x+109,y,right-x-200,53),team,Soft,11,true);
            Box(new Rect(right-86,y+15,86,23), Panel, 12);
            Box(new Rect(right-76,y+24,6,6), online ? Mint : Soft, 3);
            Text(new Rect(right-64,y+15,64,23), online ? agents.Count + " online" : "Standby", online ? Mint : Soft, 11, true);
            scroll = EditorGUILayout.BeginScrollView(scroll);
            EditorGUILayout.BeginVertical();
            var busy = CompileQueue.Label ?? Tools.PlayLabel;
            if (busy != null)
            {
                var notice = Line(23);
                Text(new Rect(notice.x+11, notice.y, notice.width-22, 23), busy, Mint, 11, true);
            }

            if (EditorApplication.isPlaying && Live.Count > 0)
            {
                EditorGUILayout.BeginHorizontal();
                EditorGUILayout.LabelField(Live.Count == 1 ? "1 change to keep when you stop" : Live.Count + " changes to keep when you stop");
                if (GUILayout.Button("Don't keep", EditorStyles.miniButton, GUILayout.Width(80))) Live.Discard();
                EditorGUILayout.EndHorizontal();
            }

            if (Playtest.Last != null && Playtest.Last != dismissed) Test(Playtest.Last);

            if (online)
            {
                var toggle = Line(29);
                var on = Outline.ShowInGame;
                Text(new Rect(toggle.x+11,toggle.y,toggle.width-62,26), "Agents in Game view", Soft, 12);
                Box(new Rect(toggle.xMax-44,toggle.y+5,32,16), on ? Mint : Panel, 8);
                Box(new Rect(toggle.xMax-(on ? 27 : 41),toggle.y+7,12,12), on ? Ink : Soft, 6);
                if (GUI.Button(toggle, GUIContent.none, GUIStyle.none)) Outline.ShowInGame = !on;
                foreach (var a in agents) Row(a);
            }
            else
            {
                var setup = Line(42);
                Box(setup, Panel, 8);
                Text(new Rect(setup.x+12,setup.y,setup.width-24,42), connections ? "Hide connections" : "Connect an app  +", White, 12, true);
                if (GUI.Button(setup, GUIContent.none, GUIStyle.none)) connections = !connections;
                if (connections)
                {
                    using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox)) Setup.OnGUI();
                }
            }

            var locks = State.Claims.Where(c => c.agent == State.You).ToList();
            if (locks.Count > 0)
            {
                EditorGUILayout.Space(6);
                EditorGUILayout.BeginHorizontal();
                Text(Line(20), "Locked by your edits", White, 12, true);
                if (GUILayout.Button("Unlock all", EditorStyles.miniButton, GUILayout.Width(70))) State.ReleaseAll(State.You);
                EditorGUILayout.EndHorizontal();
                foreach (var c in locks)
                {
                    EditorGUILayout.BeginHorizontal();
                    var target = Line(20);
                    Text(target, State.Label(c), Soft);
                    if (GUI.Button(target, GUIContent.none, GUIStyle.none)) Select(c);
                    if (GUILayout.Button("Unlock", EditorStyles.miniButton, GUILayout.Width(70))) State.Release(c);
                    EditorGUILayout.EndHorizontal();
                }
            }

            if (State.Feed.Count > 0)
            {
                EditorGUILayout.Space(6);
                var title = Line(30);
                Text(new Rect(title.x+10,title.y,title.width-20,30), "Recent activity", White, 13, true);
                if (State.Feed.Count > 3)
                {
                    Text(new Rect(title.xMax-87,title.y,80,30), showAll ? "Show less" : "Show all", Mint, 11,true);
                    if (GUI.Button(title,GUIContent.none,GUIStyle.none)) showAll = !showAll;
                }
                var activity = showAll ? State.Feed.AsEnumerable() : State.Feed
                    .Where((item, i) => i == 0 || item.conflict ||
                        item.agent != State.Feed[i-1].agent || item.text != State.Feed[i-1].text).Take(3);
                foreach (var f in activity)
                {
                    var r = Line(39);
                    var tint = f.conflict ? Gold : f.color < 0 ? Soft : State.Palette[f.color % State.Palette.Length];
                    Box(new Rect(r.x+13,r.y+8,6,6), tint, 3);
                    Text(new Rect(r.x+29,r.y,r.width-105,19), f.name ?? "Editor", Color.Lerp(tint,White,.25f), 11, true);
                    Text(new Rect(r.x+29,r.y+17,r.width-41,19), showAll ? f.text : f.text.Replace(" (no scene changes)", ""), f.conflict ? Gold : Soft, 12, false, f.text);
                    Text(new Rect(r.xMax-65,r.y,62,19), Presence.Ago(f.t), Soft, 10);
                }
            }
            EditorGUILayout.EndVertical();
            EditorGUILayout.EndScrollView();
        }

        /// What the agent testing the game is up to, or how the last test went.
        void Test(Playtest.Session t)
        {
            var live = Playtest.Running;
            var agent = State.Find(t.agent);
            var tint = agent?.Tint ?? Mint;
            var input = Playtest.Input;
            var values = string.Join("     ", t.values.Select(v => v.Key + " " + v.Value));
            var entries = t.entries.Take(allOfTest ? 60 : 5).ToList();

            float height = 54 + (live && t.step != null ? 21 : 0) + (t.progress >= 0 ? 10 : 0) + (input != null ? 21 : 0)
                + (values != "" ? 21 : 0) + (t.summary != null ? 21 : 0) + 25 + entries.Count * 19 + 8;
            var card = Line(height + 6);
            card.xMin += 6; card.xMax -= 6; card.height = height;
            var surface = Color.Lerp(Panel, tint, live ? .10f : .02f);
            Box(card, surface, 11);
            Box(card, Color.Lerp(surface, tint, live ? .55f : .15f), 11, 1);
            float x = card.x + 13, y = card.y + 7, width = card.width - 26;

            Text(new Rect(x, y, width - 74, 20), (live ? "Testing now: " : "Last test: ") + t.name, live ? Color.Lerp(tint, White, .35f) : Soft, 11, true);
            Text(new Rect(x + width - 66, y, 44, 20), Playtest.Clock(t.Seconds), live ? White : Soft, 12, true, "How long the test has run");
            if (!live)
            {
                var close = new Rect(x + width - 16, y, 18, 20);
                Text(close, "\u00d7", Soft, 15, false, "Hide this");
                if (GUI.Button(close, GUIContent.none, GUIStyle.none)) dismissed = t;
            }
            y += 20;
            Text(new Rect(x, y, width, 22), t.goal, White, 14, true);
            y += 25;
            if (live && t.step != null) { Text(new Rect(x, y, width, 19), t.step, White); y += 21; }
            if (t.progress >= 0)
            {
                Box(new Rect(x, y + 1, width, 4), Ink, 2);
                if (t.progress > 0) Box(new Rect(x, y + 1, Mathf.Max(4, width * t.progress), 4), tint, 2);
                y += 10;
            }
            if (input != null)
            {
                Text(new Rect(x, y, 56, 19), "Pressing", Soft, 11);
                Text(new Rect(x + 58, y, width - 58, 19), input, input == "nothing" ? Soft : Gold, 12, true, "Buttons and sticks on the simulated controller or keyboard this test plays with");
                y += 21;
            }
            if (values != "") { Text(new Rect(x, y, width, 19), values, Mint, 12, false, string.Join("\n", t.values.Select(v => v.Key + ": " + v.Value))); y += 21; }
            if (t.summary != null) { Text(new Rect(x, y, width, 19), t.summary, White); y += 21; }

            var tally = t.passed + t.failed == 0 ? "No checks reported" : t.passed + " passed, " + t.failed + " failed";
            if (t.errors > 0) tally += ", " + t.errors + (t.errors == 1 ? " error" : " errors");
            Text(new Rect(x, y, width - 66, 21), tally, t.failed + t.errors > 0 ? Gold : t.passed > 0 ? Mint : Soft, 11, true, t.skipped > 0 ? t.skipped + " more log lines weren't kept" : null);
            if (t.entries.Count > 5)
            {
                var more = new Rect(x + width - 62, y, 62, 21);
                Text(more, allOfTest ? "Show less" : "Show all", Mint, 11, true);
                if (GUI.Button(more, GUIContent.none, GUIStyle.none)) allOfTest = !allOfTest;
            }
            y += 25;
            foreach (var e in entries)
            {
                Text(new Rect(x, y, 34, 19), Playtest.Clock(e.at), Soft, 10);
                Text(new Rect(x + 36, y, 15, 19), Playtest.Mark(e.kind), Playtest.Shade(e.kind, tint), 12, true);
                Text(new Rect(x + 53, y, width - 53, 19), e.text + (e.times > 1 ? "  \u00d7" + e.times : ""), e.kind == Playtest.Kind.Log || e.kind == Playtest.Kind.Did ? Soft : White, 12);
                y += 19;
            }
        }

        void Row(Agent a)
        {
            var mine = State.Claims.Where(c => c.agent == a.id).OrderByDescending(c => c.touched).ToList();
            var r = Line(87);
            r.xMin += 6; r.xMax -= 6; r.height -= 5;
            bool hover = r.Contains(Event.current.mousePosition);
            bool waiting = Bridge.Waiting.Any(j => j.agent == a.id);
            var tint = waiting ? Gold : a.Tint;
            var active = waiting || a.Working || a.Thinking;
            var surface = Color.Lerp(Panel, tint, hover ? .16f : active ? .085f : .015f);
            Box(r, surface, 11);
            Box(r, Color.Lerp(surface,tint,active ? .49f : .13f), 11, 1);
            float x = r.x + 78, y = r.y, width = r.xMax - x - 10;
            if (Event.current.type == EventType.Repaint)
            {
                var portrait = new Rect(r.x+5,y+7,66,66);
                if (Characters.Of(a) is Texture body) GUI.DrawTexture(portrait, body);
                else Presence.Badge(portrait, a);
            }
            var testing = Playtest.Running && Playtest.Last.agent == a.id;
            if (testing) active = true;
            var state = waiting ? "Waiting" : testing ? "Testing" : a.Thinking ? "Thinking" : a.Done ? "Done" : active ? "Editing" : "Idle";
            var chip = new Rect(r.xMax-84,y+10,74,20);
            var accent = active ? Color.Lerp(tint,White,.38f) : Soft;
            Box(chip,Color.Lerp(Ink,tint,.09f),10);
            var phase = (float)(EditorApplication.timeSinceStartup % 6) * Mathf.PI;
            for (int i=0;i<3;i++)
            {
                var h = active ? 6 + 3*Mathf.Sin(phase*(waiting ? 1 : 3)-i*1.5f) : 2;
                Box(new Rect(chip.x+7+i*3,chip.center.y-h/2,2,h),accent,1);
            }
            Text(new Rect(chip.x+20,chip.y,53,20), state,accent,10,true);
            Text(new Rect(x,y+8,width-76,23), a.name,White,14,true);
            var task = a.updated >= a.acted ? a.overview : a.Busy ? a.status : mine.FirstOrDefault()?.doing;
            if (string.IsNullOrWhiteSpace(task)) task = string.IsNullOrWhiteSpace(a.task) ? a.status : a.task;
            Text(new Rect(x,y+31,width,21), task, White,12,false,task+"\n"+a.status);
            var summary = (expanded == a.id ? "Hide details    " : "Details +    ") + a.edits + (a.edits == 1 ? " edit" : " edits");
            if (a.conflicts > 0) summary += "   \u00b7   " + a.conflicts + " blocked";
            if (mine.Count > 0) summary += "   \u00b7   " + State.Label(mine[0])?.Split('/').Last();
            else summary += "   \u00b7   " + Presence.Ago(a.acted);
            Text(new Rect(x,y+54,width,18),summary,Soft,11,false,string.Join("\n",mine.Select(State.Label)));

            EditorGUIUtility.AddCursorRect(r,MouseCursor.Link);
            if (GUI.Button(r,GUIContent.none,GUIStyle.none)) expanded = expanded == a.id ? null : a.id;
            if (expanded != a.id) return;
            var wrap = new GUIStyle(EditorStyles.wordWrappedLabel) { fontSize = 12, richText = false, normal = { textColor = White } };
            void Detail(string text)
            {
                if (string.IsNullOrEmpty(text)) return;
                var height = wrap.CalcHeight(new GUIContent(text), Mathf.Max(120,position.width-66));
                var line = Line(height+20);
                line.xMin += 9; line.xMax -= 9; line.height -= 4;
                Box(line, Panel, 7);
                GUI.Label(new Rect(line.x+12,line.y+8,line.width-24,height),text,wrap);
            }
            if (a.responses.Count == 0) Detail(a.task);
            foreach (var message in a.responses) Detail(message);
            foreach (var claim in mine.Take(5))
            {
                var link = Line(24);
                Text(new Rect(link.x+18,link.y,link.width-32,23),State.Label(claim),Mint);
                if (GUI.Button(link,GUIContent.none,GUIStyle.none)) Select(claim);
            }
            EditorGUILayout.Space(6);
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
