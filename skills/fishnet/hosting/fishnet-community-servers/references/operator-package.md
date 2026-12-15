# Shipping a server to community operators

Read `SKILL.md` first. **Not finished in the source game:** the dogfight never handed its server to outside
operators. What its build script generates is marked **[proven]**; everything else here is **[rec]**, written from
the operator side of the same servers (`fishnet-server-tools`).

## What the source game generates beside the server build [proven]

- `README.md` with the default config printed as JSON from the defaults in code, so the document and the binary
  cannot disagree; a note that the game port is UDP; how to join by address.
- `server.json` with the map, port and name given to the build command.
- A systemd unit: a system user without a login shell (never root: the process parses packets from the open
  internet), `Restart=always`, `-logFile -` into the journal, `NoNewPrivileges`, `PrivateTmp`,
  `ProtectSystem=strict`, `ProtectHome`, `ReadWritePaths` limited to its own folder.
- A deploy script that copies the build to a folder, installs the unit, opens the UDP port with `ufw` when present
  and starts it. It ships everything the build produced except its own files and the `_DoNotShip` debug folder:
  an earlier version that named the files by hand shipped a build missing two of them.
- Gaps in that generated script, fixed only in the developer's own install script: it opens no TCP status port and
  trusts `systemctl is-active`, which reports a server that failed to bind as active. A package for others should
  open the status port and poll `/status` until protocol and map match.

## A package per protocol [rec]

```
game-server-protocol-42-linux-x86_64.tar.gz
  Server.x86_64, GameAssembly.so, Server_Data/, UnityPlayer.so
  server.json             a working default: one map, no password, power-ups off
  presets/                standard.json, arcade.json ...
  README.md               the operator guide below
  CONFIG.md               every field: meaning, default, range, refuse or clamp, read by clients or not
  NOTICES.md              the licence notices of everything inside
  CHANGELOG.md            protocol changes per release: what forces an operator update
  SHA256SUMS
```

- The protocol number is in the file name: an operator matches it against the client version players have.
- Release the server package together with every client release that changes the protocol, or every community
  server goes dark until its operator notices.

## Operator guide (README) outline [rec]

1. **Requirements**: Linux x86_64; check `ldd Server.x86_64 GameAssembly.so` shows no `not found`; CPU and
   bandwidth per player. Give measured numbers with their conditions; the dogfight's: one 2 vCPU shared VPS held 8
   craft all firing continuously and fell into a catch-up spiral at 12 with tick dropping off; ~225 KiB/s download
   per client at 12 craft (`fishnet-dedicated-server`).
2. **Ports**: game port UDP (open it), status port = game + 1 TCP (open it for the browser), admin port = game +
   100 TCP on loopback (never open it; use ssh).
3. **First start**: `./Server.x86_64 -dedicated -batchmode -nographics -config server.json -logFile -`. The first log
   line states the effective config; a refused start says why and exits with 1, an unreadable config with 2.
4. **The config**: point to `CONFIG.md`; say which fields clients also read and that those reach players at join.
5. **Running it as a service**: the unit, one instance per port pair, several instances on one box.
6. **Admin**: commands, run over ssh (see `fishnet-server-tools`).
7. **Updating**: at zero players; the protocol must match the clients; keep the previous release for rollback.
8. **Logs and recordings**: the journal, the combat recording and its disk use (about 80 MB per hour at 4 players,
   50 Hz, in the dogfight), what to attach to a bug report.
9. **What a community server is not**: not ranked, not official; the operator is responsible for its rules and for
   the player data on the box.

## Licensing and support notes [rec]

Not legal advice; check each licence's current text before shipping.

- **FishNet [docs]**: the package's `LICENSE.txt` (4.7.5) grants a royalty-free licence to use the software for a
  developed game; its exclusions target other networking products, not games. `THIRD PARTY NOTICE.md` lists
  components under their own licences, for example a BSD 2-Clause component whose binary redistribution asks for
  the notice in the documentation. Put these notices in `NOTICES.md`.
- **Engine**: a dedicated server is a Unity player build; check the engine's terms for distributing builds to third
  parties.
- **Your terms for operators**: what they may run, change, charge for and call their server; whether a modified
  binary may join the public list; no warranty; the right to delist.
- **Player data**: an operator's box sees player addresses (the admin players list, transport logs). Say in the guide
  that the operator is responsible for that data, and keep addresses out of everything the package writes by
  default (the dogfight's journal never writes one).
- **Support**: which protocol versions you support, where operators report problems, and that a report needs the
  server journal and, for a gameplay bug, the server combat recording.

## A public server list [rec]

The dogfight has none: its browser asks every server on a list baked into the client for its own status, which can
never go stale. A community list adds a registry beside that model:

- An operator registers an address; the registry asks that address's status endpoint and lists it only when the
  answer has the game's shape and a known protocol. A listing that the registry did not verify is never shown.
- The registry hands out addresses only. The browser still asks each server for its status itself, so a row shows
  what the server says now, not what the registry remembered.
- The registry re-checks on a timer and delists after several silent checks. It rate-limits registrations per
  source and never sends traffic to an address faster than a browser would.
- The browser marks registry rows as community and keeps the shipped rows as official.

## Operator maps [rec]

Maps are protocol-fixed assets in the dogfight: geometry both sides predict against, an allowlisted catalog, a
protocol bump for any change. Letting operators add maps needs, at least: maps as data (not scenes) loaded the same
way on server and client; a content hash in the status and in the begin message; the client refusing a map it does
not have or that hashes differently (or downloading it); the validator checking spawn points and the player cap on
the operator's map exactly as on a shipped one.

## Mods and server-side scripting [rec]

Neither exists in the dogfight. If added: scripts run on the server only; they change rules through the same
`SessionRules` and validator, at match boundaries only, never a rule clients predict in the middle of a match; the
status says the server is modded and lists the mods; a modded server never joins the official rows.
