using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace Crew
{
    public class Job
    {
        public string tool, agent;
        public JObject args;
        public byte[] dll, pdb;
        public double queued;
        public readonly TaskCompletionSource<JObject> done = new TaskCompletionSource<JObject>();
    }

    /// Local socket in front of the Editor. One request per connection: a line of JSON in, a line of
    /// JSON out. Agents' own processes live outside Unity and reconnect after a domain reload.
    [InitializeOnLoad]
    public static class Bridge
    {
        const double HoldSeconds = 60;

        static readonly ConcurrentQueue<Job> inbox = new ConcurrentQueue<Job>();
        static readonly List<Job> waiting = new List<Job>();
        static Action wake;
        static TcpListener listener;
        static string token;
        static int open;
        static volatile bool closing;

        /// Ticks left in which scene-change events still belong to the last agent command.
        public static int Quiet;
        static readonly object building = new object();
        public static IReadOnlyList<Job> Waiting => waiting;

        static Bridge()
        {
            if (Application.isBatchMode || AssetDatabase.IsAssetImportWorkerProcess()) return;
            // Internal, but thread-safe, and the only way to tick an Editor that isn't focused.
            var m = typeof(EditorApplication).GetMethod("SignalTick", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            if (m != null) wake = (Action)Delegate.CreateDelegate(typeof(Action), m);
            Compiler.Prepare();
            Setup.CopyServer();
            Start();
            EditorApplication.update += Pump;
            AssemblyReloadEvents.beforeAssemblyReload += Stop;
            EditorApplication.quitting += () => { try { File.Delete("Library/Crew/bridge.json"); } catch { } };
        }

        static void Start()
        {
            token = SessionState.GetString("Crew.Token", "");
            if (token == "") SessionState.SetString("Crew.Token", token = Guid.NewGuid().ToString("N"));
            listener = new TcpListener(IPAddress.Loopback, 0);
            Keep(listener.Server);
            listener.Start();
            File.WriteAllText("Library/Crew/bridge.json", JsonConvert.SerializeObject(new
            {
                port = ((IPEndPoint)listener.LocalEndpoint).Port, token,
                pid = System.Diagnostics.Process.GetCurrentProcess().Id, project = Path.GetFullPath("."),
            }));
            var l = listener;
            new Thread(() =>
            {
                while (!closing)
                {
                    TcpClient c;
                    try { c = l.AcceptTcpClient(); } catch { return; }
                    new Thread(() => Serve(c)) { IsBackground = true }.Start();
                }
            }) { IsBackground = true, Name = "Crew accept" }.Start();
        }

        /// Programs Unity starts would otherwise get a copy of the socket, which keeps it open after a
        /// reload with nobody answering.
        static void Keep(Socket s)
        {
#if UNITY_EDITOR_WIN
            SetHandleInformation(s.Handle, 1, 0);
#endif
        }

#if UNITY_EDITOR_WIN
        [System.Runtime.InteropServices.DllImport("kernel32.dll")]
        static extern bool SetHandleInformation(IntPtr handle, int mask, int flags);
#endif

        static void Stop()
        {
            closing = true;
            try { listener.Stop(); } catch { }
            while (inbox.TryDequeue(out var j)) waiting.Add(j);
            foreach (var j in waiting) j.done.TrySetResult(new JObject { ["retry"] = true });
            for (var i = 0; i < 40 && Volatile.Read(ref open) > 0; i++) Thread.Sleep(10);
        }

        static void Serve(TcpClient c)
        {
            Interlocked.Increment(ref open);
            try
            {
                using (c)
                using (var stream = c.GetStream())
                {
                    Keep(c.Client);
                    c.NoDelay = true;
                    var line = new StreamReader(stream, new UTF8Encoding(false)).ReadLine();
                    if (line == null) return;
                    JObject reply;
                    try { reply = Handle(JObject.Parse(line)); }
                    catch (Exception e) { reply = new JObject { ["error"] = e.Message }; }
                    var bytes = new UTF8Encoding(false).GetBytes(reply.ToString(Formatting.None) + "\n");
                    stream.Write(bytes, 0, bytes.Length);
                }
            }
            catch { }
            finally { Interlocked.Decrement(ref open); }
        }

        static JObject Handle(JObject req)
        {
            if ((string)req["token"] != token) return new JObject { ["error"] = "Wrong token." };
            var args = req["args"] as JObject ?? new JObject();
            var job = new Job { tool = (string)req["tool"], args = args, agent = (string)args["agent"], queued = State.Now };
            if (job.tool == "run")
            {
                var code = (string)args["code"] ?? "";
                var error = Tools.Forbidden(code) ?? Compiler.Build(code, out job.dll, out job.pdb);
                if (error != null) return new JObject { ["error"] = error };
            }
            var reply = Send(job);
            // A script written while the game runs is built here, so the game doesn't wait for it.
            if (reply["build"] != null)
                lock (building)
                {
                    // All of them together, so they can use each other.
                    var path = (string)reply["build"];
                    var error = Compiler.BuildScripts(Live.With(path), out var dll);
                    if (error != null) return new JObject { ["wrote"] = reply["wrote"], ["error"] = "It doesn't compile, so the game hasn't changed.\n" + error };
                    reply = Send(new Job { tool = "load", agent = job.agent, queued = State.Now, args = new JObject { ["agent"] = job.agent, ["dll"] = dll, ["path"] = path } });
                }
            return reply;
        }

        static JObject Send(Job job)
        {
            if (closing) return new JObject { ["retry"] = true };
            inbox.Enqueue(job);
            wake?.Invoke();
            return job.done.Task.Wait(TimeSpan.FromSeconds(180)) ? job.done.Task.Result : new JObject { ["error"] = "The Editor didn't answer within 3 minutes. A dialog may be open." };
        }

        static void Pump()
        {
            if (Quiet > 0) Quiet--;
            CompileQueue.Tick();
            while (inbox.TryDequeue(out var j)) waiting.Add(j);
            // An Editor in the background otherwise stands still, in Play Mode too.
            if (waiting.Count > 0 || Tools.KeepRunning) wake?.Invoke();
            // Independent edit-mode layouts register their own undo groups and
            // attribute their new roots directly. Share a tick up to a small budget.
            var batchStart = State.Now;
            for (var i = 0; i < waiting.Count; i++)
            {
                var job = waiting[i];
                var edits = job.tool == "layout" || job.tool == "run" || job.tool == "load" || job.tool == "play" || job.tool == "stop";
                // Let the events of the last edit arrive before the next one, so each gets the right name.
                var layout = job.tool == "layout" && !EditorApplication.isPlayingOrWillChangePlaymode;
                if (edits && Quiet > 0) continue;
                var hold = edits ? Tools.HoldReason(job) : null;
                if (hold != null && State.Now - job.queued < HoldSeconds) continue;
                waiting.RemoveAt(i--);
                JObject reply;
                try { reply = hold != null ? new JObject { ["error"] = hold } : Tools.Do(job); }
                catch (Exception e) { reply = new JObject { ["error"] = e.GetType().Name + ": " + e.Message }; }
                var a = State.Find(job.agent);
                if (a != null && !a.Human)
                {
                    a.seen = State.Now;
                    if (a.notices.Count > 0 && job.tool != "ping") { reply["notices"] = new JArray(a.notices); a.notices.Clear(); }
                }
                job.done.TrySetResult(reply);
                // A layout only creates unselected objects. No delayed event
                // from it can be mistaken for an edit to the user's selection.
                if (layout)
                {
                    if (State.Now - batchStart >= 0.008) break;
                }
                else if (edits) { Quiet = 2; wake?.Invoke(); break; }
            }
        }
    }
}
