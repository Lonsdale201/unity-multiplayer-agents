# FishNet documentation index

The official FishNet documentation lives at <https://fish-networking.gitbook.io/docs>. This index maps the pages to
the questions they answer and to the skills in this folder that build on them. An empty skill cell means no skill
here covers that page yet. Read the documentation for what an API does; read the skills for what happened when a
game relied on it.

Every link below was checked on 2026-12-15 against FishNet 4.7.5. The site also publishes a machine-readable page list
at <https://fish-networking.gitbook.io/docs/llms.txt>, which an agent can fetch to find a page that is not listed here.

The skills in this repository were built with the free FishNet package. Pages marked **Pro** describe features that
need FishNet Pro; none of them was used or validated for these skills. For those rows the skill column only points to
where the feature is mentioned.

## Getting oriented

| Page | Answers | Skill |
|---|---|---|
| [What Is FishNet?](https://fish-networking.gitbook.io/docs/overview/readme) | Feature list, licence, where to get it. | |
| [Unity Compatibility](https://fish-networking.gitbook.io/docs/overview/readme/features/unity-compatibility) | Which Unity versions the current FishNet supports. | |
| [Pro, Projects, and Support](https://fish-networking.gitbook.io/docs/overview/readme/pro-projects-and-support) | What is free and what needs Pro. | `fishnet-architecture` |
| [Networking Models](https://fish-networking.gitbook.io/docs/guides/high-level-overview/networking-models) | Server-authoritative, client-authoritative and predicted models compared. | `fishnet-architecture` |
| [Server, Client, Host](https://fish-networking.gitbook.io/docs/guides/high-level-overview/terminology/server-client-host) | The roles, and what a host (server + client in one process) means for your code. | `fishnet-architecture`, `fishnet-match-flow` (the host also plays) |
| [Transports (overview)](https://fish-networking.gitbook.io/docs/guides/high-level-overview/transports) | What a transport is and how to choose one. | `fishnet-architecture` |
| [Technical Limitations](https://fish-networking.gitbook.io/docs/guides/troubleshooting/technical-limitations) | Hard limits of the library. | |
| [Changes in API](https://fish-networking.gitbook.io/docs/guides/updating-fishnet/upgrading-api) | Renamed and removed members between versions. Read before upgrading. | |
| [FAQ](https://fish-networking.gitbook.io/docs/guides/troubleshooting/frequently-asked-questions-faq) | Common setup questions. | |

## Authority, objects and messages

| Page | Answers | Skill |
|---|---|---|
| [Executing on Server or Client](https://fish-networking.gitbook.io/docs/guides/features/server-and-client-identification/executing-on-server-or-client) | `IsServerInitialized`, `IsOwner`, `IsClientOnly` and friends, and when each is valid. | `fishnet-coop-command-bus`, `fishnet-server-bots` |
| [NetworkObjects](https://fish-networking.gitbook.io/docs/guides/features/networked-gameobjects-and-scripts/networkobjects) | What a NetworkObject is, ids, nesting. | `fishnet-coop-command-bus` |
| [Ownership](https://fish-networking.gitbook.io/docs/guides/features/ownership) | Giving, taking and reading ownership. | `fishnet-coop-command-bus`, `fishnet-server-bots` (ownerless bots) |
| [Remote Procedure Calls](https://fish-networking.gitbook.io/docs/guides/features/network-communication/remote-procedure-calls) | `ServerRpc`, `ObserversRpc`, `TargetRpc`, channels, buffering. | `fishnet-coop-command-bus` |
| [Broadcasts](https://fish-networking.gitbook.io/docs/guides/features/network-communication/broadcasts) | Messages that do not belong to an object; `requireAuthenticated`. | `fishnet-client-prediction`, `fishnet-match-flow`, `fishnet-destructible-terrain`, `fishnet-server-tools` |
| [SyncVar](https://fish-networking.gitbook.io/docs/guides/features/network-communication/synchronizing/syncvar) | Replicated fields, change callbacks. | `fishnet-client-prediction` |
| [SyncTypes: Customizing Behavior](https://fish-networking.gitbook.io/docs/guides/features/network-communication/synchronizing/customizing-behavior) | Send rate, channel and permissions of a SyncType. | |
| [SyncTimer](https://fish-networking.gitbook.io/docs/guides/features/network-communication/synchronizing/synctimer) | A replicated countdown. | `fishnet-time-and-identity` |
| [Custom Serializers](https://fish-networking.gitbook.io/docs/guides/features/data-serialization/custom-serializers-guides) | Writing your own `Write`/`Read` for a type, and how code generation finds them. | `fishnet-client-prediction` |
| [Object Pooling](https://fish-networking.gitbook.io/docs/guides/features/networked-gameobjects-and-scripts/spawning/object-pooling) | Reusing spawned NetworkObjects. | `fishnet-client-prediction` |
| [Predicted Spawning](https://fish-networking.gitbook.io/docs/guides/features/networked-gameobjects-and-scripts/spawning/predicted-spawning) | Letting a client spawn before the server confirms. | |
| [Spawning](https://fish-networking.gitbook.io/docs/guides/features/networked-gameobjects-and-scripts/spawning) | Spawning and despawning NetworkObjects from the server. | `fishnet-match-flow` |
| [Custom Player Spawner: On Scene Load](https://fish-networking.gitbook.io/docs/tutorials/simple/making-a-custom-player-spawner/on-scene-load) | Spawning a player object once the client has loaded the scene. | `fishnet-match-flow` |
| [Authenticator](https://fish-networking.gitbook.io/docs/fishnet-building-blocks/components/utilities/authenticator) | Admitting or refusing a connection before it joins (passwords, versions). | `fishnet-time-and-identity` (protocol version at the door), `fishnet-community-servers` |

## Client-side prediction

| Page | Answers | Skill |
|---|---|---|
| [What Is Client-Side Prediction](https://fish-networking.gitbook.io/docs/guides/features/prediction/what-is-client-side-prediction) | The replicate / reconcile model. | `fishnet-client-prediction`, `fishnet-destructible-terrain` (why terrain is not rolled back) |
| [Configuring PredictionManager](https://fish-networking.gitbook.io/docs/guides/features/prediction/configuring-predictionmanager) | Queued inputs, state interpolation, reconcile settings. | `fishnet-client-prediction` |
| [Configuring TimeManager](https://fish-networking.gitbook.io/docs/guides/features/prediction/configuring-timemanager) | Tick rate and physics mode for prediction. | `fishnet-time-and-identity`, `fishnet-tick-rate-and-budget` |
| [Configuring NetworkObject](https://fish-networking.gitbook.io/docs/guides/features/prediction/configuring-networkobject) | The prediction settings on a NetworkObject. | `fishnet-client-prediction` (state forwarding) |
| [Controlling an Object](https://fish-networking.gitbook.io/docs/guides/features/prediction/creating-code/controlling-an-object) | The `[Replicate]` / `[Reconcile]` pair for an owned object. | `fishnet-client-prediction`, `fishnet-server-bots` |
| [Non-Controlled Object](https://fish-networking.gitbook.io/docs/guides/features/prediction/creating-code/non-controlled-object) | Predicting objects nobody owns (balls, crates, rounds). | `fishnet-server-bots` (clients see ownerless bot craft as non-controlled) |
| [Understanding ReplicateState](https://fish-networking.gitbook.io/docs/guides/features/prediction/creating-code/understanding-replicatestate) | `Created`, `Replayed`, `Ticked`, future (invented) inputs. | `fishnet-client-prediction` |
| [Advanced Controls](https://fish-networking.gitbook.io/docs/guides/features/prediction/creating-code/advanced-controls) | Finer control over replicate and reconcile. | `fishnet-client-prediction` |
| [Custom Comparers](https://fish-networking.gitbook.io/docs/guides/features/prediction/custom-comparers) | Deciding when input or state counts as "default" (and is not re-sent). | `fishnet-client-prediction` |
| [PredictionRigidbody](https://fish-networking.gitbook.io/docs/guides/features/prediction/predictionrigidbody) | Forces and velocity on a predicted body (`PredictionRigidbody`, `PredictionRigidbody2D`). | `fishnet-client-prediction` |
| [Using NetworkColliders](https://fish-networking.gitbook.io/docs/guides/features/prediction/using-networkcolliders) | Collision and trigger callbacks that survive replays. | `fishnet-slow-motion` (they go silent at physics time scale 0) |
| [NetworkCollision](https://fish-networking.gitbook.io/docs/fishnet-building-blocks/components/prediction/network-collider/networkcollision) / [NetworkCollision2D](https://fish-networking.gitbook.io/docs/fishnet-building-blocks/components/prediction/network-collider/networkcollision2d) | The 3D and 2D components. | `fishnet-slow-motion` |
| [Offline Rigidbodies](https://fish-networking.gitbook.io/docs/guides/features/prediction/offline-rigidbodies) | Non-networked bodies inside a predicted world. | `unity-2d-physics-worlds` |
| [Interpolations](https://fish-networking.gitbook.io/docs/guides/features/prediction/interpolations) | Smoothing the graphics of predicted objects. | `fishnet-client-prediction` |
| [NetworkTickSmoother](https://fish-networking.gitbook.io/docs/fishnet-building-blocks/components/tick-smoothers/networkticksmoother) | Drawing between ticks. | `fishnet-slow-motion` |

## Time

| Page | Answers | Skill |
|---|---|---|
| [TimeManager](https://fish-networking.gitbook.io/docs/fishnet-building-blocks/components/managers/time-manager) | Tick rate, `Tick`, `LocalTick`, `PreciseTick`, physics mode, timing events. | `fishnet-time-and-identity`, `fishnet-slow-motion`, `fishnet-tick-rate-and-budget`, `unity-3d-physics-worlds` (physics mode in 3D) |
| [PredictionManager](https://fish-networking.gitbook.io/docs/fishnet-building-blocks/components/managers/predictionmanager) | The component reference behind the prediction settings. | `fishnet-client-prediction`, `fishnet-tick-rate-and-budget` (server input buffer) |

## Lag compensation (Pro)

| Page | Answers | Skill |
|---|---|---|
| [Lag Compensation](https://fish-networking.gitbook.io/docs/guides/features/lag-compensation) | Rewinding colliders to what the shooter saw. **Pro.** | `fishnet-architecture` |
| [RollbackManager](https://fish-networking.gitbook.io/docs/fishnet-building-blocks/components/managers/rollbackmanager-pro-feature) | The component behind it. **Pro.** | |

## Bandwidth and relevance

| Page | Answers | Skill |
|---|---|---|
| [Area of Interest (Observers)](https://fish-networking.gitbook.io/docs/guides/features/observers) | Who receives which object. | `fishnet-architecture`, `fishnet-coop-command-bus` |
| [ObserverManager](https://fish-networking.gitbook.io/docs/fishnet-building-blocks/components/managers/observermanager) | Default conditions and their cost. | `fishnet-coop-command-bus` |
| [Level of Detail](https://fish-networking.gitbook.io/docs/guides/features/level-of-detail) | Sending far objects less often. **Pro.** | `fishnet-architecture` |
| [Code Stripping](https://fish-networking.gitbook.io/docs/guides/features/code-stripping) | Removing server code from client builds. **Pro.** | `fishnet-architecture` |
| [StatisticsManager](https://fish-networking.gitbook.io/docs/fishnet-building-blocks/components/managers/statisticsmanager) | Built-in traffic counters. | `fishnet-net-lab`, `fishnet-tick-rate-and-budget` |
| [BandwidthDisplay](https://fish-networking.gitbook.io/docs/fishnet-building-blocks/components/utilities/bandwidthdisplay) | An on-screen traffic readout. | `fishnet-net-lab` |

## Scenes

| Page | Answers | Skill |
|---|---|---|
| [Scene Management](https://fish-networking.gitbook.io/docs/guides/features/scene-management) | Loading and unloading networked scenes. | `fishnet-dedicated-server`, `fishnet-match-flow` (map rotation), `fishnet-destructible-terrain` |
| [Loading Scenes](https://fish-networking.gitbook.io/docs/guides/features/scene-management/loading-scenes) | `SceneLoadData`, global scenes, replacing the current scene. | `fishnet-match-flow` (map rotation through `LoadGlobalScenes`) |
| [Scene Events](https://fish-networking.gitbook.io/docs/guides/features/scene-management/scene-events) | When a client has loaded a scene, and the presence events to spawn on. | `fishnet-match-flow` |
| [Persisting NetworkObjects](https://fish-networking.gitbook.io/docs/guides/features/scene-management/persisting-networkobjects) | Objects that survive a scene change. | |

## Hosting and transports

| Page | Answers | Skill |
|---|---|---|
| [Building a Dedicated Server](https://fish-networking.gitbook.io/docs/tutorials/simple/building-a-dedicated-server) | The headless build. | `fishnet-dedicated-server` |
| [ServerManager](https://fish-networking.gitbook.io/docs/fishnet-building-blocks/components/managers/server-manager) | Server settings, including the frame rate it imposes. | `fishnet-dedicated-server`, `fishnet-server-tools`, `fishnet-tick-rate-and-budget` |
| [ClientManager](https://fish-networking.gitbook.io/docs/fishnet-building-blocks/components/managers/clientmanager) | Client settings, including the client's own frame rate. | `fishnet-tick-rate-and-budget` |
| [Server Hosting](https://fish-networking.gitbook.io/docs/guides/server-hosting) | Hosting terms and services. | `fishnet-dedicated-server`, `fishnet-server-tools`, `fishnet-community-servers` |
| [Connecting to Remote Devices](https://fish-networking.gitbook.io/docs/tutorials/getting-started/connecting-to-remote-devices) | Addresses, ports, firewalls for a first remote test. | `fishnet-lan-discovery` |
| [TransportManager](https://fish-networking.gitbook.io/docs/fishnet-building-blocks/components/managers/transportmanager) | Transport selection and the latency simulator. | `fishnet-net-lab` |
| [Tugboat](https://fish-networking.gitbook.io/docs/fishnet-building-blocks/transports/tugboat) | The default UDP transport (LiteNetLib). | `fishnet-dedicated-server` |
| [Multipass](https://fish-networking.gitbook.io/docs/fishnet-building-blocks/transports/multipass) | Several transports at once, for example UDP plus Relay. | `fishnet-unity-relay` |
| [FishyUnityTransport](https://fish-networking.gitbook.io/docs/fishnet-building-blocks/transports/fishyunitytransport) | Unity Transport under FishNet, the route to Unity Relay. | `fishnet-unity-relay` |
| [FishySteamworks](https://fish-networking.gitbook.io/docs/fishnet-building-blocks/transports/fishysteamworks) | Steam networking under FishNet. | |
| [Yak](https://fish-networking.gitbook.io/docs/fishnet-building-blocks/transports/yak-pro-feature) | Offline (single-player) transport. **Pro.** | `fishnet-architecture` |
| [NetworkTransform](https://fish-networking.gitbook.io/docs/fishnet-building-blocks/components/network-transform) | Plain transform sync for objects you do not predict. | `fishnet-architecture` |

## Testing

| Page | Answers | Skill |
|---|---|---|
| [Testing with Multiple Editors](https://fish-networking.gitbook.io/docs/tutorials/simple/testing-with-multiple-editors) | Running several instances while developing. | `fishnet-net-lab` |
| [Simulating Bad Network Connections](https://fish-networking.gitbook.io/docs/tutorials/simple/simulating-bad-network-connections) | Latency, jitter and loss in the editor. | `fishnet-net-lab` |
| [PingDisplay](https://fish-networking.gitbook.io/docs/fishnet-building-blocks/components/utilities/pingdisplay) | An on-screen round-trip readout. | `fishnet-net-lab` |
| [Creating Bug Reports](https://fish-networking.gitbook.io/docs/guides/troubleshooting/creating-bug-reports) | What the FishNet maintainers need from a report. | |

## When the documentation and the package disagree

The documentation describes the current release; your project runs the version in its package lock. When a page and
the code differ, the code wins. Read the installed package (`Library/PackageCache/com.firstgeargames.fishnet@*/`) and
quote the file in your fix. Members have moved between 4.x releases more than once.
