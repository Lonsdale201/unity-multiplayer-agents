---
name: unity-2d-physics-worlds
description: >-
  Keeps many cheap cosmetic 2D bodies (debris, scraps, shards) from eating the frame, especially under a rollback
  netcode that re-steps the physics world in every replay, and chooses where they live: the main Physics2D world, a
  second legacy world (LocalPhysicsMode.Physics2D, PhysicsScene2D.Simulate) or a 2D Physics Core world
  (Unity.U2D.Physics, PhysicsWorld; Unity 6000.3+, snapshots 6000.6+). Covers Rigidbody2D cost awake, asleep, masked or unsimulated, the
  per-frame scale write that rebuilds the collider and wakes the body, holding pieces still through replays, the
  sleep timer WakeUp restarts, contact callbacks paid by the receiver (callbackLayers), drawing between ticks in
  SimulationMode2D.Script, CustomCollider2D arena mirrors and measured Core settings. Use for Rigidbody2D cost,
  Physics2D.Simulate, PhysicsScene2D, LocalPhysicsMode, timeToSleep, Physics Core, PhysicsWorld.CreateSnapshot, or
  when debris tanks the frame rate, the reconcile got slow or pieces never sleep.
metadata:
  uma-author: "Soczó Kristóf"
  uma-contact: "https://github.com/Lonsdale201"
  uma-framework: "unity"
  uma-version-tested: "Unity 6000.6 (legacy Physics2D on Box2D v2, 2D Physics Core script API), FishNet 4.7.5 (free)"
  uma-physics: "2d"
  uma-maturity: "stable"
  uma-last-updated: "2026-12-15"
---

# 2D physics worlds and cheap cosmetic bodies (Unity 6.6)

Depends on Unity's 2D physics: the legacy Physics2D components (`Rigidbody2D`, `Collider2D`, Box2D v2 underneath) and
the 2D Physics Core (`Unity.U2D.Physics`, Box2D v3). It gives measured rules for hundreds of cosmetic bodies, the
facts about a second legacy 2D world, and what a Core world costs and saves. Worked example: a 2D physics dogfight
(12 craft, 50 Hz, dedicated server) whose clients step the 2D world themselves about 480 times a second (50 live
ticks plus about 10 replayed ticks per reconcile at about 42 reconciles a second) with about 300 wreck pieces alive.
The pieces were 70% of a reconcile's cost; a per-frame `Transform.localScale` write was most of it. It does not cover
gameplay physics prediction itself.

Applies to: 2D only - relies on Physics2D (Box2D) and 2D Physics Core behaviour. The 3D counterparts
(`LocalPhysicsMode.Physics3D`, `PhysicsScene.Simulate`, `Physics.Simulate` with `SimulationMode.Script`,
`Rigidbody.Sleep`) have the same shapes, but every measurement here is Box2D's and does not carry over to PhysX.

**Unity versions.** Everything here was measured on Unity 6000.6 only. What each API needs, from the versioned
Unity script reference **[docs]**:

| What | Available from | Not available |
|---|---|---|
| A second legacy 2D world (`LocalPhysicsMode.Physics2D`, `PhysicsScene2D.Simulate`) | every Unity 6 release (6000.0) and older | |
| 2D Physics Core script API (`PhysicsWorld`, a second simulation without GameObjects) | 6000.3 as `UnityEngine.LowLevelPhysics2D`; 6000.5 renamed to `Unity.U2D.Physics` | 6000.0 - 6000.2 |
| `PhysicsWorld.CreateSnapshot` / `ApplySnapshot` | 6000.6 | 6000.3 - 6000.5 |
| Core GameObject components (package `com.unity.2d.physics`) | announced for 6000.7 **[rec]** | 6000.6 and older |

The worked example's debris runs in a second simulation: a Core `PhysicsWorld` it steps itself, with the arena
mirrored into it as static shapes and no snapshots. Written against `Unity.U2D.Physics`, that code needs 6000.5 or
later; on 6000.3 - 6000.4 it needs the old namespace (not tried). On 6000.0 - 6000.2 the only option is the legacy
second world.

Evidence marks: **[proven]** built, measured and in use in a game, **[experimental]** built but not
fully validated, **[docs]** Unity documentation or the FishNet
4.7.5 source, **[rec]** recommendation not yet measured.

## When to use this skill

- Debris, shards or scraps with `Rigidbody2D` cost frames, or the netcode's reconcile got slow after adding them.
- A census shows pieces that never fall asleep.
- Considering `LocalPhysicsMode.Physics2D`, `PhysicsScene2D.Simulate` or a separate world for cosmetic bodies.
- Considering the 2D Physics Core (`PhysicsWorld`, `CreateSnapshot` / `ApplySnapshot`) for debris or rollback.

## Why replays multiply the cost

A rollback netcode that re-steps physics replays every body in the stepped world, cosmetic or not. FishNet's
`PredictionManager` with `PhysicsMode.TimeManager` calls `Physics2D.SyncTransforms()` at the start of each reconcile,
then `Physics2D.Simulate` (and `Physics.Simulate`) for every replayed tick, on the default world only **[docs]**,
`Runtime/Managing/Prediction/PredictionManager.cs` and `Runtime/Managing/Timing/TimeManager.cs` (`SimulatePhysics`),
4.7.5. A game that steps physics itself during replays has the same multiplier. Even a sleeping legacy body costs
about 0.1 us a step, paid again in each of the ~420 replayed steps a second of the worked example; an awake one pays
its full simulation each time and, since cosmetic bodies are not rolled back, moves further with every replay.

## Measure before moving anything [proven]

- **In one run, half and half.** Give half the clients a lab switch (pieces off, or the old behaviour) and compare
  the groups. On a saturated lab PC a per-second correlation lies: more debris also means fewer craft alive, and the
  frame budget is already spent. Two wrong conclusions were drawn that way before the A/B settled it.
- **Profiler markers per phase**: live step vs replayed step (`ProfilerMarker` around the step with a replay flag),
  the netcode's reconcile phases, your game code per section. Record them with `ProfilerRecorder`;
  `ProfilerRecorderHandle.GetAvailable` lists only markers that already exist, so rescan for lazily created ones.
- **A body census once a second**: bodies per layer and state (awake, asleep, kinematic, off, static) with shape
  counts. Asleep in the census does not mean asleep inside the reconcile (rule 1).

## Rules for cosmetic bodies (legacy Rigidbody2D) [proven]

1. **Never write a body's own Transform scale per frame.** A shrink or dissolve that sets `transform.localScale` on
   the Rigidbody2D's GameObject makes the next transform sync rebuild the collider AND wake the body. Probe, 300
   sleeping bodies with a `PolygonCollider2D`: a new scale = 5.2 ms in one `Physics2D.SyncTransforms` and all 300
   awake; the same value again = 0.01 ms, none awake; a collider-less child scaled instead = 0.02 ms, none awake. In a
   netcode client the sync at each reconcile woke the pieces the reconcile had just put to sleep, so every replayed
   tick simulated them. Shrink the PICTURE:

   ```csharp
   // WRONG: rebuilds the collider and wakes the body at the next sync
   transform.localScale = Vector3.one * s;

   // RIGHT: scale the visual children about the body's origin; the body never changes
   void ScalePicture(float s)
   {
       for (int i = 0; i < _parts.Length; i++)
       {
           _parts[i].localPosition = _restPosition[i] * s;
           _parts[i].localScale = _restScale[i] * s;
       }
   }
   ```

   A child `ParticleSystem` with `scalingMode = Local` never saw the parent's scale: keep its size, move only its
   position. In-run A/B after the fix: reconcile 10.7 -> 4.3 ms, replayed step 0.56 -> 0.15 ms per tick, all 2D
   physics ~412 -> ~141 ms a second, 42 -> 56 fps.
2. **Hold pieces still through replays by sleeping them, not with `simulated = false`.** Toggling `simulated` takes
   every collider out of the broadphase and puts it back (325 pieces: 1.2 + 1.7 ms per pause and resume, against
   0.34 + 1.2 ms asleep). Box2D zeroes a sleeping body's velocity: keep the linear and angular velocity and hand them
   back on wake. Leave already-resting bodies alone.
3. **Script mode has no Rigidbody2D interpolation.** With `SimulationMode2D.Script` the transform is the body's pose
   and a frame without a step does not move it. Draw between the last two live steps by moving the body's children,
   never the body (Physics2D would read that back as a teleport).
4. **A layer mask is not a pause.** `Physics2D.Simulate(step, layers)` leaves excluded bodies still with their
   velocity, but costs more than sleeping them (350 pieces: 0.14 ms per step masked, 0.06 asleep, 0.45 awake).
   `Physics2D.simulationLayers` applies only in the automatic modes; in Script mode pass the mask to `Simulate`
   **[docs]**.
5. **Keep them off each other and off gameplay bodies.** Debris-on-debris off in the layer collision matrix (global);
   gameplay bodies ignored per collider pair. `Physics2D.IgnoreCollision` is forgotten when a collider is deactivated,
   so redo it after a pool reuse. A cosmetic piece that can shove a networked body is a correction nobody predicted.
6. **One particle system for all of them.** A per-piece ash or smoke system is dozens of systems and draws. One
   world-space system on no piece, fed with `ParticleSystem.Emit(EmitParams, 1)`, lets a piece end the moment it is
   gone while its flakes still fall.
7. **Look for the transform write before blaming the world.** Anything that moves, scales or re-parents a body's own
   transform every frame does what rule 1 describes. Effects belong on children.
8. **`WakeUp` restarts the sleep timer: a body woken more often than `Physics2D.timeToSleep` never sleeps.** Rule 2's
   pause and resume woke each awake piece at every reconcile (~42 a second), so the 0.5 s timer never ran out and the
   census showed 327 of 327 pieces awake, including those lying still. Keep the piece's own rest time over LIVE ticks
   only and put it to sleep yourself, as Box2D does offline:

   ```csharp
   void NoteRest(float dt)   // after each LIVE step, never in a replay
   {
       if (_paused || !_body.IsAwake() || _body.sleepMode == RigidbodySleepMode2D.NeverSleep) { _rest = 0f; return; }
       float lin = Physics2D.linearSleepTolerance;
       bool still = _body.linearVelocity.sqrMagnitude < lin * lin
                 && Mathf.Abs(_body.angularVelocity) < Physics2D.angularSleepTolerance;
       _rest = still ? _rest + dt : 0f;
       if (_rest >= Physics2D.timeToSleep) { _body.Sleep(); _rest = 0f; }
   }
   ```

   Measured: awake 308 -> 265 of 308 (the rest were still falling), live step 1.38 -> 1.15 ms per tick. A test must
   interleave the pause and resume with the steps, or it passes either way.
9. **Contact callbacks cost on the RECEIVER's side; mute them there.** An arena surface with `OnCollisionEnter2D` /
   `OnCollisionStay2D` is called for every awake piece touching it, every step, even if it returns at once. Probe, 300
   pieces on a floor: settling step 0.35 -> 0.17 ms when the floor's `Collider2D.callbackLayers` drops the debris
   layer; muting the pieces' own `callbackLayers` changed nothing. Clear the bit on every receiving collider, including
   colliders created later:
   `col.callbackLayers = col.callbackLayers & ~(1 << debrisLayer);`. In the game: `SendContactCallbacks`
   18.6 -> 8.9 ms a second per client.
10. **A piece near the arena costs even when it touches nothing.** Box2D keeps a contact, and computes its manifold
    every step, for every pair whose fattened AABBs overlap. 55 pieces beside the arena: 0.100 ms per step; moved into
    empty space: 0.038; with the arena's layer ignored: 0.043. Compound statics (a polygon decomposed into 38 convex
    shapes, a carved object built of rows) are the expensive neighbours.

Rules 1, 8 and 9 together, in-run A/B (12 craft, 5 clients + 7 bots, 120 s): reconcile 11.29 -> 5.05 ms, live step
1.81 -> 0.97 ms per tick, replayed step 0.568 -> 0.175 ms per tick, 37.6 -> 53.4 fps.

## Where the debris lives

Do the cheap rules first, measure again, then move the bodies only if the replayed share still matters.

- **A second legacy world** (`LocalPhysicsMode.Physics2D`) removes the pieces from replays and from the netcode's
  `Physics2D.SyncTransforms`, nothing else: their live simulation costs the same in any world. After the rules above
  that was at most ~35-45 ms a second of ~141 in the worked example, not worth the scene handling, the extra step and
  the lost explosion push. Facts and traps: `references/legacy-local-world.md`.
- **A 2D Physics Core world**, stepped on live ticks only, never replayed, with no physics components on the pieces'
  GameObjects. Built and A/B measured against the legacy pieces with all rules applied (12 craft, 5 clients + 7 bots,
  120 s): reconcile 5.01 -> 3.83 ms, replayed physics step 0.178 -> 0.088 ms per tick, live step 1.114 -> 0.641 ms per
  tick, 50.2 -> 55.9 fps. It only wins lean (no continuous collision against statics, callbacks off, one worker) and
  without per-body GameObject writes. Settings, the arena mirror and API traps: `references/physics-core-2d.md`.

## Traps

- **Pieces asleep in the census, still expensive in replays** -> a per-frame scale or transform write wakes them at
  the reconcile's `SyncTransforms` -> move the write to collider-less children (rule 1).
- **327 of 327 pieces awake, also those lying still** -> a pause/resume `WakeUp` every reconcile restarts the sleep
  timer -> own rest timer on live ticks (rule 8).
- **Falling pieces fall faster on clients than offline** -> a woken piece is simulated again in every replayed tick ->
  keep it asleep through replays (rules 1 and 2).
- **`OnCollisionStay2D` on the floor shows in the profiler with nothing to do** -> the receiver pays per contact ->
  `callbackLayers` on the receiver (rule 9).
- **An explosion stopped pushing the debris** -> the pieces moved to another world and the blast used a static
  `Physics2D` query -> query that world (`PhysicsScene2D.OverlapCircle`, or the Core world's own queries).
- **A Core world's snapshot used for every reconcile** -> `ApplySnapshot` validates and processes the whole image and
  Unity says it is not meant for high frequency **[docs]** -> measure it at your reconcile rate before building
  rollback on it.

## Cross-references

- `fishnet-client-prediction` for the reconcile and replay these bodies are kept out of.
- `fishnet-net-lab` for running the half-and-half A/B and reading recorder markers.

## What this skill does NOT cover

- Predicting gameplay bodies (`PredictionRigidbody2D`, pushes, reconcile state).
- 3D physics cost (PhysX): resting 3D bodies, kinematic movers and PhysX roles are in `unity-3d-physics-worlds`.
- Rendering cost of the pieces beyond the transform writes.

## References

- Unity documentation (6000.6):
  - Physics2D.Simulate: https://docs.unity.com/en-us/engine/6000.6/script-reference/unityengine/physics2d/simulate.md
  - Physics2D.simulationLayers: https://docs.unity.com/en-us/engine/6000.6/script-reference/unityengine/physics2d/simulationlayers.md
  - Physics2D.SyncTransforms: https://docs.unity.com/en-us/engine/6000.6/script-reference/unityengine/physics2d/synctransforms.md
  - Physics2D.timeToSleep: https://docs.unity.com/en-us/engine/6000.6/script-reference/unityengine/physics2d/timetosleep.md
  - Rigidbody2D.Sleep: https://docs.unity.com/en-us/engine/6000.6/script-reference/unityengine/rigidbody2d/sleep.md
  - Rigidbody2D.simulated: https://docs.unity.com/en-us/engine/6000.6/script-reference/unityengine/rigidbody2d/simulated.md
  - Collider2D.callbackLayers: https://docs.unity.com/en-us/engine/6000.6/script-reference/unityengine/collider2d/callbacklayers.md
  - SimulationMode2D: https://docs.unity.com/en-us/engine/6000.6/script-reference/unityengine/simulationmode2d.md
  - ParticleSystem.Emit: https://docs.unity.com/en-us/engine/6000.6/script-reference/unityengine/particlesystem/emit.md
  - PhysicsScene.Simulate (3D): https://docs.unity.com/en-us/engine/6000.6/script-reference/unityengine/physicsscene/simulate.md
- FishNet source (4.7.5): `Runtime/Managing/Prediction/PredictionManager.cs` (reconcile `SyncTransforms`, replay
  loop), `Runtime/Managing/Timing/TimeManager.cs` (`SimulatePhysics`, `PhysicsMode`).
- Detailed material: `references/legacy-local-world.md`, `references/physics-core-2d.md`.
