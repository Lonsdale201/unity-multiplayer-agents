---
name: fishnet-unity-relay
description: >-
  Lets friends join a FishNet listen host by a join code through Unity Relay, next to an existing direct
  transport. Covers linking a Unity Cloud project, the Multiplayer Services Sessions API (CreateSessionAsync,
  JoinSessionByCodeAsync, WithRelayNetwork) with a custom FishNet INetworkHandler versus raw RelayService
  allocations, FishyUnityTransport beside Tugboat through Multipass (SetClientTransport, GlobalServerActions,
  SetStartOnHeadless), the guest's Relay data arriving in RelayServerData rather than RelayClientData ("You must
  call SetRelayServerData() at least once before calling StartClient"), the transport driver left open after a
  failed join, MaxPacketQueueSize and DisconnectTimeoutMS, one Authentication profile per process, the join-code
  alphabet, and leaving without a late StopAsync ending the next game. Use for "join code", "play with friends
  behind NAT", "no port forwarding", Relay, Multipass or FishyUnityTransport, or when a second copy of the game on
  one machine cannot join the first.
metadata:
  uma-author: "Soczó Kristóf"
  uma-contact: "https://github.com/Lonsdale201"
  uma-framework: "fishnet"
  uma-version-tested: "FishNet 4.7.5 (free), Unity 6000.6, Multiplayer Services 2.5.1, FishyUnityTransport 2.0.0-pre.2"
  uma-physics: "none"
  uma-maturity: "stable"
  uma-last-updated: "2026-12-15"
---

# FishNet over Unity Relay: a join code instead of a port forward

Add Unity Relay to a FishNet game so a friend joins a listen host by typing a six-character code, while LAN and
dedicated servers keep their direct transport. Worked examples: a 2D physics dogfight (PvP up to 12, client
prediction, Tugboat for LAN and dedicated servers) that added Relay through the Sessions API, and a 4-player co-op
simulation that ran on Relay first with raw allocations. This skill does not cover matchmaking, session browsing,
host migration, or Netcode for GameObjects.

Applies to: any FishNet game. Networking only; no physics engine involved.

Evidence marks: **[proven]** built, measured and in use in a game, **[experimental]** built but not
fully validated, **[docs]** documentation or package source
(version and file named), **[rec]** recommendation not yet measured.

## When to use this skill

- "Let friends join without port forwarding", "give the host a join code", "NAT", "Relay".
- The code uses `MultiplayerService`, `SessionOptions`, `INetworkHandler`, `RelayService`, `Multipass`,
  `FishNet.Transporting.UTP.UnityTransport`.
- The guest logs `You must call SetRelayServerData() at least once before calling StartClient.`
- A second join after a failed one does nothing; `Unable to queue packet` under load; a dedicated server opens a port
  it should not; two copies on one PC cannot join each other.

## When Relay, and what it is not

- Relay is for **friends behind routers**. Nobody forwards a port; the host reads out a code. The host is still the
  FishNet server, so the trust model is a friends' game. Public matches stay on dedicated servers
  (`fishnet-architecture`).
- It does not replace LAN or a dedicated server. Keep the direct transport (Tugboat) and add Relay **beside** it
  through Multipass. A game that swaps its only transport for Unity Transport loses the dedicated path.
- [docs] All traffic goes through one Relay region, chosen by QoS unless you pass one. A session holds at most 150
  players. A Relay server drops a client after 10 s without traffic (60 s for a host alone before anyone connects).
- [proven] The host uploads to each joiner what a dedicated server would send. Dogfight, 12 craft, everyone firing
  every weapon (an upper bound): ~240 KiB/s per joiner, ~21 Mbit/s for 11 joiners; ~180 KiB/s per joiner without the
  firing. The listen host used 2.4 cores (it also renders and flies its own craft) against 0.6 for a dedicated
  server process running the same match. Size the player count for a home upload.
- Free-tier and pricing limits change: read Unity's pricing page before promising a player count.

## Setup [proven]

- **Link a Unity Cloud project** (Project Settings > Services, or the Unity CLI). An open editor keeps the old link
  and can write it back: close the editor, link, reopen, and read `CloudProjectSettings.projectId`. Relay and Lobby
  answered on a brand-new cloud project with no dashboard step.
- **Packages**: `com.unity.services.multiplayer` (2.5.1 pulls in Services Core, Authentication and Unity Transport)
  and FishyUnityTransport (`https://github.com/ooonush/FishyUnityTransport.git?path=Assets/FishNet/Plugins/FishyUnityTransport#2.0.0-pre.2`;
  asmdef `FishyUnityTransport`, namespace `FishNet.Transporting.UTP`). The networking asmdef references
  `FishyUnityTransport`, `Unity.Networking.Transport`, `Unity.Services.Core`, `Unity.Services.Authentication`,
  `Unity.Services.Multiplayer`.

## Sessions API or raw allocations [proven + docs]

- **Raw `RelayService`** (the co-op sim): `CreateAllocationAsync(maxConnections)`, `GetJoinCodeAsync(allocationId)`,
  `JoinAllocationAsync(code)`, then `allocation.ToRelayServerData("dtls")` into the transport. It works; the game then
  owns the code, the keep-alive and the clean-up.
- **Sessions** (the dogfight; Unity's recommended path): one private session gives the code, the Relay allocation,
  the heartbeat and deletion. FishNet has no built-in integration, so supply an `INetworkHandler`
  (Multiplayer Services 2.5.1 `INetworkHandler.cs`: "Implement this interface ... to use sessions with a custom
  netcode solution").

```csharp
var host = await MultiplayerService.Instance.CreateSessionAsync(
    new SessionOptions { Name = name, MaxPlayers = max, IsPrivate = true }
        .WithRelayNetwork()                                   // region by QoS
        .WithNetworkHandler(new FishNetSessionHandler(max)));
string code = host.Code;                                     // show it to the host

var guest = await MultiplayerService.Instance.JoinSessionByCodeAsync(code,
    new JoinSessionOptions().WithNetworkHandler(new FishNetSessionHandler(0)));
```

- `StartAsync` must return only when the game **listens (host) or is connected (guest)**, and throw to fail the
  session call [docs, `INetworkHandler.cs`]. Poll `ServerManager.Started` / `ClientManager.Started` with a timeout
  (15 s worked).

## The guest's Relay data is in RelayServerData [proven + docs]

`NetworkConfiguration.RelayClientData` is documented as the client's data and `RelayServerData` as "not available"
for a client. Multiplayer Services 2.5.1 (`NetworkModule.cs`) fills `RelayClientData` only under
`ENTITIES_NETCODE_AVAILABLE`; the guest's join allocation arrives in `RelayServerData`. Read the doc's way, the
transport got an empty struct and logged `You must call SetRelayServerData() at least once before calling
StartClient.` The package's own GameObjects handler passes `RelayServerData` for both roles. Do the same:

```csharp
public async Task StartAsync(NetworkConfiguration c)
{
    bool host = c.Role != NetworkRole.Client;
    RelayServerData relay = c.RelayServerData;                              // both roles
    if (!host && relay.Equals(default(RelayServerData))) relay = c.RelayClientData;
    if (!(host ? NetStart.StartRelayHost(relay, _maxPlayers) : NetStart.StartRelayClient(relay)))
        throw new InvalidOperationException(NetStart.LastReason);
    string failure = await NetStart.WaitForStart(host, timeoutSeconds: 15f);
    if (failure.Length > 0) throw new InvalidOperationException(failure);
}
```

Full handler, start helpers and the stale-stop guard: `references/relay-handler.md`.

## Multipass beside Tugboat [proven + docs, FishNet 4.7.5]

- Put `Multipass` on the NetworkManager with **Tugboat at index 0** (LAN and dedicated speak it) and UnityTransport at
  index 1, and point `TransportManager.Transport` at the Multipass. Left unset, `TransportManager` takes
  `GetComponent<Transport>()`, whichever transport component comes first.
- **Choose the client transport before every client start**: `multipass.SetClientTransport(tugboat)` or `(utp)`.
  Unset, the `ClientTransport` getter falls back to index 0 and logs an error; a Relay guest would talk Tugboat.
- **Start servers by transport**, not with `ServerManager.StartConnection()`. With `GlobalServerActions` (default
  true) that starts every transport's server: a dedicated box would open Unity Transport's port beside Tugboat's.
- **Turn off Start On Headless** (`ServerManager.SetStartOnHeadless(false)`) before `NetworkManager.Start` runs: in a
  `UNITY_SERVER` build it calls that same start-everything.
- MTU is handled: `TransportManager` splits by the lowest MTU across Multipass's transports. Nothing to set.
- FishyUnityTransport's **client host** (server and client in one process) connects locally with no round trip, and a
  client start while the server is still binding to Relay waits for the bind (`StartClient` returns true in Starting).

## FishyUnityTransport 2.0.0-pre.2 settings and traps [proven + docs]

- **The driver stays open after a join that failed before it connected.** `DisconnectLocalClient` shuts the driver
  down only when the connection reached Connected; the next `StartClient` sees `m_Driver.IsCreated` and returns false.
  Before every Relay start and on stop, when both local states are Stopped, close it by reflection (field `m_Driver`,
  property `IsCreated`, method `ShutdownInternals()`). It resolved in an IL2CPP player with Minimal managed stripping.
- **Packet queue**: `MaxPacketQueueSize` defaults to 128 (`InitialMaxPacketQueueSize`) and sizes the driver's send and
  receive queues. A busy 50 Hz game or several joins at once overflowed it (`Unable to queue packet in the transport`,
  although the message names 'Max Send Queue Size'). Set it to 1024 before the start.
- **Timeouts**: set `DisconnectTimeoutMS` to your silence rule. `SetTimeout` is not overridden in this transport, so
  the call you make on Tugboat does nothing here. With 20000 ms a killed guest's connection and craft were gone from
  the host within 43 s.
- `SetMaximumClients` only logs a warning once the server runs: set it before the start.
- When the host leaves, a guest that was connected logs `Failed to connect to server.` as an error (a second
  Disconnect event). It is noise, but it trips the editor's Error Pause and any log watcher that counts errors.

## Identity, codes, leaving [proven + docs]

- **One anonymous profile per process.** Call `new InitializationOptions().SetProfile(p)` before
  `UnityServices.InitializeAsync`, with `p` built from the player name and the install path; Authentication 3.9.1
  accepts `^[a-zA-Z0-9_-]{1,30}$`. Two copies on one machine with one profile are one player to the services, and the
  second cannot join the first. Give a lab's second copy from the same folder its own profile by a launch flag.
- **Codes**: six characters from a narrower alphabet than A-Z0-9 (seen: R6KG99, CTCML7, WNJDCG; a `Z` was refused:
  "session code 'QZQZ42' contains an invalid character 'Z'"). Accept 6-8 letters and digits in the UI and let the
  service judge. An address always has a dot or a colon, so one input field can take both.
- **Failure sentences**: `SessionException.Error` `SessionNotFound`, `SessionDeleted` or `InvalidSessionIdentifier`
  -> "the game ended or the code is wrong"; message contains "invalid character" -> "that is not a code"; "full" ->
  full; sign-in failure -> no internet; anything else keeps a fallback with the code shown.
- **Leaving**: the host calls `session.AsHost().DeleteAsync()` (the code dies at once; a guest then gets session not
  found), a guest `session.LeaveAsync()`. The session calls the handler's `StopAsync` later and asynchronously: let
  only the live handler stop FishNet, or a late stop ends the NEXT game.
- **Backing out of a host or join still signing in**: count attempts; when an old attempt lands, close its session
  instead of adopting it.
- **A join watcher that waits for `Started` misses it on Relay.** A direct join subscribes to the client state right
  after `StartConnection`. A Relay join returns only after the handler saw the client start, so the Started event is
  already gone, and the host leaving later was reported as a failed join. Seed the watcher from
  `ClientManager.Started`. Unsubscribe menu handlers in `OnDestroy`: the network host outlives the menu scene.

## How to test it [proven]

- Both directions on one machine through Unity's Relay servers: a built player hosts and the editor joins by code,
  then the editor hosts and a rebuilt player joins. Each craft must spawn, both logs error-free. Measured RTT
  70-72 ms through a Relay region in the same continent.
- The host closes its window: the guest must report connection lost and reach the menu (about 3 s measured).
- An ended game's code: session not found. A made-up code with a `Z`: invalid character.
- LAN and dedicated unchanged: run the in-process host/client test suite over Tugboat through Multipass.
- Still to prove in your game: a guest behind another NAT (a friend's network), and a dedicated server build with
  Multipass under a smoke run before deploying it **[rec]**.

## Traps

- **Guest: "You must call SetRelayServerData()"** -> handler read `RelayClientData` -> read `RelayServerData` for
  both roles.
- **Second join silently refused** -> driver left open by the failed first join -> close it before every start.
- **Dedicated box opens an extra UDP port** -> `ServerManager.StartConnection()` or Start On Headless with
  Multipass -> start servers by transport; `SetStartOnHeadless(false)`.
- **Relay guest connects through Tugboat, or an error about ClientTransport** -> client transport unset ->
  `SetClientTransport` before every client start.
- **Two copies on one PC cannot meet** -> same Authentication profile -> one profile per process.
- **The next game ends by itself after leaving** -> the old session's `StopAsync` ran late -> stop only from the live
  handler.

## Cross-references

- `fishnet-architecture` for when a listen host is acceptable and what the host can cheat.
- `fishnet-dedicated-server` for the dedicated path that keeps Tugboat, and the transport client cap.
- `fishnet-lan-discovery` for finding a host on the same network without a code.

## What this skill does NOT cover

- Matchmaking, session lists, lobbies with data, host migration, Distributed Authority.
- The match itself: starting it from the menu and the match ending when the host leaves are in `fishnet-match-flow`;
  the rule switches a host picks in the menu (sharing one validator with a dedicated config) are in
  `fishnet-community-servers`.
- Netcode for GameObjects or Netcode for Entities integration (the package handles those itself).
- WebGL (no UDP, so no DTLS to Relay).

## References

- FishNet documentation:
  - <https://fish-networking.gitbook.io/docs/fishnet-building-blocks/transports/multipass>
  - <https://fish-networking.gitbook.io/docs/fishnet-building-blocks/transports/fishyunitytransport>
  - <https://fish-networking.gitbook.io/docs/fishnet-building-blocks/components/managers/transportmanager>
  - <https://fish-networking.gitbook.io/docs/fishnet-building-blocks/components/managers/server-manager>
- Unity documentation:
  - <https://docs.unity.com/en-us/mps-sdk/create-session>
  - <https://docs.unity.com/en-us/mps-sdk/join-session>
  - <https://docs.unity.com/en-us/mps-sdk/leave-a-session>
  - <https://docs.unity.com/en-us/mps-sdk/delete-a-session>
  - <https://docs.unity.com/en-us/mps-sdk/networking/relay-servers>
  - <https://docs.unity.com/en-us/mps-sdk/relay-limitations>
  - <https://docs.unity.com/en-us/mps-sdk/networking/qos>
  - <https://docs.unity.com/en-us/mps-sdk/advanced-config/allocating-binding-joining>
  - <https://docs.unity.com/en-us/authentication/profile-management>
- FishNet source (4.7.5): `Runtime/Transporting/Transports/Multipass/Multipass.cs` (`GlobalServerActions`,
  `ClientTransport`, `SetClientTransport`, `StartConnection`), `Runtime/Managing/Transporting/TransportManager.cs`
  (`GetComponent<Transport>`, lowest MTU), `Runtime/Managing/Server/ServerManager.cs` (`SetStartOnHeadless`,
  `StartForHeadless`), `Runtime/Transporting/Transport.cs` (`SetTimeout` default).
- FishyUnityTransport 2.0.0-pre.2 source: `UnityTransport.cs` (`m_Driver`, `ShutdownInternals`, `DisconnectLocalClient`,
  `StartClient`, `MaxPacketQueueSize`, `InitialMaxPacketQueueSize`, `DisconnectTimeoutMS`, `SetMaximumClients`,
  `SetRelayServerData`).
- Multiplayer Services 2.5.1 source: `Runtime/Multiplayer/Modules/Network/NetworkModule.cs`,
  `Models/NetworkConfiguration.cs`, `Handlers/NetworkHandler/INetworkHandler.cs`,
  `Handlers/NetworkHandler/GameObjectsNetcodeNetworkHandler.cs`, `SessionOptionsExtensions.cs`; Authentication 3.9.1
  `Runtime/Core/AuthenticationExtensions.cs` (`SetProfile`, profile pattern).
- Detailed material: `references/relay-handler.md`.
