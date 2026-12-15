---
name: fishnet-tick-rate-and-budget
description: >-
  Chooses a FishNet tick rate and keeps the server inside its per-tick budget on a dedicated server and on a listen
  host. Covers what scales with the rate (reconcile bytes as objects x observers x rate, replicate traffic, client
  replay CPU, the 1000 / rate ms server budget, the physics step and fast bodies, input latency, the
  SetMaximumServerReplicates input buffer), the TimeManager settings (SetTickRate on both sides,
  PhysicsMode.TimeManager, AllowTickDropping and MaximumFrameTicks, which cap the server too), ServerManager and
  ClientManager frame rate against the tick rate, the catch-up spiral and how to diagnose it, several ticks per frame
  or frames per tick on a client, a listen host sharing one budget with its own rendering, and the round trip a
  Relay hop adds, with budget tables from 50 Hz load runs. Use when picking 30, 50 or 60 Hz, when a server falls
  behind or freezes for seconds, a host's frame rate drops as players join, a server burns a core with two players,
  or fast rounds pass through targets.
metadata:
  uma-author: "Soczó Kristóf"
  uma-contact: "https://github.com/Lonsdale201"
  uma-framework: "fishnet"
  uma-version-tested: "FishNet 4.7.4 - 4.7.5 (free), Unity 6000.6"
  uma-physics: "2d and 3d"
  uma-maturity: "stable"
  uma-last-updated: "2026-12-15"
---

# FishNet tick rate and the per-tick budget

Pick the tick rate once, knowing everything it multiplies, then keep the server's work per tick under 1000 / rate ms,
whether the server is a headless process or a listen host that also renders and plays. This skill is the one place for
the tick-rate decision; the clocks, the dedicated server's frame-rate override and the cost of a replay have their own
skills and are linked, not repeated. It does not tune prediction code, size a fleet of servers or pick a transport.

Applies to: 2D and 3D. Every number comes from a 2D physics dogfight (PvP, up to 12 craft, 50 Hz tick, client
prediction with server-final combat, dedicated Linux servers and listen hosts) on Physics2D (Box2D). **Only 50 Hz was
measured.** Every figure for 30 or 60 Hz is arithmetic from the 50 Hz runs **[rec]** or a FishNet default **[docs]**.
PhysX step costs differ from Box2D's; measure your own.

Evidence: **[proven]** built and measured in the source game, **[docs]** FishNet 4.7.5 source or documentation (file
named), **[rec]** not measured.

## When to use this skill

- Choosing `TimeManager` tick rate, or "should this be 30, 50 or 60 Hz?".
- Server tick cost grows with players; one long tick is followed by frames of one to five seconds; clients see the
  tick go backwards.
- A dedicated server uses a full core with two players; a listen host's frame rate falls as guests join.
- Deciding the server input buffer (`PredictionManager.SetMaximumServerReplicates`) or what a Relay hop costs.
- Fast rounds pass through thin targets, or a body jumps in uneven steps on screen while predicted.

## What scales with the tick rate

| Cost | Grows with | Measured at 50 Hz (12 craft unless named) | Evidence |
|---|---|---|---|
| Server budget per tick | 1000 / rate ms | 20 ms | [docs] |
| Server CPU per second | rate x cost per tick | ~1.3 ms per craft per tick on a 2 vCPU shared VPS | [proven] |
| Reconcile bytes | predicted objects x observers x rate, while anything moves | ~180 B per craft per tick per receiver; 72 KiB/s per client | [proven] |
| Replicate (input) bytes | owners x observers x rate | 18-50 KiB/s per client, by build | [proven] |
| Client replay CPU | reconciles/s x ticks per replay x ms per tick: roughly rate squared | 40-43 reconciles/s, p50 10 ticks with 80 ms added to the round trip, ~1 ms per replayed tick | [proven]; rate squared [rec] |
| Physics step | 1 / rate s; a body moves v / rate per step | a 220 u/s round moves 4.4 u per tick past a 1.6 u craft | [proven] |
| Input latency | one tick of sampling + one tick per buffered input | ~13 ms per input-buffer step (p50 input to run) | [proven] |
| `MaximumPastReplicates` | TickRate x 5 | 250 | [docs] `PredictionManager.cs` |

Replay CPU grows faster than the rate: a higher rate sends more reconciles per second **and** fits more ticks into the
same round trip, and each replayed tick costs the same. Full tables: `references/budget-tables.md`.

## Choosing a rate

- **50 Hz [proven].** Every number here. Its 0.02 s step equals Unity's default `Time.fixedDeltaTime`, so the offline
  game (Unity physics in FixedUpdate) and the online tick run one flight model.
- **60 Hz [rec].** Budget 16.7 ms; server CPU and both byte streams +20%; client replay CPU about +44%. The 2 vCPU box
  that held 8 craft at 50 Hz (p90 13.9 ms) would sit close to its budget with 8. Upload of a listen host with 11
  guests goes from ~21 to ~25 Mbit/s.
- **30 Hz [rec].** FishNet's default (`_tickRate = 30`, `Runtime/Managing/Timing/TimeManager.cs`) **[docs]**. Budget
  33 ms, bytes -40%, replay CPU about -64%. The same round moves 7.3 u per tick, sampling adds up to 33 ms, and each
  input-buffer step costs 33 ms.
- Pick the lowest rate at which the fastest thing still feels right, sweep what moves more than its own size per tick,
  and keep the physics step equal to the tick.
- Changing the rate later changes the game: forces per step, damping, cooldowns counted in ticks and every tuned feel
  number were measured at one step. Re-measure everything, not only the server **[proven: the source game logs a
  warning at session start when `Time.fixedDeltaTime` and `TickDelta` differ]**.

## TimeManager settings [docs, FishNet 4.7.5]

| Field | Default | Source game | Note |
|---|---|---|---|
| `_tickRate` (1-240) | 30 | 50 | `SetTickRate` "is not synchronized, it must be set on client and server independently". Keep it on the one NetworkManager prefab both builds use. |
| `_physicsMode` | `Unity` | `TimeManager`, set at runtime | The tick calls both `Physics.Simulate` and `Physics2D.Simulate(TickDelta x physics time scale)` after `OnTick`. Required for prediction. |
| `_allowTickDropping` | true | **false** (open decision) | Caps ticks per frame at `_maximumFrameTicks`. The code applies it on the server too (`IncreaseTick`), although tooltip and docs speak of clients. |
| `_maximumFrameTicks` (1-25) | 3 | 3 | Only read when tick dropping is on. |
| `_timingType` | `Tick` | `Tick` | Data is sent and read only on frames that tick. |

- 4.7.5 has no public setter for tick dropping or maximum frame ticks: set them on the prefab.
- `SetTickRate` does not touch `Time.fixedDeltaTime`; only the physics-mode initialization writes it. Check the two
  agree after any change.

```csharp
// Once per process, before the server or client starts. Not synchronized: every build runs it.
static void ConfigureTiming(NetworkManager nm, bool dedicated, ushort serverFrameRate = 60)
{
    TimeManager tm = nm.TimeManager;
    tm.SetTickRate(50);                              // TickDelta = 0.02
    tm.SetPhysicsMode(PhysicsMode.TimeManager);      // at runtime; see the trap about the asset
    if (Mathf.Abs(Time.fixedDeltaTime - (float)tm.TickDelta) > 0.0005f)
        Debug.LogWarning($"physics step {Time.fixedDeltaTime} differs from the tick {tm.TickDelta}");
    if (dedicated) nm.ServerManager.SetFrameRate(serverFrameRate);   // FishNet's own value is 500
}
```

## Frame rate against tick rate [docs + proven]

- FishNet writes `Application.targetFrameRate` itself (`NetworkManager.UpdateFramerate`): server only = the
  ServerManager frame rate, client only = the ClientManager frame rate, both (listen host) = **the higher of the two**.
  Both default to 500 (`MAXIMUM_FRAMERATE`). In a `UNITY_SERVER` player, 500 or anything below the tick rate becomes
  TickRate + 15. Unity ignores `targetFrameRate` while vSync is on.
- Dedicated server: 500 ran ~340 frames a second and 1.7 cores with two players; 60 ran ~0.15 core **[proven]**. The
  how and the second writer to watch are in `fishnet-dedicated-server`.
- Keep the server frame rate above the tick rate with a margin. With a 60 fps cap at 50 Hz the VPS actually ran 50-55
  frames a second, about one tick each, at ~0.17 core idle with two bots flying **[proven]**. Equal rates make 0- and
  2-tick frames from ordinary jitter **[rec]**.
- Listen host: set the cap on **both** managers (or through vSync), or the other manager's 500 wins **[docs]**.

## The server budget [proven]

| Server, 50 Hz | Craft | Tick p50 / p90 | Longest tick | CPU | Outcome |
|---|---|---|---|---|---|
| Dedicated, 2 vCPU shared VPS | 8 | 10.1 / 13.9 ms | 172 ms | 0.82 core | held 50 ticks/s |
| Dedicated, same VPS | 12 | 12-15 ms average | 40-105 ms, then 295 ms | 1.3 cores | spiral, no recovery |
| Dedicated, laptop, beside 5 rendering clients | 12 | 12.95 / 18.0 ms | 317 ms | 0.97 core | held |
| Dedicated, later build, laptop | 12 | 5.7 ms | - | 0.6 core | held |
| Listen host, same later build, renders 960x540 | 12 | 8.3 ms | - | 2.4 cores | ~52 fps against a 60 cap |

- Budget per craft: ~1.3 ms per craft per tick on the VPS, so 10 craft ~13 ms and 12 craft ~15.5 ms of a 20 ms tick.
  The p50 fitting is not enough: single ticks of 40-105 ms arrive anyway (GC, the OS, a burst of explosions).
- A development player cost ~25% more per craft than a release one. Size the box on a release server; use a
  development server only for profiler markers, and say which one each number came from.
- Where a tick went, the marker split and the client side: `references/budget-tables.md`.

## The catch-up spiral

FishNet adds each frame's unscaled time to a debt and runs as many ticks as fit (`IncreaseTick`, a do-while loop)
**[docs]**. One long tick leaves several ticks owed in the next frame. If those ticks together cost more real time than
they cover, the debt grows every frame.

- **Measured with tick dropping off [proven].** 12 craft on the 2 vCPU VPS: after the first 295 ms tick, frames of
  1.1-1.9 s whose ticks averaged 20-27 ms each, never recovering; clients saw 1.4-3.5 s frames and tick rewinds. One
  laptop with 11 clients and a headless server spiralled the same way (1.6-4.8 s frames).
- **A hitch that recovered [proven].** With nobody connected the same kind of box had 150-290 ms stalls (GC only
  13.5 ms; the source is still open, CPU steal suspected); one ran 19 ticks in 4 frames and caught up, because ticks
  were cheap. A stall becomes a spiral only when the catch-up ticks cost close to the budget.
- **Tick dropping on [docs + rec].** It caps the debt at `_maximumFrameTicks` per frame: the server's tick falls behind
  wall time instead, and clients track it through FishNet's timing adjustment (`ChangeAdjustedTickDelta`). It was never
  measured in the source game: test it under deliberate overload before trusting it, and check that everything you
  count in ticks (cooldowns, announced events, timers) tolerates a server clock that stretches.
- **Diagnose** from a once-a-second record on the server: tick cost p50 / p90 / max, longest frame, frames over 100 ms,
  ticks per frame, process CPU. The signature is a tick over ~100 ms, then frames over a second whose ticks average
  above the budget. Method and report fields: `fishnet-net-lab`.
- **Fix in this order [rec]:** cut the cost per tick until p90 stays well under budget (the source game's own bound:
  8 craft on the 2 vCPU box); then fewer players per box; then tick dropping as a guard, measured first. Do not lower
  the rate as a quick fix: it changes the game.

## Listen host: one budget for the server and the player

One process runs the server tick, the host's own predicted craft, its rendering and its cosmetic physics. The tick
runs inside the frame, so every millisecond the server needs is a millisecond the picture loses.

- **Measured [proven]:** 12 craft (5 clients + 6 bots + the host), later build, laptop that also ran the 5 clients:
  2.4 cores (p50 / p90 2367 / 3328 ms of CPU per second), tick p50 8.3 ms against 5.7 ms dedicated, frame p50 / p90
  19.1 / 21.7 ms against a 60 fps cap. `Physics2D.Simulate` cost 174 ms/s against 27 ms/s on the dedicated server:
  the host also steps the client's cosmetic debris in the same world.
- **What it means [rec]:** at a 60 fps cap the frame has 16.7 ms; tick plus render plus host-only work above that
  drops the frame rate first, long before a dedicated server would spiral. A frame that misses its tick runs two next
  frame, which is longer again. Budget the host for the frame, not for the tick.
- Keep cosmetic bodies out of the world the tick simulates, or make them sleep; see `unity-2d-physics-worlds`.
- Upload is the host's other limit: ~240 KiB/s per guest at 12 craft, ~21 Mbit/s for 11 guests, ~180 KiB/s per guest
  with nobody firing **[proven]**. It scales with the rate like the byte rows above.
- The frame cap: both managers, as above. A host on vSync at 144 Hz renders 144 frames of 50 ticks.

## Relay hop: what it feeds

A Relay guest's round trip runs guest to Relay to host and back; the host's own client has none.

- **Measured [proven]:** 70-72 ms RTT through a same-continent Relay region (`fishnet-unity-relay`). The same guests on
  a direct connection were not measured, so the hop's own share is unknown.
- **Replay depth [proven slope, rec for Relay]:** p50 replay length was 10 ticks with 80 ms added to the round trip
  and 13-14 with 150 ms added (a lab delay on each client): about one more replayed tick per reconcile for each
  20 ms of round trip at 50 Hz. At ~40 reconciles/s and ~1 ms per replayed tick at 12 craft, each 20 ms the hop
  adds costs a guest ~40 ms of CPU per second.
- **Input buffer [rec]:** Relay adds jitter as well as delay. Raise the server buffer only after measuring big
  corrections per minute on a Relay guest; each step costs one tick for everybody on that server.

## Input buffer

`SetMaximumServerReplicates(n)` sets how many inputs the server holds per owner before dropping the oldest; clamped to
2-255, default 15 (`Runtime/Managing/Prediction/PredictionManager.cs`) **[docs]**. The source game runs 2, one server
3 as a trial.

- Measured A/B at 50 Hz with 2 / 3 / 4 **[proven]**: big owner corrections 89-122 / 51 / 41 per minute with 80 ms
  added to the round trip and 244 / 140 / 72 with 150 ms and 2% loss; p50 input-to-run 135 / 148 / 161 ms at 80 ms.
  Each step: ~13 ms of input latency, one more replayed tick per reconcile. Full table:
  [replay-cost.md](../../prediction/fishnet-client-prediction/references/replay-cost.md) in `fishnet-client-prediction`.
- Each step is one tick long: 16.7 ms at 60 Hz, 33 ms at 30 Hz **[rec]**. The same jitter needs more steps at a higher
  rate.
- With `_dropExcessiveReplicates` on, FishNet lowers `_stateInterpolation` to n - 1 when it is larger **[docs]**.

## Client frames against ticks

- A client frame runs zero to several ticks: at 144 fps and 50 Hz most frames run none, at 30 fps each runs one or two
  **[docs]**; 0-3 per frame was seen **[proven]**. The host and the dedicated server tick on `TickDelta`, a client on
  an adjusted delta that tracks the server **[docs]**.
- Sample input once per `Update` into a snapshot the tick consumes, and count presses; several Updates before one tick
  once overwrote a value the tick had not read yet **[proven]**. Details: `fishnet-client-prediction`.
- `PhysicsMode.TimeManager` sets `Physics2D.simulationMode` to `Script`, and then `Rigidbody2D.interpolation` does
  nothing **[docs]**. Unnetworked free bodies stepped by the tick visibly jump; draw them between the last two tick
  poses by `GetTickPercentAsDouble()`, or use a tick smoother on the graphics **[proven]**.
- `_reduceReconcilesWithFramerate` (default on) lets a client below `_minimumClientReconcileFramerate` (50 fps)
  reconcile about four times a second instead of every tick **[docs]**. The source game turned it off. At 60 Hz the
  50 fps threshold sits below the rate.
- Replays raise the physics-simulation events too; skip one-shot work between `OnPreReconcile` and `OnPostReconcile`.

## Physics step and fast bodies [proven, 2D]

- At 50 Hz a 220 u/s round moves 4.4 u per tick past a 1.6 u craft: a step-only overlap misses it. After the step,
  cast the round's shape along the segment it travelled this tick and take the earliest accepted hit, in one function
  the server and the client tick both call (`Physics2D.CircleCast`; `Physics.SphereCast` in 3D).
- Explosions threw craft past 40 u/s and a wreck to 140 u/s (2.8 u per tick): continuous collision on such bodies
  (`CollisionDetectionMode2D.Continuous`; `Rigidbody.collisionDetectionMode` in 3D).
- 60 Hz still moves the round 3.7 u per tick **[rec]**: a higher rate is not the fix for tunnelling, the sweep is.

## Traps

- **Server frames of 1-5 s after one long tick, clients rewind** -> catch-up spiral with tick dropping off -> cut the
  cost per tick, fewer players per box, then a measured tick-dropping guard.
- **A dedicated server uses a full core with two players** -> FishNet set the frame rate to 500 -> `SetFrameRate` on
  the ServerManager, and stop any other script writing `targetFrameRate` on the server.
- **A listen host still runs hundreds of frames a second after setting the client cap** -> the higher of the client
  and server caps wins -> set both.
- **Physics stops in edit mode and offline play after saving the NetworkManager** -> FishNet before 4.7.5 (seen in
  4.7.3) applied the physics mode in `OnValidate`, writing `Physics2D.simulationMode = Script` into the project
  settings; 4.7.5 returns outside play mode -> keep the asset on `Unity` and call `SetPhysicsMode` at session start,
  restoring it at session end.
- **The craft feels different online after a rate change** -> forces and damping tuned per step at the old rate ->
  re-measure the feel; warn when `Time.fixedDeltaTime` differs from `TickDelta`.
- **Rounds pass through targets** -> movement per tick larger than the target -> sweep the travelled segment.
- **The host's frame rate falls as guests join while the tick looks fine** -> server work, guest upload and cosmetic
  physics share the host's frame -> budget the host's frame; keep cosmetic bodies out of the ticked world.

## Cross-references

- `fishnet-time-and-identity` for the clocks the tick drives and why a late joiner needs announced future events.
- `fishnet-dedicated-server` for the frame-rate override in detail, capacity planning and the server's deploy.
- `fishnet-net-lab` for load runs, the per-second record and A/B between builds.

## What this skill does NOT cover

- Prediction code, reconcile size work and replay optimization (`fishnet-client-prediction` and its references).
- Fleet sizing, autoscaling and hosting providers.
- Tick rates other than 50 Hz as measured facts; only arithmetic is given for them.
- Lag-compensated hitscan and its history buffer.

## References

- FishNet documentation:
  - <https://fish-networking.gitbook.io/docs/fishnet-building-blocks/components/managers/time-manager>
  - <https://fish-networking.gitbook.io/docs/guides/features/prediction/configuring-timemanager>
  - <https://fish-networking.gitbook.io/docs/fishnet-building-blocks/components/managers/predictionmanager>
  - <https://fish-networking.gitbook.io/docs/fishnet-building-blocks/components/managers/server-manager>
  - <https://fish-networking.gitbook.io/docs/fishnet-building-blocks/components/managers/clientmanager>
  - <https://fish-networking.gitbook.io/docs/fishnet-building-blocks/components/tick-smoothers/networkticksmoother>
  - <https://fish-networking.gitbook.io/docs/fishnet-building-blocks/components/managers/statisticsmanager>
- Unity documentation (6000.6):
  - <https://docs.unity.com/en-us/engine/6000.6/script-reference/unityengine/time/fixeddeltatime>
  - <https://docs.unity.com/en-us/engine/6000.6/script-reference/unityengine/application/targetframerate>
  - <https://docs.unity.com/en-us/engine/6000.6/script-reference/unityengine/qualitysettings/vsynccount>
  - <https://docs.unity.com/en-us/engine/6000.6/script-reference/unityengine/physics2d/simulationmode>
  - <https://docs.unity.com/en-us/engine/6000.6/script-reference/unityengine/rigidbody2d/interpolation>
  - <https://docs.unity.com/en-us/engine/6000.6/script-reference/unityengine/physics2d/circlecast>
  - <https://docs.unity.com/en-us/engine/6000.6/script-reference/unityengine/collisiondetectionmode2d>
- FishNet source (paths relative to the package root, 4.7.5):
  - `Runtime/Managing/Timing/TimeManager.cs` (`_tickRate`, `SetTickRate`, `_allowTickDropping`, `_maximumFrameTicks`,
    `IncreaseTick`, `UpdateNormalizedDeltaTime`, `SetPhysicsMode`, `InitializePhysicsMode`, `OnValidate`,
    `GetTickPercentAsDouble`, `ChangeAdjustedTickDelta`); `Runtime/Managing/Timing/PhysicsMode.cs`
  - `Runtime/Managing/Prediction/PredictionManager.cs` (`_maximumServerReplicates`, `SetMaximumServerReplicates`,
    `MINIMUM_REPLICATE_QUEUE_SIZE`, `MaximumPastReplicates`, `_dropExcessiveReplicates`, `_stateInterpolation`,
    `_reduceReconcilesWithFramerate`, `_minimumClientReconcileFramerate`, `RedundancyCount`)
  - `Runtime/Managing/NetworkManager.cs` (`MAXIMUM_FRAMERATE`, `UpdateFramerate`);
    `Runtime/Managing/Server/ServerManager.cs` and `Runtime/Managing/Client/ClientManager.cs` (`SetFrameRate`)
- Detailed material: `references/budget-tables.md`.
