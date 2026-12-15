---
name: fishnet-community-servers
description: >-
  Makes a FishNet game hostable and configurable by its community: the hosting ladder (friends' listen hosts by
  Unity Relay join code, LAN, community and official dedicated servers) with what players see and who sets the
  rules; one rule set and one validator for the host menu and the server config file; sorting rules into
  server-only, read by both sides, or fixed by the protocol or by fairness; validating and clamping operator
  input; telling players the active rules through the status endpoint, the server browser and the join
  handshake; the protocol version as the compatibility gate; why community servers never count for ranked play;
  shipping a server build with a documented config. Marks what the source game has not finished (rule presets, a
  public server list, operator maps, mods, server scripting) as recommendations. Use when adding server rule
  switches, a host settings menu, a browser info panel or a server package for others, or when a client predicts
  with a rule the server changed.
metadata:
  uma-author: "Soczó Kristóf"
  uma-contact: "https://github.com/Lonsdale201"
  uma-framework: "fishnet"
  uma-version-tested: "FishNet 4.7.4 - 4.7.5 (free), Unity 6000.6"
  uma-physics: "none"
  uma-maturity: "experimental"
  uma-last-updated: "2026-12-15"
---

# FishNet community servers: rules as data, hosting for players

Let players run their own games, and later their own servers, with their own rules, without breaking prediction,
fairness or compatibility. Worked example: a 2D physics dogfight (PvP, up to 12 craft, 50 Hz tick, client
prediction with server-final combat, dedicated Linux servers and listen hosts) whose friends' games, LAN games and
developer-run dedicated servers share one rule set. This skill decides which rules may be configured and how players
learn them; running the servers is `fishnet-server-tools`, building them is `fishnet-dedicated-server`.

Applies to: no physics engine involved. Some rules feed the client's predicted motor; that holds for 2D and 3D alike.
Tested on Unity 6000.6 only; the one Unity API named here, `JsonUtility.FromJsonOverwrite`, exists in 6000.0 **[docs]**.

**Not finished in the source game.** The dogfight has one shared rule set, a validator, a config file, a status
endpoint with the rules, a browser that shows them, a password door and an admin channel. It has never shipped a
server package to outside operators, and it has no rule presets, no public server list, no operator maps, no mods,
no server-side scripting, no ranked play. Everything past what exists is marked **[rec]**.

Evidence marks: **[proven]** built and run in the dogfight, **[docs]** documentation or package source (file
named), **[rec]** recommendation not built or not measured.

## When to use this skill

- "Let players host with their own rules", "add a power-ups switch", "make the server configurable", "community
  servers", "server browser info panel", "what may a server operator change".
- A rule is added to the host menu or to the server config, or a balance number is about to become configurable.
- A client's prediction disagrees with the server after a rule changed (corrections on every push, a magazine the
  client thinks is empty).
- A browser shows a rule as OFF for a server that never said it.
- A ranked mode, stats or a leaderboard is planned next to player-run servers.

## The hosting ladder

| Rung | Server | Found by | Seen before joining | Rules set by | Trust |
|---|---|---|---|---|---|
| 1. Friends online | listen host via Unity Relay | join code | only the code | host, menu | host can cheat |
| 2. LAN | listen host | LAN browser row | status with rules | host, menu | host can cheat |
| 3. Community | operator's dedicated | typed address | status with rules | operator, config + admin | operator can cheat |
| 4. Official | your dedicated | shipped browser list | status with rules | you | fit for ranked |

- **Rungs 1 and 2 [proven].** The same listen host, reached by Relay or by a LAN address; the host's menu fills the
  rule set and the server code validates it. On Relay the joining player sees nothing but the code: the rules
  arrive with the join. On LAN the discovery answer carries the same status snapshot as a dedicated server, so the
  browser shows the rules before the click. Relay specifics: `fishnet-unity-relay`; LAN: `fishnet-lan-discovery`.
- **Rung 3 [proven in part].** The dogfight's dedicated server reads its rules from a file, and its build script
  writes a README with the default config beside the binary. The client's browser lists only servers its build
  ships, as a reviewed asset, so a community server is joined by typing its address. A server package handed to
  outside operators was never made **[rec]**.
- **Rung 4 [proven in part].** The dedicated servers the developer ran are this rung in all but name: same binary,
  developer's config, developer's admin. No ranked mode exists **[rec]**.
- A relay only forwards packets; it checks nothing. Trust on rung 1 equals rung 2.
- One server binary and one server-authoritative code path serve rungs 3 and 4; rungs 1 and 2 run the same server
  code inside the player build.

## One rule set, one validator, two front doors [proven]

The host menu (rungs 1-2) and the config file (rungs 3-4) fill the same struct, and the same validator runs where a
server starts, not in the UI. A clamp in the menu is a courtesy; the check at start is the defence, because values
that come from a screen today may come from a message or a file tomorrow.

```csharp
[Serializable]
public struct SessionRules                        // what one session plays by; crosses a trust boundary
{
    public string mapId;                          // resolved through the map catalog, never a scene name
    public bool bots; public int botCount;
    public float respawnSeconds;                  // 0 = wait for the respawn key
    public bool powerUps, unlimitedAmmo, noFuelBurn;
    public int pushDelayTicks;                    // read by the clients too
}

public static class SessionRulesCheck
{
    public const int MaxBots = 7; public const float MaxRespawn = 30f;

    public static string Validate(in SessionRules r, bool mapKnown, int mapSeats)   // "" or a reason code
    {
        if (string.IsNullOrWhiteSpace(r.mapId)) return "NO_MAP";
        if (!mapKnown) return "UNKNOWN_MAP";
        if (r.respawnSeconds < 0f || r.respawnSeconds > MaxRespawn) return "BAD_RESPAWN";
        if (r.bots && (r.botCount < 1 || r.botCount > MaxBots)) return "BAD_BOT_COUNT";
        if (r.bots && r.botCount > mapSeats - 1) return "NOT_ENOUGH_SPAWNS";   // the host keeps one seat
        return "";
    }
}

// Menu host:        rules = Clamp(menuRules, map.seats); refused = Validate(rules, ...) in StartHost
// Dedicated server: rules = config.ToSessionRules();   refused = Validate(rules, ...) in StartDedicated
```

- A reason code, not a bool: the menu turns it into a sentence the player can act on, the server log prints both.
- The menu clamps so it never offers an impossible choice (the bot slider stops at the map's free seats).
- Defaults differ per door on purpose: a menu host starts with power-ups and slow motion on; a dedicated server has
  both off unless its file says so, so a measured test fixture never meets a random refill.
- Full field list, ranges and code: `references/rule-catalog.md`.

## Which switches a friends' menu shows [proven, rec for the reasons]

- The dogfight's host menu rows: map, bots (on, count), respawn delay (steps), fuel drain, unlimited ammo,
  power-ups, password, and the network path (LAN or direct address, or online join code).
- Not in the menu: the player cap (the map's own), slow motion (on for every menu host), round rules (fixed in a
  rules asset), and tuning numbers (input buffer, push delay), which only the config file sets.
- Put a rule in a friends' menu when a group argues about it while playing: a group went from a 5 s to a 3 s
  respawn within a minute of trying it. Keep tuning numbers that need measuring out of the menu **[rec]**.

## Sort every rule before exposing it

- **Server-only**, decided and applied on the server: player cap, bot count, map rotation, password, respawn delay,
  power-ups on or off (the server broadcasts what lies on the field), slow-motion chance and length (each event is
  announced with its start tick, end tick and scale), the input buffer. Configurable; validate and clamp.
- **Read by both sides**: unlimited fuel (the predicted motor reads it), unlimited ammo (the client predicts the
  magazine), the push delay (clients claim the push on that tick). Configurable only if it travels in the join
  handshake and the client reads it from there; clamp it again on the client.
- **Fixed by the protocol**: weapon speeds, fuses, damage the client predicts, motor constants, map geometry, tick
  rate. Assets baked into both builds; a change is a new build and a protocol bump; never server config.
- **Fixed by fairness**: anything that changes what one player can do relative to the others. Fixed on rung 4,
  free on rungs 1-3.

- **[proven]** The dogfight's protocol history is full of number changes that needed a bump: a round 5-20% faster, a
  fuse 0.1 s shorter, a push 20% harder. Each time an older client would have predicted the old number: its own
  round drawn ahead of the server's, a push predicted short. Map geometry is the same: an older client would fly a
  different map.
- **[proven]** A rule read by both sides is read from the session the server sent, never from the client's own menu
  or asset; the client clamps it again (`pushDelay = Clamp(session.pushDelayTicks, 0, 10)`), because a value from
  the wire is input too.
- **[proven]** Rules interact: with unlimited fuel or ammo the power-up mix drops the fuel or ammo pickups (weight
  0). Check every new switch against the others.
- Making a protocol-fixed number configurable **[rec]**: move it into the session rules, send it in the handshake,
  make the client's prediction read the session value instead of the asset, show it in the status, and test that
  owner and server predict the same with a non-default value.

## Tuning numbers an operator may own [proven]

Both are server config only in the dogfight, both cost something measurable, and both are the same for every player
on that server, so they are fair on one server and differ between servers.

- **Input buffer**: FishNet's `PredictionManager.SetMaximumServerReplicates` (serialized default 15 in 4.7.5,
  clamped to 2-255; the dogfight's prefab says 2) **[docs: `Runtime/Managing/Prediction/PredictionManager.cs`]**.
  A/B at 50 Hz, 1 client + 6 bots, 90 s, lab link profile of 80 ms latency, 10 ms jitter, 1% loss and reordering:
  large owner corrections (0.3 u or more) per minute 89-122 at 2 ticks, 51 at 3, 41 at 4; the input's path from
  creation to server use p50 135, 148, 161 ms, about 13 ms per buffer tick. Clients need not know it.
- **Push delay**: a travelling wave's direct-hit push held 0-10 ticks on the server so the hit pilot's client can
  claim it on the same tick. On the same lab profile 3 ticks put the claim on time at +60 ms on the push. Clients
  must know it: it rides in the session rules. Three public instances ran 0, 3 and 5.

## Validate and clamp operator input [proven]

- **Map ids go through the build's map catalog only.** A config string that becomes a scene load can name any scene
  in the build; the catalog is the allowlist and refuses unknown ids with a reason.
- Refuse what changes the server's identity (unknown map, bad port, impossible bot count), clamp tuning numbers,
  cap the player count to the map's seats with a warning, skip bad rotation entries with a warning. Details and the
  loader: the config schema reference of `fishnet-server-tools`.
- **Every config field must be read by the code that enforces it.** The dogfight's config has a kill-limit field
  that only fills the status page's fallback; the match plays the rules asset's number. Test each field end to end.
- **The password never travels and never shows.** The door sends a fresh 16-byte challenge per connection and the
  client answers with HMAC-SHA256(password, challenge); 5 wrong answers from one address in 60 s lock it out for
  60 s; a silent connection is let go after 15 s; the status says only `locked`. Built as a FishNet `Authenticator`
  **[docs: `Runtime/Authenticating/Authenticator.cs`]**. A recorded exchange still allows offline guessing: a game
  password, not a bank's.

## Tell players what they join [proven]

- **Status endpoint**: mode, kill limit, players and bots, respawn, power-ups, unlimited ammo, unlimited fuel,
  password asked, protocol, pilots. Add fields, never rename; an older server's missing rule reads "not said".
- **Browser**: an info panel (map, mode, goal, players plus bots, round, ping, power-ups, ammo, fuel, respawn,
  password, version with "yours N" when it differs) and filters (not full, not empty, no password, power-ups on,
  same version). Rule lines of a server too old to send them are left out, not shown as OFF.
- **Join handshake**: the client's hello carries its protocol, the map it loaded and its profile; the server refuses
  a protocol mismatch, then sends a begin message with the full session rules, which the client applies before it
  predicts. Every rematch sends a new begin with the rules again.

```csharp
public struct WorldBegin : IBroadcast { public uint Epoch; public string Scene; public SessionRules Rules; }

void OnBegin(WorldBegin msg, Channel channel)            // client
{
    if (_manager.IsServerStarted) return;                // a listen host already runs these rules
    Session.Apply(msg.Rules);                            // every predicted read goes through Session, not the menu
}
```

- Not in the dogfight's status: the slow-motion setting, the push delay, the input buffer. Show every rule that
  changes how a match feels **[rec]**.
- A rules hash plus a "modified" flag in the status, and a short list of non-default rules on the loading screen,
  tell a player what differs from the standard game **[rec]**.

## Protocol version and compatibility [proven]

- Keep a wire version beside the game version; show it in the status and the browser; a newer server says "update
  your game", an older one "server runs an older version". Rules for bumping: `fishnet-time-and-identity`.
- In the dogfight the mismatch is refused after the client loaded the map, in the world's hello; the authenticator
  handles only the password. Refusing it in the authenticator, before any load, is cleaner **[rec]**.
- Every bump strands community servers until their operators update **[rec]**: ship the server build with every
  client release, put the protocol in the package name and README, and keep bumps few. The dogfight never met this,
  because the developer ran every server and updated all at once.

## Community servers and ranked play [rec]

- The operator owns the binary, the config and the admin channel: any rule, any kick, any modified build. Nothing a
  community server reports (kills, results, stats) can be trusted.
- Ranked, leaderboards and stats come only from servers you run, with fixed rules, a binary you can prove by hash
  (`fishnet-dedicated-server`), and results sent to your backend with a credential the shipped server does not have.
- Mark rows that are not in your shipped list as community in the browser. The dogfight has no ranked play, no
  accounts and no backend.

## Shipping the server for others

- **[proven]** The server build script writes, beside the binary, a README with the default config as JSON
  (generated from the defaults in code, so it never drifts), a systemd unit and an install script; the README warns
  that the game port is UDP, where a TCP firewall rule looks right and passes nothing.
- **[rec]** A versioned package per protocol, a documented config with every field and its range, example rule
  presets, the licence notices, and a support statement. Template and checklist: `references/operator-package.md`.

## What the source game has and what it lacks

| Has [proven] | Lacks: not finished in the source game [rec] |
|---|---|
| One rule struct and one validator for menu and config | Rule presets (named rule sets with a hash) |
| Config file with refuse, clamp, cap and skip | A server package and guide for outside operators |
| Status endpoint and browser info panel with the main rules | Status fields for slow motion, push delay, input buffer |
| Rules sent to every client at join and rematch | A kill limit or round rules from the config |
| Protocol check at the world's hello; status and browser wording | A protocol check in the authenticator |
| Password door, admin channel, map rotation | A public server list; community rows in the browser |
| Server-only tuning numbers measured (input buffer, push delay) | Operator maps (maps are protocol-fixed assets) |
| Browser list as a reviewed asset; join by typed address | Mods, server-side scripting, per-rule client UI, ranked play |

How each missing piece could be built: `references/rule-catalog.md` (presets, rules hash, per-rule UI) and
`references/operator-package.md` (package, server list, operator maps, scripting).

## Traps

- **Client corrected on every push after a rule change** -> the client read the rule from its own menu or asset ->
  read it from the session the server sent; clamp it on the client too.
- **Browser shows OFF for a rule the server never sent** -> a JSON default reads as false -> show the line only when
  the server's protocol includes the field.
- **A config field changes nothing** -> only the status page read it -> one test per field from file to effect.
- **Fuel pickups on an unlimited-fuel server** -> rule interactions not checked -> zero the dependent weight.
- **An operator's map id loads an unrelated scene** -> the id was used as a scene name -> resolve through the catalog.
- **Every community server dead after an update** -> protocol bump without server builds for operators -> release
  client and server together.

## Cross-references

- `fishnet-server-tools` for the config loader, admin channel, status contract, deploys and smoke runs.
- `fishnet-unity-relay` for friends' games by join code on a listen host.
- `fishnet-time-and-identity` for the protocol version rules.

## What this skill does NOT cover

- Matchmaking, accounts, backends and anti-cheat.
- Building, booting and deploying the server (`fishnet-dedicated-server`).
- LAN discovery itself (`fishnet-lan-discovery`).

## References

- FishNet documentation:
  - <https://fish-networking.gitbook.io/docs/fishnet-building-blocks/components/utilities/authenticator>
  - <https://fish-networking.gitbook.io/docs/guides/features/network-communication/broadcasts>
  - <https://fish-networking.gitbook.io/docs/fishnet-building-blocks/components/managers/predictionmanager>
  - <https://fish-networking.gitbook.io/docs/guides/server-hosting>
- Unity documentation:
  - <https://docs.unity.com/en-us/engine/6000.6/manual/platform-specific/dedicated-server/build>
  - <https://docs.unity3d.com/ScriptReference/JsonUtility.FromJsonOverwrite.html>
- FishNet source (4.7.5, paths relative to the package root):
  - `Runtime/Authenticating/Authenticator.cs` (`OnRemoteConnection`, `OnAuthenticationResult`)
  - `Runtime/Managing/Prediction/PredictionManager.cs` (`_maximumServerReplicates`, `SetMaximumServerReplicates`)
  - `Runtime/Managing/Server/ServerManager.Broadcast.cs` (`Broadcast`, `RegisterBroadcast`, `requireAuthentication`)
  - `LICENSE.txt`, `THIRD PARTY NOTICE.md` (licence terms for a game built with FishNet)
- Detailed material: `references/rule-catalog.md`, `references/operator-package.md`.
