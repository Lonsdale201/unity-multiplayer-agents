# Rejoin after a server scene change: the scene-state guard

Measured on FishNet 4.7.5 and Unity 6000.6. Read `SKILL.md`, section "Clients that leave and rejoin", first.

## What breaks

`SceneManager` (FishNet 4.7.5, `Runtime/Managing/Scened/SceneManager.cs`):

- `ResetValues()` clears `SceneConnections`, the global scenes, `_queuedOperations`, `_manualUnloadScenes` and
  `_movingObjects`. It runs only from `ServerManager_OnServerConnectionState` when `IsAnyServerStarted()` is false.
  A process that is only a client never gets it.
- `__LoadScenes` reads the `MovedObjectsHolder` scene with `s.GetRootGameObjects(_movingObjects)` and moves each entry
  with `UnitySceneManager.MoveGameObjectToScene`. The list is never cleared afterwards.
- `InvokeOnSceneLoadStart` raises `OnLoadStart` earlier in the same coroutine.
- `__ProcessSceneQueue` is started only when an operation is added to an empty `_queuedOperations`.

Unity 6000.6 `Scene.GetRootGameObjects(List<GameObject>)` leaves the list as it was when the scene has no roots
(probe: two stale entries in, an empty scene read, two entries out). So a stale list survives into the next session,
`MoveGameObjectToScene` gets a destroyed object, the coroutine throws, and its operation stays first in the queue
forever.

## The guard

```csharp
using System;
using System.Collections.Generic;
using System.Reflection;
using FishNet.Managing;
using FishNet.Managing.Scened;
using FishNet.Transporting;
using UnityEngine;

/// Keeps FishNet's SceneManager from carrying one client session's leftovers into the next.
public static class SceneStateGuard
{
    const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;

    static readonly FieldInfo MovingObjects =
        typeof(SceneManager).GetField("_movingObjects", Private);
    static readonly MethodInfo ResetValues =
        typeof(SceneManager).GetMethod("ResetValues", Private, null, Type.EmptyTypes, null);

    /// For a test: fails when a FishNet upgrade renames or retypes the members.
    public static bool MembersFound =>
        MovingObjects != null && MovingObjects.FieldType == typeof(List<GameObject>) && ResetValues != null;

    public static void Install(NetworkManager manager)
    {
        SceneManager scenes = manager.SceneManager;

        // Raised inside __LoadScenes before the holder scene is read: nothing refills the list in between.
        scenes.OnLoadStart += _ => (MovingObjects?.GetValue(scenes) as List<GameObject>)?.Clear();

        manager.ClientManager.OnClientConnectionState += args =>
        {
            if (args.ConnectionState != LocalConnectionState.Stopped) return;
            if (manager.ServerManager.IsAnyServerStarted()) return;   // a host: FishNet resets on server stop
            scenes.StopAllCoroutines();                                // a load still running for the old session
            ResetValues?.Invoke(scenes, null);
        };
    }
}
```

Install it once per NetworkManager, before the first client start. Unsubscribe if the manager can be replaced.

## Tests

- EditMode: `Assert.IsTrue(SceneStateGuard.MembersFound)`. It turns a silent no-op after a FishNet upgrade into a red
  test.
- PlayMode or a scripted two-process run against a server that changes scene on a timer:
  1. client joins;
  2. the server changes scene while the client is in;
  3. client leaves;
  4. client joins again, and once more.
  Pass: every join reaches the player object, no `MissingReferenceException` in the client log. A plain join, leave,
  join without the scene change passes even without the guard and proves nothing.

Measured: without the guard 1 of 1 second joins stuck (10 operations waiting in the queue by the third join); with it
4 of 4 rejoins reached the game, 0 exceptions.

If you strip managed code harder than Minimal, preserve `FishNet.Managing.Scened.SceneManager` in a `link.xml` and log
`MembersFound` once at startup in the player, so a stripped member shows up in the log instead of as a stuck join
**[rec]**.
