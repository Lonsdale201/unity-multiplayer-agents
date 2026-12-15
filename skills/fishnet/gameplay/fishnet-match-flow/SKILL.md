---
name: fishnet-match-flow
description: >-
  Runs the match lifecycle on a FishNet server, from the first hello to the next match, on a dedicated server or a
  listen host whose host also plays. Covers starting a friends' match from the menu with a Relay join code as the
  invite, the join handshake and one-craft-per-connection spawning from SceneManager.OnClientPresenceChangeEnd,
  spawn-point choice and spawn grace, rounds, the break and the match end as pure rules, the scoreboard and a kill
  feed that carries the weapon id, match state sent as deltas, rematch without a reload, map rotation through
  LoadGlobalScenes, server-spawned pickups with an on/off switch, late joiners,
  players and the host leaving (FishNet 4.7.5 has no host migration), an empty server, and what a new match must
  reset. Use when a player shows twice on the scoreboard after rejoining, the kill feed names the wrong weapon, two
  respawns land on one spot, old state survives a rematch, clients do not come back after a map change, or guests sit
  in an empty arena after the host quit.
metadata:
  uma-author: "Soczó Kristóf"
  uma-contact: "https://github.com/Lonsdale201"
  uma-framework: "fishnet"
  uma-version-tested: "FishNet 4.7.3 - 4.7.5 (free), Unity 6000.6, Multiplayer Services 2.4.1 - 2.5.1"
  uma-physics: "2d and 3d"
  uma-maturity: "stable"
  uma-last-updated: "2026-12-15"
---

# FishNet match flow: join, spawn, rounds, rematch, rotation, leaving

Run a match on a FishNet server from the first hello to the next match: who gets a body and where, when a round ends,
how the scoreboard and the kill feed reach clients, how a rematch or a map change resets the world without stale
state, and what happens when a player or the host leaves. Two worked examples: a 2D physics dogfight (PvP, up to 12
craft, 50 Hz tick, client prediction with server-final combat, dedicated Linux servers and listen hosts) and a
4-player co-op simulation (listen host over Unity Relay, server-checked commands, hundreds of NPCs). It does not cover
bots, destructible terrain or server configuration (`fishnet-server-bots`, `fishnet-destructible-terrain`,
`fishnet-community-servers`).

Applies to: 2D and 3D. The lifecycle needs no physics engine; free-spot checks use `Physics2D.OverlapCircle` in the
dogfight and a raycast plus `Physics.CheckCapsule` in the co-op game.

Evidence: **[proven]** built and measured in one of the two games, **[docs]** FishNet 4.7.5 source or documentation
(file named), **[rec]** not measured or not finished in the source game.

## When to use this skill

- Building join, spawn, rounds, match end, rematch or map rotation; adding a scoreboard, kill feed or pickups.
- Starting and ending a friends' match from the menu; the join code as the invite.
- Symptoms: a rejoining player listed twice; the feed shows another weapon's icon; two respawns inside each other;
  the next host gets no bots or a client no craft; projectiles or holes survive a rematch; clients stay in the old
  scene after a map change; a guest waits on "Connecting..." for minutes; guests sit in an empty arena after the host
  quit.

## The lifecycle at a glance

1. **Start**: a dedicated server from its config, a listen host from the menu, or solo (a host nobody can join).
2. **Global scene**: once started, the server loads the arena with `LoadGlobalScenes`; every client follows.
3. **Join**: hello; the world (epoch, settings, current state) to that connection; one craft per ready connection.
4. **Rounds**: the authority judges each kill against pure rules; a break; the next round.
5. **Match end**: rematch in place (new epoch, every craft relaunched) or rotation to the next scene.
6. **Leaving**: FishNet despawns what the leaver owned; the match forgets them.
7. **Host leaves**: on a listen host the session ends for everybody.

## Starting a match [proven]

- One validator for every source of settings (menu, server config, a future message), run on the server path too.
- Reset per-session statics (notices, claims, counters) before the session starts: with domain reload off they keep
  the last session's values.
- Load the scene only after `ServerManager` reports `Started`. Loading at once failed with "the server is not active".
  Use `ReplaceOption.All` so the menu scene goes.
- The client never picks the arena: FishNet loads the server's global scenes for each authenticated client
  (`SceneManager.OnClientAuthenticated`, `_globalScenes`) **[docs]**.
- Solo is a listen host bound to loopback that nobody can join, so solo and multiplayer share every line (co-op game).

```csharp
public void StartHost(MatchSettings wanted)
{
    if (!MatchSettings.Validate(ref wanted, out string why)) { ShowError(why); return; }
    Session.Begin(wanted);                            // clears last session's statics first
    _nm.ServerManager.OnServerConnectionState += OnServerState;
    _nm.ServerManager.StartConnection();
    _nm.ClientManager.StartConnection();              // the host plays
}

void OnServerState(ServerConnectionStateArgs args)
{
    if (args.ConnectionState != LocalConnectionState.Started) return;
    _nm.ServerManager.OnServerConnectionState -= OnServerState;
    _nm.SceneManager.LoadGlobalScenes(new SceneLoadData(_arenaScene) { ReplaceScenes = ReplaceOption.All });
}
```

**The join code is the invite [proven].** The host's screen shows the code; guests type it. Trim and upper-case it,
refuse an empty one, and time the join out (30 s; without a timeout a guest sat on "Connecting..." for seven minutes).
Over raw Relay allocations a full session showed only as a log line ("maximum connected players"); the co-op game
watches `Application.logMessageReceivedThreaded` while joining and says "full". Sessions, codes and the transport:
`fishnet-unity-relay`.

## Join handshake and the spawn invariant [proven]

- The client sends a hello (protocol version, scene name, profile) once a second until it has accepted a world epoch.
- The server refuses a protocol mismatch with a reason code before disconnecting, with `Disconnect(false)` so the
  queued verdict is sent first **[docs: `NetworkConnection.Disconnect(bool immediately)`]**. A hello from another
  scene is not ready yet (log it).
- On a good hello: store the profile, announce "joined", then to **that connection only**: world begin (epoch,
  scene, session settings), announced future events, pickups, terrain state, live projectiles as births, a full match
  frame. Then fill.
- **One craft per connection is an invariant, not an event handler.** `Fill()` runs from
  `SceneManager.OnClientPresenceChangeEnd` (`Added`) and when the arena registers; whichever comes first, the second
  converges. "Has a craft" is read from `conn.Objects`, never from a list of your own.

```csharp
void Fill()
{
    if (!_nm.ServerManager.Started || _arena == null) return;
    foreach (NetworkConnection conn in _nm.ServerManager.Clients.Values)
    {
        if (!conn.IsActive || !_ready.Contains(conn) || !conn.Scenes.Contains(_arena.gameObject.scene)) continue;
        if (OwnsCraft(conn)) continue;
        NetworkObject craft = _arena.Build(conn.ClientId, _profiles[conn]);  // slot = ClientId, name re-capped here
        _nm.ServerManager.Spawn(craft, conn);
    }
}
static bool OwnsCraft(NetworkConnection conn)
{
    foreach (NetworkObject nob in conn.Objects) if (nob.GetComponent<NetworkedCraft>() != null) return true;
    return false;
}
```

- Departures are FishNet's: on disconnect it despawns what the connection owned unless the object prevents it
  (`ServerObjects.ClientDisconnected`, `PreventDespawnOnDisconnect`) **[docs]**.

## Spawn choice, grace and spectating [proven]

- A pure rule with a ladder: a spot free **and** unclaimed; else unclaimed even if occupied (a bump beats not
  respawning); else any. Scan from `roll % count` round the list, never repeated random draws. Claims last 0.25 s so two
  deaths in one frame do not share a spot. Roll from frame count + slot x a prime, never an instance id.
- Refuse a claim stamped later than now. A claim left from the previous session's clock (domain reload off) made every
  spot "claimed": the next host got no bots, a client no craft. Reset such statics at `SubsystemRegistration`.
- Co-op: search rings 0.4 m apart up to 4 m (floor raycast plus capsule check); a fixed spot pushed a joiner through a
  wall and it fell forever. A fall net below the floor returns a player to a free spot.
- Spawn grace, 1 s, time-based on the shared gameplay clock: no damage, no push, a blink. Without it the host was
  blasted off its spot and killed three times in 20 s.
- After death, presentation only: 2 s on the own wreck, then the watched craft if alive, else the nearest living
  team-mate, else the killer, else the nearest living craft. Snap home on respawn.

## Rounds, the break and the match end [proven]

- Pure, unit-tested rules: `JudgeRound` checks the kill limit, then the time (both 0 = never ends, practice);
  `MatchOver` = `maxRounds > 0 && finished >= maxRounds`; a team-mate kill never counts, whatever friendly fire says.
  Code: `references/match-code.md`.
- The match is a listener: the authority polls the kill registry's event counter each frame. Combat code never calls
  the match.
- The break (round over or match over): damage refused so the score stays final, pushes refused, and a halt on three
  paths: inside the predicted input, the server holding from its own match state (a late or modified input cannot fly
  through), and other clients' pictures following the local match. Use a holding force, not a velocity set. Own craft
  went from 21-36 u/s to 0 within 0.6 s, bots in about 1 s.
- Timers travel as "elapsed" and "next in"; the client sets its own start = now - elapsed.

## Scoreboard and kill feed [proven]

- One kill credit per victim, taken by the last attacker: attacker id, team, name captured at hit time, **weapon id**,
  distance, time. Death judges by a 6 s credit window (Kill, Crash, Suicide) and removes the credit, so a respawned
  craft that crashes later is not credited to the old shooter.
- **Carry the exact weapon id** from every damage call site to the kill fact; the client looks it up in one list of
  all weapons. Guessing from a cause string showed the wrong icon: one cause covered four primary guns. Keep the name
  guess only as a fallback for a path that forgot the id; adding the id was a protocol bump.
- The feed is a ring (32) plus a total sequence; the client mirrors it with one function that also handles duplicate
  frames, a client further behind than the ring and a joiner at watermark 0 (`references/match-code.md`).
- Score lines are keyed by the player's object. On its `OnStopNetwork` remove the line and remember the id as departed,
  so a late credit (a charge left behind) does not bring it back. A rejoin is a new object and starts at nought.

## Match state as deltas [proven]

Every 10 ticks (5 per second at 50 Hz); lines, feed and notices are `null` when unchanged and the client keeps what it
has; a full frame every 100 ticks, on a new epoch and to a joiner (to that connection only, not counted as sent).
Before: the whole scoreboard, a 32-line feed and the notices five times a second, ~600 strings/s per client, 8.4-9.2
KiB/s. After: 2.3 KiB/s per client (4 clients + 3 bots, 50 Hz). Standings carry no Unity ids. Code:
`references/match-code.md`.

## Rematch without a reload [proven]

On the authority, in this order: clear score lines and team kills; advance the feed watermark to the event count (do
not clear the feed: it is history, and the watermark stops re-scoring); reset terrain; relaunch every craft (its life
version goes up); clear pickups; reset the world **last** (new epoch, live projectiles destroyed, queues cleared, new
terrain checkpoints), then send each ready connection world begin + full state. Clients run nothing of their own: the
new epoch clears their pictures and the craft refit when their life counter moves.

## Map rotation with a scene change [proven; manual verdict open]

- A rotation-only hook decides at rematch time whether the scene changes; it is set only on a dedicated server with a
  rotation, so a listen host always rematches. An admin queue or restart overrides the next arena.
- `LoadGlobalScenes(new SceneLoadData(next) { ReplaceScenes = ReplaceOption.All })`: FishNet takes every client; each
  sees a new arena, starts a new world epoch and says hello again, and the invariant spawns them as fresh joiners.
  Connections that moved with the scene get no second "joined" notice.
- Skip arenas the server cannot load or with fewer spawn spots than seats, with a log line.
- Lab: 7 switches, 0 exceptions, own craft back in 1.0-1.9 s. Open: the end screen does not say what comes next.
- A client joining while the scene changes: `fishnet-dedicated-server`
  ([rejoin-scene-state.md](../../hosting/fishnet-dedicated-server/references/rejoin-scene-state.md)). A scripted
  client kicked by the server rejoined at once because its menu re-ran the launch-argument join: remember the kick.

## Pickups with an on/off switch [proven]

The authority spawns them on the tick at random open points, rolled once on the server; a craft takes one only if it
wants it; effects go into state that already travels, so no new prediction. Wire: the whole list on change and to a
joiner, a take event for the burst, both with the epoch. Switch: on by default for a menu host, off on a dedicated
server unless its config asks, so a measured setup never meets a random refill. Detail: `references/match-code.md`.

## Late joiners, leavers and an empty server

- Late joiner: the full state to that connection, never a broadcast; announced future events, not past ones
  (`fishnet-time-and-identity`). In the co-op game a snapshot plus the commands after it (`fishnet-coop-command-bus`).
- Leaving mid-round: name the leaver from the stored profile, not the ready set (pruned by `IsActive` before the
  transport event arrives). Co-op: the host publishes, as the leaver, the put-down of what they held; guests show
  stand-in hands until it arrives **[proven]**.
- Empty server: **not finished in the source game** **[rec]**. The match and the rotation keep running with bots or
  nobody. Consider resetting the match when the last human leaves, pausing rotation, and idling at a low frame rate.

## The host is a player and the server

- Host leaves = the match ends **[proven]**. A guest treats a client stop it did not ask for, on a connection that had
  been made, as "host left" and returns to the menu (~3 s over Relay). Leaving through the menu, a refusal at the door
  and a join that never connected are three other reasons; keep them apart.
- FishNet 4.7.5 has **no host migration**: no code in the package source and no page in the documentation index
  **[docs]**. Building one means moving the server's state to a guest and reconnecting everybody; not tried here.
- Ending from the menu: the co-op host saves first, then `ServerManager.StopConnection(true)` (sends a disconnect to
  clients first) **[docs: `Runtime/Managing/Server/ServerManager.cs`]**; delete the Relay session so the code dies.

## Second worked example: the co-op listen host over Relay [proven]

Title screen: Solo, Host or Join by code. Host: sign in, a Relay allocation for 3 guests, the code, server and own
client started, the store scene loaded as a global scene behind a loading screen once the server is started. Join:
the code, sign in, the client started; FishNet brings the guest into the store scene. Spawn on presence change at the
door, offset by player number, through the free-spot search. A late guest gets a gzipped snapshot plus the commands
after it. No rounds and no score: the "match" is a save slot that the host plays, saves and continues later; the rule
set chosen at "new game" travels in the snapshot and is applied before the world. Flow and traps:
`references/coop-listen-host.md`.

## What a new match must reset

| Item | How | Evidence |
|---|---|---|
| World epoch | +1; every world message carries it; clients drop others | [proven] |
| Life version per craft | +1 on relaunch; an input of another life replays as default | [proven] |
| Kill credits, score lines, team kills | cleared; feed watermark advanced, feed kept | [proven] |
| Live projectiles, event queues, confirmations | destroyed / cleared before the epoch goes up | [proven] |
| Terrain | reset first, new checkpoints in the new epoch | [proven] |
| Pickups | cleared, an empty list sent | [proven] |
| Spawn claims, session notices, per-session statics | cleared at session start and at `SubsystemRegistration` | [proven] |
| Pooled objects of the old world (effects, proxies) | returned to their pools on the epoch change | [rec] |

## Traps

- **A rejoining player appears twice** -> lines keyed by object, HUD filtered by name -> forget on `OnStopNetwork`.
- **The feed shows another weapon's icon** -> the client guessed from a cause string -> carry the weapon id.
- **The next host has no bots, a client no craft** -> a stale spawn claim from the last session's clock -> refuse
  claims later than now; reset statics at `SubsystemRegistration`.
- **"The server is not active" on scene load** -> `LoadGlobalScenes` before `Started` -> wait for `Started`.
- **A joiner falls through the world** -> a fixed spot that was occupied -> free-spot search plus a fall net.
- **The score changes in the break** -> late damage or a late input -> refuse damage; hold on the server too.
- **Old rounds are scored again after a rematch** -> feed cleared or watermark reset -> advance the watermark.
- **A respawned craft's crash is credited to the old shooter** -> the credit survived death -> remove it on death.
- **Guests sit in an empty arena after the host quit** -> an unrequested client stop not treated as a loss -> detect
  it and return to the menu with a reason.

## Cross-references

- `fishnet-time-and-identity` for the world epoch, life versions, shared clocks and announced future events.
- `fishnet-unity-relay` for sessions, the join code and leaving without ending the next game.
- `fishnet-coop-command-bus` for the co-op game's late-join snapshot, commands and leaving players.

## What this skill does NOT cover

- Bots and how they fill seats: `fishnet-server-bots`.
- The terrain itself and its reset on a new epoch: `fishnet-destructible-terrain`.
- Server configuration and community rule switches (kill limit, rounds, pickups): `fishnet-community-servers`.
- Matchmaking, lobbies with data, ranking, accounts and persistence across sessions.
- Host migration (not in FishNet 4.7.5 free).

## References

- FishNet documentation:
  - <https://fish-networking.gitbook.io/docs/guides/features/scene-management>
  - <https://fish-networking.gitbook.io/docs/guides/features/scene-management/loading-scenes>
  - <https://fish-networking.gitbook.io/docs/guides/features/scene-management/scene-events>
  - <https://fish-networking.gitbook.io/docs/guides/features/networked-gameobjects-and-scripts/spawning>
  - <https://fish-networking.gitbook.io/docs/tutorials/simple/making-a-custom-player-spawner/on-scene-load>
  - <https://fish-networking.gitbook.io/docs/guides/features/network-communication/broadcasts>
  - <https://fish-networking.gitbook.io/docs/guides/high-level-overview/terminology/server-client-host>
- Unity documentation:
  - <https://docs.unity.com/en-us/engine/6000.6/script-reference/unityengine/runtimeinitializeloadtype/subsystemregistration>
  - <https://docs.unity.com/en-us/engine/6000.6/script-reference/unityengine/application/logmessagereceivedthreaded>
  - <https://docs.unity.com/en-us/mps-sdk/delete-a-session>
- FishNet source (paths relative to the package root, 4.7.5):
  - `Runtime/Managing/Scened/SceneManager.cs` (`LoadGlobalScenes`, `OnClientPresenceChangeEnd`,
    `OnClientAuthenticated`, `_globalScenes`); `Runtime/Managing/Scened/Events/ClientPresenceChangeEventArgs.cs`;
    `Runtime/Managing/Scened/LoadUnloadDatas/SceneLoadData.cs` (`ReplaceScenes`)
  - `Runtime/Managing/Server/ServerManager.cs` (`OnServerConnectionState`, `Started`, `Clients`, `StopConnection`,
    `OnRemoteConnectionState`); `Runtime/Managing/Server/ServerManager.QOL.cs` (`Spawn`)
  - `Runtime/Connection/NetworkConnection.cs` (`Objects`, `Scenes`, `IsActive`, `Disconnect`)
  - `Runtime/Managing/Server/Object/ServerObjects.cs` (`ClientDisconnected`);
    `Runtime/Object/NetworkObject/NetworkObject.cs` (`PreventDespawnOnDisconnect`)
- Detailed material: `references/match-code.md`, `references/coop-listen-host.md`.
