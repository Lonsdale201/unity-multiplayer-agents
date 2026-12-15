---
name: fishnet-architecture
description: >-
  Chooses the netcode model and the hosting for a FishNet game before any RPC is written: a server-checked
  command bus (co-op, sims, builders), client-side prediction with server-final combat (fast action PvP), or
  orders plus intent / lockstep (RTS). Covers what the server must own, the two-timeline trap that draws remote
  players, rounds and explosions late even on LAN, one shared rule for client and server, hosting options
  (dedicated server, listen host, LAN, Unity Relay) with the FishNet parts each uses and what each means for
  cheating, which features are FishNet Pro-only (lag compensation, Network LOD, code stripping, NetworkTransform
  extrapolation, NetworkAnimator synchronized parameters, Yak), and sizing the match by player count. Use when
  starting a multiplayer game or a new networked mechanic, when choosing dedicated server vs listen host vs Relay,
  when asking whether a FishNet feature needs Pro, or for symptoms like desync, other players lagging behind, or
  explosions that arrive late.
metadata:
  uma-author: "Soczó Kristóf"
  uma-contact: "https://github.com/Lonsdale201"
  uma-framework: "fishnet"
  uma-version-tested: "FishNet 4.7.3 - 4.7.5 (free), Unity 6000.6"
  uma-physics: "2d and 3d"
  uma-maturity: "stable"
  uma-last-updated: "2026-12-15"
---

# FishNet: choose the model first

Pick the netcode model, the authority split and the hosting for a FishNet game before writing code, because each
choice decides which bugs the game will have. Two worked examples from games in development: a 4-player co-op simulation on a listen
host over Unity Relay (command bus), and a 2D physics dogfight with up to 12 craft at a 50 Hz tick on a dedicated
Linux server or a listen host (client-side prediction). This skill does not implement any model; it names the skill
that does.

Applies to: 2D and 3D. The rules are about authority, timelines and hosting, not about a physics engine. The examples
run on Physics2D (the dogfight) and PhysX (the co-op sim); nothing here changes between them. Both games run on the
free FishNet package; FishNet Pro was not used (see the Pro section).

Evidence marks: **[proven]** built, measured and in use in a game, **[experimental]** built but not
fully validated, **[docs]** FishNet documentation or the FishNet
4.7.5 package source (file named), **[rec]** recommendation not yet measured.

## When to use this skill

- A new multiplayer game, or a new kind of networked mechanic in an existing one.
- "It feels desynced", "the other ships lag behind", "the explosion comes late": find out which model the game runs
  and which timeline each picture lives on before touching code.
- Choosing between a dedicated server, a listen host, LAN play and Unity Relay.
- "Is this FishNet feature free or Pro?"
- Planning the player count, or raising it after the game was built for fewer.

## The three models

| | Command bus | Client-side prediction (CSP), server-final | Orders + intent / lockstep |
|---|---|---|---|
| Fits | co-op, sims, builders: few fast reactions, many objects | fast action PvP: the own craft must answer input at once | RTS: hundreds of units, orders not frames |
| Client sends | requests (commands) | input per tick (`[Replicate]`) | orders |
| Server sends | the accepted, numbered command to all | reconcile state of each predicted object | orders / intents and drift marks |
| Every machine | executes the same command | replays its own inputs from the server state | simulates units from the same orders |
| Evidence | 4-player co-op sim **[proven]** | 2D dogfight, up to 12 **[proven]** | **[rec]** |
| Load next | `fishnet-coop-command-bus` | `fishnet-client-prediction` | `fishnet-coop-command-bus` (RTS section) |

The models mix. The dogfight runs CSP for the craft and their rounds but sends terrain destruction as ordered,
quantised world events (a small command bus with an epoch and a hash), because destructible terrain cannot be
rolled back cheaply (`fishnet-destructible-terrain`).

Decide by the slowest acceptable answer to input. If a player tolerates a round trip before the world reacts (pick
up a box, place a building, order a unit), use commands. If the own avatar must move on the frame the key goes
down, predict it.

## What the server owns in every model [proven]

Damage, death, destruction, score, ammo and cooldowns, target choice, match state. A client may *predict* a hit or a
hole for the picture; it never decides one. A client-supplied HP value, a client-chosen position accepted as is, or
"the client says it hit" is a cheat path. Put the server's decision into the message that announces it (the random
roll, the outcome, the spawn id), so no client decides it again.

## The timeline trap [proven]

The classic split draws the own craft predicted in the present and every other craft, round and explosion from
buffered server history in the past (interpolation plus a display clock). The dogfight shipped that first and
measured it with a timeline audit (each client sample compared with the server's same tick, then the best time
offset searched; 50 Hz, craft 1.6 u long):

- own body: 2 ticks ahead of the server, p99 error 1.03 u. Fine.
- remote bodies simulated on the client: in the same present. Fine.
- remote **pictures**: 6-7 ticks behind the own craft (120-200 ms across the measured links), **even on LAN**;
  p90 2.9-3.7 u away from the present the own craft lives in.

Every interaction crossing that line needed a hand-written adapter: a round from the past hitting a craft in the
present, an explosion from the past pushing the own craft, a mine triggering on the present position while drawn in
the past. That one decision grew into 44 runtime files and a bug list that regressed with every fix.

**Rule:** in an action game, put everything the player sees and touches on ONE client timeline, the predicted
present.

- Own craft: CSP.
- Other craft: drawn from their own predicted bodies on the same clock. On a client, repeat the other pilot's last
  input for longer when the next one is missing (the dogfight: 15 ticks = 300 ms, a 150 ms round trip plus the
  buffers); the server and the own craft keep a short hold (5 ticks). A client never fires for another pilot, so a
  longer guess moves a picture and nothing else.
- Rounds: started on the shooter's tick, fast-forwarded on other clients from the server's birth message.
- Explosions and pushes: the same simulation function on server and client.
- The server's word arrives in the client's past and is applied by reconcile and replay. Show the correction as ONE
  time-bounded smoothing (100-150 ms), not a speed limit and not a wait.

History-based lag compensation becomes unnecessary for this design: under CSP the server processes a shot in the same
world moment the client predicted it. What remains is the remote player's input nobody can know; do not try to
compensate it. Measured after the switch, same rig: remote picture vs the own present at 80 ms RTT, p90 3.40 -> 0.67 u
and no 3 u jumps; other pilots' rounds moved from 7 ticks in the past into the present; the server's catch-up work
for late rounds fell to zero. At 150 ms RTT the price shows as more small corrections (0.5-1 u, p99 3-5 u): the
unknowable remote input.

Two timelines are not a safe fallback. Threats against the own craft (homing missiles, mines, shock waves) always look
late or wrong under them. The dogfight measured both and then deleted the two-timeline mode. When one-timeline numbers
are bad, look at the remote-input guess, the correction smoothing and the input buffer first
(`fishnet-time-and-identity`).

## One rule, two callers [proven]

Anything the client predicts and the server also computes is ONE function both call, with time and age passed in as
arguments, never read from a private clock. One evening's prediction bugs in the dogfight (cooldowns, explosion
point, push tick) were all the same bug: client and server computed one thing with two pieces of code. A weapon wired
in nine places became one asset plus one shared simulation function.

```csharp
// WRONG: two implementations, two clocks
// server: bool ready = Time.time - _lastShotTime >= _cooldown;
// client: bool ready = _localTimer <= 0f;

// RIGHT: one rule on the weapon asset; each caller passes the tick it is simulating
[CreateAssetMenu] public sealed class WeaponDef : ScriptableObject
{
    public uint cooldownTicks = 25;
    public bool Ready(uint tick, uint lastShotTick) => tick - lastShotTick >= cooldownTicks;
}
// inside [Replicate] on both sides: def.Ready(input.GetTick(), state.LastShotTick)
// a replay passes the replayed input's tick, so the answer is the same every time
```

## Hosting options

| Mode | Who runs the server | FishNet parts | Reach | Trust |
|---|---|---|---|---|
| Dedicated server | a headless process on your box or a host service | Dedicated Server build (`UNITY_SERVER`); `ServerManager` start-on-headless (default `true`); `ServerManager.SetFrameRate`; Tugboat UDP (default port 7770); `Tugboat.SetMaximumClients` | public address and port | server-authoritative |
| Listen host | one player's game: `ServerManager.StartConnection()` then `ClientManager.StartConnection()` | the same code; `IsHostInitialized`, `NetworkConnection.IsLocalClient` mark the host's own client | LAN, or a forwarded port | the host can cheat |
| LAN | a listen host or a dedicated server on the local network | Tugboat to a LAN address; discovery is your code | same subnet | as the host |
| Unity Relay | a listen host reached by join code | FishyUnityTransport (separate package) + Unity Multiplayer Services; `Multipass` keeps Tugboat beside it | anywhere, no port forward | as a listen host |

Facts behind the table **[docs]**, FishNet 4.7.5:

- FishNet supports both dedicated and listen-server models out of the box (networking-models page). A headless build
  starts the server by itself: `_startOnHeadless = true`, toggled with `SetStartOnHeadless`
  (`Runtime/Managing/Server/ServerManager.cs`).
- On server start FishNet changes the frame rate to `NetworkManager.MAXIMUM_FRAMERATE = 500` unless told otherwise
  (`ServerManager._frameRate`, `Runtime/Managing/NetworkManager.cs`). A dedicated box then burns a core idle **[proven]**:
  call `ServerManager.SetFrameRate(yourRate)`.
- Tugboat's port defaults to 7770 and its client cap to 4095 in code (`Tugboat.cs`), but a prefab can serialize less:
  a prefab admitting 8 refused players 9-12 silently while the game's config said 12 **[proven]**. Set the cap from
  the session size at start.
- LAN discovery is not part of FishNet. Tugboat bundles LiteNetLib, whose `NetManager` has `BroadcastReceiveEnabled`
  and `SendBroadcast`, but Tugboat uses neither (`Runtime/Transporting/Transports/Tugboat/LiteNetLib/`). Write the
  broadcast and the responder yourself (`fishnet-lan-discovery`).
- `Multipass` runs several transports at once. With `GlobalServerActions` (default `true`) one server start opens every
  transport's server, so a dedicated box would also open the Relay transport's port: start servers per transport.
  Pick the client transport with `SetClientTransport(...)` before every client start
  (`Runtime/Transporting/Transports/Multipass/Multipass.cs`). Relay specifics: `fishnet-unity-relay`.

### Hosting and cheating [proven reasoning, rec for your game]

| Product mode | Runs | Protection |
|---|---|---|
| Friends, LAN | listen host, direct or through a relay (Unity Relay, Steam networking) | trust only: the host can cheat |
| "New game" from a menu or browser | an on-demand dedicated server on your infrastructure; the creator picks rules and map, the server validates them | server-authoritative |
| Official servers | dedicated | server-authoritative |
| Community servers | dedicated, run by someone else | the admin can change anything: never ranked (`fishnet-community-servers`) |

- A relay only forwards packets (NAT traversal, hidden addresses); it checks nothing.
- A lobby is a control-plane object (platform SDK, Unity Gaming Services, or your own API). On start a backend
  allocates a server instance and hands players an endpoint and a short-lived join ticket.
- Ship one server binary and one server-authoritative code path; modes differ only in who runs it. Several matches
  can share a machine, each on its own UDP port. Measure one match's CPU before planning a fleet.
- A database-as-server backend (SpacetimeDB style) is also server-authoritative; it suits the meta layer (accounts,
  stats, server registry), not 50 Hz physics combat **[rec]**.

## FishNet Pro: what the free package lacks [docs]

**Not used by us.** Everything in this collection runs on the free package; no feature below was tried, measured or
validated. The table is what the documentation page "Pro, Projects, and Support" says and what the FishNet 4.7.5
free package source shows. Check the current documentation before you plan around a Pro feature.

| Feature | Pro only | What the 4.7.5 free package shows |
|---|---|---|
| Lag compensation (collider rollback) | yes | `RollbackManager.Rollback(...)` overloads have empty bodies (`Runtime/Plugins/ColliderRollback/Scripts/RollbackManager.cs`) |
| Network Level of Detail | yes | ObserverManager section "Level of Detail *", NetworkTransform "* Use Level of Detail" |
| Automatic code stripping | yes | `StripReleaseBuilds` toggle labelled "(Pro Only)" (`Runtime/Editor/Configuring/SettingsProvider.cs`) |
| NetworkTransform extrapolation | yes | "* Extrapolation" field |
| NetworkAnimator synchronized parameters | yes | "* Synchronized Parameters" field |
| Yak (offline transport) | yes | `Yak` class present, `Initialize` empty (`Runtime/Plugins/Yak/Yak.cs`) |
| Multipass, Tugboat | no | full source; the docs call Multipass "available to free users" |
| Client-side prediction | no | `[Replicate]` / `[Reconcile]`, `PredictionRigidbody`, `PredictionRigidbody2D` (`Runtime/Object/Prediction/`) |
| Dedicated server, observers and conditions | no | full source; only the LOD part of observers is Pro |

The `*` fields are explained by `PRO_ASSETS_LOCKED_TEXT`: "Fields marked with * are only active with Fish-Networking
Pro." (`Runtime/Editor/Constants.cs`). The paid projects (Lobby and Worlds, FPS Land) are separate purchases, not part
of Pro. The one-timeline CSP design above did not need lag compensation **[proven]**. According to the documentation,
it is meant for a hitscan shooter that draws remote players in the past; we have not tried it **[docs]**.

## Size the match before the architecture is final [proven]

Build and measure at the real player count early. The dogfight was built and measured at 2-4 players and then asked
for 10-12. The first limit was server CPU, about 1.3 ms per craft of a 20 ms tick (50 Hz, every client firing every
weapon continuously, 2 vCPU server), not bandwidth: 8 craft ran a 10.1 ms p50 tick, 12 craft fell into the catch-up
spiral. Bandwidth grows roughly with N squared (every client receives every craft): about 225 KiB/s per client at 12
craft, mostly reconcile, projectile moves and replicate traffic. Every client also replays every round in flight,
and more remote players mean more corrections. Tick budget: `fishnet-tick-rate-and-budget`; capacity numbers and the
load lab: `fishnet-dedicated-server`, `fishnet-net-lab`.

## Traps

- **Other players look 120-200 ms behind even on LAN** -> remote pictures drawn from interpolated server history
  while the own craft is predicted in the present -> one client timeline (above).
- **Each fix to a cross-timeline interaction breaks another** -> adapters between the past and the present -> remove
  the second timeline instead of adding adapters.
- **Client and server disagree on a cooldown or an explosion point** -> two implementations, two clocks -> one rule,
  two callers, ticks passed in.
- **Lag compensation calls do nothing** -> the free package's `RollbackManager` methods are empty -> a design that
  does not draw targets in the past (what the dogfight did), or FishNet Pro (not tried here).
- **Extrapolation or LOD switched on, no change** -> the field is marked `*`, Pro only -> do not plan bandwidth around it.
- **A dedicated server uses a full core with two players** -> FishNet raised the frame rate to 500 ->
  `ServerManager.SetFrameRate`.
- **Players past 8 refused, no error** -> the transport prefab's client cap is lower than the game's max ->
  `Tugboat.SetMaximumClients(maxPlayers)` before the server starts.

## Cross-references

- `fishnet-client-prediction` for building the predicted craft, rounds and pushes.
- `fishnet-coop-command-bus` for the command model, late joiners and the RTS notes.
- `fishnet-dedicated-server` for the headless build, deploy, capacity and bandwidth.

## What this skill does NOT cover

- Implementing any model (load the skill in the model table).
- Relay, lobby, matchmaking or session service setup, and LAN discovery code.
- Buying or installing FishNet Pro.
- Non-FishNet stacks (Netcode for GameObjects, Photon, Mirror).

## References

- FishNet documentation:
  - Pro, Projects, and Support: https://fish-networking.gitbook.io/docs/overview/readme/pro-projects-and-support
  - Networking models: https://fish-networking.gitbook.io/docs/guides/high-level-overview/networking-models
  - Server hosting terminology: https://fish-networking.gitbook.io/docs/guides/server-hosting/terminology
  - Prediction: https://fish-networking.gitbook.io/docs/guides/features/prediction
  - Lag compensation: https://fish-networking.gitbook.io/docs/guides/features/lag-compensation
  - Level of Detail (Pro): https://fish-networking.gitbook.io/docs/guides/features/level-of-detail
  - Tugboat: https://fish-networking.gitbook.io/docs/fishnet-building-blocks/transports/tugboat
  - Multipass: https://fish-networking.gitbook.io/docs/fishnet-building-blocks/transports/multipass
  - Yak (Pro): https://fish-networking.gitbook.io/docs/fishnet-building-blocks/transports/yak-pro-feature
  - FishyUnityTransport: https://fish-networking.gitbook.io/docs/fishnet-building-blocks/transports/fishyunitytransport
  - Building a dedicated server: https://fish-networking.gitbook.io/docs/tutorials/simple/building-a-dedicated-server
- Unity documentation:
  - Dedicated Server: https://docs.unity.com/en-us/engine/6000.6/manual/platform-specific/dedicated-server.md
  - Relay: https://docs.unity.com/ugs/en-us/manual/relay/manual/introduction
- FishNet source (4.7.5, paths relative to the package root):
  - `Runtime/Managing/Server/ServerManager.cs` (`_startOnHeadless`, `SetStartOnHeadless`, `_frameRate`, `SetFrameRate`)
  - `Runtime/Managing/NetworkManager.cs` (`MAXIMUM_FRAMERATE = 500`, `FISHNET_VERSION`)
  - `Runtime/Transporting/Transports/Tugboat/Tugboat.cs` (`_port = 7770`, `_maximumClients = 4095`, `SetMaximumClients`)
  - `Runtime/Transporting/Transports/Multipass/Multipass.cs` (`GlobalServerActions`, `SetClientTransport`)
  - `Runtime/Plugins/ColliderRollback/Scripts/RollbackManager.cs`, `Runtime/Plugins/Yak/Yak.cs`
  - `Runtime/Editor/Constants.cs`, `Runtime/Editor/Configuring/SettingsProvider.cs`,
    `Runtime/Managing/Observing/Editor/ObserverManagerEditor.cs`,
    `Runtime/Generated/Component/NetworkTransform/Editor/NetworkTransformEditor.cs`,
    `Runtime/Generated/Component/NetworkAnimator/Editor/NetworkAnimatorEditor.cs`
  - `Runtime/Object/Prediction/` (`PredictionRigidbody.cs`, `PredictionRigidbody2D.cs`, `Interfaces.cs`)
