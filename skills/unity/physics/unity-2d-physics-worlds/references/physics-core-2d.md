# The 2D Physics Core (Box2D v3) for cosmetic bodies

2D only. The Core is a separate 2D engine with its own worlds; there is no 3D counterpart in Unity's PhysX API.
Measured in Unity 6000.6 (editor probes and in-game A/B runs of a 2D dogfight, 12 craft, 50 Hz, 5 clients + 7 bots,
dedicated server, 120 s).

## Versions and requirements

- Not in 6000.0 - 6000.2. 6.3: `UnityEngine.LowLevelPhysics2D`. 6.5: renamed to `Unity.U2D.Physics` in its own module
  (`UnityEngine.PhysicsCore2DModule`). 6.6: `PhysicsWorld.CreateSnapshot` / `ApplySnapshot` (not in the 6.5
  reference). **[docs]**
- GameObject components for the Core were announced for 6.7 in the package `com.unity.2d.physics`; 6000.6 has none.
  Check what an editor has with a type probe:
  `System.Type.GetType("Unity.U2D.Physics.PhysicsWorld, UnityEngine.PhysicsCore2DModule") != null`. **[rec]**
- The API works on platforms that support compute shaders. The manual calls it "more deterministic" (the same results
  each run); it promises no cross-machine bit-exactness, so test before building lockstep on it. **[docs]**
- Unity issue UUM-150029: a large finite `ApplyWind` or `Explode` force silently corrupts the whole world with NaN.
  Check the issue for the patch release that carries the fix before using either. **[docs]**

## What it is

- **No GameObjects needed.** Bodies and shapes are handles in a `PhysicsWorld`. Each world has its own gravity,
  sleeping, sub-steps, workers, transform write and tween modes, and callbacks. With
  `PhysicsWorld.SimulationType.Script` it runs only when you call `PhysicsWorld.Simulate(dt)`. **[docs]**
- **It never meets the legacy components.** `Rigidbody2D`, `Collider2D` and `Physics2D` queries do not see it and it
  does not see them: mirror the arena into it as static shapes. **[docs]**
- A body can write a GameObject's transform (`PhysicsBody.transformObject` with a world `transformWriteMode`), or
  stay a pure handle that your code draws. **[docs]**

## Measured settings (editor, 300 pieces, median of 3 runs) [proven]

Among a real arena's 328 colliders, copied in as 488 static shapes through `Collider2D.GetShapes`, ms per step:

| World | ms per step |
|---|---|
| Legacy Physics2D | 0.226 |
| Core, default definition | 0.405 |
| Core lean: `continuousAllowed = false`, every `auto*Callbacks`, `contactFilterCallbacks` and `preSolveCallbacks` off, `simulationWorkers = 1` | 0.136 |
| The same lean world on 12 workers | 0.392 |

- Writing each body's GameObject (`transformObject`, `TransformWriteMode.Fast2D`) added 0.25 ms for 300 bodies, more
  than the whole saving. Keep `TransformWriteMode.Off` and write the pictures yourself.
- At this body count more workers only cost. The manual calls the continuous-collision saving minor; the lean gain was
  measured as a whole, not per setting.
- 12 of the 500 arena shapes were not copied: polygons above `PhysicsConstants.MaxPolygonVertices` (8).

```csharp
using Unity.U2D.Physics;

var def = PhysicsWorldDefinition.defaultDefinition;
def.simulationType = PhysicsWorld.SimulationType.Script;      // stepped by your code, live ticks only
def.simulationWorkers = 1;
def.continuousAllowed = false;
def.autoContactCallbacks = false; def.autoTriggerCallbacks = false;
def.autoBodyUpdateCallbacks = false; def.autoJointThresholdCallbacks = false;
def.contactFilterCallbacks = false; def.preSolveCallbacks = false;
def.transformWriteMode = PhysicsWorld.TransformWriteMode.Off; // draw the pictures yourself
PhysicsWorld debris = PhysicsWorld.Create(def);

var body = PhysicsBodyDefinition.defaultDefinition;
body.type = PhysicsBody.BodyType.Dynamic;                       // set the type explicitly
body.position = spawnAt;
PhysicsBody piece = debris.CreateBody(body);
piece.CreateShape(PolygonGeometry.CreateBox(new Vector2(0.3f, 0.2f)));

// on each LIVE tick, never in a replay
debris.Simulate(tickDelta);
```

## A debris world, built and measured [proven]

Design that held up in the game:

- One Core world for every cosmetic piece, lean settings as above, stepped inside the live step only; never in a
  replay. Offline (no netcode) a `FixedUpdate` driver steps it.
- The GameObject stays as the piece's picture (mesh, burn, smoke, outline unchanged) and carries no physics component.
  Each frame the world writes the moving pieces' root transforms, interpolated between the last two tick poses.
  Nothing wakes, nothing rebuilds: shrinking and writing are free of physics side effects. Cost: 15.7 ms a second for
  about 320 pieces.
- The arena is a static copy: every collider the debris layer collides with (solid, non-dynamic; never a player
  craft), kinematic bodies followed. A destructible object reports each changed box and the copy updates that
  collider in the next step; a scene load re-reads everything.
- Box2D's hull rules dropped sliver triangles from decomposed outlines (12-14 of 500 shapes in one arena). Replace
  slivers with thin capsules and check each hull before creating it: the Core logs a warning for every rejection.
- A blast finds the Core pieces itself and pushes each once; a static `Physics2D` query would not reach them.
- Building the world and its arena copy on the first death took 50 ms in the editor (6 deaths in one frame: 144 ms).
  Build it at session start instead.

In-game A/B against the legacy pieces with every rule of `SKILL.md` already applied, Core / legacy: 55.9 / 50.2 fps;
reconcile 3.83 / 5.01 ms; replayed physics step 0.088 / 0.178 ms per tick; live physics step including the debris
world 0.641 / 1.114 ms per tick; about 320 pieces in both groups. Still open **[experimental]**: the world's step in
the game (0.52 ms per tick for about 320 pieces) is several times the clean editor probe (0.136); the in-step arena
updates, the event work and the piece count have not been separated yet.

## Snapshots and rollback [docs]

- `CreateSnapshot(Allocator)` returns a `PhysicsWorld.Snapshot` that must be disposed (`Temp`, `TempJob` or
  `Persistent` only).
- `ApplySnapshot(snapshot)` restores the world in place and keeps the same handles; it returns false and leaves the
  world unchanged if the image is rejected.
- Unity: "Validating and applying a snapshot processes the whole image, so this is not intended to be called at high
  frequency." A netcode reconciling 40+ times a second is high frequency: measure it before building rollback on it.

## Script-side API traps [proven + docs]

- `PhysicsBodyDefinition.defaultDefinition`, then set `type` (`Dynamic`, `Kinematic`, `Static`) explicitly.
- `PolygonGeometry.Create(vertices, radius)` takes 3 to 8 vertices; check `isValid`.
  `PolygonGeometry.CreateBox(size, radius, inscribe)` for boxes.
- The contact filter is `PhysicsShape.ContactFilter { categories, contacts }` of `PhysicsMask` bits.
- `PhysicsWorld.Destroy()` destroys everything in the world with it.
- The editor ships the API's XML documentation (`UnityEngine.PhysicsCore2DModule.xml` under the editor's managed
  folder): an offline reference when the online one lags.

## References

- Physics Core introduction: https://docs.unity.com/en-us/engine/6000.6/manual/unity2d/2d-physics-api/get-started/introduction.md
- PhysicsWorld: https://docs.unity.com/en-us/engine/6000.6/script-reference/unity/u2d/physics/physicsworld.md
- PhysicsWorld.CreateSnapshot: https://docs.unity.com/en-us/engine/6000.6/script-reference/unity/u2d/physics/physicsworld/createsnapshot.md
- PhysicsWorld.ApplySnapshot: https://docs.unity.com/en-us/engine/6000.6/script-reference/unity/u2d/physics/physicsworld/applysnapshot.md
- PhysicsWorld.continuousAllowed: https://docs.unity.com/en-us/engine/6000.6/script-reference/unity/u2d/physics/physicsworld/continuousallowed.md
- PhysicsWorld.TransformWriteMode: https://docs.unity.com/en-us/engine/6000.6/script-reference/unity/u2d/physics/physicsworld/transformwritemode.md
- PhysicsBodyDefinition: https://docs.unity.com/en-us/engine/6000.6/script-reference/unity/u2d/physics/physicsbodydefinition.md
- PolygonGeometry: https://docs.unity.com/en-us/engine/6000.6/script-reference/unity/u2d/physics/polygongeometry.md
- The 6000.3 namespace: https://docs.unity.com/en-us/engine/6000.3/script-reference/unityengine/lowlevelphysics2d/physicsworld.md
- Unity issue UUM-150029: https://issuetracker.unity3d.com/product/unity/issues/guid/UUM-150029
- Fragmenting sample (6000.6 branch): https://github.com/Unity-Technologies/PhysicsExamples2D/blob/6000.6/Sandbox/Assets/Examples/Fragmenting.cs
