---
name: unity-measurement-method
description: >-
  Measures a Unity game, especially a multiplayer one, so that the numbers can be trusted. Covers measuring the
  player build instead of the editor and recording which build (binary hash, backend, development flag, command line,
  run folder), a long-running editor that slows down after many domain reloads, IL2CPP vs Mono and first-call JIT
  costs with a sliced warm-up, A/B/A and ABBA ordering with a control build, repeats with p50/p90/p99/max, frame
  cap, vSync, contention and machine state, profiling every role (dedicated server, listen host, guest over Relay,
  owner and observer), ProfilerRecorder and ProfilerMarker counters and what a release player lacks, headless
  batchmode clients and their limits, and evidence layers from a connection smoke to a human playtest. Use for
  "benchmark", "profile", "frame time", "is it faster", "it got slower", "regression", host smooth but guests stutter,
  two runs of one build that disagree, or before trusting any performance or netcode number.
metadata:
  uma-author: "Soczó Kristóf"
  uma-contact: "https://github.com/Lonsdale201"
  uma-framework: "unity"
  uma-version-tested: "Unity 6000.6 (Mono and IL2CPP players, Windows and Linux), FishNet 4.7.4 - 4.7.5 (free)"
  uma-physics: "none"
  uma-maturity: "stable"
  uma-last-updated: "2026-12-15"
---

# Measuring a Unity game so the numbers hold

Turn "it feels faster" into a number the next run reproduces: what to measure (the shipped build, in every role), how
to order and repeat runs, which counters exist in which player, and what a result does and does not prove. Worked
examples: a 2D physics dogfight (PvP, up to 12 craft, 50 Hz tick, client prediction with server-final combat,
dedicated Linux servers and listen hosts) and a 4-player co-op simulation (listen host over Unity Relay,
server-checked commands, hundreds of NPCs). This skill is the method; `fishnet-net-lab` applies it to netcode
scenarios and load runs, `unity-gc-allocation` to managed garbage. It does not cover render optimisation itself.

Applies to: no physics engine. The method holds for any Unity game. Where a worked number comes from the dogfight's
Physics2D step it says so; the rules do not depend on it.

Evidence marks: **[proven]** built and measured in one of the two games, **[docs]** Unity documentation (page named
under References), **[rec]** a recommendation not measured.

Tested on Unity 6000.6 only. Every engine API cited here (`ProfilerRecorder`, `ProfilerMarker`, `FrameTimingManager`,
the profiler counters, `PlayerLoop`, `EditorUtility.RequestScriptReload` and the rest) is also in the 6000.0 script
reference; none needs a newer Unity 6 release.

## When to use this skill

- "Is it faster?", "it got slower", "benchmark this", "profile the client", "prove the regression".
- Two runs of the same build disagree, or a before/after pair flips on a rerun.
- The host is smooth and the guests stutter, or a server's CPU or tick budget is in question.
- The code touches `ProfilerRecorder`, `ProfilerMarker`, `FrameTimingManager`, `Stopwatch` timing, `-batchmode`,
  `-nographics`.
- A performance or netcode claim is about to be handed over.

## 1. Measure the build, and write down which one [proven]

- **Only a player counts.** The editor adds its own cost (the co-op game: ~10 ms with 300 animated characters) and runs
  some systems differently. Use a development player when you need markers and allocation counters (section 7), a
  release player for CPU and frame time, and say which one each number came from.
- **A stale build measures old code without an error.** In the dogfight 30 lab runs measured pre-change code until
  build and source timestamps were compared. The runner refuses a build older than the newest game source (scripts
  outside `Editor` folders, configs, prefabs, scenes), takes an override flag for a deliberate old build, and writes
  the build time into the run. Date a Mono build by `<Product>_Data/Managed/*.dll`, an IL2CPP build by
  `GameAssembly.dll` / `.so`; `globalgamemanagers` is rewritten by every build. A commit hash plus "dirty" does not
  catch a stale build.
- **A file date is not an identity.** A rebuild that changed only a text resource left `GameAssembly.dll` with its old
  date. Generate a build label into the player at build time, log it at start, and hash the code binary (SHA-256 of
  `GameAssembly.*` or the managed DLLs) into the run record. A version or protocol number does not prove the same
  binary. Before handing a build over, compare its code binary with the one you measured (the co-op game compares the
  lab build's and the release build's `Assembly-CSharp.dll`).
- **One run, one folder.** Every run writes its record, raw rows and report into a new folder; a rerun never
  overwrites. Fields and a start-up logger: `references/run-record.md`.

## 2. The editor lies in its own ways [proven]

- **A long-running editor slows down.** An editor that had hosted a two-editor rig all day, about 57 domain reloads,
  dropped the client's fps p50 from ~140 to 70 and the host's from 42 to 30. Every frame- or RTT-sensitive metric fell
  with it, and the report flagged 10 groups as regressions, including a netcode mode the change did not touch. After
  a restart the same code was green. Restart the editor before a measured editor run and put the fps in the report.
- **Statics survive without a domain reload** (Enter Play Mode Options). After a rig session 8-10 input tests failed
  until a domain reload (`EditorUtility.RequestScriptReload()`); a spawn reservation stamped with the previous
  session's `Time.time` kept bots off the pads in the next one. Reset every static in
  `[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]`.
- **An editor multiplayer rig is noise for timing.** Clones on one machine had 0-25 ms RTT, and editor-only effects made
  50-80 ms frames. Treat a timing finding from the rig as a lead until a build shows it.

## 3. Backend and first calls [proven]

- **Mono compiles each method on its first call.** In a fresh Mono process the first shot, the first explosion and the
  first death picture cost 13-46 ms in their own frame and looked like a netcode bug. Compile the hot path at load
  instead (`RuntimeHelpers.PrepareMethod`, then `MethodHandle.GetFunctionPointer()`, over the named types, their
  nested types and the closed generic types in their fields). All at once that was 870 ms (9,066 methods) in the frame
  the craft appeared; spread over frames it costs 3 ms a frame in the menu and 40 ms a frame behind the loading screen.
  The fix is the warm-up, never a looser threshold.
- **IL2CPP compiles ahead of time.** Skip the JIT warm-up there (`#if !ENABLE_IL2CPP`) and measure on the backend you
  ship. The co-op game, Mono vs IL2CPP on one laptop: a plain C# job 158.7 vs 25.2 ms, memory 5,466 vs 4,894 MB, but a
  GPU-bound frame 20.1 vs 20.8 ms. IL2CPP shows on the main thread and in memory, not in a GPU-bound frame.
- **Other first uses remain on any backend.** A new look's pipeline states (the co-op game's first frame at Low: 534 ms,
  96 ms after a traced warm-up), a cache filled on first sight, a physics trial run the first time a thing is seen
  (1.7 s). Light and reflection probes still capture in the first seconds after a load: wait ~10 s before the first
  measured step (31 ms there, 19 ms later). Skip the first 30 s of a load or allocation run.
- **Log what the backend can silently lose.** Windows Smart App Control refused a build's unsigned
  `lib_burst_generated.dll`: Burst turned itself off and the frame went from 20 to 64 ms with no error. Log
  `BurstCompiler.IsEnabled` at start and fail a benchmark that ran without it. The same block stopped an IL2CPP
  player from starting ("Failed to load il2cpp").

Warm-up and Burst code: `references/run-record.md`.

## 4. Order, repeat, compare [proven]

- **One build, two runs, two answers.** The co-op game measured the same build's GPU time at 17.4 ms in one run and 24.2
  ms in another; a whole run can sit 3-6 ms higher. A single A/B pair nearly threw away a good change: B looked 3.5 ms
  worse because every step of that run was 3.5 ms slower, the changed part hidden too.
- **Alternate A, B, A** for a performance variant. **ABBA** (A B B A, repeated) for a small effect or a flaky check. In
  the dogfight a serializer change flipped two scenario groups from PASS to FAIL and a rerun seemed to confirm it.
  A control build from the same source (only the change undone) and ABBA x3 gave A 6/18, B 7/18: no effect. The check
  itself scattered 35-90% on one build within an hour.
- **Report the control's spread.** The first load run of a series was 25% cheaper than the rest. Interleave (C B B C)
  and print the control runs' range beside the change (reconcile traffic: control 76.1-78.3, change 71.5-73.5 KiB/s).
- **Steps inside one run compare well:** "as it is", the variant, "as it is" again. A row that differs while the changed
  part is hidden is the run, not the change.
- **Never one shot.** Report p50/p90/p99/max over N runs, plus the count of frames over a limit (50 ms) with where each
  fell. An average hides a hitch: keep the slowest frames one by one. A 4 s window misses a 5 s periodic hitch a fifth
  of the time; its absence in one window proves nothing.
- **Exact counts beat times.** Draw calls, set-pass calls, triangles, allocations, messages do not drift; trust them
  when they disagree with a time.
- **Judge continuous metrics, not pass counts**, and first ask whether the change was active in the measured window.

## 5. Conditions: frame cap, vSync, the machine

- **Fix the frame cap in both variants and record it [proven].** Per-frame costs scale with the frame rate: a HUD that
  rebuilt its text on every read allocated 19 KB/s at 60 fps and more above it. The `PlayerLoop` marker includes the
  cap's wait, and `FrameTimingManager`'s `cpuMainThreadFrameTime` includes waits for the render thread and present:
  neither is pure script cost.
- **vSync does nothing without a display [proven].** A headless server whose frame cap was overwritten ran ~340 frames/s
  and 1.7 cores with 2 players; capped, it idled at ~0.17 core. Set `Application.targetFrameRate` after anything else
  that writes it, and read the real frame rate back into the record.
- **A quiet machine [proven].** A test game left open or a large upload raised the main thread 4-5 ms and spoiled four
  runs. List processes before a run; never build, package or import while a measured run is going; stop only the
  processes your runner started.
- **Contention [proven].** Every process on one machine slows the others: 0.80 ms per replayed tick with one client,
  0.97 ms with four clients and a server. A rendering client took ~0.9 core of a 12-thread laptop, and 11 clients plus
  a server starved it into a catch-up spiral (1.6-4.8 s frames). For a cost question run the fewest processes and
  report per unit (per craft, per replayed tick), not per second.
- **Disk [proven].** A 12-craft load run wrote ~650 MB; a full disk ended a run with `IOException` (Win32 112) and made
  it INVALID. Check free space before a series.
- **Laptop power [rec].** Run on mains in the same power mode, start cool, and write the power source and mode into the
  record. Not measured separately here; the whole-run offsets in section 4 were put down to clocks and heat.

## 6. Profile every role [proven]

A multiplayer game is several programs. Measure each role you ship, with its own RTT, frame rate and backend.

| Role | What runs in it | The worked example |
|---|---|---|
| Dedicated server | simulation, no rendering | development server ~25% more CPU per craft than release; it lost the tick at 12 craft where release held |
| Listen host | server + its own client + rendering in ONE process | dogfight, same build, 12 craft (5 headless guests, 6 bots, the host's craft): 2.4 cores vs 0.6 for a development batch dedicated server, tick p50 8.3 vs 5.7 ms, Physics2D step 174 vs 27 ms/s (the host also steps its client's debris), frame p50/p90 19.1/21.7 ms at a 60 cap |
| Guest (remote client) | the paths the authority skips | co-op over Relay: one check cost 0.2-4.5 ms per frame on the host and 20-110 ms (up to 136) on every guest |
| Owner vs observer | own predicted object vs others' interpolated ones | different pictures, different corrections: measure both (`fishnet-net-lab`) |
| Late joiner | catch-up from a snapshot | the co-op game's per-role runs include one that joins mid-scenario |

- **A listen host's numbers are neither a server's nor a guest's.** It pays the server's work, its own client's
  cosmetic work and rendering. Its own client has no network round trip, and its traffic counter counts that client as
  a connection: take per-guest upload from the guests' measured download, not from the host's counter.
- **A guest runs code the host never reaches.** In the co-op game a per-object "is this box loose?" check skipped held
  boxes on the host early (they were kinematic there); on a guest nothing simulates, so all 4,330 boxes took the slow
  path through every holder. The fix (holders report what they hold into one set per pass, "is it stored" cached until
  the parent changes) is built; its guest measurement is still open in the source game **[experimental]**. An early-out that
  exists only on the authority hides the real cost.
- **A guest over Unity Relay has an extra hop:** client, relay, host and back. The dogfight measured 70-72 ms RTT
  through a same-continent Relay region with both ends on one machine, so all of it was the trip through the relay.
  A guest's own line comes on top. Report RTT per role and per path; a host's own client is not a guest.
- Keep a running mean of each system's own cost per machine (section 7), so a guest-only regression shows as its own
  column.

## 7. Counters inside the game [proven + docs]

| Counter | Editor | Development player | Release player |
|---|---|---|---|
| `ProfilerMarker` samples, `ProfilerRecorder` on a marker | yes | yes | no (proven: a release server wrote none) |
| "GC Allocated In Frame", "GC Allocation In Frame Count" | yes | yes | no [docs: counters reference; proven] |
| `GC.CollectionCount(0)`, `GC.GetTotalMemory(false)` | yes | yes | yes |
| `FrameTimingManager` CPU/GPU times | yes | needs Frame Timing Stats in Player Settings | same |
| `Stopwatch` running means, player-loop timing | yes | yes | yes |

- Wrap your own hot work in a `ProfilerMarker`. A library's marker reads 0 when your code does the work outside it (the
  dogfight steps physics itself, so the library's physics marker was empty).
- Find marker recorders by name with `ProfilerRecorderHandle.GetAvailable`; a marker created later (on the first flown
  tick) is not listed yet, so rescan until it appears.
- Stamp a recorded row with the frame's own time (`Time.unscaledTimeAsDouble`, the same for the whole frame), not a
  clock read when the row is written late in a heavy frame: write stamps gave 14-27 false clock steps per client,
  frame stamps 0.
- For a hitch in a release player, time the player loop system by system; a hitch inside
  `WaitForLastPresentationAndUpdateTime` is the main thread waiting for the GPU or render thread, not script work.
- Coroutine hitches land in `Update.ScriptRunDelayedDynamicFrameRate`, which names no script: time each coroutine step
  behind a switch (the co-op game found steps of 50-330 ms that way).

Code for each: `references/in-game-counters.md`.

## 8. Headless batchmode clients [proven]

- `-batchmode -nographics` clients simulate, predict, replay and send, but draw nothing. Use them for server and wire
  questions; their frame time is not a player's.
- They have no loading screen: whatever warm-up remains runs at world entry (~7,000 methods, ~450 ms in one frame in the
  dogfight), so a batch client's first second is never a player's picture. Use windowed clients (for example 960x540)
  for the player's path: loading, HUD, first seconds.
- They skip rendering-only work (a hit ring built only with graphics), so they under-report a real client's cost and
  garbage. Fixture code adds its own: the lab's scripted pilot was a third of a client's remaining allocation.
- A scripted pilot can skip what a hand does (a press too short to cross an input race). Prove from its own log that
  the fixture produced the input before judging the game.

## 9. Evidence layers and verdicts [proven]

| Layer | Proves | Does not prove |
|---|---|---|
| Unit and rule tests | transitions, deadlines, arithmetic | physics, timing, real input |
| PlayMode tests with real prefabs | component wiring, lifecycle, restore | the remote build path |
| Connection smoke | the shipped files start, connect and load | combat parity, cost, feel |
| Isolated scenario (one situation, server + owner + observer, repeated) | that situation under named conditions | other situations, free play |
| Load run (full player count, everyone acting) | capacity, cost per unit (an upper bound) | how a real match feels |
| Human playtest | the real experience, new bug reports | the root cause |

- **A scoped PASS proves its scope.** It does not close a player's manual bug report; the report stays open until that
  case is reproduced or measured.
- **FAIL, INVALID and not-run are separate.** Writer errors, dropped rows, runtime warnings or a full disk make a run
  INVALID, never PASS. Missing data is not zero.
- **Zero actions is not a PASS.** Check that the action happened (input, shot, server event, right life) before
  judging a difference.
- **Keep negative results.** Store the failing recording beside the fixed one; a withdrawn result stays withdrawn with
  its reason; a broken file is never rewritten as clean.
- **Never loosen a threshold to get green.** Fix the measurement (warm-up), the fixture (the pilot's press) or the code.
  A threshold change gets its own reason and is re-judged on the stored raw data.
- **Measure before and after with the same function** (a flow check once passed because "before" and "after" were
  counted differently), and **save a screenshot while measuring**: a player that drew nothing measured 2.3 ms with 0
  draw calls.

## Traps

- **Regression in a mode the change did not touch** -> long-running editor or a busy machine -> restart, quiet the
  machine, rerun; behavioural metrics, not frame or RTT metrics, decide.
- **Fresh code, green tests, old behaviour in the lab** -> the runner started a stale build -> refuse builds older than
  the sources; log the build label and binary hash.
- **First event of a run costs 13-46 ms** -> Mono JIT in a fresh process -> sliced warm-up; never a looser threshold.
- **B is worse, then better on the rerun** -> run-to-run spread larger than the effect -> A/B/A or ABBA, control build,
  the control's spread in the report.
- **Host fine, guests stutter** -> an early-out only the authority takes -> profile every role.
- **Frame triples with no error** -> Burst disabled at load (Smart App Control) -> log `BurstCompiler.IsEnabled`, fail
  the run.
- **Idle server burns a core** -> no display, so vSync does nothing, and the cap was overwritten -> set the frame rate
  after start, record the measured rate.
- **Absurdly fast frame** -> the renderer drew nothing -> screenshot every measured step.
- **Clock "steps" in a recording** -> rows stamped when written -> stamp with the frame's own time.

## Cross-references

- `fishnet-net-lab`: this method applied to FishNet netcode (scenario catalog, network profiles, event ledger, load
  runs, control builds).
- `unity-gc-allocation`: measuring and removing managed garbage.
- `fishnet-dedicated-server`: the server frame rate FishNet writes, release server builds, capacity per player.

## What this skill does NOT cover

- Render optimisation (LODs, instancing, shadows, pipeline-state tracing); only how to measure it.
- Test-framework setup and CI.
- Netcode-specific checkers, ledgers and network shaping (`fishnet-net-lab`).

## References

- Unity documentation, 6000.6 pages. Every Unity API this skill cites is also in the 6000.0 script reference (checked
  page by page), so no rule here needs a newer Unity 6 release:
  - ProfilerRecorder: <https://docs.unity.com/en-us/engine/6000.6/script-reference/unity/profiling/profilerrecorder>
  - ProfilerMarker: <https://docs.unity.com/en-us/engine/6000.6/script-reference/unity/profiling/profilermarker>
  - Profiler counters reference: <https://docs.unity.com/en-us/engine/6000.6/manual/analysis/profiler/counters-reference>
  - ProfilerRecorderHandle.GetAvailable: <https://docs.unity.com/en-us/engine/6000.6/script-reference/unity/profiling/lowlevel/unsafe/profilerrecorderhandle/getavailable>
  - FrameTimingManager: <https://docs.unity.com/en-us/engine/6000.6/script-reference/unityengine/frametimingmanager>
  - Frame Timing Stats: <https://docs.unity.com/en-us/engine/6000.6/script-reference/unityeditor/playersettings/enableframetimingstats>
  - PlayerLoop: <https://docs.unity.com/en-us/engine/6000.6/script-reference/unityengine/lowlevel/playerloop>
  - Time.unscaledTimeAsDouble: <https://docs.unity.com/en-us/engine/6000.6/script-reference/unityengine/time/unscaledtimeasdouble>
  - Application.targetFrameRate: <https://docs.unity.com/en-us/engine/6000.6/script-reference/unityengine/application/targetframerate>
  - QualitySettings.vSyncCount: <https://docs.unity.com/en-us/engine/6000.6/script-reference/unityengine/qualitysettings/vsynccount>
  - Player command-line arguments: <https://docs.unity.com/en-us/engine/6000.6/manual/unity-editor/command-line-arguments/player>
  - IL2CPP: <https://docs.unity.com/en-us/engine/6000.6/manual/programming-environment/scripting-backends/il2cpp>
  - Enter Play Mode options: <https://docs.unity.com/en-us/engine/6000.6/manual/programming-environment/code-reload-serialization/code-reload/code-reloading-editor/configurable-enter-play-mode>
  - Domain reloading: <https://docs.unity.com/en-us/engine/6000.6/manual/programming-environment/code-reload-serialization/code-reload/code-reloading-editor/domain-reloading>
  - EditorUtility.RequestScriptReload: <https://docs.unity.com/en-us/engine/6000.6/script-reference/unityeditor/editorutility/requestscriptreload>
  - Debug.isDebugBuild: <https://docs.unity.com/en-us/engine/6000.6/script-reference/unityengine/debug/isdebugbuild>
- Burst package. The source games resolved Burst 2.0.0 on 6000.6; these are the 1.8 pages, which also document
  `BurstCompiler.IsEnabled`:
  - <https://docs.unity3d.com/Packages/com.unity.burst@1.8/manual/index.html>
  - <https://docs.unity3d.com/Packages/com.unity.burst@1.8/api/Unity.Burst.BurstCompiler.IsEnabled.html>
- FishNet source (4.7.5, paths relative to the package root), for the frame rate a server start writes:
  `Runtime/Managing/Server/ServerManager.cs` (`SetFrameRate`, Change Frame Rate), `Runtime/Managing/NetworkManager.cs`
  (`MAXIMUM_FRAMERATE`).
- Detailed material: `references/run-record.md` (run record, build label, warm-up, Burst check),
  `references/in-game-counters.md` (marker recorders, running means, player-loop timing, frame timing).
