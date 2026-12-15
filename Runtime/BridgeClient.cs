using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net.WebSockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace PsyGamesLab.PsyUnity
{
    public enum BridgeState { Off, Connecting, Ready, Closing, Closed, Interrupted }

    // Only Poll mutates session state on the Unity thread. Keep one reader and one ordered writer.
    internal sealed class BridgeClient : IDisposable
    {
        public BridgeState State { get; private set; } = BridgeState.Connecting;
        public readonly string Driver;
        readonly PsySession owner;
        readonly bool video;
        readonly JToken catalog;
        readonly ClientWebSocket socket = new ClientWebSocket();
        readonly Dictionary<string,bool> pending = new Dictionary<string,bool>();
        readonly Dictionary<string,long> pings = new Dictionary<string,long>();
        readonly byte[] buffer = new byte[16384];
        Process child;
        Task sending = Task.CompletedTask;
        Task<(JObject packet,long time)> reading;
        long deadline, nextPing, closeAfter;
        int sequence, sent, failed, rejected;
        string hello, open, closing, error;
        bool disposed;

        public BridgeClient(PsySession session, bool mock, bool record, JToken catalog)
        {
            owner = session;
            Driver = mock ? "mock" : "none";
            video = record;
            this.catalog = catalog;
        }

#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
        [DllImport("user32.dll", CharSet=CharSet.Unicode)]
        static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string className, string title);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr window);
#endif
        static long PlayerWindow()
        {
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            using var process = Process.GetCurrentProcess();
            IntPtr handle = IntPtr.Zero;
            while ((handle = FindWindowEx(IntPtr.Zero, handle, "UnityWndClass", null)) != IntPtr.Zero)
            {
                GetWindowThreadProcessId(handle, out uint pid);
                if (pid == process.Id && IsWindowVisible(handle)) return handle.ToInt64();
            }
#endif
            throw new InvalidOperationException("window_missing");
        }

        public void Start(string executable)
        {
            if (Environment.OSVersion.Platform != PlatformID.Win32NT)
                throw new PlatformNotSupportedException("Windows required");
            long window = video ? PlayerWindow() : 0;
            string root = Path.GetDirectoryName(Path.GetFullPath(owner.DirectoryPath));
            string file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                                       "PsyBridge", "desktop.json");
            JObject info = File.Exists(file) ? JObject.Parse(File.ReadAllText(file)) : null;
            if (video && !Array.Exists(info?["native_windows"]?.ToObject<string[]>() ?? Array.Empty<string>(), s => s == "psyunity")) info = null;
            if (info == null)
            {
                if (string.IsNullOrEmpty(executable) || !Path.IsPathRooted(executable) || !File.Exists(executable))
                    throw new FileNotFoundException("bridge_missing");
                child = Process.Start(new ProcessStartInfo(executable,
                    $"--managed --output \"{root}\"" + (video ? " --obs" : "")) {
                    UseShellExecute = false, CreateNoWindow = true,
                    RedirectStandardInput = true, RedirectStandardOutput = true
                });
            }
            deadline = owner.Now + (video ? 35000000 : 15000000);
            hello = NextId();
            sending = Connect(info, root, window);
            reading = ReadAfterHello(sending);
        }

        async Task Connect(JObject info, string root, long window)
        {
            if (info == null)
            {
                string line = await child.StandardOutput.ReadLineAsync().ConfigureAwait(false);
                info = JObject.Parse(line ?? "{}");
            }
            int port = (int?)info["port"] ?? 0;
            string token = (string)info["token"];
            if (port < 1 || port > 65535 || string.IsNullOrEmpty(token)) throw new IOException("invalid_launcher");
            socket.Options.Proxy = null;
            await socket.ConnectAsync(new Uri($"ws://127.0.0.1:{port}/v1"), CancellationToken.None).ConfigureAwait(false);
            var body = JObject.FromObject(new {
                token, sdk = "psyunity", sdk_version = PsySession.Version, clock_id = "stopwatch",
                game = owner.Game, output = root, driver = Driver
            });
            if (video) body["window"] = window;
            await SendAfter(Task.CompletedTask, Packet("hello", hello, body)).ConfigureAwait(false);
        }

        string NextId() => "r" + (++sequence);
        string Packet(string type, string rid, object body) => JsonConvert.SerializeObject(new {
            v = PsySpecTargets.BridgeProtocol, session_id = owner.Id, request_id = rid, type, body
        });

        async Task SendAfter(Task previous, string text)
        {
            await previous.ConfigureAwait(false);
            await socket.SendAsync(new ArraySegment<byte>(Encoding.UTF8.GetBytes(text)),
                                   WebSocketMessageType.Text, true, CancellationToken.None).ConfigureAwait(false);
        }

        string Send(string type, object body)
        {
            string rid = NextId();
            string text = Packet(type, rid, body);
            if (type == "marker.request") Append("marker_requests", text);
            sending = SendAfter(sending, text);
            return rid;
        }

        void Append(string name, string text) =>
            File.AppendAllText(Path.Combine(owner.DirectoryPath, name + ".jsonl"), text + "\n", new UTF8Encoding(false));

        async Task<(JObject,long)> ReadAfterHello(Task ready)
        {
            await ready.ConfigureAwait(false);
            int n = 0;
            while (n < buffer.Length)
            {
                var r = await socket.ReceiveAsync(new ArraySegment<byte>(buffer, n, buffer.Length - n),
                                                  CancellationToken.None).ConfigureAwait(false);
                long arrival = owner.Now;
                if (r.MessageType != WebSocketMessageType.Text) throw new IOException(r.CloseStatusDescription ?? "disconnected");
                n += r.Count;
                if (r.EndOfMessage) return (JObject.Parse(Encoding.UTF8.GetString(buffer, 0, n)), arrival);
            }
            throw new IOException("packet_too_large");
        }

        public void Marker(string eventId, string tag, int code, long time)
        {
            string rid = Send("marker.request", new {
                event_id = eventId, event_tag = tag, clock_id = "stopwatch", code,
                source_usec = time, requested_usec = owner.Now
            });
            pending.Add(rid, false);
            ++sent;
        }

        void Ping()
        {
            long start = owner.Now;
            pings.Add(Send("clock.ping", new { t0_usec = start }), start);
            nextPing = start + 5000000;
        }

        public void Close()
        {
            State = BridgeState.Closing;
            closeAfter = owner.Now + (video ? 650000 : 0);
            deadline = owner.Now + (video ? 30000000 : 10000000);
            Ping();
        }

        object Counts() => new { sent, failed, rejected, unknown = pending.Count, suppressed = 0 };
        public JObject Report() => JObject.FromObject(new {
            driver = Driver, status = State == BridgeState.Closed ? "closed" : "interrupted",
            reason = error, counts = Counts(), pending = pending.Keys
        });

        public void Poll()
        {
            if (disposed) return;
            try
            {
                if (sending.IsFaulted || sending.IsCanceled) sending.GetAwaiter().GetResult();
                while (reading.IsCompleted)
                {
                    var (packet, time) = reading.GetAwaiter().GetResult();
                    Receive(packet, time);
                    if (State == BridgeState.Closed) { Dispose(); return; }
                    reading = ReadAfterHello(Task.CompletedTask);
                }
                long now = owner.Now;
                if (now > deadline) throw new TimeoutException("bridge_timeout");
                if (State == BridgeState.Ready && now >= nextPing) Ping();
                if (State == BridgeState.Closing && closing == null && now >= closeAfter &&
                    pending.Count == 0 && pings.Count == 0)
                    closing = Send("session.close", new { counts = Counts() });
            }
            catch (Exception e)
            {
                error = e.Message;
                Dispose();
                throw;
            }
        }

        void Receive(JObject packet, long arrival)
        {
            string type = (string)packet["type"], rid = (string)packet["request_id"];
            if ((string)packet["v"] != PsySpecTargets.BridgeProtocol || (string)packet["session_id"] != owner.Id ||
                string.IsNullOrEmpty(rid) || !(packet["body"] is JObject body))
                throw new IOException("invalid_packet");
            if (type == "error") throw new IOException((string)body["reason"]);
            if (type == "hello.ok" && rid == hello && open == null)
            {
                if (Driver == "mock" && (string)body["driver"] != Driver) throw new IOException("driver_mismatch");
                open = Send("session.open", new { driver = Driver, record = video, catalog });
            }
            else if (type == "session.ready" && rid == open && nextPing == 0)
            {
                if ((string)body["driver"] != Driver || (string)body["status"] != "active" ||
                    (video && (string)body["obs"]?["status"] != "recording")) throw new IOException("bridge_not_ready");
                Ping();
            }
            else if (type == "clock.pong" && pings.TryGetValue(rid, out long start))
            {
                if ((long)body["t0_usec"] != start || (long)body["t2_usec"] < (long)body["t1_usec"] ||
                    (string)body["clock_id"] != "bridge_perf_counter") throw new IOException("clock_mismatch");
                pings.Remove(rid);
                body["t3_usec"] = arrival;
                body["session_id"] = owner.Id;
                body["source_clock"] = "stopwatch";
                Append("clock_pairs", body.ToString(Formatting.None));
                if (State != BridgeState.Closing) deadline = owner.Now + 12000000;
                if (State == BridgeState.Connecting)
                {
                    State = BridgeState.Ready;
                    owner.Log("media", "sync_pulse", new { code = 241, label = "start" }, 241);
                }
            }
            else if (pending.TryGetValue(rid, out bool accepted))
            {
                Append("marker_requests", packet.ToString(Formatting.None));
                if (!accepted && type == "marker.accepted") pending[rid] = true;
                else if (accepted && type == "marker.result" && (string)body["driver"] == Driver &&
                         (string)body["status"] == "simulated") pending.Remove(rid);
                else
                {
                    pending.Remove(rid);
                    if (type == "marker.rejected") ++rejected; else ++failed;
                    throw new IOException((string)body["reason"] ?? "marker_failed");
                }
            }
            else if (type == "session.closed" && rid == closing)
            {
                if ((string)body["session_id"] != owner.Id || (string)body["status"] != "closed" ||
                    (string)body["driver"] != Driver || (string)body["source_clock"] != "stopwatch" ||
                    !JToken.DeepEquals(body["catalog"] ?? JValue.CreateNull(), catalog ?? JValue.CreateNull()) ||
                    ((int?)body["counts"]?["accepted"] ?? 0) != sent ||
                    ((int?)body["counts"]?["simulated"] ?? 0) != sent)
                    throw new IOException((string)body["reason"] ?? "invalid_receipt");
                if (video)
                {
                    string name = (string)body["obs"]?["video"];
                    if ((string)body["obs"]?["status"] != "archived" || string.IsNullOrEmpty(name) ||
                        Path.GetFileName(name) != name || Path.GetFileNameWithoutExtension(name) != owner.Id + "_gameplay" ||
                        new FileInfo(Path.Combine(owner.DirectoryPath, name)).Length == 0)
                        throw new IOException("archive_failed");
                }
                State = BridgeState.Closed;
            }
            else throw new IOException("unexpected_reply");
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            if (State != BridgeState.Closed) State = BridgeState.Interrupted;
            socket.Dispose();
            if (child != null)
            {
                child.StandardInput.Close();
                child.Dispose();
            }
        }
    }
}
