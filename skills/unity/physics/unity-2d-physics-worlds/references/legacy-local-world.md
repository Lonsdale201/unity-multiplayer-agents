# A second legacy 2D world (LocalPhysicsMode.Physics2D)

Facts from the Unity 6000.6 documentation and probes run in Unity 6000.6. 2D only: the 3D counterpart is
`LocalPhysicsMode.Physics3D` with `PhysicsScene.Simulate`; none of the measurements below were taken on it.

## Facts

- **Create** in play mode: `SceneManager.CreateScene(uniqueName, new CreateSceneParameters(LocalPhysicsMode.Physics2D))`,
  then `scene.GetPhysicsScene2D()`. At edit time use `EditorSceneManager.NewScene` / `NewPreviewScene` (editor only,
  closed with `ClosePreviewScene`). **[docs]**
- **It is never stepped for you**, in any simulation mode, offline included: call `physicsScene.Simulate(dt)`. The
  static `Physics2D.Simulate` steps only the default world (measured both ways), and so does a netcode library that
  drives physics: FishNet's `TimeManager.SimulatePhysics` calls the static `Physics2D.Simulate`
  (`Runtime/Managing/Timing/TimeManager.cs`, 4.7.5). **[proven + docs]**
- **Settings are global.** Gravity, iterations, the layer collision matrix and `IgnoreLayerCollision` are static
  `Physics2D` members; `PhysicsScene2D` has only `subStepCount` / `subStepLostTime` plus its own queries. Different
  gravity means per-body `gravityScale`. **[docs]**
- **Moving objects in**: `SceneManager.MoveGameObjectToScene` takes root objects only, into a loaded scene. The whole
  hierarchy is disabled and enabled again, so pair ignores (`IgnoreCollision`) are lost and an `AudioSource` stops
  (Unity issue UUM-72579, "Audio Source stops playing when moved to a scene with LocalPhysicsMode.Physics2D
  Parameter"). A body moved after it was created does carry on in the new world (measured: it landed on the mirror).
  `Object.Instantiate(original, scene)` creates straight into a scene. **[proven + docs]**
- **`Physics2D.SyncTransforms()` reaches local worlds too** (measured: a local body followed its transform after the
  global call). So a netcode reconcile's sync still visits the bodies you moved out. **[proven]**
- **Queries are per world.** Static `Physics2D.OverlapCircle` / `Raycast` and the UGUI `Physics2DRaycaster` see only
  the default world; use `physicsScene.OverlapCircle(...)` and friends. Anything that pushed the pieces through a
  static query (an explosion wave) stops reaching them. **[proven]**
- **Unloading the scene destroys the world**, and so does anything that unloads every scene: FishNet's
  `ReplaceOption.All` on a scene change, any `LoadSceneMode.Single` load. Recreate lazily and check `IsValid()` before
  `Simulate`. Never let it become the active scene. **[proven + docs]**

## Mirroring the static arena into it [proven]

- A `CustomCollider2D` given `SetCustomShapes(group)`, the group filled by the source collider's `GetShapes`,
  reproduces the shape (measured: identical bounds).
- `GetShapes` returns vertices in the attached Rigidbody2D's space, which for a static collider is world space: put
  the twin on an identity transform.
- A same-type, same-count update only rewrites vertices and radius; otherwise the shape is recreated and contacts are
  recalculated in the next step. `Collider2D.GetShapeHash` is the cheap "did it change" check.
- One twin per source collider (per carved row), not one giant collider.
- Copy no gameplay components onto the twins: scene-wide `FindObjectsByType` lookups (minimaps, recorders) would find
  them.

## When it pays [proven]

Only the replayed share. The live simulation of the pieces costs the same in any world; the second world removes them
from the replays and from the netcode's syncs. In the worked example, after the cheap rules, that was at most
~35-45 ms a second of ~141 ms of 2D physics: not worth the scene handling, the second offline step and the lost
explosion push. The 2D Physics Core world (`physics-core-2d.md`) removed more, at the price of a larger rebuild.

## References

- PhysicsScene2D: https://docs.unity.com/en-us/engine/6000.6/script-reference/unityengine/physicsscene2d.md
- PhysicsScene2D.Simulate: https://docs.unity.com/en-us/engine/6000.6/script-reference/unityengine/physicsscene2d/simulate.md
- GetPhysicsScene2D: https://docs.unity.com/en-us/engine/6000.6/script-reference/unityengine/physicssceneextensions2d/getphysicsscene2d.md
- LocalPhysicsMode: https://docs.unity.com/en-us/engine/6000.6/script-reference/unityengine/scenemanagement/localphysicsmode.md
- CreateSceneParameters: https://docs.unity.com/en-us/engine/6000.6/script-reference/unityengine/scenemanagement/createsceneparameters.md
- Multi-scene physics: https://docs.unity.com/en-us/engine/6000.6/manual/physics-section/physics-overview/physics-multi-scene.md
- SceneManager.MoveGameObjectToScene: https://docs.unity.com/en-us/engine/6000.6/script-reference/unityengine/scenemanagement/scenemanager/movegameobjecttoscene.md
- CustomCollider2D.SetCustomShapes: https://docs.unity.com/en-us/engine/6000.6/script-reference/unityengine/customcollider2d/setcustomshapes.md
- Collider2D.GetShapes: https://docs.unity.com/en-us/engine/6000.6/script-reference/unityengine/collider2d/getshapes.md
- Collider2D.GetShapeHash: https://docs.unity.com/en-us/engine/6000.6/script-reference/unityengine/collider2d/getshapehash.md
- Unity issue UUM-72579: https://issuetracker.unity3d.com/product/unity/issues/guid/UUM-72579
- CustomCollider2D compound sample: https://github.com/Unity-Technologies/PhysicsExamples2D/blob/master/OldPhysics2D/Assets/Scripts/SceneSpecific/CustomCollider2D_Compound.cs
