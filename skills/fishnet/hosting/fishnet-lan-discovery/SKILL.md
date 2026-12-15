---
name: fishnet-lan-discovery
description: >-
  LAN game discovery for FishNet, which FishNet does not ship: a listen host answers a UDP broadcast probe on its
  own discovery port with name, game port, player count and protocol; the browser probes every local network,
  lists, refreshes and expires rows, and joins through Tugboat. Use when players must find a game on the same
  network without typing an IP, when building the LAN part of a server browser, or when code uses UdpClient,
  EnableBroadcast, IPAddress.Broadcast, NetworkInterface.GetAllNetworkInterfaces or SocketOptionName.ReuseAddress
  beside Tugboat or Multipass. Also for the symptoms: a host visible on one machine but not from another, found on
  Ethernet but not Wi-Fi, a Windows firewall prompt or a Public network profile hiding the game, a scan ending
  early with a connection reset on Windows, an old client hiding a newer host instead of saying update, rows that
  never disappear after the host quits, or a discovery port that would answer the internet as a UDP reflection
  amplifier.
metadata:
  uma-author: "Soczó Kristóf"
  uma-contact: "https://github.com/Lonsdale201"
  uma-framework: "fishnet"
  uma-version-tested: "FishNet 4.7.5 (free), Unity 6000.6"
  uma-physics: "none"
  uma-maturity: "experimental"
  uma-last-updated: "2026-12-15"
---

# FishNet LAN game discovery

Let a browser find games hosted on the local network without anyone reading out an IP. FishNet 4.7.5 has no
discovery component, and Tugboat does not expose LiteNetLib's broadcast or unconnected messages, so build a small
UDP service beside Tugboat: the host answers a broadcast probe on a fixed discovery port, the browser lists the
answers and joins through the ordinary address path. Worked example: a 2D dogfight, up to 12 players, whose listen
hosts appear as LAN rows beside the dedicated servers in one browser. This skill does not cover internet server
lists, NAT traversal or Relay join codes.

Maturity: **experimental**. Built and tested on one machine (unit tests, a loopback exchange, the game's own browser
joining a listen host); never run between two machines on a real network. Treat section 4 as a checklist to verify.

Applies to: no physics engine involved. Desktop and dedicated builds (Windows, macOS, Linux) with
`System.Net.Sockets`; not WebGL, where the browser sandbox has no IP sockets.

## When to use this skill

- The user asks for "find LAN games", "local multiplayer browser", "games on my network" in a FishNet game.
- The code opens a `UdpClient` or `Socket` with `EnableBroadcast`, sends to `IPAddress.Broadcast`, walks
  `NetworkInterface.GetAllNetworkInterfaces()`, or binds a second UDP port beside Tugboat.
- The symptom is a host that only its own machine sees, a host found over Ethernet but not Wi-Fi, a row that
  never goes away, a duplicated row, or an old build that silently shows nothing for a newer host.

## What FishNet gives you, and what it does not [docs]

- No discovery: nothing in the 4.7.5 package matches "discovery" outside LiteNetLib's MTU discovery.
- Tugboat creates its LiteNetLib `NetManager` without enabling `BroadcastReceiveEnabled` or
  `UnconnectedMessagesEnabled` (both default `false` in `LiteNetLib/NetManager.cs`), and has no setting for them.
  A probe sent to the game port is dropped. Use a separate discovery port.
- Tugboat's default game port is 7770 (`Tugboat.cs`). Pick one fixed discovery port far from your game and status
  ports, for example 47770; the numbers here are examples. A broadcast has to go somewhere before anyone knows where
  the games are, so the discovery port is a constant of the build, not a setting of the host.

## The exchange

```
browser                                    host (listen server running Tugboat; ports are examples)
  UDP probe  -> 255.255.255.255:47770
             -> each interface's directed broadcast:47770
             -> 127.0.0.1:47770
                                           checks source, size, tag, rate
  <- UDP reply to the probe's source port  "tag|nonce|instance|gamePort|statusJson"
merge rows, show, join host:gamePort through Tugboat
```

## 1. A discovery format of its own [proven]

- Probe: an ASCII tag that names the discovery format and its version, a random nonce, padded to 64 bytes.
- Reply: the reply tag, the echoed nonce, an instance id, the game port, and a status JSON. At most 1200 bytes,
  one unfragmented datagram. If the status does not fit, drop the optional player list and try again.
- The status JSON is the same one a dedicated server serves on its status page: name, map, players, max players,
  build version, network protocol, and optional extras (mode, bots, a locked flag, the player list). One schema,
  one parser, one row-state rule for LAN rows and listed servers.
- Bump the discovery tag only when the discovery format changes, never with the game protocol. The game's protocol
  travels inside the status. An old client still parses a new host and labels it "newer version, update your
  game"; a new client labels an old host "older version, cannot join". A probe format tied to the game protocol
  makes a mismatched host invisible, and the player assumes the network is broken.
- Add status fields only additively. `JsonUtility` leaves a missing field at its default and ignores an unknown
  one, so treat 0 or empty as "not sent" (protocol 0 = unknown).
- Row states: no answer, joinable, full, newer, older. Only "joinable" is clickable.

## 2. The host side [proven]

- Start the responder when the listen host's Tugboat server is up, with the game name, max players and
  `tugboat.GetPort()`. Do not start it for a game hosted over Unity Relay: nobody listens on that address; the join
  code is the way in.
- Stop it where the server stops, before `ServerManager.StopConnection`, so the row leaves other browsers.
- Answer on a background thread: blocking `Receive` with a 500 ms timeout. Never touch a Unity API there. The main
  thread rebuilds the status JSON once a second and hands it over as a `volatile string`.
- Bind `0.0.0.0` on the discovery port with `ReuseAddress`, so a second host on the same machine (two test
  instances) can bind too. Both hear a broadcast; which one gets a unicast or loopback probe is up to the OS
  **[rec]**. A failed bind is not fatal: log it, the game is still joinable by address.
- Refuse, before parsing anything else:
  - any source that is not IPv4 loopback (127/8), RFC 1918 private (10/8, 172.16/12, 192.168/16), link-local
    (169.254/16) or carrier-grade NAT (100.64/10); map IPv4-mapped IPv6 first, answer no other IPv6;
  - a datagram shorter than 64 bytes or without the probe tag;
  - more than 30 replies a second, all askers together.
  The reply is larger than the probe, and a UDP service that answers anyone is a reflection amplifier for a spoofed
  victim address. A spoofed internet packet cannot carry a private source address through a home router.
- Read only the tag and the nonce from a probe. Nothing in it reaches the game.
- Instance id: a random id per hosting process, 1-16 lower-case hex digits, so it cannot smuggle a separator.
- On Windows, turn off `SIO_UDP_CONNRESET` on the socket: an ICMP "port unreachable" otherwise surfaces as a reset
  on the next `Receive` and stops the loop.

## 3. The browser side [proven]

- Send each probe to 255.255.255.255, to the directed broadcast of every up IPv4 interface (address OR NOT mask;
  skip /31 and /32, such as VPN point-to-point links), and to 127.0.0.1. Windows sends the limited broadcast out of
  one interface only, so a machine on Wi-Fi and Ethernet misses half its neighbours without the directed ones.
- Send two probes a third of the wait apart, each with its own nonce. Wi-Fi drops broadcasts more readily than
  unicast, and the echoed nonce makes each reply's ping its own.
- Listen for 700 ms with `Socket.Poll`, on a worker thread (`Task.Run`); merge the result on the main thread.
- One host heard on loopback and on its LAN address is one game: key rows by instance id, prefer the LAN address
  (others can join it too), keep the lower ping.
- Skip an answer whose address the curated server list already shows.
- Refresh every 5 s on `WaitForSecondsRealtime`. Forget a row after 12.5 s without a reply, two and a half
  refreshes, so one lost broadcast does not blink it out. Never drop the row the player is joining.
- Join through the same path as a typed address: `tugboat.SetClientAddress(host)`, `tugboat.SetPort(port)`,
  `multipass.SetClientTransport(tugboat)` when Multipass is used, then `ClientManager.StartConnection()` (the
  source game calls `tugboat.StartConnection(false)`; both start the chosen client transport). With Multipass,
  avoid `ClientManager.StartConnection(address, port)`: `Multipass.SetClientAddress` and `SetPort` write every
  transport, the Relay one included **[docs]**.
- A LAN row has no status page to ask after a failed join. Explain the failure from its last reply (full, newer,
  older, gone).
- The name is typed by another player: cap its length and render it without rich text **[rec]**.

Code: `references/LanDiscoverySample.cs` (format, responder thread, scanner, and the browser's merge rule).

## 4. Firewalls and platforms [rec]

- Windows Defender Firewall asks the first time a program binds a listening socket. The host's game port and its
  discovery port belong to one program, so one "allow" covers both, if the player allows it for the profile in
  use. On a network marked Public with only Private allowed, inbound UDP is dropped: the host is invisible and
  unjoinable from other machines, while it still sees itself over loopback.
- Rules are per executable path. The Unity Editor, each build folder and each renamed build is a new program and
  may prompt again. An installer can add one rule for the game's UDP ports.
- The browser needs no inbound rule in the usual case: the reply returns to the port the probe left from. Verify
  on the platforms you ship; Windows treats a unicast reply to a broadcast as allowed by default.
- macOS shows its own "accept incoming network connections" prompt for an unsigned or newly built app.
- Linux dedicated servers: open the game port in the server firewall; a dedicated server on a LAN can run the same
  responder, though one in a data centre is better served by a status page.
- Mobile devices often filter received broadcasts (Android without a multicast lock). Test before promising it.

## 5. Test it [proven on one machine]

- Unit tests: the probe is padded and its nonce reads back; a short or foreign probe is refused; a reply reads only
  for its own nonce; a bad instance, port or status is refused; an oversized status does not fit; the private
  source table, case by case; the directed broadcast follows the mask; a responder with no status says nothing.
- A real loopback exchange in a test: start a responder on a test port, scan loopback, find it, stop it, scan
  again, find nothing.
- A scan script for labs and load tests: a scripted host plus a scan that waits for the expected game port, so a
  load run can start its clients the moment the listen host answers. Measured with that pair: replies 287-444
  bytes, round trip 1-7 ms. The game's own browser listed the host beside three internet servers and joined it on
  a click; a stopped host's row left after 8-28 s with a 5 s refresh and a 12.5 s expiry.
- Manual, once per release **[rec]**: two machines on the same network (one on Wi-Fi), the host on a
  Public-profile network, and an old client against a new host.

## Traps

- **Found on the host's own machine, not from another** -> firewall or Public network profile on the host -> allow
  the program for the profile in use; tell the player which ports it uses.
- **Found over Ethernet, not over Wi-Fi** -> the limited broadcast left through one interface -> also send to every
  interface's directed broadcast; send two probes.
- **Scan ends at once, or the host's loop throws a socket reset (10054) on Windows** -> ICMP port unreachable from
  the loopback probe -> disable `SIO_UDP_CONNRESET` on both sockets.
- **The same game listed twice** -> heard on loopback and on the LAN address -> key by instance id.
- **Rows that never leave** -> no expiry, or the responder outlives the server -> forget after 2.5 refreshes; stop
  the responder where the server stops.
- **An old client shows nothing for a newer host** -> discovery tag bumped with the game protocol, or a strict
  parser -> independent tag, lenient JSON, "newer version" label.
- **Probes sent to the Tugboat port get no answer** -> LiteNetLib drops broadcast and unconnected packets in
  Tugboat -> a separate discovery port.
- **A Relay-hosted game shows a LAN row nobody can join** -> responder started for every host -> only for Tugboat.
- **The UI hitches during a scan** -> blocking receive on the main thread -> worker thread, merge on the main thread.
- **A second host on one machine fails to start discovery** -> port in use -> `ReuseAddress`, and treat failure as
  non-fatal.

## Cross-references

- `fishnet-dedicated-server` for the status page and the server list the LAN rows sit beside.
- `fishnet-unity-relay` for hosting over the internet with a join code instead of an address.
- `fishnet-net-lab` for scripted hosts and scans in lab and load runs.

## What this skill does NOT cover

- Internet server lists, matchmaking and lobbies; NAT punch-through.
- The rules a LAN host picks in its menu: `fishnet-community-servers` (one rule set and validator for the host menu
  and a dedicated config).
- Mobile-specific broadcast permissions beyond the warning above.
- IPv6-only networks (discovery here is IPv4 broadcast).

## References

- FishNet documentation:
  - Tugboat: <https://fish-networking.gitbook.io/docs/fishnet-building-blocks/transports/tugboat>
  - Multipass: <https://fish-networking.gitbook.io/docs/fishnet-building-blocks/transports/multipass>
  - Using Multipass: <https://fish-networking.gitbook.io/docs/guides/features/transports/multipass>
  - Transports overview: <https://fish-networking.gitbook.io/docs/fishnet-building-blocks/transports>
- Unity documentation:
  - Web networking limits (no sockets): <https://docs.unity3d.com/Manual/webgl-networking.html>
  - .NET profile support: <https://docs.unity3d.com/Manual/dotnet-profile-support.html>
  - `WaitForSecondsRealtime`: <https://docs.unity3d.com/ScriptReference/WaitForSecondsRealtime.html>
- FishNet source (4.7.5, paths relative to the package root):
  - `Runtime/Transporting/Transports/Tugboat/Tugboat.cs` (`_port = 7770`, `SetClientAddress`, `SetPort`, `GetPort`)
  - `Runtime/Transporting/Transports/Tugboat/Core/ServerSocket.cs` (the `NetManager` Tugboat builds)
  - `Runtime/Transporting/Transports/Tugboat/LiteNetLib/NetManager.cs` (`BroadcastReceiveEnabled`,
    `UnconnectedMessagesEnabled`, both `false`)
  - `Runtime/Transporting/Transports/Multipass/Multipass.cs` (`SetClientTransport`, `SetPort` on every transport)
  - `Runtime/Managing/Client/ClientManager.cs` (`StartConnection(string address, ushort port)`)
- Detailed material: `references/LanDiscoverySample.cs`.
