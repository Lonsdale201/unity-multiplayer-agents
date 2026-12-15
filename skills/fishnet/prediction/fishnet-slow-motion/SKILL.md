---
name: fishnet-slow-motion
description: >-
  Match-wide slow motion (bullet time) under FishNet client-side prediction: the server decides a window and
  announces it in server ticks ahead of time, every machine reads one speed curve per server tick, the tick stays
  real time while the physics step shrinks, the game steps Physics2D or Physics itself after SetPhysicsTimeScale(0),
  and every clock is sorted into real ticks or world time. Use when adding slow motion, bullet time, a kill
  slowdown or time dilation to a game with [Replicate] and [Reconcile], PredictionRigidbody or
  PredictionRigidbody2D; when code touches Time.timeScale, TimeManager.SetPhysicsTimeScale, Physics2D.Simulate or
  Physics.Simulate in OnPostTick or OnPostReplicateReplay; or when the symptom is: Time.timeScale does not slow the
  network, the owner is corrected at every reconcile during the slowdown, fuses or rounds burst early in slow
  motion, rounds jump back when it starts, clients enter it at different moments, or a NetworkTickSmoother
  graphic lags while it runs.
metadata:
  uma-author: "Soczó Kristóf"
  uma-contact: "https://github.com/Lonsdale201"
  uma-framework: "fishnet"
  uma-version-tested: "FishNet 4.7.5 (free), Unity 6000.6"
  uma-physics: "2d and 3d"
  uma-maturity: "stable"
  uma-last-updated: "2026-12-15"
---

# FishNet slow motion under client-side prediction

Slow the whole match for a few seconds, the same on every machine, in a game where the owner predicts its craft and
FishNet replays inputs on every reconcile. The tick stays real time and only the physics step shrinks; the server
announces the window in server ticks; every clock in the game is sorted into "real ticks" or "world time". Worked
example: a 2D physics dogfight, up to 12 craft, 50 Hz tick, dedicated server or listen host, where a weapon kill
rolls a 15% chance of 4.5 s at 0.35x speed. This skill does not cover a slowdown on one object (a debuff travels in
that object's reconciled state, not as a world event) or pausing a networked match.

Applies to: 2D and 3D. The worked example steps Physics2D (Box2D) in Script simulation mode. For 3D call
`Physics.Simulate` (or `PhysicsScene.Simulate` per physics scene) with the same step; no rule changes.

## When to use this skill

- The user asks for slow motion, bullet time, a slowed kill moment or a time-dilation pickup in a FishNet game.
- The code sets `Time.timeScale` during a networked match, or calls `TimeManager.SetPhysicsTimeScale`,
  `Physics2D.Simulate` / `Physics.Simulate` from `OnPostTick` or `PredictionManager.OnPostReplicateReplay`.
- The symptom is one of: slow motion looks fine offline but the network keeps full speed; the owner's craft is
  corrected at every reconcile while the speed eases in or out; a fuse, lifetime or homing phase ends early in slow
  motion; rounds in flight jump when it starts; one client slows a few ticks after another.

## Where it fits

The technique is about time, not about the craft in the example. Only the dogfight measured it; the other uses below
are recommendations **[rec]**:

- **Shooters and brawlers:** a last-kill or finishing-blow moment that everyone sees at the same speed.
- **Racing and sports:** a photo finish or a goal moment, eased in close to the line.
- **Physics sandboxes and co-op:** a collapse or a big explosion shown at a fraction of the speed to every player.
- **3D games:** the same rules; step `Physics.Simulate` or `PhysicsScene.Simulate` and scale animation and effects
  the way section 5 does.
- **Games without client-side prediction** (a command bus, NetworkTransform only): the server scales its own step
  and the clients interpolate the slowed motion. The announce-ahead and clock-sorting rules still apply; the replay
  parts do not.

## The model

`TimeManager` counts ticks on `Time.unscaledDeltaTime` (`Runtime/Managing/Timing/TimeManager.cs`, 4.7.5), so
`Time.timeScale` never slows ticks, input, prediction or reconcile **[docs]**. Do not slow the tick rate either:
input buffers, round trips, replay windows and tick-keyed ids all count in ticks and would change meaning.

Slow the motion instead **[proven]**:

- Every tick advances the world by `TickDelta x scale(serverTick)`.
- `scale` is a pure function of one announced event and a server tick. The server stepping tick n, the owner
  predicting tick n and a replay of tick n all compute the same step.
- Velocities stay in world units. Only the step shrinks.

## 1. The server decides and announces the window

```csharp
public struct SlowMotionEvent { public ushort Id; public uint Start, End; public float Depth; } // server ticks
public struct SlowMotionAnnounce : IBroadcast { public uint Epoch; public SlowMotionEvent Event; }
```

- Roll on the server only, where the trigger is decided (a kill resolved, a pickup taken). Conditions in order:
  feature on, eligible cause, no event running, cooldown passed, roll. The source game counts a weapon kill and a
  blast that throws a craft into a wall, not a craft flown into a wall **[proven]**.
- Start in the future: `Start = now + lead`. The owner predicts about `RTT + input buffer` ticks ahead of the
  server tick at which the message reaches it, so a lead of that size lets every client learn the window before it
  predicts the first slowed tick **[rec]**. The source game ships a 0.1 s lead (5 ticks at 50 Hz) **[proven]**.
- Ease in and out (smoothstep, 0.3 s each, then hold). No step for the eye, and a client that learns of the window
  a few ticks late has predicted those ticks at almost the right speed; the next reconcile replays them exactly.
  Arithmetic for 0.35x depth: 3 ticks (60 ms) late costs 0.0014 s of world time, about 0.03 u at 20 u/s.
- Send the event on a reliable broadcast with the world epoch. A client accepts it once (by id), keeps the newest
  and the previous one (a replay or a flight timer can still span the old window), and ignores an old epoch.
- Send the running event to a late joiner when it is admitted, if `TimeManager.Tick < End`.
- One at a time. A new event, forced ones included, is refused while one runs **[proven]**.
- Cooldown on real ticks, counted from the previous event's `End`: `now >= last.End + ceil(cooldown / TickDelta)`.

Measured density **[proven]**: one human and five bots, 15% per weapon kill, 4.5 s at 0.35x: 60 windows in 21
minutes, about 21% of play slowed, four of the first six nearly back to back. Waves expand at world speed inside a
window, so pushes landed 1.0-1.7 s after a blast instead of 0.3-0.6 s, and the player reported it as network lag. A
30 s gap caps the rate at about 1.7 windows a minute; play then settled on 20 s. Make the cooldown, length, depth
and chance server settings with clamps (the source: length 1-15 s, depth 0.1-0.9, chance 0-1, cooldown up to 600 s).

## 2. Take the physics step from FishNet

FishNet computes `tickDelta = TickDelta * GetPhysicsTimeScale()` once per frame before its tick loop
(`TimeManager.cs`, 4.7.5) and once before the replay loop (`PredictionManager.cs`, 4.7.5). One value covers every
tick of the frame and every replayed tick, so a per-tick curve cannot go through it: a replay that crosses the ramp
runs with the wrong step and the owner is corrected at every reconcile until the ramp leaves the replay window.

Both loops skip their own simulate when that step is not above zero **[docs]**:

```csharp
// TimeManager.cs (4.7.5)
if (PhysicsMode == PhysicsMode.TimeManager && tickDelta > 0f) { /* pre event, SimulatePhysics, post event */ }
// PredictionManager.cs (4.7.5), inside the replay loop
if (timeManagerPhysics && tickDelta > 0f) { /* the same three calls */ }
```

So hand the step to yourself **[proven]**:

```csharp
TimeManager tm = networkManager.TimeManager;
PredictionManager pm = networkManager.GetComponent<PredictionManager>(); // NetworkManager.PredictionManager is internal
tm.SetPhysicsMode(PhysicsMode.TimeManager);  // sets Physics/Physics2D simulationMode to Script
tm.SetPhysicsTimeScale(0f);                  // FishNet's tick and replay now skip Simulate
tm.OnPreTick += () => WorldClock.Enter(PresentServerTick());
tm.OnPostTick += () => Step((float)tm.TickDelta * WorldClock.ScaleAt(PresentServerTick()));
pm.OnPreReplicateReplay += (client, server) => WorldClock.Enter(server);
pm.OnPostReplicateReplay += (client, server) => Step((float)tm.TickDelta * WorldClock.ScaleAt(server));
pm.OnPostReconcile += (client, server) => { NoteMapping(client, server); WorldClock.Enter(PresentServerTick()); };

void Step(float dt)
{
    if (dt <= 0f) return;
    BeforePhysics(dt);       // your own hook: FishNet's OnPrePhysicsSimulation is not raised now
    Physics2D.Simulate(dt);  // 3D: Physics.Simulate(dt), or PhysicsScene.Simulate(dt) per scene
    AfterPhysics(dt);        // your own hook: FishNet's OnPostPhysicsSimulation is not raised now
}
```

`PresentServerTick` and `NoteMapping` are section 3. The whole component, with the curve, the world clock, the
roll, the broadcast and the picture clock, is `references/SlowMotionSample.cs`.

- Subscribe before the server or client starts. FishNet's order is `OnPreTick`, reconcile (`OnPreReconcile`,
  then per replayed tick `OnPreReplicateReplay`, replicate, physics, `OnPostReplicateReplay`, then
  `OnPostReconcile`), `OnTick`, physics, `OnPostTick`. Your step must be the first `OnPostTick` and
  `OnPostReplicateReplay` handler of any spawned object, because `NetworkObject`'s prediction smoother reads the
  post-physics pose there (`Runtime/Object/NetworkObject/NetworkObject.Prediction.cs`, 4.7.5) **[docs]**.
- Set the physics mode and the scale when the session starts and undo both when it stops. A `PhysicsMode` saved
  in the NetworkManager prefab leaked into offline play and play-mode tests in the source game: nothing
  simulated, a craft hung in the air on its pad **[proven]**.
- Step a cosmetic physics world (debris, ragdolls) on live ticks only, never in a replay.
- Keep a unit test that reads both guard lines from the installed package source. A FishNet update that drops one
  steps the world twice or never.

## 3. Which server tick is "this tick"

| Machine and moment | Server tick to read the curve at |
|---|---|
| Server, live tick | `TimeManager.Tick` |
| Owner client, live tick | `LocalTick + offset`, offset from the last reconcile pair (`serverTick - clientTick`), rounded |
| Client before its first reconcile | `TimeManager.Tick` (the estimate) |
| Any replayed tick | the `serverTick` argument of `OnPreReplicateReplay` / `OnPostReplicateReplay` |

Keep this mapping raw for simulation: announced ticks and replay keys must agree with the server to the tick. The
source game snaps it on a change above 3 ticks and otherwise follows 5% per reconcile. Smooth only the picture's
copy (section 5).

## 4. Sort every clock by what it measures

The source game shipped this split and measured it **[proven]**; reloads, timeouts and heartbeats are added by kind.

| Real ticks (the player's hands and the match) | World time (anything that runs along a moving thing) |
|---|---|
| input, fire cadence, cooldowns, reloads | fuses, arming delays, round and mine lifetimes |
| respawn, the match clock, the slow-motion cooldown | muzzle grace, guidance phases, speed profiles |
| work budgets: AI re-plans, path searches | tether path and reel, a wave front's radius |
| timeouts, network heartbeats, the HUD countdown | the motor's dt and any per-tick integration in the replicate |

- Already slowed by the shorter step: gravity, damping, `ForceMode.Force` / `ForceMode2D.Force` and
  `ForceMode.Acceleration`. Do not slow them twice. Impulses (`ForceMode.Impulse`, `ForceMode.VelocityChange`,
  `ForceMode2D.Impulse`) stay as they are: a momentum change at one instant.
- World seconds between two ticks = real seconds minus the lost time (the integral of `1 - scale`). Outside a
  window the helper must return the real difference to the bit, so normal play is unchanged.
- The client's copies (its predicted round, a fuse picture, the rejection of a predicted blast) ask the same
  helper with the same server ticks, or client and server disagree only in slow motion.
- Map every timer of every weapon before changing any, then test each inside and outside a window.

Getting this wrong is visible. A fuse left on real time burst at a third of its range at 0.35x; the developer
found it in play, the lab did not **[proven]**. A hands-side clock moved to world time stretches cooldowns and
launch gates during the window, and if the client's gate and the server's gate read the curve at different ticks
the server refuses an action the client already predicted: a craft that will not start, a shot that is predicted
and then rejected **[rec]**.

Projectiles: keep a round's age (the index of a server step) on real ticks and slow only the distance flown. The
full method, the three clock-mixing bugs and their measurements are in `references/projectiles-and-timers.md`.

## 5. The picture

- Set `Time.timeScale` every frame to the curve at the picture's server tick. Particles, `Animator` in Normal
  update mode, shader time and `Update` effects then slow with the world; FishNet ticks do not. Everything the
  network presentation does must already run on unscaled time. Keep one writer of `Time.timeScale` in a session.
  HUD and menu effects that must not slow: `ParticleSystem.MainModule.useUnscaledTime`, `AnimatorUpdateMode`
  set to unscaled time, `WaitForSecondsRealtime`.
- On a client, read the picture tick from a monotonic clock that runs on real time, slews to the raw value over
  about 0.25 s, never goes back, and jumps only for a gap above 0.5 s **[proven]**. The raw present tick steps
  whenever the owner mapping moves: measured 7 back-steps of up to 11.4 ticks in a two-editor rig, and the curve
  read on it jumped 0.35 to 0.93 in one frame. With the slewed clock: 0 back-steps, the largest per-frame curve step
  0.26, on the ramp in a 70 ms frame.
- Show the countdown in real seconds. Reset `Time.timeScale` to 1 when the session ends, or the menu runs slowed.
- Audio does not follow `Time.timeScale`; lower `AudioSource.pitch` if the sound should slow **[rec]**.

## 6. Test it

- Unit tests: scale is 1 outside and eases, holds and eases back; lost time equals a numerical integral of
  `1 - scale`; world seconds equal real seconds outside to the bit; the step of tick n is `TickDelta x scale(n)`;
  one event at a time, each learnt once; cooldown; settings clamped; the package guard lines; per weapon, a fuse's
  range is the same inside and outside a window and the client's predicted burst tick equals the server's.
- A forced event: a server command that starts one now with a length and depth, skipping the roll and the cooldown
  but not the one-at-a-time rule. In a lab run, set the chance to 1.
- A continuity audit: record the scale per frame and compare each picture's per-frame displacement with
  `v x dt x scale`. An audit that expects `v x dt` counts every slowed frame as a correction.
- Measured in a two-editor rig, 40 ms, 12 windows: the owner's jumps above 0.5 u were 44.1 per minute inside and
  41.7 outside (the rig's noise), excess p50 0.016 u inside and 0.072 u outside **[proven]**.

## Traps

- **Time.timeScale slows the picture, not the match** -> FishNet ticks on unscaled time -> scale the physics step
  per tick as above; use `Time.timeScale` only for the look.
- **Owner corrected at every reconcile while the speed ramps** -> FishNet's single physics step per frame and per
  replay -> `SetPhysicsTimeScale(0)` and step yourself with the curve at each tick.
- **World stepped twice, or frozen, after a FishNet update** -> a guard line changed -> the source-reading test.
- **NetworkTrigger / NetworkCollision stop reporting** -> `NetworkColliderBase` listens to
  `OnPostPhysicsSimulation`, which FishNet no longer raises at scale 0 (`InvokeOnPhysicsSimulation` is internal)
  -> raise your own contact checks from your step, and verify any FishNet component that subscribes there **[docs]**.
- **NetworkTickSmoother graphics fall behind in slow motion** -> its controller moves on `Time.deltaTime`
  (`TickSmootherController.cs`, `TickSmoothingManager.cs`, 4.7.5) while ticks stay real time -> smooth on unscaled
  time yourself, or test the smoother in a forced window before relying on it **[docs + rec]**.
- **Fuses and lifetimes expire early inside the window** -> real-time flight timers -> world seconds.
- **Rounds jump back when slow motion starts or at birth** -> real age with full-speed ballistics, or world seconds
  added to a real age -> `references/projectiles-and-timers.md`.
- **One client enters a few ticks late** -> lead shorter than RTT plus input buffer -> longer lead, ease-in ramp.
- **Gameplay in `FixedUpdate` or on `Time.deltaTime` slows differently per machine** -> local `Time.timeScale` ->
  move it into the tick.
- **Fire-and-smoke flipbooks stutter in slow motion** -> a 9 fps sheet plays at about 3 fps at 0.35x -> blend
  between sheet frames in the particle shader **[proven cause, rec fix]**.

## Cross-references

- `fishnet-time-and-identity` for the tick domains, the display clock and announced events with epochs.
- `fishnet-client-prediction` for the replicate loop, replay rules and the force queue the scaled step feeds.
- `fishnet-net-lab` for forced-event rigs, recordings and continuity audits.

## What this skill does NOT cover

- Slowing one craft or one area (a local debuff, a time bubble): that is per-object reconciled state.
- Pausing a networked match; a lag-compensated rewind of colliders.
- Audio design for slow motion beyond the pitch note.

## References

- FishNet documentation:
  - TimeManager: <https://fish-networking.gitbook.io/docs/fishnet-building-blocks/components/managers/time-manager>
  - Configuring TimeManager for prediction: <https://fish-networking.gitbook.io/docs/guides/features/prediction/configuring-timemanager>
  - PredictionManager: <https://fish-networking.gitbook.io/docs/fishnet-building-blocks/components/managers/predictionmanager>
  - Broadcasts: <https://fish-networking.gitbook.io/docs/guides/features/network-communication/broadcasts>
  - NetworkTickSmoother: <https://fish-networking.gitbook.io/docs/fishnet-building-blocks/components/tick-smoothers/networkticksmoother>
  - Network colliders: <https://fish-networking.gitbook.io/docs/guides/features/prediction/using-networkcolliders>
- Unity documentation:
  - `Time.timeScale`: <https://docs.unity3d.com/ScriptReference/Time-timeScale.html>
  - `Time.unscaledDeltaTime`: <https://docs.unity3d.com/ScriptReference/Time-unscaledDeltaTime.html>
  - `Physics2D.Simulate`: <https://docs.unity3d.com/ScriptReference/Physics2D.Simulate.html>
  - `Physics.Simulate`: <https://docs.unity3d.com/ScriptReference/Physics.Simulate.html>
  - `PhysicsScene.Simulate`: <https://docs.unity3d.com/ScriptReference/PhysicsScene.Simulate.html>
  - `Physics2D.simulationMode`: <https://docs.unity3d.com/ScriptReference/Physics2D-simulationMode.html>
  - `Physics.simulationMode`: <https://docs.unity3d.com/ScriptReference/Physics-simulationMode.html>
  - `AudioSource.pitch`: <https://docs.unity3d.com/ScriptReference/AudioSource-pitch.html>
  - `ParticleSystem.MainModule.useUnscaledTime`: <https://docs.unity3d.com/ScriptReference/ParticleSystem.MainModule-useUnscaledTime.html>
  - `Animator.updateMode`: <https://docs.unity3d.com/ScriptReference/Animator-updateMode.html>
- FishNet source (4.7.5, paths relative to the package root):
  - `Runtime/Managing/Timing/TimeManager.cs` (`Time.unscaledDeltaTime` tick loop, `GetPhysicsTimeScale`,
    `SetPhysicsTimeScale` clamps to 0 and up, the `tickDelta > 0f` guard, `SetPhysicsMode`, `SimulatePhysics`)
  - `Runtime/Managing/Prediction/PredictionManager.cs` (replay loop, its guard, the event delegates)
  - `Runtime/Object/NetworkObject/NetworkObject.Prediction.cs` (smoother on `OnPostTick` / `OnPostReplicateReplay`)
  - `Runtime/Generated/Component/Prediction/NetworkColliderBase.cs` (`OnPostPhysicsSimulation`)
  - `Runtime/Generated/Component/TickSmoothing/TickSmootherController.cs`, `TickSmoothingManager.cs` (`Time.deltaTime`)
- Detailed material: `references/projectiles-and-timers.md`, `references/SlowMotionSample.cs`.
