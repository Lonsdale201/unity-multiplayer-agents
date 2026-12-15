---
name: fishnet-dedicated-server
description: >-
  Builds, boots, deploys and sizes a headless FishNet dedicated server, usually on Linux. Covers the
  Dedicated Server build subtarget and the sticky standaloneBuildSubtarget, IL2CPP Linux builds from a
  Windows editor ("Unable to find an Linux Sysroot"), FishNet writing Application.targetFrameRate on
  server start (ServerManager.SetFrameRate), TimeManager tick dropping and the catch-up spiral, the
  transport's own client cap (Tugboat SetMaximumClients), a status endpoint, release folders with
  systemd and rollback, hashing GameAssembly.so to prove a deploy, CPU and bandwidth per player, and
  clients that cannot rejoin after a server scene change (MissingReferenceException in SceneManager,
  MovedObjectsHolder). Use when the server burns a core while idle, players past a fixed count are
  refused silently, the server falls behind and never recovers, a deploy needs proof, or a client
  connects but never loads the scene on its next join.
metadata:
  uma-author: "Soczó Kristóf"
  uma-contact: "https://github.com/Lonsdale201"
  uma-framework: "fishnet"
  uma-version-tested: "FishNet 4.7.4 - 4.7.5 (free), Unity 6000.6"
  uma-physics: "2d and 3d"
  uma-maturity: "stable"
  uma-last-updated: "2026-12-15"
---

# FishNet dedicated server: build, boot, deploy, size

Build a headless FishNet server, make it run at the frame rate you chose, put it on a Linux box with a rollback
path, prove which binary runs there, and know how many players it holds before players find out. Worked example:
a 2D physics dogfight, up to 12 craft, 50 Hz tick, client prediction, Tugboat UDP, bots simulated on the server,
one match per small VPS. This skill does not choose between dedicated, listen host and Relay
(`fishnet-architecture`) and does not cover container orchestration or matchmaking.

Applies to: 2D and 3D. The build, boot and deploy rules involve no physics engine. The capacity numbers come from a
Physics2D game whose server simulated every round as a `Rigidbody2D`; a PhysX server (`Rigidbody`, `Physics.Simulate`)
has its own cost per body, so measure it rather than reuse the numbers.

Evidence marks: **[proven]** built, measured and in use in a game, **[experimental]** built but not
fully validated, **[docs]** FishNet documentation or package source
(version and file named), **[rec]** recommendation not yet measured.

## When to use this skill

- "Build a Linux server", "deploy to a VPS", "write the systemd unit", "how do I roll back".
- A Linux IL2CPP server build fails with `Unable to find an Linux Sysroot`.
- The next client build after a server build opens no window.
- The server uses a whole core with nobody connected, or `Application.targetFrameRate` is not what you set.
- Player 9 (or any fixed number) cannot join though the config allows more.
- The server falls behind under load and frames grow to seconds.
- After the server changed scene (map rotation), a client that left cannot rejoin: it connects, never loads the
  scene, and the log shows `MissingReferenceException` from `SceneManager`.
- "How many players per box", "how much bandwidth per player".

## Build [proven]

- Build the **Dedicated Server subtarget** (`StandaloneBuildSubtarget.Server`): it defines `UNITY_SERVER` and runs a
  headless player loop. A normal player started with `-batchmode -nographics` is not the same build (see the frame
  rate rule below).
- **Restore the subtarget after the build.** `EditorUserBuildSettings.standaloneBuildSubtarget` is sticky. Left on
  Server, the next ordinary player build silently comes out headless and the build you hand over opens no window.
- **Dedicated Server Optimizations strips shaders and more.** Shared code that read material properties
  (`Material.HasProperty`) on the server broke on Linux with repeated errors. Keep the option off until no server
  path touches materials. Game logic must never read renderers, `Animator` events, `Camera` or renderer bounds;
  use colliders.
- **Detect headless three ways**, and do not use `Application.isBatchMode` for it: batch-mode QA clients without
  `-nographics` still render.

```csharp
public static bool IsHeadless()
{
#if UNITY_SERVER
    return true;                                                        // Dedicated Server subtarget
#else
    if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null) return true;   // engine has no GPU device
    return System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-nographics") >= 0;
#endif
}
```

- Guard everything that only draws behind that check. A server that painted render textures on every hit filled its
  log with errors nobody read.
- Give the normal player a launch flag (for example `-dedicated`) that runs the same server code, so the server logic
  can be tested on a Windows machine before the Linux module or box exists.
- Write a build report (result, target, subtarget, errors, seconds, size) to a file. The deploy script refuses to run
  without a fresh `Succeeded` for the right target.

## IL2CPP Linux server from a Windows editor [proven]

The Linux IL2CPP toolchain comes from the sysroot packages (`com.unity.sdk.linux-x86_64`, `com.unity.sysroot.base`,
`com.unity.toolchain.win-x86_64-linux`). `UnityEditor.Il2Cpp.SysrootPackage` implements the build pipeline's
`UnityEditor.LinuxStandalone.Sysroot` only under `#if UNITY_STANDALONE_LINUX_API` (`com.unity.sysroot.base`,
`Editor/Unity.SysrootPackage.cs`), a define the editor assemblies get only with Linux as the **active** build target.
`BuildPipeline.BuildPlayer` switching the target itself does not recompile the editor assemblies, so the build fails
with `Unable to find an Linux Sysroot`.

1. Switch the active target to Linux with the Server subtarget.
2. Wait for the domain reload; check by reflection that `SysrootPackage` now derives from
   `UnityEditor.LinuxStandalone.Sysroot`.
3. Build.
4. Switch back to the client target. Each switch recompiles: a build gate that wants tests newer than the last
   compile must see them rerun.

IL2CPP traps [proven]:

- `System.Diagnostics.Process.TotalProcessorTime` throws in an IL2CPP player. A CPU meter built on it broke the
  recorder. Read `GetProcessTimes` on Windows and `/proc/self/stat` on Linux instead.
- The release must carry `GameAssembly.so`; check it with `ldd` on the box (no `not found` lines).
- When switching scripting backends, delete the other backend's leftovers (`<Product>_Data/Managed` vs
  `GameAssembly.*`). A tool that still looks for a managed DLL either reads a stale copy or refuses a fresh build.
  Date and hash an IL2CPP build by `GameAssembly.*` and `globalgamemanagers`.
- Minimal managed stripping ran FishNet 4.7.5 without a game-side `link.xml` (lab builds and live servers). Measure
  before stripping harder.

## Boot settings that each cost a core or a player

**Frame rate [docs + proven].** FishNet writes `Application.targetFrameRate` itself when a server or client starts
(`NetworkManager.UpdateFramerate`). The server's value is `ServerManager` Frame Rate, default 500
(`NetworkManager.MAXIMUM_FRAMERATE`), applied while Change Frame Rate is on (default on). In a `UNITY_SERVER` player
FishNet replaces 500, or anything below the tick rate, with `TickRate + 15`; in any other build that runs a server
(a normal player used as a server, a listen host) 500 stands. Your own frame-cap code runs on the server too, and
vSync means nothing without a display. Measured: a server running a normal player build at ~340 frames/s and
1.7 cores with 2 players; pinned to 60, idle CPU fell to ~0.15 core.

```csharp
// Before the server starts. SetFrameRate also turns Change Frame Rate on.
manager.ServerManager.SetFrameRate(60);   // a 50 Hz tick needs at least 50; 60 leaves room
// Skip your own vSync / frame-cap code when IsHeadless(). Then log Application.targetFrameRate
// after the first scene load and measure idle CPU.
```

**Tick dropping [docs + proven].** `TimeManager` Allow Tick Dropping defaults to true with Maximum Frame Ticks 3, but
a serialized prefab value overrides the default; check the NetworkManager prefab for `_allowTickDropping: 0`. With
dropping off, the dogfight server at 12 craft on a 2 vCPU shared VPS hit one 295 ms tick and spiralled into 1.1-1.9 s
frames that never recovered. Whether to turn it on, what it does under overload (not measured here **[rec]**) and how
to diagnose a spiral: `fishnet-tick-rate-and-budget`.

**The transport's client cap is its own setting [docs + proven].** Tugboat's `_maximumClients` defaults to 4095 in
code, but a prefab carries its own serialized value. The dogfight prefab said 8 while the server config said 12:
players 9-12 were refused with nothing in the game log (8 of 11 load clients got in). Set it from the session size
before the start:

```csharp
tugboat.SetMaximumClients(config.MaxPlayers);   // FishyUnityTransport refuses this once its server runs
```

**Start On Headless [docs].** In a `UNITY_SERVER` player `NetworkManager.Start` calls
`ServerManager.StartForHeadless`, which calls `ServerManager.StartConnection()` if Start On Headless is on (default
on). With Multipass that starts every transport's server. Turn it off with `ServerManager.SetStartOnHeadless(false)`
before that `Start` runs, and start your server explicitly (`fishnet-unity-relay`, Multipass).

## Status endpoint [proven]

Serve a tiny read-only `GET /status` on a TCP port next to the game's UDP port (game 7770, status 7771, for example):
protocol, build hash, map, players, bots, uptime. Run `HttpListener` on its own thread (it blocks); take the JSON
snapshot on the main thread once a second and let the listener thread only hand out the string. It is the only proof
the server listens: `systemctl is-active` reports a unit that failed to bind its ports as active. A failed status
bind is a warning, not a reason to refuse to start. Code sketch: `references/deploy-layout.md`.

## Deploy, prove, roll back [proven]

- One folder per release under a root, a `current` symlink to the running one, a systemd unit whose
  `WorkingDirectory` and `ExecStart` go through `current`, `Restart=always`, a non-login system user. Layout, unit
  and install steps: `references/deploy-layout.md`.
- The install script verifies the archive's SHA-256, unpacks into a new release folder, writes the server config,
  checks that nothing else holds the game or status port, swaps `current` with `ln -sfn`, restarts, and polls
  `/status` until protocol and map match. On any failure it points `current` back at the previous release and
  restarts. Keep the previous release on disk.
- Several matches on one box: one root, unit, game port and status port per instance (instances, ports and
  launch arguments: `fishnet-server-tools`).
- **Deploy at zero players.** Read `/status` first; in the source game this is done by hand, and the deploy script
  does not refuse a busy server (an automatic refusal is **[rec]**). A protocol bump locks out every older client:
  ship the matching client package with it.
- **Prove the deploy by hash.** A protocol number proves wire compatibility only, not the same build. Hash the shipped
  binary and game assemblies (managed DLLs under Mono, `GameAssembly.so` under IL2CPP) on every box against the local
  build, and keep a receipt (release tag, hashes, protocol, config).
- **Smoke after every deploy**: N batch clients join, move, fire and leave; PASS or FAIL to a log (the PASS rule and
  report format: `fishnet-server-tools`). Load trials run from a separate folder and stop the live service only at
  zero players, restarting it after.

## Capacity and bandwidth: measure per player [proven]

Dogfight load runs, 5 batch clients plus bots, every client firing every weapon continuously (an upper bound),
50 Hz tick, tick dropping off:

| | 12 craft, laptop, no added latency | 8 craft, 2 vCPU shared VPS, real line | 12 craft, same VPS |
|---|---|---|---|
| server tick avg p50 / p90 | 12.95 / 18.0 ms (budget 20) | 10.1 / 13.9 ms | 12-15 ms, then the spiral above |
| longest tick | 317 ms | 172 ms | 295 ms, then 1.1-1.9 s frames |
| server CPU | 0.97 core | 0.82 core | 1.3 cores (spiralling) |
| client download | 225 KiB/s | 171 KiB/s | 31 KiB/s (spiralling) |
| client replay | 311 ms per s | 285 ms per s | - |

The laptop server shared its CPU with the 5 rendering clients; the client numbers there are an upper bound.

- **The first limit was server CPU**: ~1.3 ms per craft per 20 ms tick, mostly server physics (every round a body)
  plus tick logic. Four fighting bots alone took 0.32 core (one run). Fix in order: a cheaper server tick (rounds as numbers,
  not bodies), a dedicated-vCPU machine, fewer players per box; tick dropping only as a guard, measured first
  (`fishnet-tick-rate-and-budget`).
- **Bandwidth at 12 craft**: ~225 KiB/s (~1.9 Mbit/s) to each client, so the server sends ~2.7 MB/s (~22 Mbit/s,
  ~10 GB per match hour). Breakdown in KiB/s: reconcile 72, projectile moves 51, replicate 50, world events 9.5,
  projectile births 4.1. Cut in this order: ballistic rounds send birth plus corrections only; a tighter
  hand-written reconcile state (178 to 88 bytes per craft at rest cut reconcile traffic by ~18%;
  `fishnet-client-prediction`); reconcile less often (halves client replay too).
- **No delta compression in FishNet 4.7.5 [docs]**: the delta reconcile and replicate writers sit behind
  `#if DO_NOT_USE` in `NetworkBehaviour.Prediction.cs`; every send carries the full state struct. Compress your own.
- Keep the tick rate (physics and prediction run on it); cut what is sent. Interest management pays only when the map
  is larger than what a player sees **[rec]**.

## Clients that leave and rejoin after a server scene change [proven + docs]

FishNet 4.7.5's `SceneManager` resets its state (`ResetValues`: queued scene operations, `_movingObjects`, global
scenes) only when no server is left running. A pure client keeps that state across sessions on the same
NetworkManager. Two facts meet:

- `__LoadScenes` moves the roots of its `MovedObjectsHolder` scene with `scene.GetRootGameObjects(_movingObjects)` and
  never clears the list afterwards [docs, `SceneManager.cs`];
- Unity 6000.6's `GetRootGameObjects(List)` leaves the list untouched when the scene has no roots [proven: two stale
  entries in, an empty scene read, two out].

A server scene change moves the client's spawned objects through the holder and leaves them in the list. Leaving
destroys them. On the next join the holder is empty, FishNet walks the dead list and throws `MissingReferenceException`
at `MoveGameObjectToScene`. The load coroutine dies with its operation still first in `_queuedOperations`, and a
non-empty queue is never started again: every later join in that process connects but never loads the scene, so no
player object appears, until the game restarts.

- **Fix**: on `SceneManager.OnLoadStart` (raised inside the same coroutine before the holder is read) clear
  `_movingObjects`; when the client stops and no server runs in the process, `StopAllCoroutines()` on the SceneManager
  and invoke its private `ResetValues()`. Both by reflection, with a test that asserts the private members exist, so
  an upgrade fails loudly. Code: `references/rejoin-scene-state.md`.
- **Test recipe**: join, sit through a server scene change, leave, rejoin. A plain leave and join passes and hides
  it. Before the fix 1 of 1 rejoins stuck; after it 4 of 4 succeeded with 0 exceptions.
- **Server side**: bookkeeping keyed by a player's object (score rows) must go when that object despawns
  (`OnStopNetwork`), or the returning player, a new object under the same name, shows twice.

## Traps

- **Next client build opens no window** -> `standaloneBuildSubtarget` left on Server -> restore it after every server
  build.
- **`Unable to find an Linux Sysroot`** -> editor not on Linux as the active target -> switch, wait for the reload,
  build, switch back.
- **Idle server uses a core** -> FishNet's 500 (normal player as server) or your own frame cap with no vSync ->
  `ServerManager.SetFrameRate`, skip the cap when headless, measure.
- **Players past N refused, no error** -> transport prefab's serialized client cap -> `SetMaximumClients` from the
  config before start.
- **Server frames grow to seconds under load** -> catch-up spiral with tick dropping off -> make the tick cheaper and
  size the box from a load run; tick dropping as a measured guard (`fishnet-tick-rate-and-budget`).
- **`systemctl is-active` says active, nobody can join** -> another process holds the port -> trust only `/status`.
- **Windows PowerShell 5.1 deploy script dies before the remote command runs** -> ssh/scp print warnings on stderr
  (an identity file the ssh config lists but this machine lacks) and `$ErrorActionPreference = 'Stop'` turns them
  into errors -> run native calls under `Continue`, filter that line, pass `-o BatchMode=yes -o ConnectTimeout=10`.
- **Second join after a map rotation hangs** -> stale `_movingObjects` and a dead scene queue -> the fix above.

## Cross-references

- `fishnet-architecture` for choosing dedicated server vs listen host vs Relay, and the trust model of each.
- `fishnet-unity-relay` for Multipass beside Tugboat and starting servers by transport.
- `fishnet-net-lab` for load runs, per-client traffic by message kind and A/B between builds.

## What this skill does NOT cover

- Matchmaking, fleets, autoscaling, containers, Unity Multiplay or other hosting services.
- Authentication and anti-cheat beyond "the server owns the result".
- Client-side prediction itself (`fishnet-client-prediction`).

## References

- FishNet documentation:
  - <https://fish-networking.gitbook.io/docs/tutorials/simple/building-a-dedicated-server>
  - <https://fish-networking.gitbook.io/docs/fishnet-building-blocks/components/managers/server-manager>
  - <https://fish-networking.gitbook.io/docs/fishnet-building-blocks/components/managers/time-manager>
  - <https://fish-networking.gitbook.io/docs/fishnet-building-blocks/transports/tugboat>
  - <https://fish-networking.gitbook.io/docs/guides/features/scene-management>
  - <https://fish-networking.gitbook.io/docs/guides/server-hosting>
- Unity documentation (6000.6):
  - <https://docs.unity.com/en-us/engine/6000.6/manual/platform-specific/dedicated-server/build>
  - <https://docs.unity.com/en-us/engine/6000.6/manual/platform-specific/dedicated-server/get-started/optimizations>
  - <https://docs.unity.com/en-us/engine/6000.6/manual/programming-environment/scripting-backends/il2cpp/linux-il2cpp-crosscompiler>
  - <https://docs.unity.com/en-us/engine/6000.6/script-reference/unityeditor/editoruserbuildsettings/standalonebuildsubtarget>
  - <https://docs.unity.com/en-us/engine/6000.6/script-reference/unityengine/application/targetframerate>
  - <https://docs.unity.com/en-us/engine/6000.6/script-reference/unityengine/scenemanagement/scene/getrootgameobjects>
- FishNet source (paths relative to the package root, 4.7.5):
  - `Runtime/Managing/NetworkManager.cs` (`MAXIMUM_FRAMERATE`, `UpdateFramerate`)
  - `Runtime/Managing/Server/ServerManager.cs` (`_changeFrameRate`, `_frameRate`, `SetFrameRate`,
    `SetStartOnHeadless`, `StartForHeadless`)
  - `Runtime/Managing/Timing/TimeManager.cs` (`_allowTickDropping`, `_maximumFrameTicks`, `IncreaseTick`)
  - `Runtime/Transporting/Transports/Tugboat/Tugboat.cs` (`_maximumClients`, `SetMaximumClients`)
  - `Runtime/Managing/Scened/SceneManager.cs` (`ResetValues`, `_movingObjects`, `_queuedOperations`, `OnLoadStart`,
    `__LoadScenes`); `Runtime/Managing/Scened/SceneProcessorBase.cs` (`GetMovedObjectsScene`)
  - `Runtime/Object/NetworkBehaviour/NetworkBehaviour.Prediction.cs` (`DO_NOT_USE`)
- Detailed material: `references/deploy-layout.md`, `references/rejoin-scene-state.md`.
