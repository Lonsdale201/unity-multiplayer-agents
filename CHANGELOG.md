# Changelog

Entries are dated. This is a documentation collection that changes continuously, not a versioned release.

## 2026-12-15

First publication.

- Evidence marks on every rule: **[proven]**, **[experimental]**, **[docs]**, **[rec]**; each skill's overall
  maturity in `uma-maturity` (`stable` or `experimental`).
- FishNet domain, fifteen skills:
  - architecture: `fishnet-architecture`, `fishnet-coop-command-bus`, `fishnet-tick-rate-and-budget`;
  - prediction: `fishnet-client-prediction`, `fishnet-time-and-identity`, `fishnet-slow-motion`;
  - gameplay: `fishnet-match-flow`, `fishnet-server-bots`, `fishnet-destructible-terrain`;
  - hosting: `fishnet-dedicated-server`, `fishnet-server-tools`, `fishnet-community-servers` (experimental),
    `fishnet-unity-relay`, `fishnet-lan-discovery` (experimental);
  - testing: `fishnet-net-lab`.
- Unity domain: `unity-measurement-method`, `unity-gc-allocation`, `unity-2d-physics-worlds` (2D only),
  `unity-3d-physics-worlds` (3D only).
- `skills/fishnet/docs-index.md`: the official FishNet documentation mapped to questions and skills, every link
  checked against FishNet 4.7.5.
