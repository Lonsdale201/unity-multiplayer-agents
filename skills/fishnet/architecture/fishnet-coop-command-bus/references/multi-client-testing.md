# Automated multi-client runs with a state diff [proven]

How the worked example (a 4-player co-op simulation on a listen host over Unity Relay) proved that every machine held
the same world. The comparison is the test; a run that only "did not crash" proves nothing.

## The rig

- A lab build of the game. A shell script starts a host and N clients on one PC (small windows, for example 800x450),
  each with command-line flags: host or join (by code or address), a player name, a screenshot folder, and a bot role
  (stocker, cashier, driver, ...).
- Bots send exactly the commands a player would: they walk the NavMesh, aim and click through the real input path,
  and log `[Name] done` plus "n of N" progress lines. A late joiner joins mid-scenario on purpose.
- Every machine writes its state as JSON every few seconds. A small script compares the files and prints `SAME` or
  the differences: positions within 5 cm, counts exact, ownership, money, in-progress processes.
- Exclude only what is legitimately local (what an NPC's local copy carries mid-walk) and list each exclusion in the
  comparer with the reason.

## Rules

- One scenario per feature. After any network change run the base scenario too.
- Read the bots' own lines before the verdict. `SAME` with nothing done proves nothing: a bot that walked fixed
  coordinates silently failed for days; bots walk the NavMesh.
- A bot must not do what a player cannot (one took a box from under two others). Drive the real input path, not the
  API.
- Capture at a common moment. Machines dumped at different moments while the clock and NPCs ran gave false
  `DIFFERENT`. Pause the clock, or dump on a server signal.
- Kill only the lab executable when cleaning up. Close the editor for 4-instance runs (memory).
- A Relay 404 or hang after many runs is the relay service, not the game: rerun; it counts neither way.
- Performance: no screenshots during measurement; a development build with the profiler, per role (server, client,
  late joiner). The worst stall of the worked example showed only on guests.

## For a dedicated server [rec]

Add a headless server instance to the same script and dump its state too. The server is the reference: every client
is compared against it, not against another client.
