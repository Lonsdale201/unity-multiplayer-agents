# Resting bodies: the side world in detail, and crates in the main world

3D only (PhysX), Unity 6000.6. Worked example: a 4-player co-op simulation (listen host over Unity Relay) whose
crates of loose pieces settle in a local physics scene, and whose ~4,300 carriable crates are bodies in the main world.
Marks as in `SKILL.md`. The scene-handling facts of a second world (root objects only, unloading destroys it, queries
per world) are written for 2D in `unity-2d-physics-worlds` (`references/legacy-local-world.md`); the 3D game used the
same handling and is described here only where it differs or adds.

## The side world [proven]

- **Create it lazily, rebuild everything tied to it when it is gone.** In play:
  `SceneManager.CreateScene(name, new CreateSceneParameters(LocalPhysicsMode.Physics3D))`; at edit time, so levels
  built and stocked in the editor settle before they are saved: `EditorSceneManager.NewPreviewScene()` (editor only,
  close it with `ClosePreviewScene`) **[docs]**. Check `scene.IsValid() && scene.isLoaded` before every use; when the
  check fails, clear the containers, shape templates and falling list that referred to the old world.
- **Query the side world through its own `PhysicsScene`** (`physicsScene.Raycast`, `physicsScene.OverlapBox`). The
  game's drop placement and overlap tests all do.
- **One world, one slot per container.** Each container's root sits at its own slot (slot x 5 m along one axis, a slot
  never handed out twice in one world), so heaps never meet. A world per container (150 pieces) stepped in 0.040 ms in
  the probe, but one shared world with colliders-only resting pieces costs only what falls in it, however many
  containers exist.
- **Map through the container's local frame.** The drawn piece is a child of the real container; its stand-in is a
  child of the container's slot root. Positions and rotations are copied as local values, never as world values.

```csharp
// After a step: the drawn piece follows its stand-in, through the two local frames
piece.localPosition = slotRoot.InverseTransformPoint(body.position);
piece.localRotation = Quaternion.Inverse(slotRoot.rotation) * body.rotation;
```

## A container's inside [proven]

- A floor and four walls of `BoxCollider`s, 0.1 m thick. The walls go a little straight past the rim (a quarter of a
  piece's height), then lean inwards at 45 degrees up to 1.6 piece heights over the rim: a heap's own slope, so what
  lies high rests over the container, never against thin air at its edge.
- The walls are on the Ignore Raycast layer: the drop's downward ray finds the heap and passes the walls.
- **Tilt.** A carried crate's heap settles along the crate's own down: its slot root keeps an identity rotation,
  whatever angle the crate is carried at. A crate mounted tilted on a display copies its tilt into the slot root, so
  world gravity piles the pieces towards its low side as on the real one. After turning a slot root outside the
  physics step, call `Physics.SyncTransforms()` before the next query **[docs]**; the game runs with
  `autoSyncTransforms` off, so a query would otherwise see the walls where they were.

## Piece shapes [proven]

- **One shape template per piece type, made behind the loading screen.** The model's meshes become convex
  `MeshCollider`s; renderers and mesh filters are stripped; the template stays inactive and stand-ins are instantiated
  from it.
- **A model of separate parts gets one hull per part** where its type says so (a bunch of pieces nests that way):
  weld vertices at 0.1 mm, join triangles that share a vertex, keep the 8 largest parts, in the mesh's own order so
  every machine builds the same hulls. A packaged piece gets a single `BoxCollider` round its meshes: a box settles
  cheaper than a hull, and its mesh need not be readable.
- **Meshes made in code need `HideFlags.DontUnloadUnusedAsset`.** An unload of unused assets (a scene load, the
  editor's clean-up) destroyed the part meshes; their colliders were left without a hull and the heap fell through its
  container.
- **Bake the hulls ahead** with `Physics.BakeMesh` (in a player the mesh needs Read/Write enabled **[docs]**). Its
  signature changed within Unity 6: an int instance id in 6000.0 - 6000.2, an `EntityId` overload from 6000.3, the int
  overload marked removed from 6000.5 **[docs]**.
- Body settings while falling: mass 1, linear damping 0.1, angular damping 0.8, discrete collision detection. Pieces
  that must stay the right way up get angular damping 8: with 0.8 about a sixth of them came to rest upside down.
- One `PhysicsMaterial` for every collider in the world: static friction 0.5, dynamic 0.4, bounciness 0 with the
  `Minimum` bounce combine.

## Dropping a piece [proven]

- **No `UnityEngine.Random`.** The drop's random tries come from a `System.Random` seeded with the piece type, the
  container's drop count and its piece count, so every machine tries the same spots. Build the seed from a hash of
  your own rather than `string.GetHashCode` if machines may run different runtimes or scripting backends **[rec]**.
- Try 10 random spots (long pieces lengthwise, the rest turned at random); for each, a `physicsScene.Raycast` straight
  down finds the heap's top, and the piece is raised 1 cm at a time (at most 40 cm) until a `physicsScene.OverlapBox`
  with half extents of 42% of its size (30% for multi-hull pieces) is clear. Let it go at the lowest clear spot.
- A piece whose pivot ended outside the container's inside is let go again over the lowest spot, at most twice.

## Settle, take and remove [proven]

```csharp
// One settle: run the side world until everything falling rests or reaches its cap, in this call
const float Step = 0.02f;
const int Cap = 300, CapAfterTake = 60;

void Settle()
{
    for (int guard = 0; _falling.Count > 0 && guard < Cap * 4; guard++)
    {
        _sideScene.Simulate(Step);
        for (int i = _falling.Count - 1; i >= 0; i--)
        {
            var f = _falling[i];
            f.Follow();                                         // the drawn piece takes the stand-in's local pose
            bool asleep = ++f.steps > 5 && f.body.IsSleeping();
            if (f.steps < f.cap && !asleep) continue;
            if (f.OutsideInside() && f.redrops++ < 2) { f.DropAgain(); continue; }
            f.body.transform.SetPositionAndRotation(f.body.position, f.body.rotation);
            Rest(f.body.gameObject);                            // DestroyImmediate the Rigidbody
            _falling.RemoveAt(i);
        }
    }
}
```

- **Take.** `DestroyImmediate` the taken piece's stand-in, then give a body (`cap = CapAfterTake`) to each resting
  stand-in whose centre lies in a cube round the taken one (edge 1.2 times the piece's diagonal) and more than half a
  piece's height over that cube's bottom; settle.
- **Many at once.** Destroy every stand-in first, collect their boxes, wake the pieces in any of them once, settle once.
- **Record every settle**: steps, pieces woken, milliseconds, stand-ins in the world. The game's lab reads it per take.

| Case (largest test level, host) | Before | After |
|---|---|---|
| A take, 7,465 resting pieces | 6-17 ms, all kinematic, at least 21 steps | 1.1-3.7 ms, resting pieces colliders only |
| A piece rolling on in a tilted container | ran to 300 steps, 30 ms a take | 60-step cap after a take |
| A handful of pieces taken in one frame, each settled to 300 steps | 189 ms in that frame | one piece per frame, 60-step cap |
| 2,607 spoiled pieces removed in one game hour | ~8 ms a settle each, 5.5 s frozen | one settle per batch (not re-timed) |

Why at least 21 steps: "at rest" waited for PhysX to put the body to sleep, about 0.4 s of simulated time (20 steps
of 0.02 s). A shorter wait would need your own rest test; the game did not build one for 3D **[rec]**
(`unity-2d-physics-worlds`, rule 8, shows an own rest timer on Box2D).

## Capacity, saves and late joiners

- **Capacity is baked [proven].** How many pieces a container takes was found by a trial fill, piece by piece, until
  the heap rose half a piece over the rim, once per piece type, inside size and tilt. In play a trial was expensive and
  not reliably the same on every machine, so the editor bakes it into the piece type's data and play only looks it up.
- **The snapshot carries the poses [proven].** Each pile is saved as an ordered list of local poses. Restoring
  validates them first (exact count, finite values, unit quaternions), then registers every piece as a resting
  collider: no drop, no simulation. A comparison of sent and restored snapshots allowed only float32 quaternion
  normalisation noise (unit-norm error up to 2e-7) and found nothing else.
- **Live machines are not compared piece by piece [experimental].** Every machine runs the same drops and takes with
  the same seeds, step and caps; nobody has diffed the resulting piece poses between machines. If your game reads a
  pose as state (which piece is on top), compare them in your multi-client run. Unity suggests destroying and
  re-creating pre-populated physics scenes to improve determinism **[docs]**; not tried here.

## Crates in the main world [proven]

- **One body per crate, its mode from where it is.** Mass = the empty container plus the count times the unit weight
  (at least 0.3 kg); `ContinuousSpeculative` collision detection; interpolation `Interpolate` only while loose.
- **Loose or held still.** Becoming kinematic: zero the velocities first. Becoming dynamic: recompute the mass from
  what it holds now and `WakeUp()`. On a machine that does not simulate (a guest) it stays kinematic either way.
- **Picked up.** Every collider of the crate is disabled (remember which were enabled), the body is kinematic, and a
  stack on it comes down (each crate on top set loose unless a holder keeps it).
- **Put down.** Set the pose on the transform AND the body, `Physics.SyncTransforms()`, re-enable the colliders, and
  ignore the carrier's own controller for 0.5 s; on a cart the carrier pushes, the crate stays ignored until the push
  ends.
- **Thrown.** The thrower's machine decides the velocity and the spin (its random spin included) and sends them in the
  command; only a machine where the body is dynamic applies them, the others show the host's flight.
- **Set down over an edge [experimental].** A crate set down half over an edge stood there. The game samples a 9 x 9
  grid of 5 cm downward rays under its bottom (after `Physics.SyncTransforms()`), and when the centre of mass is
  within a margin (8% of the smaller half size, at least 2 cm) of the supported area's edge, it gives the crate
  1.2 rad/s of spin towards that side. Only where the body is dynamic (the host).

## Walkers and crates on the floor [proven]

The rules decide by weight and by a per-pair contact mode (pass through, avoid, solid, push); all of it runs where
physics runs, from every walker's position (see `SKILL.md`, multiplayer rules 3-5).

| Crate | Walker | What happens |
|---|---|---|
| light (up to 5 kg) | anyone | kicked ahead and out of the walker's line; measured 1.4-1.5 m; an empty one hops and tumbles |
| middling (up to 15 kg) | player, worker NPC | shoved: the walker may press in 10 cm, the crate moves away as fast as it is pressed (`min(1.6, depth x 16)` m/s), the walker slows to 0.6 of its speed |
| middling or heavy | customer NPC | steps round it (a carving `NavMeshObstacle`, stationary only) |
| heavy | player | steps over it when it is at most 0.45 m high (`stepOffset` raised for 0.3 s), else a wall |

- **The controller never touches a crate it may not pass.** Each frame its next position is pushed out of every such
  crate's footprint by its radius plus 3 cm, so it slides along the side as along a wall. Collisions between the
  controller and kickable crates are ignored (`Physics.IgnoreCollision`), set again 0.6 s after a crate is let go.
- **Kick speed from the sliding law:** `v0 = 0.7 x sqrt(2 x friction x 9.81 x distance)`, scaled by the walker's pace;
  a kicked crate tumbles and goes about twice as far as it slides (measured), hence 0.7.
- **No random direction.** Dead ahead, the crate goes aside by its network id's parity, the same on every machine.
- **Walker speed per frame, not per fixed step:** measured per fixed step, a long frame read as a dash.
- Tests: an offline probe, 13 of 13 checks; a co-op run where a guest kicked, shoved and stepped over crates, and the
  three crates lay in the same places on every machine.

## References

- SceneManager.CreateScene: https://docs.unity.com/en-us/engine/6000.6/script-reference/unityengine/scenemanagement/scenemanager/createscene.md
- CreateSceneParameters: https://docs.unity.com/en-us/engine/6000.6/script-reference/unityengine/scenemanagement/createsceneparameters.md
- EditorSceneManager.NewPreviewScene: https://docs.unity.com/en-us/engine/6000.6/script-reference/unityeditor/scenemanagement/editorscenemanager/newpreviewscene.md
- GetPhysicsScene: https://docs.unity.com/en-us/engine/6000.6/script-reference/unityengine/physicssceneextensions/getphysicsscene.md
- PhysicsScene: https://docs.unity.com/en-us/engine/6000.6/script-reference/unityengine/physicsscene.md
- PhysicsScene.Raycast: https://docs.unity.com/en-us/engine/6000.6/script-reference/unityengine/physicsscene/raycast.md
- PhysicsScene.OverlapBox: https://docs.unity.com/en-us/engine/6000.6/script-reference/unityengine/physicsscene/overlapbox.md
- Physics.BakeMesh: https://docs.unity.com/en-us/engine/6000.6/script-reference/unityengine/physics/bakemesh.md
- Physics.SyncTransforms: https://docs.unity.com/en-us/engine/6000.6/script-reference/unityengine/physics/synctransforms.md
- Rigidbody.IsSleeping: https://docs.unity.com/en-us/engine/6000.6/script-reference/unityengine/rigidbody/issleeping.md
- Rigidbody.Sleep: https://docs.unity.com/en-us/engine/6000.6/script-reference/unityengine/rigidbody/sleep.md
- Rigidbody.isKinematic: https://docs.unity.com/en-us/engine/6000.6/script-reference/unityengine/rigidbody/iskinematic.md
- Rigidbody.interpolation: https://docs.unity.com/en-us/engine/6000.6/script-reference/unityengine/rigidbody/interpolation.md
- CollisionDetectionMode: https://docs.unity.com/en-us/engine/6000.6/script-reference/unityengine/collisiondetectionmode.md
- Object.DestroyImmediate: https://docs.unity.com/en-us/engine/6000.6/script-reference/unityengine/object/destroyimmediate.md
- Multi-scene physics: https://docs.unity.com/en-us/engine/6000.6/manual/physics-section/physics-overview/physics-multi-scene.md
