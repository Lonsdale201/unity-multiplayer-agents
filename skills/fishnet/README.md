# FishNet

Skills for multiplayer games on [FishNet](https://github.com/FirstGearGames/FishNet), the networking library for
Unity by FirstGearGames. **Everything here was built and tested with the free edition of FishNet**, 4.7.3 to 4.7.5,
on Unity 6000.6; each skill names its exact versions in `uma-version-tested`.

Start with `fishnet-architecture`. It decides which of the other skills the game needs.

## Skills

| Folder | Skill | Physics | Status | Summary |
|---|---|---|---|---|
| `architecture/` | [`fishnet-architecture`](architecture/fishnet-architecture) | 2D and 3D | stable | The model (command bus, client-side prediction, orders/lockstep), server ownership, one client timeline, hosting options, FishNet Pro vs free, match size. |
| `architecture/` | [`fishnet-coop-command-bus`](architecture/fishnet-coop-command-bus) | 2D and 3D | stable | Server-checked commands for co-op and simulation games, network ids, late joiners, NPCs, leaving players. References: a code skeleton, dedicated server and RTS notes, multi-client testing. |
| `architecture/` | [`fishnet-tick-rate-and-budget`](architecture/fishnet-tick-rate-and-budget) | 2D and 3D | stable | The tick rate and what scales with it, the server's per-tick budget, TimeManager and frame-rate settings, the catch-up spiral, a listen host's shared budget. Reference: budget tables. |
| `prediction/` | [`fishnet-client-prediction`](prediction/fishnet-client-prediction) | 2D and 3D | stable | `[Replicate]` / `[Reconcile]` for action games: input, replays, cooldowns, pushes, predicted rounds, explosions, corrections. References: reconcile size, replay cost, garbage-free wire code. |
| `prediction/` | [`fishnet-time-and-identity`](prediction/fishnet-time-and-identity) | none | stable | Which clock answers which question, identities that survive respawns and rematches, protocol versions. |
| `prediction/` | [`fishnet-slow-motion`](prediction/fishnet-slow-motion) | 2D and 3D | stable | A match-wide slow motion under prediction. References: projectiles and timers, a C# sample. |
| `gameplay/` | [`fishnet-match-flow`](gameplay/fishnet-match-flow) | 2D and 3D | stable | Join, spawn, rounds, scoreboard and kill feed, rematch, map rotation, pickups, late joiners, leaving players and hosts. References: match code, the co-op listen host. |
| `gameplay/` | [`fishnet-server-bots`](gameplay/fishnet-server-bots) | 2D and 3D | stable | Bots as ownerless server players on the human input path, their picture on clients, cost, count, navigation and tactics. References: the bot input loop, navigation, tactics. |
| `gameplay/` | [`fishnet-destructible-terrain`](gameplay/fishnet-destructible-terrain) | 2D and 3D | stable | Carves as ordered server events, checkpoint and joiners, rematch, hashes, the pending hole, colliders, headless servers. References: wire and checkpoint, the pending hole, collision and 3D. |
| `hosting/` | [`fishnet-dedicated-server`](hosting/fishnet-dedicated-server) | 2D and 3D | stable | Headless Linux server builds, FishNet's server settings, deploy and rollback, capacity. References: deploy layout, rejoin and scene state. |
| `hosting/` | [`fishnet-server-tools`](hosting/fishnet-server-tools) | none | stable | The config file, instances, the admin channel, the status contract, deploy receipts, smoke runs, a watcher, server-side recording. References: config schema, admin channel, receipts and reports. |
| `hosting/` | [`fishnet-community-servers`](hosting/fishnet-community-servers) | none | experimental | Player-hosted and community servers: one rule set and validator, configurable vs fixed rules, telling players the rules, the protocol gate. Partly unfinished in the source game. References: rule catalog, operator package. |
| `hosting/` | [`fishnet-unity-relay`](hosting/fishnet-unity-relay) | none | stable | Join codes through Unity Relay with FishyUnityTransport and Multipass. Reference: the network handler. |
| `hosting/` | [`fishnet-lan-discovery`](hosting/fishnet-lan-discovery) | none | experimental | Finding LAN games, which FishNet does not do for you. Tested on one machine only. Reference: a C# sample. |
| `testing/` | [`fishnet-net-lab`](testing/fishnet-net-lab) | 2D and 3D | stable | Proving netcode changes with numbers: scenarios, network profiles, thresholds, audits, load and allocation runs. References: lab files, load and allocation. |

## Common combinations

- **Fast action PvP** (shooter, brawler, vehicles): `fishnet-architecture`, `fishnet-client-prediction`,
  `fishnet-time-and-identity`, `fishnet-tick-rate-and-budget`, `fishnet-match-flow`, `fishnet-net-lab`. Add
  `fishnet-server-bots` for AI opponents, `fishnet-destructible-terrain` for a breakable arena and
  `fishnet-slow-motion` for a match-wide slow-motion moment.
- **Co-op or simulation** (crafting, building, management): `fishnet-architecture`, `fishnet-coop-command-bus`,
  `fishnet-unity-relay` for friends' games, `fishnet-match-flow` (its co-op listen-host reference) for sessions.
- **Running your own servers:** `fishnet-dedicated-server`, `fishnet-server-tools` and
  `fishnet-tick-rate-and-budget`, then `fishnet-net-lab` for load runs before raising the player count.
- **Letting players run servers:** `fishnet-community-servers` with `fishnet-server-tools`, plus
  `fishnet-unity-relay` and `fishnet-lan-discovery` for the listen-host rungs.
- **Many cheap 2D bodies in a predicted game** (debris, shards): `fishnet-client-prediction` with
  [`unity-2d-physics-worlds`](../unity/physics/unity-2d-physics-worlds).
- **A 3D co-op world full of physics objects:** `fishnet-coop-command-bus` with
  [`unity-3d-physics-worlds`](../unity/physics/unity-3d-physics-worlds).
- **Any of the above, before trusting a number:** [`unity-measurement-method`](../unity/performance/unity-measurement-method)
  and [`unity-gc-allocation`](../unity/performance/unity-gc-allocation).

## FishNet documentation

[`docs-index.md`](docs-index.md) lists the official FishNet documentation pages by the question each answers, with
the skill that builds on each page and the Pro-only features marked.

## FishNet Pro

Not used. The games behind these skills ran on the free package, and no Pro feature has been tried or validated
for them. `fishnet-architecture` lists what Pro adds according to the documentation and the 4.7.5 package (lag
compensation, Network LOD, code stripping, NetworkTransform extrapolation, NetworkAnimator synchronized parameters,
the Yak transport). Every mention of a Pro feature in a skill is marked **Pro** and comes from the documentation
only; check it before you plan around it. Multipass, Tugboat, client-side prediction and dedicated servers are free,
and those are what the skills cover.
