# Skills

Each domain has its own folder and README. Inside a domain, skills are grouped by topic. Status repeats each skill's
`uma-maturity`: **stable** when its core is built, measured and in use, **experimental** when the core is partly
built, lab-only or unfinished in the source game.

| Domain | Topic | Skill | Physics | Status |
|---|---|---|---|---|
| [fishnet](fishnet) | architecture | [`fishnet-architecture`](fishnet/architecture/fishnet-architecture) | 2D and 3D | stable |
| | architecture | [`fishnet-coop-command-bus`](fishnet/architecture/fishnet-coop-command-bus) | 2D and 3D | stable |
| | architecture | [`fishnet-tick-rate-and-budget`](fishnet/architecture/fishnet-tick-rate-and-budget) | 2D and 3D | stable |
| | prediction | [`fishnet-client-prediction`](fishnet/prediction/fishnet-client-prediction) | 2D and 3D | stable |
| | prediction | [`fishnet-time-and-identity`](fishnet/prediction/fishnet-time-and-identity) | none | stable |
| | prediction | [`fishnet-slow-motion`](fishnet/prediction/fishnet-slow-motion) | 2D and 3D | stable |
| | gameplay | [`fishnet-match-flow`](fishnet/gameplay/fishnet-match-flow) | 2D and 3D | stable |
| | gameplay | [`fishnet-server-bots`](fishnet/gameplay/fishnet-server-bots) | 2D and 3D | stable |
| | gameplay | [`fishnet-destructible-terrain`](fishnet/gameplay/fishnet-destructible-terrain) | 2D and 3D | stable |
| | hosting | [`fishnet-dedicated-server`](fishnet/hosting/fishnet-dedicated-server) | 2D and 3D | stable |
| | hosting | [`fishnet-server-tools`](fishnet/hosting/fishnet-server-tools) | none | stable |
| | hosting | [`fishnet-community-servers`](fishnet/hosting/fishnet-community-servers) | none | experimental |
| | hosting | [`fishnet-unity-relay`](fishnet/hosting/fishnet-unity-relay) | none | stable |
| | hosting | [`fishnet-lan-discovery`](fishnet/hosting/fishnet-lan-discovery) | none | experimental |
| | testing | [`fishnet-net-lab`](fishnet/testing/fishnet-net-lab) | 2D and 3D | stable |
| [unity](unity) | performance | [`unity-measurement-method`](unity/performance/unity-measurement-method) | none | stable |
| | performance | [`unity-gc-allocation`](unity/performance/unity-gc-allocation) | none | stable |
| | physics | [`unity-2d-physics-worlds`](unity/physics/unity-2d-physics-worlds) | 2D only | stable |
| | physics | [`unity-3d-physics-worlds`](unity/physics/unity-3d-physics-worlds) | 3D only | stable |

Supporting material: [`fishnet/docs-index.md`](fishnet/docs-index.md), the official FishNet documentation by
question.

Every skill name is unique across the repository, so the folders can be linked side by side into one runtime skills
folder.
