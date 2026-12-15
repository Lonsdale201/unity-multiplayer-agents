# unity-multiplayer-agents

Agent Skills for building multiplayer games in Unity, in two domains: [FishNet](https://github.com/FirstGearGames/FishNet),
the networking library, used throughout in its free edition; and Unity itself, for the engine-level physics and
performance work the multiplayer skills lean on.

The skills come from two games in development that were built, measured and played online: a 2D physics dogfight
(PvP, up to 12 players, 50 Hz client-side prediction, dedicated Linux servers, listen hosts, Unity Relay join codes,
LAN discovery) and a four-player co-op simulation (listen host over Unity Relay, server-checked commands). Neither is
commercially released. The skills record what held up under latency, load and real players, what broke, and how
each break was found.

Every rule carries its evidence:

| Mark | Meaning |
|---|---|
| **[proven]** | Built, measured and in use in one of the two games. |
| **[experimental]** | Built and running, but not fully validated: measured only in a lab or in automated tests, measured once, or with a known open problem. Use it, and verify it in your game. |
| **[docs]** | From the FishNet or Unity documentation or the package source, with the version and file named. Not tried by us unless it says so. |
| **[rec]** | A recommendation that has not been built or measured. |

Each skill also states its overall maturity in `uma-maturity`: **stable** when its core is [proven], **experimental**
when the core is partly built, lab-only or unfinished in the source game. The skill tables below repeat it.

A skill is a folder with a `SKILL.md` file: YAML frontmatter that tells an agent when to load it, and a Markdown body
with the rules, code and traps. The format is the open [Agent Skills specification](https://agentskills.io/specification),
so the folders work in Claude Code, claude.ai, Codex and any other client that reads the format. Nothing here is
installed into a Unity project; it is documentation an agent reads while it works on yours.

## Skills

### FishNet

| Skill | Use it for | Physics | Status |
|---|---|---|---|
| [`fishnet-architecture`](skills/fishnet/architecture/fishnet-architecture) | Start here. Command bus vs client-side prediction vs orders/lockstep, what the server owns, the two-timeline trap, dedicated vs listen host vs LAN vs Relay, what is FishNet Pro-only, sizing the match. | 2D and 3D | stable |
| [`fishnet-coop-command-bus`](skills/fishnet/architecture/fishnet-coop-command-bus) | Co-op and simulation games: commands checked and decided by the server, network ids, server-only physics, late joiners from a snapshot, NPCs by intent, leaving players; notes for a dedicated-server RTS. | 2D and 3D | stable |
| [`fishnet-tick-rate-and-budget`](skills/fishnet/architecture/fishnet-tick-rate-and-budget) | Choosing the tick rate and keeping the server inside its per-tick budget: what scales with the rate, the TimeManager settings, frame rate against tick rate, the catch-up spiral and how to diagnose it, a listen host's shared budget. | 2D and 3D | stable |
| [`fishnet-client-prediction`](skills/fishnet/prediction/fishnet-client-prediction) | Fast action on `[Replicate]` / `[Reconcile]`: input snapshots and press counters, life identity, Created vs Replayed, cooldowns in input ticks, pushes through `PredictionRigidbody(2D)`, predicted rounds, explosions and holes, Sim vs Seen, reconcile size, replay cost, garbage-free wire code. | 2D and 3D | stable |
| [`fishnet-time-and-identity`](skills/fishnet/prediction/fishnet-time-and-identity) | Named clocks (input tick, server tick, display clock, replay ticks, wall time), shared timers, announced future events, shot/life/epoch identities, protocol versions. | none | stable |
| [`fishnet-slow-motion`](skills/fishnet/prediction/fishnet-slow-motion) | A match-wide slow-motion moment under client-side prediction: the server announces it ahead, every clock sorted into real ticks or world time, replays of a scaled step. | 2D and 3D | stable |
| [`fishnet-match-flow`](skills/fishnet/gameplay/fishnet-match-flow) | The match from the first hello to the next one: join handshake and spawning, rounds and match end as pure rules, scoreboard and kill feed, rematch without a reload, map rotation, pickups with an on/off switch, late joiners, players and the host leaving. | 2D and 3D | stable |
| [`fishnet-server-bots`](skills/fishnet/gameplay/fishnet-server-bots) | AI opponents as ownerless server objects on the same input path as players: spawning, how clients see them (an open problem), cost per bot, bot count as a server setting, bots on a listen host, navigation through destructible terrain, tactics. | 2D and 3D | stable |
| [`fishnet-destructible-terrain`](skills/fishnet/gameplay/fishnet-destructible-terrain) | Terrain that agrees on every machine under client prediction: carves as ordered, quantised server events, a checkpoint for joiners, rematch under a new epoch, state hashes, the client's pending hole, collider cost, headless servers. | 2D and 3D | stable |
| [`fishnet-dedicated-server`](skills/fishnet/hosting/fishnet-dedicated-server) | The headless Linux build (IL2CPP from a Windows editor), FishNet's server frame rate, tick dropping, transport caps, a status endpoint, release folders and rollback, capacity and bandwidth per player. | 2D and 3D | stable |
| [`fishnet-server-tools`](skills/fishnet/hosting/fishnet-server-tools) | Operating dedicated servers: one binary and a JSON config, several instances per machine, a loopback admin channel, the status endpoint as a contract, deploy receipts, a smoke run that passes on numbers, a watcher, server-side recording. | none | stable |
| [`fishnet-community-servers`](skills/fishnet/hosting/fishnet-community-servers) | Letting players host and configure the game: the hosting ladder, one rule set and validator for the host menu and the server config, which rules may be configurable, telling players the rules, the protocol gate, unranked community servers. Partly unfinished in the source game. | none | experimental |
| [`fishnet-unity-relay`](skills/fishnet/hosting/fishnet-unity-relay) | Friends' games by join code: the Sessions API with a FishNet network handler, FishyUnityTransport beside Tugboat through Multipass, the traps of the guest side. | none | stable |
| [`fishnet-lan-discovery`](skills/fishnet/hosting/fishnet-lan-discovery) | LAN game discovery, which FishNet does not ship: a UDP probe and responder, a reply that old clients can still read, private-address filtering. Tested on one machine only. | none | experimental |
| [`fishnet-net-lab`](skills/fishnet/testing/fishnet-net-lab) | Proving a netcode change: scenario catalog, latency/jitter/loss profiles, thresholds and repeats, an event ledger, timeline audits, a net monitor, load runs, allocation A/B, and the traps that faked netcode bugs. | 2D and 3D | stable |

[`skills/fishnet/docs-index.md`](skills/fishnet/docs-index.md) maps the official FishNet documentation to the
questions each page answers and to the skill that builds on it.

### Unity

| Skill | Use it for | Physics | Status |
|---|---|---|---|
| [`unity-measurement-method`](skills/unity/performance/unity-measurement-method) | Numbers you can trust: measure the player build and record which one, IL2CPP vs Mono and first-call JIT, ABBA ordering with a control build, repeats and percentiles, frame cap and machine state, profiling every role (server, listen host, guest over Relay), counters inside the game, headless clients. | none | stable |
| [`unity-gc-allocation`](skills/unity/performance/unity-gc-allocation) | Managed garbage in gameplay, UI and network code: meter it, capture allocation call stacks in a player and sum them, the usual allocators and their fixes, pooling, tests that fail on allocation, incremental GC. | none | stable |
| [`unity-2d-physics-worlds`](skills/unity/physics/unity-2d-physics-worlds) | Many cheap cosmetic 2D bodies (debris, shards) in a predicted game, what a body costs awake, asleep or unsimulated, a second legacy 2D world, and the 2D Physics Core (Box2D v3) with world snapshots. | 2D only | stable |
| [`unity-3d-physics-worlds`](skills/unity/physics/unity-3d-physics-worlds) | Thousands of resting 3D pieces in a local physics scene, colliders without bodies, settling a heap at once, a kinematic collide-and-slide for carried, pushed and driven objects, PhysX on each network role, stepping a 3D world under FishNet. | 3D only | stable |

## 2D, 3D and engine-specific parts

Most of what breaks in a networked game is about authority, time, identity, bandwidth and testing, and none of
that depends on the physics engine. Each skill states its reach in its first paragraph and in its `uma-physics`
field, and the Physics column above repeats it. The Status column repeats `uma-maturity`.

- **none.** No physics engine is involved (clocks, identities, Relay, LAN discovery).
- **2D and 3D.** The rules hold for either engine. Where code touches physics, the worked example is usually 2D
  (`PredictionRigidbody2D`, `Physics2D.Simulate`) and the skill names the 3D counterpart (`PredictionRigidbody`,
  `Physics.Simulate`) with any difference in behaviour. For example, `Velocity()` drops queued forces in both
  classes, but the 3D class also drops `AddExplosiveForce`. The co-op examples run on PhysX.
- **2D only.** `unity-2d-physics-worlds` depends on Unity's 2D physics, which runs on Box2D (legacy `Physics2D` on
  Box2D v2, the 2D Physics Core on Box2D v3). Its measurements do not carry over to PhysX.
- **3D only.** `unity-3d-physics-worlds` depends on Unity's 3D physics (PhysX) and comes from the co-op game. Its
  measurements do not carry over to Box2D.
- Measurements carry their conditions (player count, tick rate, platform). A number measured on Physics2D is marked
  as such where PhysX was not measured.

### What "2D" means in the examples

The dogfight simulates in 2D: Physics2D (Box2D) on one plane, with 3D models of the craft drawn over it. When a
skill says "2D", it means the simulation, not the art. The co-op simulation is a 3D game on PhysX, and it is the
second worked example wherever its experience applies; its PhysX measurements are in `unity-3d-physics-worlds`.

### Using the skills in a 3D game

| How a skill carries over to 3D | Skills |
|---|---|
| As is: no physics engine involved | `fishnet-time-and-identity`, `fishnet-unity-relay`, `fishnet-lan-discovery`, `fishnet-server-tools`, `fishnet-community-servers`, `unity-measurement-method`, `unity-gc-allocation` |
| As is: engine-neutral rules, examples from both games | `fishnet-architecture`, `fishnet-coop-command-bus` (3D worked example), `fishnet-match-flow` |
| As is, with the 3D API the skill names in place of the 2D one | `fishnet-client-prediction` (`PredictionRigidbody`), `fishnet-slow-motion` (`Physics.Simulate`), `fishnet-net-lab` |
| The rules carry over; measure your own numbers | `fishnet-tick-rate-and-budget`, `fishnet-dedicated-server` (capacity), `fishnet-server-bots` (its navigation is 2D) |
| The network design carries over; the implementation is 2D | `fishnet-destructible-terrain` (3D voxel or mesh destruction was not built **[rec]**) |
| 2D only | `unity-2d-physics-worlds` |
| 3D only, measured on PhysX | `unity-3d-physics-worlds` (resting bodies, kinematic movers, PhysX per network role) |

What changes when the simulation is 3D:

- **State size.** FishNet's 2D body state already sends a 3D position and a quaternion; the 3D body state sends a
  `Vector3` velocity and a `Vector3` angular velocity instead of a `Vector2` and one float, 12 bytes more per body
  before packing **[docs]** (`Runtime/Generated/Component/Prediction/RigidbodyState.cs`, 4.7.5). Your own state
  grows more: three axes instead of two and a rotation instead of one angle. Measure the reconcile size again
  (`fishnet-client-prediction`, reconcile size reference).
- **Physics cost.** Every CPU, replay and capacity figure in the FishNet skills was measured on Box2D. PhysX costs
  differ per body and per contact (`unity-3d-physics-worlds` has the co-op game's PhysX numbers), and with
  `PhysicsMode.TimeManager` FishNet's replay loop re-steps the 3D scene too (`Physics.Simulate` per replayed tick)
  **[docs]**. PhysX replay cost was not measured.
- **Determinism.** A replay reproducing itself bit for bit was measured on Physics2D only.
- **Navigation.** The bots' grid and flow field are built from Physics2D queries; a 3D game would use a NavMesh or
  its own 3D grid **[rec]**.

## Unity versions

The skills were run on Unity 6000.6, and `uma-version-tested` says so. Most of what they use exists in every Unity 6
release, but not all of it. Where a skill relies on an engine or package API that an older Unity 6 lacks, the skill
names the version it appeared in, taken from the versioned Unity script reference **[docs]**. The ones to know:

| Feature | Needs | Used in |
|---|---|---|
| 2D Physics Core (`PhysicsWorld`): a second 2D simulation without GameObjects | 6000.3 (`UnityEngine.LowLevelPhysics2D`), 6000.5 as `Unity.U2D.Physics` | `unity-2d-physics-worlds` |
| `PhysicsWorld.CreateSnapshot` / `ApplySnapshot` | 6000.6 | `unity-2d-physics-worlds` |
| `FindObjectsByType<T>()` without arguments | 6000.5; older versions pass `FindObjectsSortMode` | `fishnet-coop-command-bus` (skeleton), `unity-3d-physics-worlds` |
| `Physics.BakeMesh(EntityId, bool)` | 6000.3; older versions pass the mesh's int instance id, an overload marked removed from 6000.5 | `unity-3d-physics-worlds` |

A second legacy 2D world (`LocalPhysicsMode.Physics2D`) works in every Unity 6 release. Package versions
(Multiplayer Services, FishyUnityTransport, Multiplayer Play Mode) are the ones each skill lists as tested; check the
package's own supported editor range before using another.

## FishNet free, versions, and Pro

**Every skill was built, run and measured with the free FishNet package.** The games behind them never used FishNet
Pro, so no Pro feature has been tried, measured or validated here.

Where a skill mentions a Pro feature (lag compensation, Network LOD, code stripping and the others), it is marked
**Pro** and the statement comes only from the FishNet documentation or the free package's source. Read it as a
pointer to check, not as tested advice. `fishnet-architecture` lists the Pro-only features as the documentation
describes them; it does not compare them in practice.

The skills were run against FishNet 4.7.3 to 4.7.5 on Unity 6000.6; each skill names its own versions in
`uma-version-tested`, with the edition in brackets. FishNet API claims are checked against the package source of
that version, because members move between 4.x releases.

## Repository layout

```
skills/
  README.md                 every skill in every domain
  fishnet/
    README.md               the FishNet domain: skills, combinations, versions
    docs-index.md           the official FishNet documentation, by question
    architecture/           choosing the model; the co-op command bus; tick rate and budget
    prediction/             client-side prediction, time and identity, slow motion
    gameplay/               match flow, server bots, destructible terrain
    hosting/                dedicated server, server tools, community servers, Unity Relay, LAN discovery
    testing/                the net lab
  unity/
    README.md               the Unity domain: engine-level skills
    performance/            measurement method, GC allocation
    physics/                2D and 3D physics worlds
```

A skill folder holds `SKILL.md`, and `references/` when the material is longer than one file should be. The
`SKILL.md` links to its references; an agent reads them only when the task needs them.

## Using the skills

### Claude Code

Agent runtimes look for skills one level below their skills folder, so link each skill folder, not a domain:

```bash
git clone https://github.com/Lonsdale201/unity-multiplayer-agents.git ~/unity-multiplayer-agents

mkdir -p ~/.claude/skills
ln -s ~/unity-multiplayer-agents/skills/fishnet/architecture/fishnet-architecture ~/.claude/skills/fishnet-architecture
ln -s ~/unity-multiplayer-agents/skills/fishnet/prediction/fishnet-client-prediction ~/.claude/skills/fishnet-client-prediction
```

For one project only, link into the project's `.claude/skills/` instead. On Windows, use `mklink /D` from an
elevated prompt or copy the folders.

### Other runtimes

Clients that implement the Agent Skills specification load the folders as they are. Others can use them with a thin
adapter, for example as rule files. The collection's own metadata (author, tested versions, physics applicability,
last update) sits under `metadata` with the `uma-` prefix, where any compliant client ignores it.

### Triggering

Ask in plain language; the description in each skill's frontmatter decides when it loads:

- "The other players' ships look a few frames behind, even on LAN."
- "My shot fires twice right after respawn."
- "Set up a dedicated Linux server build for this FishNet project."
- "Add join codes so friends can play without port forwarding."
- "Add bots that fill the empty seats on our dedicated server."
- "Is this 4% improvement real, or noise?"

You can also name a skill: "Use fishnet-net-lab to plan a test for this change."

## Changelog

[CHANGELOG.md](CHANGELOG.md) records what was added or changed and when.

## Contributing

Reports of wrong or outdated advice are the most useful contribution. See [CONTRIBUTING.md](CONTRIBUTING.md) for the
issue forms, the frontmatter rules and the writing checklist; [SKILL_TEMPLATE.md](SKILL_TEMPLATE.md) is the starting
point for a skill.

## License

MIT. See [LICENSE](LICENSE). FishNet is a separate project by FirstGearGames with its own licence; this repository
contains no FishNet source.
