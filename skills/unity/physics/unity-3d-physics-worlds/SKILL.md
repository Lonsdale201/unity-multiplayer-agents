---
name: unity-3d-physics-worlds
description: >-
  Keeps thousands of resting 3D bodies cheap and moves carried, pushed or driven objects without forces in a PhysX
  game whose shared physics runs on the server only. Covers a local physics scene (LocalPhysicsMode.Physics3D,
  PhysicsScene.Simulate) whose resting pieces are colliders without a Rigidbody, settling a heap at once with a step
  cap, kinematic vs static cost; a kinematic collide-and-slide with OverlapBox and Physics.ComputePenetration for
  carts, hand trucks, pallet jacks and forklift-like vehicles (thin-wall tunnelling, speed lost along walls, stuck on
  what it touches); IgnoreCollision with a CharacterController; isKinematic on clients and per-object checks that cost
  a hundred times more on guests; SimulationMode.Script and what FishNet's PhysicsMode and replay do to the default 3D
  scene. Use for Rigidbody cost, PhysicsScene, ComputePenetration, collide and slide, a vehicle that sticks to or
  tunnels through walls, a pick-up hitch, or a host that runs fine while guests stutter.
metadata:
  uma-author: "Soczó Kristóf"
  uma-contact: "https://github.com/Lonsdale201"
  uma-framework: "unity"
  uma-version-tested: "Unity 6000.6 (PhysX), FishNet 4.7.3 (free); FishNet source checked at 4.7.3 and 4.7.5"
  uma-physics: "3d"
  uma-maturity: "stable"
  uma-last-updated: "2026-12-15"
---

# 3D physics worlds: resting bodies, kinematic movers and PhysX in a networked game (Unity 6.6)

Depends on Unity's 3D physics (PhysX: `Rigidbody`, `Collider`, `PhysicsScene`). It gives measured rules for thousands
of resting 3D pieces in a separate physics scene, a kinematic collide-and-slide for carried, pushed and driven objects,
what shared physics costs on each role of a multiplayer game, and how a 3D world is stepped, by your code or by FishNet.
Worked example: a 4-player co-op simulation (listen host over Unity Relay, server-checked commands, hundreds of NPCs)
with about 4,300 carriable crates, up to about 7,500 loose pieces resting in crates, pushed carts, a hand truck, a
pallet jack and a forklift-like vehicle. PhysX runs in `FixedUpdate` at 50 Hz; shared bodies are simulated on the
host only. It does not cover predicting a physics avatar (`PredictionRigidbody`).

Applies to: 3D only - relies on PhysX behaviour. The 2D counterparts (a second legacy 2D world, the 2D Physics Core,
debris under rollback) are in `unity-2d-physics-worlds`. No Box2D number there carries over here, and no PhysX number
here carries over to 2D.

**Unity versions.** Everything here was run on Unity 6000.6 only. From the versioned script reference **[docs]**:

| What | Available from | Note |
|---|---|---|
| `LocalPhysicsMode.Physics3D`, `PhysicsScene.Simulate`, `Physics.simulationMode` (`FixedUpdate`, `Update`, `Script`), `Physics.ComputePenetration`, `Rigidbody.linearVelocity` / `linearDamping`, `PhysicsMaterial` | 6000.0 | every Unity 6 release |
| `Physics.BakeMesh(EntityId, bool)` | 6000.3 | 6000.0 - 6000.2 take the mesh's int instance id; the int overload is marked removed from 6000.5 |
| `FindObjectsByType<T>()` without arguments | 6000.5 | older releases pass a `FindObjectsSortMode` |

Evidence marks: **[proven]** built, measured and in use in the co-op game, **[experimental]** built and in use but
measured only in editor probes or automated runs, or with a known open problem, **[docs]** Unity documentation or the
FishNet 4.7.5 source (file named), **[rec]** a recommendation not built or measured.

## When to use this skill

- Hundreds or thousands of 3D pieces that mostly rest (items in containers, rubble, loot piles) cost frames, or taking
  one out causes a hitch.
- Considering `LocalPhysicsMode.Physics3D`, `PhysicsScene.Simulate` or `SimulationMode.Script`.
- A carried, pushed or driven object must stop at walls and slide along them without forces, and it sticks, stops
  dead, tunnels through a thin wall or crawls along a wall.
- `Physics.ComputePenetration`, `Physics.OverlapBox`, `Physics.IgnoreCollision` with a `CharacterController`.
- The host runs fine and the guests stutter, or a shared body rests in different places on different machines.
- Choosing FishNet's `PhysicsMode` for a 3D game, or Project Settings' simulation mode keeps changing at runtime.

## What a 3D body costs [proven]

Probe in the editor (Unity 6000.6): a preview scene with 7,500 resting convex hulls and one falling piece, 21 steps,
ms per `PhysicsScene.Simulate` step:

| Resting pieces as | ms per step |
|---|---|
| kinematic `Rigidbody` | 0.58 |
| kinematic `Rigidbody`, `Sleep()` called | 0.60 |
| **collider only, no `Rigidbody`** | **0.049** |
| one container's 150 pieces in a world of their own (kinematic) | 0.040 |

- **A kinematic body is paid for at every step, asleep or not.** `Sleep()` did not lower it. A collider without a
  body costs close to nothing per step, so a world of resting things costs what moves in it only if the resting things
  have no body.
- 100 standing carts in view, each with a kinematic body and its script: neither cost anything measurable; the cost
  was all drawing.
- Not measured: the main world's ~4,300 crate bodies, most kinematic. At the probe's rate (about 0.08 microseconds
  per kinematic body per step) that is about 0.3 ms a step **[rec]**: measure before making stored things bodiless.

## Resting pieces in a side world [proven]

Crates of loose pieces settle where the pieces fall: each piece let go over the heap rolls until it rests and the next
lands on it. They live in a local 3D physics scene, apart from the main world (players, aim and crates never meet it).

1. **One side world for all containers**, made lazily and checked before use: `SceneManager.CreateScene(name, new
   CreateSceneParameters(LocalPhysicsMode.Physics3D))`, then `scene.GetPhysicsScene()`. At edit time the game used
   `EditorSceneManager.NewPreviewScene()` so levels built in the editor settle too. A local scene is never stepped for
   you **[docs]**: call `PhysicsScene.Simulate(step)`.
2. **Each container gets its own slot** in that world (the game: 5 m apart, so heaps never touch), with a floor and
   walls of plain `BoxCollider`s, in the container's own local frame. The drawn piece in the main world and its
   stand-in are mapped through that frame, never through world positions.
3. **A resting stand-in is a collider without a body.** Add a `Rigidbody` only while it falls, remove it with
   `DestroyImmediate` when it rests: `Destroy` waits until after the current Update loop **[docs]**, and a settle loop
   runs more steps in the same frame. In the game, a take cost 6-17 ms on the host with 7,465 kinematic pieces in the
   largest level; with colliders only, 1.1-3.7 ms. The falling pieces took the same number of steps either way.

```csharp
// A stand-in in the side world: collider only at rest, a body only while it falls
static Rigidbody StartFalling(GameObject standIn, float angularDamping)
{
    if (standIn.TryGetComponent(out Rigidbody body)) { body.WakeUp(); return body; }
    body = standIn.AddComponent<Rigidbody>();
    body.mass = 1f; body.linearDamping = 0.1f; body.angularDamping = angularDamping;
    body.collisionDetectionMode = CollisionDetectionMode.Discrete;
    return body;
}

static void Rest(GameObject standIn)
{
    if (standIn.TryGetComponent(out Rigidbody body)) Object.DestroyImmediate(body); // not Destroy: see rule 3
}
```

Shapes, drop placement, walls for tilted containers, edit-time worlds and late joiners: `references/resting-bodies.md`.

## Settling at once

- **Settle in one call, with a fixed step, not over frames [proven].** A drop or a take runs
  `PhysicsScene.Simulate(0.02f)` in a loop until every falling piece sleeps or hits its step cap. Where a piece lies is
  game state (the next one lands on it, the top one is taken first), and frame timing differs between machines.
- **A rest takes at least 21 steps [proven].** The loop waited for PhysX to put the body to sleep: about 0.4 s of
  simulated time, 20 steps of 0.02 s. Count on it when budgeting a take.
- **Cap the steps, the same cap on every machine [proven].** A piece rolling on in a tilted container never slept and
  ran to the 300-step cap: 30 ms a take. After a take the woken pieces get at most 60 steps (1.2 s simulated).
- **Wake only what leaned on the removed piece [proven]:** the pieces in a small cube round it, minus the lowest.
- **Remove many at once with one settle [proven].** One settle per removed piece (about 8 ms each) froze the game for
  5.5 s when 2,607 spoiled pieces were removed in one game hour.
- **Bake capacity trials in the editor [proven].** "How many fit" was found by a trial fill until the heap rose half
  a piece over the rim; in play that was too slow and not reliably the same, so it is baked per piece type and size.
- **Every machine runs the same settle [experimental].** The game treats the result as identical on all machines and
  gives late joiners the exact poses in the snapshot (restored as resting colliders, never simulated). Piece poses
  were never compared between live machines. Unity calls a fixed step "more deterministic", not identical **[docs]**.

## Bodies in the main world [proven]

- A crate is a dynamic body only while it lies loose. In hands, on a carrier, on a shelf or in storage it is
  kinematic; in hands its colliders are also off and interpolation is off (interpolated, it trailed behind the view).
- Put down or thrown: set the pose on the transform AND the body, call `Physics.SyncTransforms()` before any query in
  the same frame **[docs]** (the game runs with `autoSyncTransforms` off), re-enable the colliders, and ignore the
  carrier's own `CharacterController` for 0.5 s.
- A `CharacterController` rode up onto some low crates and not others (its lower curve is above a low edge). The game
  keeps it off them by constraining its motion against their footprints, and ignores collisions with the ones it may
  kick (`Physics.IgnoreCollision`); the controller's own step and slope handling no longer decides.

Kicks, shoves and stepping over by weight, and the put-down details: `references/resting-bodies.md`.

## Kinematic collide-and-slide for carried, pushed and driven objects [experimental]

Carts, trolleys, a hand truck, a pallet jack and a forklift-like vehicle move kinematically (no wheels, no forces: they
never tip or bounce). Each step is tested before it is taken; a step that would run into something is not thrown away:
it is pushed out of what it met, flat on the floor, and keeps the rest of its way. Built and in use for every carrier
and vehicle; measured in editor probes and automated co-op drive runs.

1. **Test a pose, not a sweep.** `Physics.OverlapBox` with the object's own boxes (deck up to the load's top, mast,
   each fork blade) at the wanted pose. Skip its own children, its operator, triggers and loose dynamic bodies.
   Return what it met AND which of its boxes met it.
2. **What it touches where it stands does not stop it**, or it never moves again once pushed against something. Only
   a new contact, or going deeper into an old one, stops it.
3. **Push out along the flat way out** (`Physics.ComputePenetration` with a probe box sized like the box that met;
   drop the vertical part; ignore a way out that is mostly up or down). Up to 4 push-outs (a corner is two walls), a
   4 mm skin, never further from the start than 1.5 times the step.
4. **"Deeper" compares the way out too.** `ComputePenetration` gives the least way out **[docs]**: past the middle of
   a thin wall that is the far side, and the depth shrinks again. Depth alone let a 12 cm step through a thin wall.
   Refuse a push-out that points along the step; count a reversed way out as going through.
5. **Head on, guide by a little:** the least sideways shift (up to 8 cm) or the least turn (up to 1 degree a step)
   that frees the step. That is also what slides a fork's tip off a block's corner into a pallet's opening.
6. **No slide frees it:** halve along the step (6 times) to the furthest free pose, else stay.
7. **Lose speed as a rub, never by multiplying.**

```csharp
// lost: the share of the step that went into what it met (0 along a wall, 1 head on)
// WRONG: compounds every frame, 0.5 m/s along a wall instead of 2.4
speed *= 1f - lost;
// RIGHT: a rub proportional to the loss
speed = Mathf.MoveTowards(speed, 0f, lost * brake * 0.5f * Time.deltaTime);

// "Deeper into something it already touched": 3 mm further in, or the way out turned round (through it)
static bool Deeper(float depthWas, Vector3 wayWas, float depthNow, Vector3 wayNow) =>
    depthNow > depthWas + 0.003f
    || (depthWas > 0.002f && depthNow > 0.002f && Vector3.Dot(wayWas, wayNow) < 0f);
```

Measured in probes: a pallet truck's forks enter a pallet's short end at up to 8 degrees and 5 cm off and straighten to
2 degrees, and stop at 12; a forklift straightens from 12 to 4.7 degrees; both slide along a wall met at 30 degrees at
their top speeds (2.4 and 3.0 m/s). The full resolver, the carts and the player who pushes them, vehicles pushing loose
crates and pallets, and how to test it: `references/collide-and-slide.md`.

## Physics in a multiplayer game

The server simulates shared bodies; clients make them kinematic and show the server's poses (unreliable batches while
they move, a reliable settle when they rest). That model is `fishnet-coop-command-bus` (patterns 6 and 7). What PhysX
adds to it:

1. **`isKinematic` means something different on every role [proven].** On the host a held crate is kinematic and a
   loose one is not; on a guest every shared body is kinematic. A per-object "is this crate loose?" check that skipped
   kinematic bodies early on the host sent all 4,330 crates down the slow path on guests (each asked every holder).
   Co-op over Relay, a check every 0.25 s: 0.2-4.5 ms per frame on the host, 20-110 ms (up to 136) on every
   guest. Keep "loose / held / stored" in your own state, never in `isKinematic`.
2. **Gather once per pass, not once per object.** Putting what the walkers hold into sets once per check, then one
   pass over the crates, had already taken that check from 5 to 0.35 ms a frame (4,330 crates, about 50 walkers)
   **[proven]**. The guest fix does the
   same for the holders (each reports what it holds into one set per pass) and caches "is it stored" until the crate's
   parent changes; it is built, its guest measurement still open **[experimental]**.
3. **Another player's copy has no body on your machine [proven].** Remote players' `CharacterController`s are
   disabled, so a physics overlap does not find them. "Is someone standing there?" (unloading a hand truck, pushing
   a pallet, a door) asks a registry of walkers by position.
4. **Push and kick on the host, from every walker's position [proven].** The host applies kicks and shoves from where
   each walker is (a guest's copy has no body there); the walker's speed is measured per frame from its transform, and
   over 8 m/s is a teleport that kicks nothing (a leaving guest's copy once swept a crate away). Ignore pairs, walls and
   NPC obstacles are computed on every machine from the same data. Co-op run: a guest kicked, shoved and stepped over
   crates, and all three lay in the same place on both machines.
5. **A guest pushing a host-simulated body feels the round trip [proven].** A guest's machine holds them at the press
   depth (10 cm) until the host's crate moves; they shove at about 1 m/s.
6. **A carried, pushed or driven object is resolved on its operator's machine [proven]**, against that machine's copy
   of the world, and its pose is streamed (`fishnet-coop-command-bus`, pattern 7). Nobody else runs its collisions.
7. **Profile every role [proven]**: server, host, guest, late joiner. A check that is cheap where physics runs can be
   the most expensive thing where it does not (`unity-measurement-method`).
8. **Contact callbacks were not measured on PhysX [rec].** The co-op game has one `OnCollisionEnter`. On Box2D the
   receiver pays per contact (`unity-2d-physics-worlds`, rule 9); measure PhysX callbacks in each role before relying
   on many of them.

## Stepping a 3D world, and what FishNet does to it [docs]

- `Physics.simulationMode`: `FixedUpdate` (default), `Update`, or `Script` (you call `Physics.Simulate`). A local
  scene cannot auto-simulate: step it with its own `PhysicsScene.Simulate`, whatever the mode.
- Pass a fixed step: frame-dependent steps are less deterministic, and steps over 0.03 s likely inaccurate.
- FishNet's `TimeManager` writes the global mode when the `NetworkManager` initialises (`SetInitialValues`, and again
  from `OnValidate` in play mode), `Runtime/Managing/Timing/TimeManager.cs` (4.7.5):

| `PhysicsMode` | `Physics.simulationMode` | Who steps the default 3D scene |
|---|---|---|
| `Unity` (default) | `FixedUpdate` | Unity, every `FixedUpdate`. A `Script` mode set in Project Settings is overwritten. |
| `TimeManager` | `Script`, and `Time.fixedDeltaTime = TickDelta` | FishNet: `Physics.Simulate(TickDelta x physics time scale)` after `OnTick`, and once per replayed tick in a reconcile |
| `Disabled` | `Script` | nobody: FishNet never calls `Simulate`, you must |

- **With `PhysicsMode.TimeManager`, a reconcile re-steps the whole default 3D scene.** `PredictionManager` calls
  `Physics.SyncTransforms()` (and the 2D one), then `TimeManager.SimulatePhysics` per replayed tick: `Physics.Simulate`
  AND `Physics2D.Simulate` (`Runtime/Managing/Prediction/PredictionManager.cs`, 4.7.5). Every resting body in the
  default scene is paid again per replayed tick; local scenes are not touched. In the other two modes a replay steps
  no physics. Not measured on PhysX **[rec]**: keep
  resting bodies out of the default scene, or bodiless, before predicting in a 3D game.
- The worked example left `PhysicsMode` at `Unity`: a command-bus game predicts nothing, so PhysX runs in
  `FixedUpdate` on the host and the side world is stepped by its own code **[proven]**.

## Traps

- **A take or pick-up hitches 6-17 ms with nothing visibly moving** -> every resting piece is a kinematic body, paid
  at every step of the settle -> colliders without a body at rest, a body only while falling.
- **The settle sometimes takes 30 ms or more** -> a piece rolls in a tilted container and never sleeps -> a step cap,
  the same on every machine.
- **Host smooth, guests at 100 ms a frame** -> a per-object early-out on `isKinematic` only the host takes -> game
  state in your own fields, gather per pass, profile every role.
- **"Nobody is standing there", yet another player is** -> a physics overlap cannot see a remote player's disabled
  controller -> ask the walkers' positions.
- **A vehicle goes through a thin wall when fast** -> the depth rule saw the least way out flip to the far side ->
  compare the way out's direction, refuse a push-out along the step.
- **Along a wall the vehicle crawls (0.5 instead of 2.4 m/s)** -> speed multiplied by `1 - lost` every frame ->
  `MoveTowards` by `lost x brake`.
- **A vehicle pushed against a cart never moves again** -> what it already touches blocks it -> exclude what it
  touches where it stands, unless it goes deeper.
- **After letting go of a cart the player stands on top of it** -> collisions with an overlapping controller were
  re-enabled at once -> keep the pair ignored until the capsule is 5 cm clear; no collider on the handle.
- **The player walks into a cart's handle just after taking it from its stand** -> the ignore pairs were set (for
  enabled colliders only) before the cart's colliders came back on -> set the ignore pairs after enabling colliders.
- **Project Settings say `Script`, physics still runs in `FixedUpdate`** -> FishNet's `PhysicsMode.Unity` rewrote it
  -> pick `PhysicsMode.Disabled` or `TimeManager` in the `TimeManager`, or set the mode after it initialises.
- **"Slides along a wall" passes, the vehicle still tunnels in the game** -> the test wall was shorter than the slide
  and the vehicle went round its end -> a test wall longer than any slide (the game's: 40 m).

## Cross-references

- `unity-2d-physics-worlds` for the 2D counterparts and the scene-handling facts of a second world.
- `fishnet-coop-command-bus` for server-only physics, pose streams and settles, and driven poses.
- `unity-measurement-method` for profiling every role and reading the numbers.

## What this skill does NOT cover

- Predicting a physics avatar with `PredictionRigidbody` (`fishnet-client-prediction`).
- Wheel colliders, joints, ragdolls, cloth; vehicle and chase cameras.
- Bit-exact physics across machines.

## References

- Unity documentation (6000.6):
  - PhysicsScene.Simulate: https://docs.unity.com/en-us/engine/6000.6/script-reference/unityengine/physicsscene/simulate.md
  - Physics.Simulate: https://docs.unity.com/en-us/engine/6000.6/script-reference/unityengine/physics/simulate.md
  - Physics.simulationMode: https://docs.unity.com/en-us/engine/6000.6/script-reference/unityengine/physics/simulationmode.md
  - SimulationMode: https://docs.unity.com/en-us/engine/6000.6/script-reference/unityengine/simulationmode.md
  - LocalPhysicsMode: https://docs.unity.com/en-us/engine/6000.6/script-reference/unityengine/scenemanagement/localphysicsmode.md
  - Multi-scene physics: https://docs.unity.com/en-us/engine/6000.6/manual/physics-section/physics-overview/physics-multi-scene.md
  - Physics.ComputePenetration: https://docs.unity.com/en-us/engine/6000.6/script-reference/unityengine/physics/computepenetration.md
  - Physics.SyncTransforms: https://docs.unity.com/en-us/engine/6000.6/script-reference/unityengine/physics/synctransforms.md
  - Physics.IgnoreCollision: https://docs.unity.com/en-us/engine/6000.6/script-reference/unityengine/physics/ignorecollision.md
  - Object.Destroy: https://docs.unity.com/en-us/engine/6000.6/script-reference/unityengine/object/destroy.md
- FishNet documentation: TimeManager: https://fish-networking.gitbook.io/docs/fishnet-building-blocks/components/managers/time-manager
- FishNet source (4.7.5): `Runtime/Managing/Timing/TimeManager.cs` (`SetInitialValues`, `InitializePhysicsMode`,
  `SetAutomaticPhysicsSimulation`, `SimulatePhysics`), `Runtime/Managing/Timing/PhysicsMode.cs`,
  `Runtime/Managing/Prediction/PredictionManager.cs` (reconcile `SyncTransforms`, replay loop).
- Detailed material and more documentation pages: `references/resting-bodies.md`, `references/collide-and-slide.md`.
