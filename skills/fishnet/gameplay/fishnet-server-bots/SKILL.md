---
name: fishnet-server-bots
description: >-
  Builds AI opponents for a FishNet action game as ownerless server objects that drive the same Replicate input path
  and weapon rules as human players, so a bot cannot cheat and the server stays authoritative. Covers spawning a bot
  with no owner (IsController on the server), how clients predict bot craft (state forwarding, a longer input hold,
  the open teleport-like picture problem and its diagnosis), the per-bot tick cost on a dedicated server and on a
  listen host, bot count as a validated server setting, who adds bots on a friend's listen host over Unity Relay and
  what happens to them when the host leaves, navigation through destructible 2D terrain (a grid built from physics, a
  flow field, a re-planning budget), target selection, weapon-aware tactics, beatable aim, and bots in load runs and
  smoke tests. Use when adding bots or AI players, filling empty slots, sizing a server that runs bots, or when bot
  craft jitter, teleport or outperform players. Contrasts them with co-op NPCs synced by intent.
metadata:
  uma-author: "Soczó Kristóf"
  uma-contact: "https://github.com/Lonsdale201"
  uma-framework: "fishnet"
  uma-version-tested: "FishNet 4.7.4 - 4.7.5 (free), Unity 6000.6"
  uma-physics: "2d and 3d"
  uma-maturity: "stable"
  uma-last-updated: "2026-12-15"
---

# FishNet server bots

Run AI opponents as players without a connection: ownerless networked craft on the server whose brain writes the same
input a human sends, through the same `[Replicate]` and the same weapon rules. For PvP action games that need
something to shoot when few humans are online, and for load and smoke tests. It does not cover client-side test bots
that drive a real client, or crowds of non-player NPCs beyond the contrast at the end.

Applies to: 2D and 3D. The ownership, input, budget and slot rules do not depend on a physics engine. The worked
example is a 2D physics dogfight (PvP, up to 12 craft, 50 Hz tick, client prediction with server-final combat,
dedicated Linux servers and listen hosts); its navigation grid is built from Physics2D queries and is marked 2D, with
the 3D counterpart named. The contrast case is a 4-player co-op simulation (listen host over Unity Relay,
server-checked commands, hundreds of NPCs).

## When to use this skill

- "Add bots", "AI opponents", "fill empty slots", "something to fight when the server is empty".
- Sizing a dedicated server or a listen host that runs bots; choosing a bot count per server.
- Code spawns a pilot with `ServerManager.Spawn(nob)` and no owner, or branches on `Owner.IsValid`,
  `IsController` or `IsServerInitialized` to drive one.
- Bot craft look teleport-like or jittery on clients while the server flies them smoothly.
- A bot fires faster, reloads sooner or turns harder than a player could.
- Bots must find their way through terrain that players destroy.

## Where a bot runs and who owns it [docs + proven]

- **On the server, owned by nobody.** Spawn the bot from the same networked craft prefab a player gets, with
  `ServerManager.Spawn(nob)` and no owner connection. In 4.7.5 `IsController` is
  `IsOwner || (IsServerInitialized && !Owner.IsValid)`, so the server controls an ownerless object and
  `Replicate_Current` takes the authoritative path for it, on the tick it is called. **[docs]**
- **One input path.** The bot pilot writes into the same input struct a player's device fills: turn, thrust, brake,
  a press counter per weapon. The replicate then runs the same motor and weapon rule, so magazine, cooldown, loadout
  and every switch rule apply to the bot unchanged. The pilot never calls a weapon, sets a velocity or spawns a round
  itself. **[proven]**
- **Order inside the server tick**: if the craft has no owner, step the pilot, then build the replicate data from its
  input and run the replicate. A bot's input has no wire delay and never waits in the server's replicate queue
  (`PredictionManager.GetMaximumServerReplicates()`, package default 15; the dogfight ran 2-3), which a human's does.
  **[docs + proven]**
- **Enable the parts by role.** The pilot component only where `IsServerInitialized` and the owner is not valid; the
  input component where `IsOwner` or a server pilot drives it. **[proven]**
- **Everything else is a player with a bot flag**: spawn pad, respawn, kill credit, scoreboard, the end-of-round
  freeze. At a match break the bot halts through the same input path, with a neutral input. **[proven]**
- **A bot reads exact server state**: every craft's position and velocity, with no latency and no fog. That is why
  bots come out too good; make them worse on purpose (Combat below), do not give them a client. **[proven]**

Sample tick driver, pilot step and spawn: `references/bot-input-loop.md`.

## How clients see a bot [docs + proven + experimental]

- The server sends an ownerless object's replicates and reconciles to clients only with state forwarding on
  (`NetworkObject.EnableStateForwarding`, on by default). Without it 4.7.5 sends neither for an object with no owner,
  so the bot needs some other sync. With it, clients predict the bot like any remote craft. **[docs]**
- A remote input is old on arrival, so the client holds the last one as a guess: the dogfight holds it up to 15 ticks
  for remote craft and 5 on the server and the owner, so a late packet does not cut a remote engine. **[proven]**
- Bot rounds take the same server-final combat path and are named and ticked on clients like player rounds: 24 of 24
  bot rounds vs 445 of 447 player rounds in one lab run. **[experimental]**

### Open problem: bot movement looks teleport-like on clients [experimental]

Players reported bots moving in jumps. Measured in lab runs on the client's frame clock against the server's own
flight of the same bots (acceleration of the craft, u/s^2):

| Where | p95 | p99 |
|---|---|---|
| Server flight of a bot | 36-50 | 90-113 |
| The client's drawn bot, before the change | 134-188 | 374-423 |

- **Diagnosis [experimental]:** the bot's input does reach clients. Bots toggle thrust about 1.1 times a second (humans
  0.6-0.7) and steer proportionally, so a held stale input is wrong more often for a bot than for a human. The drawn
  pose was eased towards the predicted pose with an exponential 0.08 s correction that closed the error fastest right
  after each server state, kicking the picture's velocity about 43 times a second per hull.
- **Change [experimental]:** a critically damped spring for the drawn pose (`Vector2.SmoothDamp`, smooth time 0.08 s, the
  same steady offset, caps of 20 u/s and 360 deg/s, frame delta clamped to 1/30 s). Drawn excess acceleration p95
  98-129 -> 68-98 u/s^2; jerks over 300 u/s^2 fell from 4-10x the server's rate to 1.4-2.5x. Per-state correction of a
  bot's prediction: p50 0.03-0.05 u, p95 0.19-0.26 u (a remote human: p50 0.01-0.035 u).
- **Ruled out [experimental]:** decaying the held turn over 8 or 16 ticks instead of holding it changed nothing measurable,
  so the remaining jerk is in the picture correction, not in the stick guess.
- **Still open:** the drawn noise is about 2.5x the server's, and the players' verdict is pending. Contacts with a
  turning remote craft are also misread (an impact predicted on a turning bot that missed on the server; hull
  bounces against a turning bot mispredicted). Do not present any of this as solved.
- **Next to try [rec], not built:** let the server commit each bot's input a few ticks ahead and send it, so remote
  prediction stops guessing for those ticks; or draw remote bots interpolated in the past, at the price of fighting
  a picture that is behind. The picture correction itself is in `fishnet-client-prediction` (Sim and Seen).

## What a bot costs [experimental]

A bot costs about one craft: the pilot replaces the processing of a human's incoming input, and the craft's physics,
combat and reconcile are the same. Size by craft count, then add the pilot. Each row below is one measurement (or a
short series) under the named conditions, not a validated capacity figure.

| Setup (50 Hz tick, frame rate capped) | Measured |
|---|---|
| Dedicated, shared 2 vCPU Linux VPS, 2 bots flying, no humans | ~0.17 core |
| Same box, 4 fighting bots, no humans, 20 s average | 0.32 core |
| Same box, 8-12 craft mixed | ~1.3 ms per craft per 20 ms tick; 8 craft p50 10.1 ms; 12 craft fell into a catch-up spiral |
| Dedicated, a later build after physics and allocation work, 12 craft | 5.7 ms tick, 0.6 core |
| Listen host on a 12-thread laptop: host craft + 5 clients + 6 bots, everyone firing | 2.4 cores, tick 8.3 ms, ~52 fps |

- **Most of it is physics, not the brain.** Per-craft time was mostly server physics (every round a body) and tick
  logic. The pilot re-plans its route at most twice a second; the pilot's own cost was not profiled on the server.
  **[experimental + rec]**
- **A headless server must not build pictures.** One bot death cost frames of 1108 and 616 ms and 27 hitches over
  100 ms within a second, from wreck and particle work on a server nobody watches; not garbage collection and not
  terrain. The fix skips wrecks and particles on a headless server; its re-measurement is missing. **[experimental]**
- Tick budget, the catch-up spiral and per-player bandwidth: `fishnet-tick-rate-and-budget` and
  `fishnet-dedicated-server`.

### On a listen host [proven + experimental + rec]

- Bots run on the host player's machine, in the process that also renders the host's game and runs the host's own
  predicted craft. Every millisecond of bot tick is a millisecond of the host's frame. **[proven]**
- The 2.4 cores above are 12 craft as a whole; the same 12 craft took 0.6 core on a dedicated server of the same
  build. The difference is the host's own client (rendering, its prediction replays), not the bots alone. A per-bot
  figure on a listen host was not measured. **[experimental + rec]**
- Budget host bots separately and lower than a dedicated box: default to one, let the host raise it, and cap it by
  the arena and a process ceiling. Each bot is one more craft every joiner downloads; host upload was 241 KiB/s per
  joiner in that run, which projects to ~21.7 Mbit/s for 11 joiners (computed, not measured). **[rec]**

## Bot count, slots and who decides [proven + rec]

- **A per-server setting.** Bots on or off and a count, validated by the server at start: at least 1 when on, at most
  a process ceiling (7 in the dogfight), at most the arena's spawn pads minus one so a human always has a pad. Human
  capacity is capped by the pads; bots are not counted against it because they take off and free the pad. The
  dogfight ran one server with 5 bots (6 humans max), one with 0 bots (4 humans) and a 1v1 server with 1 bot.
  Config loading, refusal and clamping: `fishnet-server-tools`. **[proven]**
- **Report bots apart from players** in the status endpoint and admin listings. A bot is not a connection: kick
  and ban do not apply. A fresh server reports 0 bots until the match runs. **[proven]**
- **Making room when humans join is not built.** The setting promised "fill the empty slots", but the count is fixed.
  **[rec]:** keep `bots = clamp(target - humans, 0, ceiling)`; on a join, retire a bot that is dead or respawning
  first, never one mid-fight in front of a player; on a leave, add one after a short delay; use the same spawn and
  despawn path as a player and re-run the same validation.

### On a friend's game: listen host and Unity Relay [proven + experimental]

- **The host decides, in the menu.** Bots and their count are on the host's create screen. The menu clamps the
  count to the arena (pads minus one, at most 7), and the server validates it again when the session starts: a menu
  clamp is a courtesy, not a defence. A "just start" host gets one bot; a scripted host takes the count as a launch
  argument (used by tests).
- **Joiners cannot add or remove bots, and the host cannot change the count mid-session**: in-game add or remove is
  not built. **[rec]:** a server RPC accepted only when the caller's `NetworkConnection.IsLocalClient` is true (the
  host's own client; the dogfight's server already tells the host's craft apart this way), queuing the next round's
  count through the same validator.
- **When the host leaves, the bots go with it.** The server lives in the host's process; stopping it despawns every
  object. Clients get a "host left" disconnect reason, return to the menu with a notice, and the Relay session is
  deleted, so the join code dies at once. There is no host migration. Measured in a lab between two machines; a
  test from a friend's network is still open. **[experimental]** Relay session handling: `fishnet-unity-relay`.

## Navigation in a destructible arena [proven, 2D]

Details, numbers and a flow-field sketch: `references/navigation.md`.

- **Build the grid from physics, not from art.** One cell per unit; a cell is solid when a static collider overlaps
  it (`Physics2D.OverlapBox` per cell, dynamic bodies ignored). The carved terrain colliders are then the truth.
  In 3D the counterpart is a NavMesh updated per area or a grid from `Physics.OverlapBox`. **[proven 2D, rec 3D]**
- **Rebuild on a timer, sliced, swapped whole.** Every 3 s, 8 rows per frame into a second buffer; a version counter
  tells pilots to re-plan. A blasted hole becomes a route within about 3 s. **[proven]**
- **One flow field from the goal.** A Dijkstra pass outward from the goal with a wall-clearance penalty and a threat
  penalty, no diagonal corner cutting; the bot follows it downhill. **[proven]**
- **Re-planning budget.** At most twice a second per bot, sooner when threatened, and on a grid version change.
  **[proven]**
- **Get unstuck.** Under 2.5 u moved in 2 s -> re-plan plus an escape manoeuvre. Check the way ahead with a
  hull-sized `Physics2D.CircleCast`, not a ray: a ray slipped through a thin wall the hull could not. **[proven]**
- **Refuse pockets.** A goal in a dead-end pocket (low openness) moves to open space. **[proven]**

## Targets, tactics and beatable aim [proven + experimental + rec]

Thresholds and per-weapon rules: `references/tactics-table.md`.

- **Target**: the nearest living hostile in sight range, skipping spawn-protected ones; re-pick at most every 0.75 s;
  engage inside one range and break off outside a larger one, so the bot does not flip between targets. **[proven]**
- **Aim**: first-order lead with the round's real speed (muzzle plus inherited velocity), capped at 1 s of flight;
  fire only within an aim tolerance and along a hull-wide clear line. **[proven]**
- **Weapon-aware**: a preferred range per secondary weapon; special weapons by situation; breach a destructible wall
  when the target hides behind it long enough and ammunition allows; retreat at low hull. **[proven]**
- **Beatable on purpose.** A bot reads exact state, so make it slower and less exact than the engine allows: an aim
  time and an error per cast for a cursor-aimed weapon, a pause of surprise when it is caught, bursts and pauses
  instead of perfect fire. Added after players found that bots escaped too fast; the players' verdict on the
  change is not in. **[experimental]**
- **Not built:** a general perception and reaction delay, difficulty levels, team play. **[rec]:** one difficulty
  struct per bot (reaction delay, aim error in degrees, retarget interval, fire discipline), and targets read from a
  ring buffer of past snapshots instead of the live state.

## Bots in testing [proven]

- **Load runs.** Bots are free craft: the local load lab ran 5 real clients + 7 bots = 12 craft with every weapon
  firing, for tick time, bandwidth and allocation. Method: `fishnet-net-lab`.
- **Smoke after a deploy.** One unattended probe client joins and passes only if every sample sees the expected craft
  count with exactly one owned. Expected = bots + the probe (+ humans online). A run that expected 1 craft against a
  server with one bot failed. Read the server's bot setting first.
- **Bots do not catch input races.** A scripted pilot bypasses the device callbacks where a real press-ordering bug
  lived; test real Input System events too.
- **Server bots are not lab bots.** Server bots are players; client-side lab bots drive a real client's input to test
  the netcode end to end (the co-op game's multi-client runs, `fishnet-coop-command-bus`). Use both. **[rec]**

## Contrast: hundreds of co-op NPCs by intent [proven + experimental]

| | Server bots (dogfight) | Co-op NPCs |
|---|---|---|
| Count | 0-7 per server | hundreds |
| What travels | the same per-tick input as a player | rare intents (enter, go to target, take, leave) plus 10-byte unreliable position marks, a quarter of the NPCs every 0.25 s |
| On a client | predicted like a remote craft | a puppet walks the NavMesh to the intent's target |
| Wire cost | about one craft each | 300 NPCs ~3 KB/s per guest; drift over 0.6 m fell from 19.5% to 2.6% with the marks |
| Decides | the server | the host only; puppets never make blocking decisions |

- On the co-op listen host over Relay the NPC brain runs on the host at 5 Hz, staggered. Measured: the bandwidth and
  drift above, crowd steering 0.05-0.09 ms a frame for ~50 walkers, and an offline bench of 300 NPCs at ~5.1 ms a
  frame (release player, laptop GPU, mostly drawing). The host CPU of the NPC brain in a live co-op session was not
  measured. **[experimental + rec]**
- Measure the guests too: one per-object system cost 20-110 ms a frame on guests and 0.2-4.5 ms on the host, because
  guests took a different branch; the fix is written, its measurement is pending. **[experimental]**
- Use per-tick inputs when a bot must fight under a player's rules; use intents when there are many and nothing about
  them must be exact per tick. **[rec]**

## Traps

- **Bot fires faster or turns harder than a player** -> the pilot calls the weapon or sets the body directly ->
  write only into the input struct; let the replicate's rule do the rest.
- **Bot does nothing on a dedicated server, or a client steers its own copy** -> the pilot enabled by `IsOwner` (no
  owner on the server) or left on for clients -> enable it on `IsServerInitialized && !Owner.IsValid`.
- **Clients see a bot frozen where it spawned** -> state forwarding off on the prefab: no replicates and no
  reconciles leave the server for an ownerless object -> keep `NetworkObject` state forwarding on for bot craft.
- **Bot craft teleport-like on clients, smooth on the server** -> an aggressive picture correction kicking at each
  server state, worse for a bot's frequent input changes -> a damped correction; still open, see above.
- **Server hitch of a second when a bot dies** -> wreck and particle work on a headless server -> skip pictures
  when headless; measure again.
- **Smoke test fails against a healthy server** -> the expected craft count left out the bots -> expected = bots +
  probe, read from the server's settings.
- **A host's bot count bypasses the arena limit** -> only the menu clamped it -> validate again on the server.
- **"Bots are too good"** -> they read exact, current state -> reaction delay, aim error, bursts.

## Cross-references

- `fishnet-client-prediction` for remote craft, the held input and the Sim/Seen picture correction.
- `fishnet-coop-command-bus` for NPCs synced by intent and client-side lab bots.
- `fishnet-unity-relay` for listen-host sessions, join codes and what happens when the host leaves.

## What this skill does NOT cover

- Host migration or handing bots to another machine; client-side bots that play through a real client.
- Learning AI, behaviour trees or utility AI frameworks; the pilot here is plain rules.
- Destructible terrain itself (`fishnet-destructible-terrain`) and server config or admin tools
  (`fishnet-server-tools`).

## References

- FishNet documentation:
  - Ownership: <https://fish-networking.gitbook.io/docs/guides/features/ownership>
  - Prediction, non-controlled objects:
    <https://fish-networking.gitbook.io/docs/guides/features/prediction/creating-code/non-controlled-object>
  - Prediction, controlling an object:
    <https://fish-networking.gitbook.io/docs/guides/features/prediction/creating-code/controlling-an-object>
  - Executing on server or client:
    <https://fish-networking.gitbook.io/docs/guides/features/server-and-client-identification/executing-on-server-or-client>
  - Server, client, host: <https://fish-networking.gitbook.io/docs/guides/high-level-overview/terminology/server-client-host>
- Unity 6000.6 script reference (all four exist in every Unity 6 release):
  - `Physics2D.OverlapBox`: <https://docs.unity.com/en-us/engine/6000.6/script-reference/unityengine/physics2d/overlapbox.md>
  - `Physics2D.CircleCast`: <https://docs.unity.com/en-us/engine/6000.6/script-reference/unityengine/physics2d/circlecast.md>
  - `Vector2.SmoothDamp`: <https://docs.unity.com/en-us/engine/6000.6/script-reference/unityengine/vector2/smoothdamp.md>
  - `NavMesh.Raycast`: <https://docs.unity.com/en-us/engine/6000.6/script-reference/unityengine/ai/navmesh/raycast.md>
- FishNet 4.7.5 source (relative to the package root):
  - `Runtime/Object/NetworkBehaviour/NetworkBehaviour.QOL.cs` (`IsController`)
  - `Runtime/Object/NetworkBehaviour/NetworkBehaviour.Prediction.cs` (`Replicate_Current`, `Replicate_Authoritative`,
    `Replicate_NonAuthoritative`)
  - `Runtime/Object/NetworkObject/NetworkObject.Prediction.cs` (`EnableStateForwarding`)
  - `Runtime/Managing/Prediction/PredictionManager.cs` (`GetMaximumServerReplicates`)
  - `Runtime/Managing/Server/ServerManager.QOL.cs` (`Spawn`), `Runtime/Connection/NetworkConnection.QOL.cs` (`IsLocalClient`)
  - `Runtime/Utility/Template/TickNetworkBehaviour.cs` (`TimeManager_OnTick`)
- Detailed material: `references/bot-input-loop.md`, `references/navigation.md`, `references/tactics-table.md`.
