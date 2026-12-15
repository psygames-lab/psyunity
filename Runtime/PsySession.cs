using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace PsyGamesLab.PsyUnity
{
    /// <summary>One local PsySpec session. Use on the Unity main thread. End explicitly to mark success.</summary>
    public sealed class PsySession : IDisposable
    {
        public const string Version = "0.2.0";
        public string Id { get; }
        public string DirectoryPath { get; }
        public bool Closed { get; private set; }
        public int Tick { get; private set; }
        public BridgeState BridgeState => bridge?.State ?? BridgeState.Off;
        internal long Now => clock.Elapsed.Ticks / 10;
        internal string Game => (string)manifest["game_name"];
        BridgeClient bridge;

        readonly Stopwatch clock = Stopwatch.StartNew();
        readonly string manifestPath;
        readonly StreamWriter writer;
        readonly JObject manifest;
        readonly bool replay;
        int accepted, written, blockNumber, episodeNumber, probeNumber;
        int? block;
        string episode, probe;

        public PsySession(string game, string participant, string study = "pilot", string root = null,
                          object initialState = null, double stepUsec = 0, int seed = 0,
                          string stateSchema = null, string inputMap = null,
                          string catalogId = null, string catalogVersion = null)
        {
            if (string.IsNullOrWhiteSpace(game) || string.IsNullOrWhiteSpace(study) ||
                string.IsNullOrWhiteSpace(participant)) throw new ArgumentException("Missing session label");
            var now = DateTime.UtcNow;
            Id = $"unity_{now:yyyyMMdd-HHmmss}_{Guid.NewGuid():N}";
            DirectoryPath = Path.Combine(root ?? Path.Combine(Application.persistentDataPath, "Sessions"), Id);
            manifestPath = Path.Combine(DirectoryPath, Id + "_session_manifest.json");
            var metadata = JObject.FromObject(new { sdk = "psyunity", sdk_version = Version, clock_id = "stopwatch" });
            if (catalogId != null || catalogVersion != null)
            {
                if (string.IsNullOrWhiteSpace(catalogId) || string.IsNullOrWhiteSpace(catalogVersion))
                    throw new ArgumentException("Missing catalog id or version");
                metadata["event_catalog"] = JObject.FromObject(new { id = catalogId, version = catalogVersion });
            }
            replay = initialState != null;
            if (replay)
            {
                if (!(stepUsec > 0) || double.IsInfinity(stepUsec) || string.IsNullOrWhiteSpace(stateSchema)
                    || string.IsNullOrWhiteSpace(inputMap)) throw new ArgumentException("Invalid replay settings");
                metadata["replay"] = JObject.FromObject(new {
                    version = "draft-1", state_schema = stateSchema, input_map = inputMap,
                    step_usec = stepUsec, seed, initial_state = JObject.FromObject(initialState)
                });
            }
            manifest = JObject.FromObject(new {
                session_id = Id, game_name = game, study_id = study, participant_label = participant,
                build_version = string.IsNullOrEmpty(Application.version) ? "dev" : Application.version,
                platform = Application.platform.ToString(), time_origin_usec = 0L,
                wall_time_iso = now.ToString("o"), schema_version = PsySpecTargets.EventSchema, metadata
            });
            Directory.CreateDirectory(DirectoryPath);
            SaveManifest(false, "recording");
            writer = new StreamWriter(Path.Combine(DirectoryPath, Id + "_raw_events.jsonl"), false, new UTF8Encoding(false));
            clock.Restart();
            Write("session", "session_start", new JObject());
        }

        void SaveManifest(bool complete, string reason)
        {
            manifest["recording"] = JObject.FromObject(new {
                status = Closed ? "closed" : "recording", complete, end_reason = reason,
                accepted_events = accepted, written_events = written, dropped_events = 0,
                dropped_samples = 0, write_error = reason == "write_error" ? 1 : 0
            });
            string temp = manifestPath + ".tmp";
            File.WriteAllText(temp, manifest.ToString(Formatting.Indented), new UTF8Encoding(false));
            if (File.Exists(manifestPath)) File.Replace(temp, manifestPath, null);
            else File.Move(temp, manifestPath);
        }

        long Write(string type, string tag, JObject payload)
        {
            if (Closed) throw new InvalidOperationException("Session is closed");
            long time = accepted == 0 ? 0 : Now;
            var row = new JObject {
                ["event_id"] = "e" + (++accepted), ["event_type"] = type, ["event_tag"] = tag,
                ["timestamp_usec"] = time, ["session_elapsed_usec"] = time, ["payload"] = payload
            };
            if (block.HasValue) row["block_index"] = block.Value;
            if (episode != null) row["episode_id"] = episode;
            if (probe != null) row["probe_id"] = probe;
            try
            {
                writer.WriteLine(row.ToString(Formatting.None));
                if (accepted == 1 || accepted % 120 == 0) writer.Flush();
                written++;
            }
            catch (IOException)
            {
                Closed = true;
                bridge?.Dispose();
                try { writer.Dispose(); } finally { SaveManifest(false, "write_error"); }
                throw;
            }
            return time;
        }

        public void OpenBridge(bool mock, bool recordVideo, string fallbackExecutable = null)
        {
            if (Closed || accepted != 1 || bridge != null || (!mock && !recordVideo))
                throw new InvalidOperationException("Select Mock or OBS immediately after session creation");
            var meta = manifest["metadata"];
            bridge = new BridgeClient(this, mock, recordVideo, meta["event_catalog"]);
            meta["equipment"] = JObject.FromObject(new {
                driver = bridge.Driver, protocol = PsySpecTargets.BridgeProtocol, record = recordVideo, pulses = true
            });
            try
            {
                SaveManifest(false, "recording");
                bridge.Start(fallbackExecutable);
            }
            catch
            {
                bridge.Dispose();
                throw;
            }
        }

        public BridgeState PollBridge()
        {
            if (!Closed) bridge?.Poll();
            return BridgeState;
        }

        public void CloseBridge()
        {
            if (Closed || BridgeState != BridgeState.Ready) throw new InvalidOperationException("Bridge not ready");
            if (block.HasValue) EndBlock();
            Log("media", "sync_pulse", new { code = 242, label = "end" }, 242);
            bridge.Close();
        }

        void RequireReady()
        {
            if (bridge != null && BridgeState != BridgeState.Ready) throw new InvalidOperationException("Bridge not ready");
        }

        public void Log(string type, string tag, object payload = null, int markerCode = 0)
        {
            if (string.IsNullOrWhiteSpace(type) || string.IsNullOrWhiteSpace(tag) ||
                type == "session" || type == "block" || type == "episode" || type == "probe" ||
                tag == "input_step" || tag == "frame_sample")
                throw new ArgumentException("Missing or reserved event name");
            if (markerCode < 0 || markerCode > 255) throw new ArgumentOutOfRangeException(nameof(markerCode));
            RequireReady();
            long time = Write(type, tag, payload == null ? new JObject() : JObject.FromObject(payload));
            if (markerCode != 0 && bridge?.Driver == "mock") bridge.Marker("e" + accepted, tag, markerCode, time);
        }

        public void BeginBlock()
        {
            RequireReady();
            if (block.HasValue) throw new InvalidOperationException("Block already active");
            block = ++blockNumber;
            Write("block", "block_start", new JObject());
        }

        public void BeginEpisode()
        {
            if (!block.HasValue || episode != null) throw new InvalidOperationException("Expected an open block");
            episode = "episode_" + (++episodeNumber);
            Write("episode", "episode_start", new JObject());
        }

        public void BeginProbe()
        {
            if (episode == null || probe != null) throw new InvalidOperationException("Expected an open episode");
            probe = "probe_" + (++probeNumber);
            Write("probe", "probe_start", new JObject());
        }

        public void EndProbe()
        {
            if (probe == null) throw new InvalidOperationException("No active probe");
            Write("probe", "probe_end", new JObject());
            probe = null;
        }

        public void EndEpisode()
        {
            if (episode == null) throw new InvalidOperationException("No active episode");
            if (probe != null) EndProbe();
            Write("episode", "episode_end", new JObject());
            episode = null;
        }

        public void EndBlock()
        {
            if (!block.HasValue) throw new InvalidOperationException("No active block");
            if (episode != null) EndEpisode();
            Write("block", "block_end", new JObject());
            block = null;
        }

        public void RecordStep(Array actions, object state)
        {
            RequireReady();
            if (!replay) throw new InvalidOperationException("Configure replay before recording steps");
            var input = JArray.FromObject(actions);
            var frame = JObject.FromObject(state);
            int tick = Tick + 1;
            Write("input", "input_step", new JObject { ["tick"] = tick, ["actions"] = input });
            Write("frame", "frame_sample", new JObject { ["tick"] = tick, ["state"] = frame });
            Tick = tick;
        }

        public void End(string reason = "completed")
        {
            if (Closed) return;
            if (bridge != null)
            {
                bridge.Dispose();
                manifest["transport"] = bridge.Report();
                if (BridgeState != BridgeState.Closed) reason = "interrupted";
            }
            if (block.HasValue) EndBlock();
            bool complete = reason != "shutdown" && reason != "interrupted" && reason != "cancelled"
                && reason != "aborted" && reason != "open_failed" && (!replay || Tick > 0);
            Write("session", "session_end", new JObject { ["reason"] = reason });
            Closed = true;
            try { writer.Dispose(); }
            catch (IOException) { SaveManifest(false, "write_error"); throw; }
            SaveManifest(complete, reason);
        }

        public void Dispose() => End("interrupted");
    }
}
