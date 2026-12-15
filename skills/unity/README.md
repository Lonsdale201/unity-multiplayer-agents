# Unity

Skills about Unity itself that a multiplayer game runs into, independent of the networking library. Tested on Unity
6000.6; where a rule needs a newer Unity 6 release than 6000.0, the skill names the version.

## Skills

| Folder | Skill | Physics | Status | Summary |
|---|---|---|---|---|
| `performance/` | [`unity-measurement-method`](performance/unity-measurement-method) | none | stable | Measuring so the numbers can be trusted: the player build and its record, IL2CPP vs Mono and JIT, ordering and control builds, repeats, machine state, every network role, counters inside the game, headless clients. References: the run record, in-game counters. |
| `performance/` | [`unity-gc-allocation`](performance/unity-gc-allocation) | none | stable | Finding and removing managed garbage: the meter, allocation call stacks summed by caller, the usual allocators and their fixes, pooling, allocation tests, incremental GC. References: meter and capture, allocator fixes. |
| `physics/` | [`unity-2d-physics-worlds`](physics/unity-2d-physics-worlds) | 2D only | stable | Cosmetic 2D bodies in a predicted game: what a body costs awake, asleep and unsimulated, a second legacy 2D world, and the 2D Physics Core (Box2D v3) with world snapshots. References: the legacy local world, the Physics Core API. |
| `physics/` | [`unity-3d-physics-worlds`](physics/unity-3d-physics-worlds) | 3D only | stable | PhysX in a networked game: thousands of resting pieces as bodiless colliders in a local scene, settling at once, a kinematic collide-and-slide for movers, shared physics on the server only, cost per role, stepping a 3D world. Its collide-and-slide part is experimental. References: resting bodies, collide-and-slide. |

## 2D physics in Unity

Unity has two 2D physics systems that share no code:

- **Legacy 2D physics** (`Rigidbody2D`, `Collider2D`, `Physics2D`), built on Box2D v2. This is what FishNet's
  `PredictionRigidbody2D` wraps and what its replay steps.
- **2D Physics Core** (`Unity.U2D.Physics`: `PhysicsWorld` and related types), built on Box2D v3. It ignores the
  legacy components and has its own worlds. It is a script API from Unity 6000.3 (as `UnityEngine.LowLevelPhysics2D`,
  renamed `Unity.U2D.Physics` in 6000.5); world snapshots need 6000.6; GameObject components arrive with the
  `com.unity.2d.physics` package in 6000.7. It does not exist in 6000.0 - 6000.2.

Neither is PhysX, and 3D physics measurements do not carry over to them or the other way round. The 2D skill marks
which system each rule is about; 3D physics (PhysX) has its own skill, `unity-3d-physics-worlds`.
