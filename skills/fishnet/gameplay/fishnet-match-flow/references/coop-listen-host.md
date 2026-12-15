# The co-op listen host over Relay: session flow

The second worked example: a 4-player co-op simulation (listen host over Unity Relay, server-checked commands,
hundreds of NPCs). FishNet 4.7.3 (free), Unity 6000.6, Multiplayer Services 2.4.1 with raw Relay allocations,
FishyUnityTransport 2.0.0-pre.2. All of it **[proven]** in that game unless marked. Not compiled as written here. The
Relay and transport details (Sessions API vs raw allocations, the guest's Relay data, the driver left open after a
failed join, queue sizes, timeouts) live in `fishnet-unity-relay`; the world sync in `fishnet-coop-command-bus`.

## There is no round

The "match" is a session on a save slot: the host picks a new game or a save from a list, plays, saves, and continues
another day. No score, no rounds, no rematch. Everything below is about getting in, staying consistent and getting out.

## One session component

- It sits on the NetworkManager object and survives scene loads. Re-entering the title scene creates a second copy;
  the newcomer destroys itself.
- It subscribes once to `ServerManager.OnServerConnectionState`, `ClientManager.OnClientConnectionState` and
  `ServerManager.OnRemoteConnectionState`, and unsubscribes on destroy.

## Solo, host, join

| Path | Steps | Status lines the player sees |
|---|---|---|
| Solo | transport on loopback, server and own client started; nobody can join; same code path as a host | "Solo game" |
| Host | sign in (anonymous, one profile per name and install path), allocation for `MaxPlayers - 1` guests, join code, transport given the Relay data (`"dtls"`), server and own client started; on `Started` the store scene as a global scene with `ReplaceOption.All`, behind a loading screen | "Signing in...", "Opening the store to others...", "Hosting, code X" |
| Join | code trimmed and upper-cased, empty refused ("Type the code first."), sign in, join the allocation, Relay data, client started; FishNet brings the guest into the host's global scene | "Connected", or "full", or "Could not reach the store" |

```csharp
// Host (raw allocations, Multiplayer Services 2.4.1; the Sessions API wraps the same steps).
Allocation allocation = await RelayService.Instance.CreateAllocationAsync(MaxPlayers - 1);
JoinCode = await RelayService.Instance.GetJoinCodeAsync(allocation.AllocationId);
_transport.SetRelayServerData(allocation.ToRelayServerData("dtls"));
_nm.ServerManager.StartConnection();
_nm.ClientManager.StartConnection();
// OnServerConnectionState(Started) -> LoadGlobalScenes(new SceneLoadData(storeScene) { ReplaceScenes = ReplaceOption.All })
```

- **The join times out.** 30 s without `Started`, then the client is stopped and the player told "could not reach".
  Before the timeout a test guest sat on "Connecting..." for seven minutes.
- **A full session says so only in the log.** The Relay refusal is an error line containing "maximum connected
  players". While joining, the session listens on `Application.logMessageReceivedThreaded` and turns that line into
  "The store is full: 4 players at most."
- **A failed join leaves the transport's driver open** in FishyUnityTransport 2.0.0-pre.2; the session closes it on
  the client's stop (see `fishnet-unity-relay`).

## Spawning

- On `SceneManager.OnClientPresenceChangeEnd` with `Added` for the store scene, the server gives the connection a
  number n (a counter reset when the server starts) and spawns the player at the door offset by `0.8 * ((n - 1) % 4)`.
- The spot goes through a free-floor search: rings 0.4 m apart up to 4 m, 12 directions per ring, a downward raycast
  that must hit level floor at the door's height, then `Physics.CheckCapsule` for the body. A fixed spot once put a
  joiner between a new shelf and a wall; physics pushed it through the wall and it fell forever.
- `ServerManager.Spawn(go, conn, scene)`, then the player number goes into a SyncVar.
- A fall net: a player below y -20 is put back on a free spot.

## Late guests

A gzipped snapshot (containers, stock, prices, fixtures, money, a half-done sale at a till, the rule set) plus the
commands after it. The rule set is parsed first and applied before the world is restored; an old save without one plays
the standard set. Two guests joining at once overflowed the transport's packet queue with snapshots; the queue size is
in `fishnet-unity-relay`. The method: `fishnet-coop-command-bus`.

## The rule set is the game mode

A game mode is a rule set chosen at "new game". Play a **copy** of the asset, never the asset in `Resources` (a write
into it persists in the editor). The chosen set travels in the snapshot, so a late guest runs the host's rules, and the
static holding it is reset at `SubsystemRegistration`.

## Leaving

- **A guest leaves:** on `ServerManager.OnRemoteConnectionState` `Stopped`, the leaver's objects are still in
  `conn.Objects`; the host publishes, as that player, the put-down of whatever they held, where they stood. A guest
  machine that sees the leaving copy with something in hand gives it stand-in hands until the put-down arrives.
- **The host leaves:** it saves first, then `ServerManager.StopConnection(true)` (disconnect messages to clients
  first) and stops its own client. Every guest's client stops; the guest closes its transport, cancels any loading
  screen, shows "Disconnected" and loads the title scene. The game ends for everybody; FishNet 4.7.5 offers no host
  migration **[docs]**.
- **A guest's client stops for any reason** (host gone, refused, timed out): one handler picks the message (full,
  unreached, disconnected) and always returns to the title, never leaving a loading screen over it.

## What it would take to continue without the host [rec]

Not built. The host's save is the continuation: the same host reloads it later. Continuing at once would need the
newest world on a guest (each guest holds the full state after its snapshot plus commands), a new allocation and code,
and every other guest reconnecting; none of it is provided by FishNet or Relay.
