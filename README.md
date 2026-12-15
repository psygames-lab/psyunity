<h1>
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="https://raw.githubusercontent.com/psygames-lab/.github/main/profile/assets/marks/dark/psyunity.png">
    <img align="absmiddle" src="https://raw.githubusercontent.com/psygames-lab/.github/main/profile/assets/marks/psyunity.png" width="56" height="56" alt="">
  </picture>
  PsyUnity
</h1>

[简体中文](README.zh-CN.md) · [Website](https://psygames-lab.github.io/) · [PsyGames Lab](https://github.com/psygames-lab) · [PsySpec contract](https://github.com/psygames-lab/psyspec#protocol)

**Unity recording package 0.2.0.** Record PsySpec 0.2.0 behavior files and verify fixed-step replay locally. Windows players can use [PsyBridge](https://github.com/psygames-lab/psybridge) protocol 0.1 for Mock markers, OBS video or both. Hardware markers are outside this release.

## Try the Unity package

In Package Manager, choose **Install package from disk** and select [package.json](package.json). The package depends on Unity's Newtonsoft JSON package. For scripts in a custom assembly, reference `PsyGamesLab.PsyUnity`. The local integration was tested with Unity 6000.7.0f1 on Windows x64.

Attach this `ThreeResponses.cs` to an active GameObject in a test scene. Run the scene with Play. The three responses are synthetic.

```csharp
using PsyGamesLab.PsyUnity;
using UnityEngine;

public class ThreeResponses : MonoBehaviour
{
    void Start()
    {
        using (var session = new PsySession("three-responses", "pilot"))
        {
            session.BeginBlock();
            session.BeginEpisode();
            session.BeginProbe();
            for (int i = 1; i <= 3; i++)
                session.Log("gameplay", "response", new { number = i, hit = i != 2 });
            session.End();
            Debug.Log(session.DirectoryPath);
        }
    }
}
```

The Console prints the session folder under `Application.persistentDataPath/Sessions`. In the sibling `psyspec` directory, run `python check.py "<session folder>"` after installing its requirements. Expect 11 events including both session boundaries and all three pairs of scope boundaries.

## Recording and replay

- Create one [PsySession](Runtime/PsySession.cs) on the Unity main thread after consent. Use a pseudonym for the participant. Supply plain JSON objects for event payloads and states. Convert engine objects to scalar fields first.
- Scopes nest in the order block → episode → probe. End calls close active child scopes. Call `End()` after the final event. Disposing without an explicit end marks an interrupted recording as incomplete. A crash may lose buffered rows. The initial manifest remains incomplete until the stream closes.
- For optional draft-1 replay, supply `initialState`, `stepUsec`, `seed`, `stateSchema` and `inputMap`. Call `RecordStep(actions, state)` after each logical step, including idle ticks. Each step stores one ordered action array and the resulting state. The timestamps measure software activity on a monotonic clock.
- [PsyReplay.Verify<T>](Runtime/PsyReplay.cs) expects an unrenamed Unity session directory and an isolated simulation callback. Supply the same build, schema, input map, initial state, step duration and seed. The callback consumes each action array and returns a JSON-compatible state. Verification checks exact serialized values and returns the ordered steps or throws on mismatch. Keep the callback free of recording, device and score-saving side effects.

## Optional Windows capture

Use a standalone player for video. Enable OBS WebSocket, mute global desktop audio and microphone sources, exit Studio Mode and stop other outputs. Keep the game visible with a unique title. OBS captures the player window and its application audio. The SDK refuses editor capture. See [Pearl Drift](https://github.com/psygames-lab/unitygames/tree/main/games/pacman-unity) for a working integration and event catalog.

1. Obtain consent for each selected stream. Construct a session, optionally supplying `catalogId` and `catalogVersion`. Immediately call `session.OpenBridge(mock, recordVideo, fallbackExecutable)` if either switch is enabled. Desktop discovery uses the local user's private file. If absent, or if video needs newer window support, supply a trusted absolute path to the CLI build of `PsyBridge.exe` with its dependencies. The child uses loopback, a temporary port and a pipe credential.
2. Call `session.PollBridge()` on the main thread every Update, including during pauses and shutdown. Wait for `BridgeState.Ready` before starting a block. Log selected events with e.g. `session.Log("gameplay", "round_start", markerCode: 10)`. Zero skips the marker. Video alone uses driver `none`.
3. Call `session.CloseBridge()` once. It ends active scopes. Continue polling until `BridgeState.Closed`, then call `session.End()`. The SDK logs sync events 241 and 242 and leaves 650 ms for a closing video cue. The game renders the cues. Clock observations are collected at both ends and every five seconds.
4. Catch exceptions during setup, logging, polling and shutdown. Dispose on failure or exit. Ending early leaves an incomplete recording. Start a new session for retries. Never resend markers.

The session contains `clock_pairs.jsonl`, `bridge.json`, `markers.jsonl` and, for Mock, `marker_requests.jsonl`. The OBS receipt names the archived `<session_id>_gameplay.*`. Validate with `python check.py "<session folder>" --rules "<marker_config.json>"` from PsySpec when using a catalog. Verify the picture and audio separately. Timing and Mock receipts describe software observations only.
