---
name: fishnet-net-lab
description: >-
  Proves a FishNet netcode change with numbers instead of a playtest feeling. Covers a scenario catalog that
  stages one situation per run, named network profiles on TransportManager's LatencySimulator (it has no jitter
  and delays only what the enabling process sends), a thresholds table, repeats with p50/p90/max, re-judging
  stored raw recordings after a checker fix, FAIL / INVALID / not-run statuses, an event ledger that pairs each
  predicted event with the server's by one key, a timeline audit that finds which moment a pose shows, an in-game
  net monitor, free-play and full-player-count load runs, allocation A/B between builds (GC Allocated In Frame,
  GC.Collect ms), control builds and ABBA ordering, which lab scenes a physics shooter needs first, and the traps
  that faked netcode bugs. Use for "latency test", "jitter", "packet loss", "prove the fix", "regression", "load
  test", "how many players", "GC spikes", "desync measurement", or when a rerun disagrees with a before/after pair.
metadata:
  uma-author: "Soczó Kristóf"
  uma-contact: "https://github.com/Lonsdale201"
  uma-framework: "fishnet"
  uma-version-tested: "FishNet 4.7.4 - 4.7.5 (free), Unity 6000.6"
  uma-physics: "2d and 3d"
  uma-maturity: "stable"
  uma-last-updated: "2026-12-15"
---

# FishNet net lab: same situation, same conditions, same threshold, one command

Build the tooling that proves a netcode change: staged scenarios under named network conditions, judged by a table,
repeated, compared with the last accepted run, plus free play, load and allocation runs for what a scenario cannot
stage. Worked example: a 2D physics dogfight, up to 12 craft, 50 Hz tick, client prediction with server-final combat,
dedicated server or listen host. This skill describes the lab; it does not say how to fix what the lab finds
(`fishnet-client-prediction`, `fishnet-time-and-identity`).

Applies to: 2D and 3D. The lab design is engine-neutral. Where a physics engine shows: FishNet's physics marker is
`TimeManager.Physics2D.Simulate(float)` for Physics2D and `TimeManager.Physics.Simulate(float)` for PhysX, and a load
report counts `Rigidbody2D` or `Rigidbody` bodies.

Evidence marks: **[proven]** built, measured and in use in a game, **[experimental]** built but not
fully validated, **[docs]** FishNet documentation or package source
(version and file named), **[rec]** recommendation not yet measured.

## When to use this skill

- "Prove this fix", "is it a regression", "test it under 150 ms and loss", "how many players does it hold".
- A netcode change, a new weapon or a new predicted mechanic is about to ship.
- Two measurements disagree, or a before/after pair flips on a rerun.
- GC spikes or a frame budget question between two builds.
- The code touches `LatencySimulator`, `TimeManager.RoundTripTime`, `StatisticsManager`, `ProfilerRecorder`.

## Why a lab [proven]

Three prediction bugs found in one evening were each caught by an ad-hoc script in a free bot run. The mix of
situations differed run to run, so two measurements could not be compared and no fix could be proven. The lab replaces
that: **the same situation, the same network conditions, the same threshold, after every change, with one command.**
Rule: a new weapon or netcode change is done when its lab is green.

## The parts [proven]

- **Scenario catalog.** Each scenario stages one situation (one shot, two craft, fixed positions) as an asset or in
  code. One catalog file (name, weapon, which checkers run with which switches, suite quick/full) drives the runner,
  the checkers and the report. A test fails when an asset or code-built scenario is missing from the catalog, or the
  catalog passes a switch a checker does not know.
- **The runner records, the checkers judge.** Each run: a dedicated server plus an owner client and an observer
  client, all batch-mode, recording facts (CSV rows) with their tick. Checkers read the recordings and return measured
  values; they never decide PASS themselves.
- **Network profiles**, one file, named:

  | profile | added latency | jitter | loss | reorder | client frame cap |
  |---|---|---|---|---|---|
  | wire | 0 | 0 | 0 | 0 | 60 |
  | typical | 80 ms | 10 ms | 1% | 1% | 60 |
  | bad | 150 ms | 25 ms | 2% | 2% | 60 (and a 30 fps variant) |

- **FishNet's `LatencySimulator` [docs, 4.7.5 `LatencySimulator.cs`]** sits on `TransportManager`. It delays what
  **this process sends** (`AddOutgoing`), so enabled on the client only it delays client to server only, and the
  profile's latency adds that much to RTT. It has latency, packet loss and out-of-order, **no jitter**; loss and
  out-of-order are fractions 0-1, not percent. A "lost" reliable packet is delayed by 30% more, not dropped;
  out-of-order applies to unreliable packets only. Add jitter yourself: draw a new delay per tick within base +/-
  jitter from a seeded random and call `SetLatency`. Order is kept, because the queue releases in send order.
  Code: `references/lab-files.md`.
- **Measured link in every report**: RTT min/p50/p90/max per client. `TimeManager.RoundTripTime` includes the tick
  ([docs] `TimeManager.cs`), so a local wire run reads ~40 ms at 50 Hz. It reads 0 until the first pong arrives
  (a cloned editor never got one in 40 s): print "n/a", never 0.
- **Mode axis.** If the game has netcode modes (a new timeline behind a flag), the mode is a launch switch, written
  into the session file and the report, and the runner checks the client really ran it.
- **Thresholds table.** Per metric, per profile, per mode: the limit and its reason. The report shows
  measured / limit / PASS. Move a constant from a checker into the table when it must differ by profile.
- **Repeat.** N runs per scenario and profile, p50/p90/max. One shot is not a statistic.
- **Re-judge, do not re-run.** Keep the raw recordings. After a checker fix, run the new checkers on the stored
  recordings with the same switches, keeping the old verdict beside the new one.
- **Baseline per protocol**, committed with its reason. Regression: a group goes PASS to FAIL, or a thresholded metric
  gets worse by more than 25%.
- **Measure the build, not the editor.** The runner refuses when game sources are newer than the build (override flag
  for a deliberate old build) and writes the build time into the lab record.
- **Statuses**: FAIL, INVALID and not-run are separate. A recording with writer errors, dropped rows or runtime
  warnings is INVALID, never PASS. A rerun goes to a new evidence folder.

## Lab scenes a physics shooter needs first [proven + rec]

Start with these, each one shot between two craft, owner plus observer, on every profile:

| Scene | Stages | Catches |
|---|---|---|
| Straight shot at a moving craft | primary fire across a target flying sideways | round drawn short of the contact, late or doubled shot |
| Two craft collide | head-on and glancing hull contact | the two pictures part at different times |
| Explosion near a craft | a wave or blast pushes a craft at several distances, behind a wall, flying toward, away, across | push direction and timing, push shown before the explosion |
| Direct hit on a hull | an explosive round hits the target's body | explosion waiting for the server, wrong surface point |
| Shot into destructible terrain | a carve | terrain state hash differs, hole drawn but not on the server |
| Homing missile on a turning target | capture and impact | missile end far from the flash, flash before the hit |
| World hazard pulse | a map force with no shooter | phase and response of the craft differ |
| Charged or held input released early | a timed press | input lost or fired twice; scripted input hides it |
| Respawn with the button held | press across lives | an old press fires in the new life |

**New-weapon gate**: a generator clones four scenes for a new thrown or fired round from existing fixtures: point-blank
wall, moving target craft, fuse running out in the air, deflected in flight by another force. It adds them to the
catalog; a threshold row for the weapon is added by hand with its reason. Check the fixture geometry against the
weapon's range first.

## Ledger: pair every predicted event with the server's [proven]

Client and server log each event with the same key. One matcher per event type reports matched, position and tick
error, unmatched on each side, and how early the client showed it.

| Event | Client side | Server side | Key |
|---|---|---|---|
| shot | own launch | server birth | owner, life, weapon, input tick, barrel |
| contact | last predicted contact | server impact or explosion | shot key |
| explosion | first predicted explosion the player saw | server explosion | shot key |
| push | own predicted impulse | push on the own craft | shot key |
| collision | first simulation of a contact episode | contact episode | craft pair + start tick, +/-25 ticks |
| terrain | carve applied | carve applied | cell + radius; last state hash per obstacle |

Pair only inside the client's recording window. The first run of the matcher found its own traps: the host wrote an
obstacle's local id before the network id was assigned (pair obstacles by shared cells instead); two weapons can fire
on one input tick (the weapon belongs in the key); a world hazard's push has no shot (not a prediction miss); and the
game's own "confirmed" tolerance booked a picture 2.55 units off as confirmed (measure the real distance, not the
flag).

## Timeline audit: which moment does a pose show? [proven]

Compare every client pose sample with the server's samples, search the time offset with the smallest error, and
report it per object class. It tells which moment a picture shows (own body +2 ticks, remote craft -6/-7 ticks in
the dogfight's first design) and how wrong it is. This measurement, not a feeling, found a two-timeline design flaw
(`fishnet-architecture`). Frame continuity: per frame `|dp - v*dt|` on the drawn picture, same life, in flight.

## In-game net monitor [proven]

A key toggles it in every build except a dedicated server or batch mode. Hidden, it costs nothing: subscribe to the
event trace only while visible. Rows: mode and protocol; role, RTT, tick, local tick; **state age** (own input to its
newest server state: RTT plus the server's input buffer, the length every own correction replays); **picture clock**
(how far behind or ahead of the server's present rounds and other craft are drawn); simulator state; reconciles per
second; own picture step per frame beyond velocity, with the causes seen in the 150 ms before the last big step; per
weapon predicted shown / confirmed / corrected / rejected / withdrawn / refused, with refusal names. A marker key
writes a snapshot beside the recording, so the player's manual test speaks the lab's language.

## Free play and load [proven]

- **Free play** with bots on a two-editor rig (Multiplayer Play Mode) catches compound cases a one-shot scene cannot
  (death in an explosion, a squeezed craft). Its analysers feed the same thresholds and report; the free-play checker
  judges only the evidence: pair present, protocol and mode match, at least 30 s of flight, bots flew. The bot pilots
  themselves: `fishnet-server-bots`.
- **Load**: the real player count on the real server machine over the real line, every client firing every weapon
  (an upper bound). Report server tick avg/p90/max, server CPU, per-client download by message kind, client replay ms
  per second, corrections per minute, wrong contact guesses, phantom own shots. Fields and the dogfight's numbers:
  `references/load-and-allocation.md`.
- **Per-client overrides for what is under test** (craft, a weapon per slot) as launch flags read into the hello,
  never written to the saved profile. Then "three-rocket salvo on two clients against a real server" is one command;
  count births per salvo from the server's ledger by owner, life and barrel.
- **Traffic by message kind**: FishNet's `StatisticsManager` / `NetworkTrafficStatistics` (the Network Profiler's
  source). It is Disabled by default; in a release or `UNITY_SERVER` player it needs Run In Release and Enable Mode
  Headless, and its event is marked internal API [docs, 4.7.5 `Runtime/Managing/Statistic/`].
- **Server CPU on a non-development player.** The development server cost ~25% more per craft and lost the tick at 12
  craft where the release one held. Profiler markers exist only in development players: use both, and say which.

## Allocation A/B between builds [proven]

Measured on the dogfight (4 clients + 3 bots, 150 s, development builds alternated A B A B, first 30 s skipped):
client 8.8 to 0.82 MB/s and `GC.Collect` 26.7 to 2.7 ms/s, server 3.2 to 0.73 MB/s and 11.4 to 2.8 ms/s, tick time
unchanged. The meter, the call-stack capture, the allocators and the guard tests are engine-level and live in
`unity-gc-allocation`; the FishNet-specific allocators and the full result table are in
`references/load-and-allocation.md`.

## Prove a small effect: control build and ABBA [proven]

A serializer swap flipped two scene groups PASS to FAIL and a rerun seemed to confirm it. Then:

1. **Control build from the same source**: undo only the change under test (rename the custom serializer's methods so
   code generation writes the old one back). The two builds differ in one thing. Never hand over the control build.
2. **Diff the IL** of the managed assemblies: the wire was field-for-field identical.
3. **ABBA-ordered repeats** (A B B A, x3): A 6/18, B 7/18. No effect. The observer check itself scattered 35-90% on
   one build within an hour.

Judge continuous metrics (endpoint residue, wait in ms), not pass counts. First ask whether the changed bytes were on
the wire in the measured window: a cut that starts 25 ticks after a push cannot change a check that decides before
then. Load numbers are noisy too: report the control's spread next to the difference (reconcile traffic: control
76.1-78.3 KiB/s, change 71.5-73.5). Ordering, repeats and control spread for any measurement:
`unity-measurement-method`.

## What each layer proves

| Layer | Proves | Does not prove |
|---|---|---|
| pure rule test | transitions, deadlines, dedupe, ammo and force maths | physics, network timing, real input |
| PlayMode with real prefabs | force queue, restore, colliders, lifecycle | the remote Linux and two-client path |
| InputSystem test | device callback vs Update and tick order, rebind, focus | the human experience |
| capture or picture test | camera, renderer, frame continuity | authoritative damage |
| dedicated server + owner + observer | the same action and end state in three processes | weapons not run, free-play cases |
| packaged smoke | the shipped files connect, map and recorder work | combat parity, feel |
| the player's manual test | real experience, new bug reports | the root cause |

## Traps that faked netcode bugs [proven]

- **Zero hits read as PASS** -> the action never happened -> check press/held in the input trace, the real shot, the
  server birth and contact, the right life, before judging any difference.
- **A weapon "bug" in a scripted run** -> the scripted pilot's press was too short and bypassed the real input race ->
  add real InputSystem-event tests; keep the negative recording beside the positive one.
- **First shot, explosion or death costs 13-46 ms in one frame** -> JIT compiling that path in a fresh Mono lab
  process -> warm the combat path up at load; never loosen the threshold (`unity-measurement-method`).
- **A "teleport" on the headless server** -> several physics ticks in one render frame -> use the real tick delta; never
  fill a missing step with an estimate and call it measured.
- **One-way delay from two machines' clocks** -> UTC on two machines cannot give it -> measure round trips or tick
  differences.
- **Clock "steps" in a recording** -> rows stamped when written, not at frame start -> stamp the frame's
  `Time.unscaledTimeAsDouble` (`unity-measurement-method`).
- **Cost numbers inflated** -> every process on one machine slows the others (4 clients + server: 0.97 ms per
  replayed tick; 1 client: 0.80) -> the fewest processes for a cost question, per unit (`unity-measurement-method`).
- **A tick meter that "explodes"** -> it spans OnPreTick to OnPostTick, which holds the whole client reconcile and
  replay (76% of the tick) -> time the parts. If the game steps physics itself, FishNet's `Physics2D.Simulate` marker
  reads 0: wrap your own step in a `ProfilerMarker`.
- **Building on the machine during a measured run** -> CPU contention -> never build while measuring; stop only your
  own fixture processes (`unity-measurement-method`).

## Cross-references

- `fishnet-client-prediction` for what to change when the ledger or the monitor shows corrections.
- `fishnet-time-and-identity` for the clocks the timeline audit measures and the keys the ledger pairs.
- `fishnet-dedicated-server` for the server box the load run sizes and the deploy smoke.

## What this skill does NOT cover

- Unit-test frameworks themselves, CI setup, or a co-op command-bus game's state-diff testing
  (`fishnet-coop-command-bus`).
- The fixes the lab points at.
- OS-level network shaping tools beyond naming them (the FishNet tutorial below lists some).

## References

- FishNet documentation:
  - <https://fish-networking.gitbook.io/docs/tutorials/simple/simulating-bad-network-connections>
  - <https://fish-networking.gitbook.io/docs/fishnet-building-blocks/components/managers/transportmanager>
  - <https://fish-networking.gitbook.io/docs/fishnet-building-blocks/components/managers/time-manager>
  - <https://fish-networking.gitbook.io/docs/fishnet-building-blocks/components/managers/statisticsmanager>
  - <https://fish-networking.gitbook.io/docs/fishnet-building-blocks/components/utilities/bandwidthdisplay>
  - <https://fish-networking.gitbook.io/docs/tutorials/simple/testing-with-multiple-editors>
- Unity documentation:
  - <https://docs.unity.com/en-us/engine/6000.6/script-reference/unity/profiling/profilerrecorder>
  - <https://docs.unity.com/en-us/engine/6000.6/manual/analysis/profiler/counters-reference>
  - <https://docs.unity.com/en-us/engine/6000.6/script-reference/unityengine/profiling/profiler/enableallocationcallstacks>
  - <https://docs.unity.com/en-us/engine/6000.6/script-reference/unity/profiling/profilermarker>
  - <https://docs.unity.com/en-us/engine/6000.6/script-reference/unityengine/time/unscaledtimeasdouble>
  - <https://docs.unity3d.com/Packages/com.unity.multiplayer.playmode@3.0/manual/index.html>
  - <https://docs.unity3d.com/Packages/com.unity.test-framework@1.4/manual/reference-custom-constraints.html>
- FishNet source (4.7.5): `Runtime/Managing/Transporting/LatencySimulator.cs` (`AddOutgoing`, `IterateOutgoing`,
  `SetLatency`, `SetPacketLoss`, `SetOutOfOrder`), `Runtime/Managing/Transporting/TransportManager.cs`
  (`LatencySimulator`), `Runtime/Managing/Timing/TimeManager.cs` (`RoundTripTime`, `OnPreTick`, profiler markers),
  `Runtime/Managing/Prediction/PredictionManager.cs` (profiler markers),
  `Runtime/Managing/Statistic/StatisticsManager.cs`, `NetworkTrafficStatistics.cs` (`EnabledMode`, `IsEnabled`),
  `Runtime/Serializing/Helping/Comparers.cs` (`EqualityCompare`).
- Detailed material: `references/lab-files.md`, `references/load-and-allocation.md`.
