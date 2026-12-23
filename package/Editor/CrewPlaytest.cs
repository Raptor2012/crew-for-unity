using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Newtonsoft.Json;
using UnityEditor;
using UnityEngine;

namespace Crew
{
    /// What an agent is doing while it tests the running game, for the person watching.
    ///
    /// Crew fills most of it in by itself: who is testing and for how long, what they run, what the game
    /// logs, and the buttons a simulated player presses. Test code can add the rest from anywhere:
    ///
    ///   Crew.Playtest.Step("Fight 2: sell every hit", 0.4f);
    ///   Crew.Playtest.Show("health", hp);
    ///   Crew.Playtest.Check("the goon falls", goon.IsDown);
    ///
    /// Main thread only. Survives domain reloads. Every call is safe when no test is running.
    [InitializeOnLoad]
    public static class Playtest
    {
        public enum Kind { Did, Step, Passed, Failed, Error, Log }

        public class Entry
        {
            public double at;        // seconds since the test began
            public Kind kind;
            public string text;
            public int times = 1;
        }

        public class Session
        {
            public string agent, name, goal, step, summary;
            public float progress = -1;
            public double began, ended;
            public int passed, failed, errors, skipped;
            public List<Entry> entries = new List<Entry>();   // newest first
            public List<KeyValuePair<string, string>> values = new List<KeyValuePair<string, string>>();
            [JsonIgnore] public double Seconds => (ended > 0 ? ended : State.Now) - began;
        }

        const int Most = 200, PerSecond = 12;

        /// The test that is running, or the last one. Null when there hasn't been one.
        public static Session Last { get; private set; }
        public static bool Running => Last != null && Last.ended <= 0;

        /// What a simulated player is pressing, as "left stick up, X". Filled in where the Input System is.
        public static Func<string> Pressing;
        public static string Input => Running && EditorApplication.isPlaying ? Pressing?.Invoke() : null;

        static double second;
        static int thisSecond;

        static Playtest()
        {
            if (Application.isBatchMode) return;
            var json = SessionState.GetString("Crew.Playtest", "");
            if (json != "") try { Last = JsonConvert.DeserializeObject<Session>(json); } catch { }
            AssemblyReloadEvents.beforeAssemblyReload += () => SessionState.SetString("Crew.Playtest", Last == null ? "" : JsonConvert.SerializeObject(Last));
            EditorApplication.playModeStateChanged += mode => { if (mode == PlayModeStateChange.ExitingPlayMode || mode == PlayModeStateChange.EnteredEditMode) End(); };
            Application.logMessageReceived += OnLog;
        }

        // ---- for test code

        /// Say what is being tested. Crew's play tool does this when it is given a goal.
        public static void Begin(string goal) => Open(State.Current ?? (Running ? Last.agent : Tools.PlayOwner), goal);

        /// Say what is happening now, and how far along the test is, from 0 to 1.
        public static void Step(string what, float progress = -1)
        {
            if (!Ready() || string.IsNullOrWhiteSpace(what)) return;
            Last.progress = progress < 0 ? -1 : Mathf.Clamp01(progress);
            what = Short(what);
            if (Last.step == what) return;
            Last.step = what;
            Add(Kind.Step, what);
        }

        /// Keep a live value in view. The same name replaces the one before.
        public static void Show(string name, object value)
        {
            if (!Ready() || string.IsNullOrWhiteSpace(name)) return;
            var text = value is float f ? f.ToString("0.##", CultureInfo.InvariantCulture) : value is double d ? d.ToString("0.##", CultureInfo.InvariantCulture) : Short(value?.ToString() ?? "none", 60);
            var pair = new KeyValuePair<string, string>(Short(name, 30), text);
            var i = Last.values.FindIndex(v => v.Key == pair.Key);
            if (i >= 0) Last.values[i] = pair;
            else if (Last.values.Count < 12) Last.values.Add(pair);
        }

        /// Record whether something worked. Returns what it was given, so it fits inside an if.
        public static bool Check(string what, bool passed, string detail = null)
        {
            if (!Ready()) return passed;
            if (passed) Last.passed++; else Last.failed++;
            Add(passed ? Kind.Passed : Kind.Failed, Short(string.IsNullOrEmpty(detail) ? what : what + ": " + detail));
            return passed;
        }

        /// The test is over. Happens by itself when the game stops.
        public static void End(string summary = null)
        {
            if (!Running) return;
            Last.ended = State.Now;
            Last.summary = string.IsNullOrWhiteSpace(summary) ? null : Short(summary, 300);
            Presence.Repaint();
        }

        // ---- for the rest of Crew

        internal static void Open(string agent, string goal)
        {
            var who = State.Find(agent);
            if (who == null || who.Human) return;
            goal = Short(new[] { goal, who.overview, who.task }.FirstOrDefault(x => !string.IsNullOrWhiteSpace(x)) ?? "Playing the game");
            if (Running && Last.agent == agent)
            {
                if (Last.goal != goal) { Last.goal = goal; Last.step = null; Last.progress = -1; Add(Kind.Step, goal); }
                return;
            }
            Last = new Session { agent = agent, name = who.name, goal = goal, began = State.Now };
            Presence.Repaint();
        }

        /// Something an agent did through Crew while the game ran.
        internal static void Did(string agent, string text)
        {
            if (!Running || agent == null || agent == State.You) return;
            Add(Kind.Did, Short((agent == Last.agent ? "" : State.NameOf(agent) + ": ") + text.Replace(" (no scene changes)", "")));
        }

        public static string Clock(double seconds) => $"{(int)seconds / 60}:{(int)seconds % 60:00}";

        internal static string Mark(Kind kind) => kind switch { Kind.Passed => "\u2713", Kind.Failed => "\u2717", Kind.Error => "!", Kind.Step => "\u25b8", _ => "\u00b7" };

        internal static Color Shade(Kind kind, Color agent) => kind switch
        {
            Kind.Passed => new Color32(105, 226, 184, 255), Kind.Failed => new Color32(255, 128, 112, 255), Kind.Error => new Color32(255, 128, 112, 255),
            Kind.Step => agent, _ => new Color32(166, 179, 200, 255),
        };

        static bool Ready()
        {
            if (Running) return true;
            // Test code that reports without having begun, in a game an agent started.
            if (EditorApplication.isPlaying) Open(State.Current ?? Tools.PlayOwner, null);
            return Running;
        }

        static void OnLog(string message, string stack, LogType type)
        {
            if (!Running || !EditorApplication.isPlaying || type == LogType.Warning || message.StartsWith("Crew: ") || message.StartsWith("Crew couldn't")) return;
            var error = type != LogType.Log;
            if (error) Last.errors++;
            // A game can log every frame. Repeats are counted, and a flood is cut short.
            if (State.Now - second >= 1) { second = State.Now; thisSecond = 0; }
            var text = Short(message);
            var same = Last.entries.Take(8).FirstOrDefault(e => e.text == text && (e.kind == Kind.Error || e.kind == Kind.Log));
            if (same != null) { same.times++; return; }
            if (!error && ++thisSecond > PerSecond) { Last.skipped++; return; }
            Add(error ? Kind.Error : Kind.Log, text);
        }

        static void Add(Kind kind, string text)
        {
            var top = Last.entries.FirstOrDefault();
            if (kind == Kind.Did && top != null && top.kind == kind && top.text == text) { top.times++; return; }
            Last.entries.Insert(0, new Entry { at = Last.Seconds, kind = kind, text = text });
            if (Last.entries.Count > Most)
            {
                // Checks and errors are what the test was for, so ordinary lines go first.
                var i = Last.entries.FindLastIndex(e => e.kind == Kind.Log || e.kind == Kind.Did);
                Last.entries.RemoveAt(i > 0 ? i : Last.entries.Count - 1);
            }
            Presence.Repaint();
        }

        static string Short(string text, int most = 160)
        {
            text = text.Trim();
            var line = text.IndexOf('\n');
            if (line >= 0) text = text.Substring(0, line).TrimEnd();
            return text.Length > most ? text.Substring(0, most - 1) + "…" : text;
        }
    }
}
