---
name: fishnet-server-tools
description: >-
  Operator tooling for FishNet dedicated servers: one server binary configured by a JSON file plus a few launch
  arguments (precedence, refuse versus clamp, the effective config printed at boot, exit codes for systemd),
  several instances per machine (ports, per-instance settings, map rotation), a loopback-only admin HTTP channel
  reached over ssh (status, players, maps, kick with a reason, map change, restart, say) run on the main thread,
  the status endpoint as a versioned contract for scripts and the server browser, deploy scripts with validated
  flags and JSON receipts, a post-deploy smoke run that passes or fails on numbers, a watcher, server-side combat
  recording and a run journal, editor build scripts with build receipts, and a zipped tester client package. Use
  when writing deploy, admin, smoke or watch scripts, when a kick or map change sent with curl does nothing (411
  Length Required), when a second server must share a box, or when a bug report needs the server's own record.
metadata:
  uma-author: "Soczó Kristóf"
  uma-contact: "https://github.com/Lonsdale201"
  uma-framework: "fishnet"
  uma-version-tested: "FishNet 4.7.4 - 4.7.5 (free), Unity 6000.6"
  uma-physics: "none"
  uma-maturity: "stable"
  uma-last-updated: "2026-12-15"
---

# FishNet server tools: config, instances, admin, deploy, smoke, watch

Run FishNet dedicated servers as an operator: one binary configured from a file, several instances on one box, an
admin channel nobody on the internet can reach, deploys that leave receipts, a smoke run after each deploy, and the
logs and recordings that answer a bug report after the match. Worked example: a 2D physics dogfight (PvP, up to 12
craft, 50 Hz tick, client prediction with server-final combat, dedicated Linux servers and listen hosts), run as
three public instances on two small VPS boxes through weeks of playtests. This skill builds on
`fishnet-dedicated-server` (headless IL2CPP build, frame rate, transport cap, the status listener, release folders
with systemd and rollback, hash proof, capacity, rejoin after a scene change) and does not repeat it.

Applies to: no physics engine involved. The tools touch processes, ports, files and logs; the game code they call
(match end, map load, kick) is the same in a 2D or 3D game. Tested on Unity 6000.6 only; every Unity API named here
(`StandaloneBuildSubtarget`, `PlayerSettings.dedicatedServerOptimizations`, `BuildPipeline.BuildPlayer`,
`JsonUtility.FromJsonOverwrite`, `RuntimeInitializeOnLoadMethod`, `Application.Quit(int)`) exists in 6000.0 **[docs]**.

Evidence marks: **[proven]** built and run in the dogfight, **[docs]** FishNet 4.7.5 or Unity documentation or
package source (file named), **[rec]** recommendation not built or not measured.

## When to use this skill

- "Write a deploy script", "add admin commands", "kick a player", "change the map without a restart", "run two
  servers on one box", "smoke test after deploy", "watch the servers while we play", "package the client".
- A server must read its settings from a file an operator edits without Unity.
- A `curl -X POST` to an admin endpoint returns `411 Length Required` and nothing happens.
- A player reports "the shot went through him" and you need what the server saw.
- Client and server builds come from one editor script and the next client build opens no window.

## The toolchain at a glance

| Tool | Runs on | Proves or does |
|---|---|---|
| Config file + launch args | server | what this instance is (`references/config-schema.md`) |
| Status endpoint | server, public TCP | it listens; protocol, map, players, rules |
| Admin channel | server, loopback TCP | status, players, kick, map, restart, say (`references/admin-channel.md`) |
| Build scripts | editor | client and server builds plus a one-line receipt each |
| Deploy script | build machine, then the box | validated flags, archive hash, install, receipt |
| Smoke script | build machine | a real client joins and passes or fails on numbers |
| Watcher | build machine | status every 20 s, journal tail every 60 s |
| Journal, combat recording | server | the run's story; every shot as the server saw it |
| Client package | build machine | a zip for testers with a receipt (`references/receipts-and-reports.md`) |

## One binary, one config [proven]

- **Values live in a file, not on the command line.** The server reads `server.json` beside the binary, or the path
  after `-config`. A valueless `-dedicated` flag selects the role; the map, name, player cap and rules live only in
  the file, so there is one place that says which map. The command line overrides only what a second instance or a
  launcher needs: `-port`.
- **Precedence: built-in defaults, then the file, then the command line.** Parse the file onto a fresh default
  object, so a file naming only the map keeps every other default instead of zeroing it. Unity's
  `JsonUtility.FromJsonOverwrite` does this for a class; a struct must be boxed and unboxed around the call.
- **A missing file runs on defaults and says so; an unreadable or unparseable file refuses to start.** A first
  deploy then works before anyone writes a config, and an edit that did not take never silently becomes defaults.
- **Refuse what changes the server's identity, clamp what tunes it.**
  - Refuse with a reason code and a sentence: unknown map id, a port outside the allowed range, a bot count above
    the hard maximum or above the spawn points, a negative respawn delay.
  - Clamp into a range and keep going: tuning numbers (an input buffer 2-15 ticks, a push delay 0-10 ticks, a
    slow-motion length 1-15 s). A zero or missing number takes its default.
  - Cap and warn: a player cap above the map's spawn points is lowered to them with a log line.
  - - Skip and warn: a rotation entry that names an unknown map, or a map with too few spawn points, is left out; the
    starting map was already checked.
- **Print the effective config once at boot**, one line, after every override and clamp:
  `[server] config /srv/game/current/server.json: 'Example' on map_a, port 7770, up to 6 players, 5 bot(s), power-ups,
  password set, rotation map_a,map_b`. Say "password set", never the value.
- **Exit codes an init system can act on**: 2 for an unreadable config, 1 for a refused start (bad settings, port
  bind failed). With `Restart=always` systemd restarts both every few seconds; adding `RestartPreventExitStatus=2`
  keeps a broken config down instead of looping **[rec]**.
- **Validate in three layers**: the deploy script's parameter patterns on the build machine, the install script's
  checks on the box, the server's own validator at boot. Only the last one is a defence; the first two give a
  readable error before an upload.
- **Parse launch arguments strictly**: a flag that needs a value never takes the next flag as its value
  (`-config -batchmode` is an error, not a path); two roles at once (`-host` and `-dedicated`) are refused, not
  resolved; flags are case-insensitive; `argv[0]` is a path, never a flag.

Schema, loader, clamp table and exit codes: `references/config-schema.md`.

## Several instances on one box [proven]

- An **instance name** derives everything else: service `game-INSTANCE`, root `/srv/game-INSTANCE`, its own
  `server.json`, its own release folders (layout in `fishnet-dedicated-server`).
- **Ports follow from the game port by fixed offsets**: status = game + 1 (TCP), admin = game + 100 (TCP, loopback).
  Step instances by at least 2 so no status port meets another game port: 7770/7771/7870 and 7772/7773/7872. A
  config value of 0 means "game port + 100", a positive value is used as written, -1 turns the admin channel off.
- **The install script refuses a port another process holds**: list the listeners on the game (UDP) and status
  (TCP) ports and accept only the unit's own `MainPID`; an older unit or a forgotten test fixture must not keep it.
- **Per-instance settings live in that instance's config and in its last deploy receipt.** Redeploy with the flags of
  the previous receipt unless someone asked for a change; in the dogfight an operator copied them by hand. Reading
  them from the receipt automatically is **[rec]**.
- **Map rotation.** A comma-separated list of map ids starting on the configured map. After each finished match the
  next map loads instead of a rematch; a single map rematches in place. Check every entry against the build's map
  catalog and against the player cap at boot. A scene change through rotation has a FishNet rejoin trap: see
  `fishnet-dedicated-server`.
- A load or test run on the same box gets its own instance name and ports. Never clean up a test by restarting the
  public service.

## Admin channel: loopback only, reached over ssh [proven]

- A second `HttpListener` on `http://127.0.0.1:ADMIN_PORT/` only, never the `+` wildcard the status endpoint uses.
  Also refuse any request whose `RemoteEndPoint` is not loopback (403). No password or token is stored or sent:
  reaching the port means being on the box, and the box is locked by ssh keys.
- **Operate it over ssh.** The dogfight's admin script runs `curl` on the box through `ssh BOX "curl ..."` and
  prints a table. A local port forward (`ssh -N -L 7870:127.0.0.1:7870 BOX`, then `curl http://127.0.0.1:7870/...`)
  works the same way **[rec]**. Never open the admin port in the firewall.
- **The listener thread only queues; the main thread acts.** Unity, FishNet and the match can only be touched from
  the main thread: enqueue the request, run it in `Update`, and let the listener wait up to 5 s for the answer.
- **Reads are GET, actions are POST.** `status`, `players`, `maps` answer GET; `kick`, `map`, `restart`, `end`,
  `say` and the game's own actions refuse GET with "send it as POST", so a prefetching tool cannot act.
- **One JSON shape for every answer**: `{"ok":true,"message":"..."}`, reads add their data. The admin script exits
  0 when the server said ok, 1 when it refused, 2 when it could not be asked, so it can run inside other scripts.
- **Every action writes one `[admin] ...` line** to the server log, with the target and the reason.
- **Kick with a reason the player can read.** Send the reason in a broadcast, then `Disconnect(false)`, which sends
  pending data first. FishNet's `ServerManager.Kick` calls `conn.Disconnect(true)` (immediately) **[docs:
  `Runtime/Managing/Server/ServerManager.QOL.cs`]**, so a reason sent just before may never arrive.

```csharp
manager.ServerManager.Broadcast(target, new KickNotice { Reason = reason }, requireAuthenticated: false);
target.Disconnect(false);   // false: flush the notice, then close; the client shows the reason on its menu
```

- **A map change ends the match first.** The command queues the map (refused when it is unknown or has fewer spawn
  points than the player cap), shows the end screen, and the queued map loads when its countdown ends; `restart`
  queues the same map, `end` ends the match and lets the rotation decide.
- **Clean admin text** before it reaches every screen and log: fold accents, drop non-printable characters, collapse
  spaces, cap the length (90 characters for a line to everyone, 60 for a kick reason).
- A player's address appears only in the admin `players` list, never on the status endpoint or in the journal.

Not built in the source game: live rule changes, a bot-count command (bots: `fishnet-server-bots`), a config
reload, bans. Suggested shapes and the command table: `references/admin-channel.md` **[rec]**.

## The status endpoint is a contract [proven]

The public `GET /status` (listener in `fishnet-dedicated-server`) has more readers than the browser: the install
script's readiness check (protocol and map), the smoke script's precheck (zero players, protocol, map), the watcher,
and an operator's quick look. Treat its JSON as an API.

- **Add fields, never rename or remove them.** A reader on an older build leaves an unknown field out; a missing
  field reads as "not said", never as "off". The dogfight's browser hides the rule lines for a server too old to send
  them instead of showing OFF.
- Fields in the dogfight: name, map, players, maxPlayers, round, version, protocol, mode, killLimit, bots, respawn,
  rule switches, locked, pilots (name, kills, bot; at most 24 rows). Never the password, never an address.
- `Access-Control-Allow-Origin: *` lets a web page read it later; no such page exists yet **[rec]**.
- **Protocol in the row decides the wording**: a server on a newer protocol tells the player to update, an older one
  says the server is behind. Ping the status port with a TCP connect, not a full HTTP request: ~40-60 ms against
  188 ms on the same internet path.
- **After a failed join, ask the status again** and name the cause: no answer (restarting), full, other protocol,
  or status up but the game port silent, which is what a firewall blocking UDP looks like.

## Build automation [proven]

- **One editor entry point per output** (client, server), each writing a one-line receipt file: first
  `RUNNING utc`, then `Succeeded target=StandaloneLinux64 backend=IL2CPP errors=0 seconds=... size=...MB` followed by
  any error lines, or `FAILED exception`. A queued build is not a result: poll the receipt and compare file times so
  an old receipt does not count. The deploy and package scripts refuse without a fresh `Succeeded` for their target.
- **Client and server from one script, in this order**: client build, switch the editor to Linux Server, wait for
  the reload, server build, switch back. The sysroot reason and the switch are in `fishnet-dedicated-server`.
- **Restore everything the server build touches in a `finally`**: `standaloneBuildSubtarget`, the active build
  target (an editor left on Linux served play mode from the wrong imports and ran 27 of its 50 ticks a second),
  `PlayerSettings.dedicatedServerOptimizations`; then `AssetDatabase.SaveAssets()` so `ProjectSettings.asset` on disk
  matches memory and does not show up dirty in the next commit.
- **Separate output folders** for a Windows test server and the Linux server: both name their data folder the same,
  and a mixed folder would ship Windows data next to a Linux binary.
- **A build label** (`build-N-topic-yyyymmdd` in a `Resources` text file) is printed by the journal, the status
  endpoint and the combat recording, so every artefact says which build made it.

## Deploy scripts: validated flags, receipts [proven]

- Parameters with patterns and ranges on the build machine (`-Instance '^[a-z0-9]{0,12}$'`, `-Port 1024-65000`,
  `-BotCount 0-11`, a password of `[A-Za-z0-9._-]{0,32}` so it crosses ssh and bash unquoted), passed positionally
  to the install script, which checks them again with the same patterns.
- **A JSON receipt per deploy**: time, instance, release tag, ports, every rule flag, protocol, archive SHA-256,
  install exit code and output, the build receipt. `passwordSet: true`, never the value. When a password is set the
  install script makes `server.json` readable by the service user only (`chmod 600`).
- **The dogfight's deploy script does not refuse a live match.** The operator reads `/status` on every server first
  and deploys only at zero players; the smoke script does refuse a non-empty server. Make the deploy script itself
  refuse unless `players` is 0, with an explicit override **[rec]**.
- One release goes to every server at once, and the tester package goes out only after every server runs its
  protocol: a protocol bump locks every older client out.
- Prove the binary per box by hash (`fishnet-dedicated-server`); two archives of one build differ, binaries do not.

Receipt formats: `references/receipts-and-reports.md`.

## Smoke after every deploy [proven]

- **Precheck** the target's `/status`: zero players, the protocol of the source being released, the expected map.
- **One development client joins over the real internet**: `-batchmode -join HOST:PORT`, a small window, its own
  log and recording folder, and a probe (`#if UNITY_EDITOR || DEVELOPMENT_BUILD` only) that appends one JSON line
  every 0.2 s and quits the process through its own timer after 35 s.
- **PASS on numbers**, not on "it connected": at least 25 samples in which the client sees exactly the expected
  craft (bots + 1) with exactly one owned, and the same destructible count in every sample; exit code 0; no
  exception, refusal or protocol-mismatch line in the client log; a clean recorder receipt (stopped, no error, zero
  dropped rows). Write the verdict and the last sample to `smoke.json`.
- **Scope it honestly.** This smoke proves reachability and a whole join, not combat. A probe mode that weaves and
  fires every weapon for the whole run exists for the load lab (`fishnet-net-lab`); using it in the post-deploy
  smoke is **[rec]**.
- Right after a start the status shows 0 bots; bots appear when the match runs. Count craft from inside the match.

Report format and the PASS rule as data: `references/receipts-and-reports.md`.

## Watch, record, read [proven]

- **Heartbeat**: one server log line a minute (uptime, players, craft, round, last refused join) plus the loaded
  scenes and the global scenes FishNet offers new connections. A server silent for six hours looks the same as a
  wedged one.
- **The empty global scene list.** On a live box the map was loaded and the match ran while FishNet's global scene
  list was empty, so every joining client was told to load nothing. A 5 s check re-offers the loaded map and logs a
  warning with a counter; it fires once at every start. The re-offer works; the cause was never tracked down
  **[experimental]**.
- **Watcher** on the build machine: every 20 s each server's `/status` into a CSV; every 60 s the new lines of the
  server journal over ssh; stdout only for events (a human joined or left, a new round, a protocol change meaning a
  redeploy, no answer, a problem line, a minute with hitches while a human plays).
- **Journal**: one plain file per run, a few lines a minute, problems prefixed `!!`, 8 MiB soft cap (only problems
  after it), 12 MiB hard cap, the newest 80 runs kept, no addresses and no argument values, so it can be handed over.
- **Server combat recording, on every public server** (`-combat-log DIR` in the unit): one folder per start with
  `session.json` (protocol, build label, UTC start, process clock) and `events.csv` (round births, explosions,
  push verdicts, craft state per tick). A bounded queue (32 768 rows) on a background writer thread, a 512 MiB cap
  per session, dropped rows counted, a writer receipt at shutdown. The server records only while a client is
  connected. About 80 MB per hour on a 4-player instance at 50 Hz. Wall time of a row = `session.json` UTC + (row
  time - process clock at start).
- **Read the server's recording first on a manual bug report.** "The round passed through him and exploded behind"
  was answered from it: the server's round missed the hull by ~0.7 u while the target pitched down, so the bug was
  the client's picture of a turning remote craft, not the hit rule.

## Client package for testers [proven]

- A script copies the last successful client build (refusing without a fresh `Succeeded` receipt), skips logs and
  Unity's `_BackUpThisFolder_ButDontShipItWithYourGame` / `_DoNotShip` folders, refuses Mono leftovers beside an
  IL2CPP build, adds a launcher and a README with the protocol number filled in, zips it, and writes a receipt
  (release name, protocol, build label, archive SHA-256 and size, hashes of the game assemblies).
- It never overwrites an existing release name: a tester who reports "the zip from Tuesday" can still be matched.
- Ship the README as plain ASCII with CRLF line ends; the Windows launcher reads it as it is.
- A public release would ship a non-development build without the probe **[rec]**.

## Traps

- **Admin POST over ssh does nothing; the answer is `<h1>Length Required</h1>`** -> `curl -X POST` without a body
  sends no `Content-Length` and `HttpListener` answers 411 before your handler runs -> `curl -X POST --data ''`.
- **Kicked player sees "connection lost", not the reason** -> `ServerManager.Kick` disconnects immediately ->
  broadcast the reason, then `Disconnect(false)`.
- **A kicked scripted client walks straight back in** -> its menu acts on `-join` every time it opens -> remember
  the kick in the process and skip the automatic join.
- **The smoke script refuses a server that runs the released build** -> it reads the protocol from the source, which
  was already bumped -> query the admin `status` for released servers; smoke only matching ones.
- **A broken `server.json` restarts every 5 s forever** -> exit code 2 under `Restart=always` -> refuse loudly and
  stop retrying that exit code.
- **Operator edits `server.json`, nothing changes** -> the file is read at boot only -> restart the instance at zero
  players; a reload command is **[rec]**.

## Cross-references

- `fishnet-dedicated-server` for the headless build, status listener, release folders, systemd, hash proof, capacity.
- `fishnet-community-servers` for which rules may be server-configurable and how players learn them.
- `fishnet-net-lab` for load runs, the fighting probe and per-message traffic.

## What this skill does NOT cover

- Fleets, autoscaling, containers, matchmaking and hosting services.
- Authentication of players, accounts, bans and anti-cheat.
- The server build and boot itself (`fishnet-dedicated-server`).

## References

- FishNet documentation:
  - <https://fish-networking.gitbook.io/docs/fishnet-building-blocks/components/managers/server-manager>
  - <https://fish-networking.gitbook.io/docs/guides/features/network-communication/broadcasts>
  - <https://fish-networking.gitbook.io/docs/fishnet-building-blocks/components/managers/predictionmanager>
  - <https://fish-networking.gitbook.io/docs/guides/server-hosting>
- Unity documentation:
  - <https://docs.unity.com/en-us/engine/6000.6/script-reference/unityeditor/buildpipeline/buildplayer>
  - <https://docs.unity.com/en-us/engine/6000.6/script-reference/unityeditor/editoruserbuildsettings/standalonebuildsubtarget>
  - <https://docs.unity.com/en-us/engine/6000.6/script-reference/unityengine/application/quit>
  - <https://docs.unity3d.com/ScriptReference/JsonUtility.FromJsonOverwrite.html>
  - <https://docs.unity3d.com/6000.6/Documentation/Manual/PlayerCommandLineArguments.html>
- FishNet source (4.7.5, paths relative to the package root):
  - `Runtime/Managing/Server/ServerManager.QOL.cs` (`Kick` disconnects immediately)
  - `Runtime/Connection/NetworkConnection.cs` (`Disconnect(bool immediately)`)
  - `Runtime/Managing/Server/ServerManager.Broadcast.cs` (`Broadcast` to one connection, `requireAuthenticated`)
  - `Runtime/Managing/Prediction/PredictionManager.cs` (`SetMaximumServerReplicates`)
- Detailed material: `references/config-schema.md`, `references/admin-channel.md`, `references/receipts-and-reports.md`.
