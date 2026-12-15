# Receipts, reports and recordings

The files the dogfight's tools wrote and read, as generic shapes. Read `SKILL.md` first. Values below are
placeholders; key names are what the tools used, minus project-specific ones.

## Build receipts

One text file per output, overwritten by every build. The first line is the verdict; error lines follow.

```
RUNNING 2026-12-01T12:00:00.0000000Z
```

```
Succeeded target=StandaloneLinux64 backend=IL2CPP errors=0 warnings=3 seconds=212.4 size=96MB additionalAssetStripping=False
```

```
Succeeded errors=0 backend=IL2CPP warnings=1 seconds=188.0
```

- A script waiting for a build polls until the first line starts with `Succeeded` or `Failed` AND the file is newer
  than the build it started after. An old receipt from the previous build otherwise passes the wait.
- `backend=` also lists leftovers of the other scripting backend the build deleted from the output folder.
- Deploy and package scripts read the first line and refuse anything but a fresh `Succeeded` for their target.

## Deploy receipt

One JSON file per deploy on the build machine, named by the release tag (UTC `yyyyMMdd-HHmmss`).

```json
{
  "utc": "2026-12-01T12:00:05Z",
  "remote": "ssh-alias",
  "service": "game-small",
  "release": "/srv/game-small/releases/20261201-120000",
  "port": 7772,
  "map": "map_a",
  "rotation": "map_a,map_b",
  "maxPlayers": 4,
  "botCount": 0,
  "powerUps": true,
  "noFuelBurn": true,
  "slowMotion": true,
  "inputBuffer": 3,
  "pushDelayTicks": 5,
  "passwordSet": false,
  "serverName": "Example Small",
  "protocol": 42,
  "archive": "archives/linux-20261201-120000.tar.gz",
  "sha256": "64 hex digits",
  "installExit": 0,
  "installOutput": "the /status JSON that accepted the release, the previous release path",
  "buildReport": "Succeeded target=StandaloneLinux64 backend=IL2CPP errors=0 ..."
}
```

- The receipt is the memory of an instance's flags: the next deploy of that instance starts from it.
- The receipt is written even when the install failed (`installExit` not 0); the box then kept or restored the
  previous release (rollback in `fishnet-dedicated-server`).
- Binary hashes per box (`GameAssembly.so` under IL2CPP) belong in the same record; the archive hash differs per
  box and proves only the upload.

## Client package receipt

```json
{
  "utc": "2026-12-01T12:30:00+00:00",
  "release": "client-N-topic",
  "protocol": 42,
  "build": "build-N-topic-20261201",
  "buildReport": "Succeeded errors=0 backend=IL2CPP ...",
  "archive": "Builds/client-N-topic.zip",
  "archiveSha256": "64 hex digits",
  "archiveMiB": 180.4,
  "binaries": { "client-N-topic/GameAssembly.dll": "64 hex digits" }
}
```

A tester's copy is checked against `archiveSha256` after the transfer.

## Smoke report

`smoke.json` in a new folder per run (`smoke-UTC`), beside `client.log`, `client.jsonl` (one probe sample every
0.2 s) and the client's recording folder.

```json
{
  "result": "PASS",
  "server": "host",
  "protocol": 42,
  "scope": "map_a join, 6 craft, destructibles 9; no scripted player input; not a combat correctness matrix",
  "map": "map_a",
  "ships": 6,
  "terrain": "9",
  "readings": 170,
  "samples": 162,
  "runtimeExceptions": 0,
  "cleanDiagnosticShutdown": true,
  "finalSample": { "tick": 123456, "owner": 3, "ships": [ "..." ], "terrain": [ "..." ] }
}
```

PASS rule, all of:

| Check | Threshold |
|---|---|
| Precheck `/status` | `players == 0`, `protocol` == the released protocol, `map` == the expected map |
| Client process | exited through its own timer (35 s), exit code 0, within 120 s |
| Joined samples | at least 25 samples with exactly the expected craft count (bots + 1) and exactly one owned craft |
| Terrain | the expected destructible count, or (when any count is accepted) the same count in every joined sample |
| Client log | no line matching an exception, a world refusal or a protocol mismatch |
| Recorder | exactly one writer receipt: stopped, no error, zero dropped rows |

The `scope` string says what the smoke does not prove, so a PASS is never read as a combat test.

## Watcher outputs

- `status.csv`: `utc,server,protocol,players,bots,round,humans,pilots_json,error` every 20 s per server; a server
  that does not answer is a row with only `error`.
- `journal-SERVER.log`: the server journal's new lines, fetched every 60 s over ssh.
- `events.txt`: the same lines the watcher prints, for `tail -f`:

```
20:14:03 [server-a] protocol 42, players 0, round 3, humans -
20:31:43 [server-a] + PilotName joined (players 1)
20:44:10 [server-a] round 3 -> 4; last round's top: PilotName 25, Bot 2 19
20:52:00 [server-b] protocol 42 -> 43 (redeployed)
21:05:20 [server-a] PROBLEM !! exception ...
```

## Server combat recording

Started by a launch flag (`-combat-log DIR`) in the systemd unit. One folder per process start:

```
DIR/server-20261201-120005123-1a2b3c4d/
  session.json    schema, protocol, utc, process clock at start, role, build label, Unity version
  events.csv      stage,time,frame,tick,owner,life,weapon,input,barrel,projectile,target,x,y,value,sourceTick
  writer.json     written, dropped, high water, error, stopped
  traffic.csv     bytes and packets per message kind per second (when FishNet's traffic statistics are on)
  markers.csv     ms per profiler marker per second (development players only)
```

- Wall time of a row: `session.json` `utc` + (`time` - the process clock at start). Pair rows between machines by
  build, shot identity and server tick, never by two machines' UTC.
- Stages on the server: round births and explosions, push verdicts, craft state per tick, one line a second each for
  frame summary, tick cost, process CPU, managed allocations and dropped rows.
- The writer is bounded (queue 32 768 rows, 512 MiB per session) and counts what it drops; a recording with dropped
  rows is incomplete, not clean.
- It records only while a client is connected. About 80 MB per hour on a 4-player instance at a 50 Hz tick.

## Journal

One plain text file per run in the player's persistent data folder (`diagnostics/journal`), on in every build:

- the start (build label, role, flags without their values), scene loads, the game's tagged log lines (`[server]`,
  `[net]`, `[admin]`), every engine warning and error (repeats counted, not repeated), hitches, and a summary each
  minute;
- problems start their kind with `!!`, so a reader (or the watcher) finds them first;
- 8 MiB soft cap (only problems after it), 12 MiB hard cap, the newest 80 runs kept, `-no-journal` turns it off;
- no addresses and no argument values, so a journal can be handed to someone else.
