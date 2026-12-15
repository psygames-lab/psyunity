using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json.Linq;

namespace PsyGamesLab.PsyUnity
{
    public static class PsyReplay
    {
        // Supply a fresh simulation, never the active game. No device or logging calls.
        public static T[][] Verify<T>(string directory, string schema, string inputMap, object initial,
                                     double stepUsec, int seed, Func<T[],object> advance)
        {
            string id = new DirectoryInfo(directory).Name;
            var manifest = JObject.Parse(File.ReadAllText(Path.Combine(directory,id+"_session_manifest.json")));
            var profile = manifest["metadata"]?["replay"];
            var rec = manifest["recording"];
            if ((string)manifest["session_id"] != id || (string)manifest["schema_version"] != PsySpecTargets.EventSchema ||
                (string)manifest["build_version"] != UnityEngine.Application.version ||
                (string)profile?["version"] != "draft-1" || (string)profile["state_schema"] != schema ||
                (string)profile["input_map"] != inputMap || (int)profile["seed"] != seed ||
                Math.Abs((double)profile["step_usec"]-stepUsec) > .00001 ||
                !JToken.DeepEquals(profile["initial_state"], JObject.FromObject(initial)))
                throw new InvalidDataException("Incompatible recording");
            if ((bool?)rec?["complete"] != true || (string)rec["status"] != "closed" ||
                (int)rec["dropped_samples"] != 0 || (int)rec["dropped_events"] != 0 || (int)rec["write_error"] != 0)
                throw new InvalidDataException("Incomplete recording");
            var steps = new List<T[]>();
            T[] pending = null;
            int count = 0;
            string last = null;
            foreach (var line in File.ReadLines(Path.Combine(directory,id+"_raw_events.jsonl")))
            {
                var e = JObject.Parse(line);
                string tag = (string)e["event_tag"];
                if ((count++ == 0) != (tag == "session_start") || last == "session_end")
                    throw new InvalidDataException("Invalid session boundary");
                last = tag;
                if (tag != "input_step" && tag != "frame_sample") continue;
                var p = e["payload"];
                int tick = steps.Count+1;
                if ((int)p["tick"] != tick || (pending == null) != (tag == "input_step"))
                    throw new InvalidDataException("Invalid step at tick "+tick);
                if (pending == null)
                {
                    pending = ((JArray)p["actions"]).ToObject<T[]>();
                    continue;
                }
                if (!JToken.DeepEquals(p["state"], JObject.FromObject(advance(pending))))
                    throw new InvalidDataException("State mismatch at tick "+tick);
                steps.Add(pending);
                pending = null;
            }
            if (pending != null || steps.Count == 0 || last != "session_end" ||
                count != (int)rec["written_events"] || count != (int)rec["accepted_events"])
                throw new InvalidDataException("Missing events");
            return steps.ToArray();
        }
    }
}
