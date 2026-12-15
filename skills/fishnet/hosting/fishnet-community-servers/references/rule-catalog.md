# Rule catalog: the dogfight's rule set, the shared validator, presets

Read `SKILL.md` first. The first two sections describe what the dogfight built **[proven]**; the C# is written for
this page from that shape and was not compiled here. Presets, the rules hash and per-rule UI are **[rec]**: not
built in the source game.

## The rule set as built [proven]

| Rule | Host menu | Config key | Range or check | Class | Reaches clients by | Status / browser |
|---|---|---|---|---|---|---|
| Map | picker | `map` | the build's map catalog | server-only | global scene + begin message | yes |
| Player cap | no (the map's own) | `maxPlayers` | capped to the map's seats | server-only | - | yes |
| Bots, count | yes | `bots`, `botCount` | 1-7, at most seats - 1 | server-only | bots are server craft | bot count |
| Respawn delay | yes (steps) | `respawnSeconds` | 0-30 s; 0 = wait for the key | server-only, HUD countdown reads it | begin message | yes |
| Unlimited fuel | yes | `noFuelBurn` | bool | both sides: the predicted motor | begin message | yes |
| Unlimited ammo | yes | `unlimitedAmmo` | bool | both sides: the predicted magazine | begin message | yes |
| Power-ups | yes | `powerUps` | bool | server-only; the field is broadcast | begin message + field list | yes, filterable |
| Slow motion | no (on for a host) | on/off, seconds, scale, chance, cooldown | 1-15 s, 0.1-0.9, 0-1, up to 600 s | server-only; each event announced | event broadcast | no |
| Push delay | no | `pushDelayTicks` | 0-10 ticks, clamped on both sides | both sides | begin message | no |
| Input buffer | no | `inputBuffer` | 2-15 ticks | server-only (FishNet) | - | no |
| Password | yes | `password` | menu: 1-32 visible, no spaces; config: trimmed, 32 | server-only | challenge at the door | `locked` only |
| Rotation | no | `rotation` | each id: catalog and seats | server-only | scene change | current map |
| Server name | the host's player name | `name` | non-empty | server-only | - | yes |
| Kill limit, round time, rounds, friendly fire, game type, spawn protection | no | none that works | a rules asset in both builds | fixed by the build | - | mode, kill limit |

The config's kill-limit field only fills the status page's fallback; the match plays the rules asset's number. Treat
that as a defect, not a feature: every config field needs a test from the file to its effect.

## One struct, one validator, a clamp for the menu

```csharp
using System;

[Serializable]
public struct SessionRules
{
    public string mapId;
    public int port;
    public bool bots; public int botCount;
    public float respawnSeconds;
    public bool powerUps, unlimitedAmmo, noFuelBurn;
    public bool slowMotion; public float slowSeconds, slowScale, slowChance;
    public int pushDelayTicks;

    public static SessionRules ForHost(string mapId) => new SessionRules
    {
        mapId = mapId, port = 7770, bots = true, botCount = 1, respawnSeconds = 5f,
        powerUps = true, slowMotion = true, slowSeconds = 4.5f, slowScale = .35f, slowChance = .15f,
    };
}

public static class SessionRulesCheck
{
    public const int MaxBots = 7;
    public const float MaxRespawn = 30f;

    /// "" when the rules may start a session, else a reason code. Runs where a server starts, for every door.
    public static string Validate(in SessionRules r, bool mapKnown, int mapSeats)
    {
        if (string.IsNullOrWhiteSpace(r.mapId)) return "NO_MAP";
        if (!mapKnown) return "UNKNOWN_MAP";
        if (r.port < 1 || r.port > 65535) return "BAD_PORT";
        if (r.respawnSeconds < 0f || r.respawnSeconds > MaxRespawn) return "BAD_RESPAWN";
        if (r.bots)
        {
            if (r.botCount < 1) return "BAD_BOT_COUNT";
            if (r.botCount > MaxBots) return "TOO_MANY_BOTS";
            if (r.botCount > mapSeats - 1) return "NOT_ENOUGH_SPAWNS";   // the host or first player keeps a seat
        }
        return "";
    }

    /// For the menu: never offer an impossible choice. The server still calls Validate.
    public static SessionRules Clamp(SessionRules r, int mapSeats)
    {
        int room = Math.Max(0, Math.Min(MaxBots, mapSeats - 1));
        r.botCount = Math.Max(1, Math.Min(r.botCount, room));
        if (room == 0) r.bots = false;
        r.respawnSeconds = Math.Max(0f, Math.Min(MaxRespawn, r.respawnSeconds));
        return ClampTuning(r);
    }

    /// Tuning numbers into range. Applied to the menu, the config file AND on the client after the begin message.
    public static SessionRules ClampTuning(SessionRules r)
    {
        r.slowSeconds = r.slowSeconds <= 0f ? 4.5f : Math.Max(1f, Math.Min(15f, r.slowSeconds));
        r.slowScale = r.slowScale <= 0f ? .35f : Math.Max(.1f, Math.Min(.9f, r.slowScale));
        r.slowChance = r.slowChance < 0f ? .15f : Math.Min(1f, r.slowChance);
        r.pushDelayTicks = Math.Max(0, Math.Min(10, r.pushDelayTicks));
        return r;
    }

    public static string Explain(string code) => code switch
    {
        "" => "",
        "NO_MAP" => "Pick a map first.",
        "UNKNOWN_MAP" => "This build does not have that map.",
        "BAD_PORT" => "That is not a usable port.",
        "BAD_BOT_COUNT" => "A game with bots needs at least one.",
        "TOO_MANY_BOTS" => "At most " + MaxBots + " bots.",
        "NOT_ENOUGH_SPAWNS" => "This map has no free spawn point for that many bots.",
        "BAD_RESPAWN" => "The respawn delay has to be between 0 and " + MaxRespawn + " seconds.",
        _ => "Cannot start: " + code,
    };
}
```

Two doors, one path:

```csharp
// Host menu (listen host, LAN or Relay)
var rules = SessionRulesCheck.Clamp(menuRules, map.Seats);
string refused = server.StartHost(rules);                 // StartHost calls Validate before any transport starts

// Dedicated server
var rules = SessionRulesCheck.ClampTuning(config.ToSessionRules());
string refused = server.StartDedicated(rules, config);    // same Validate; a refusal is logged and exits with 1
```

The client applies what the server sent and never its own menu:

```csharp
void OnBegin(WorldBegin msg, Channel channel)
{
    if (_manager.IsServerStarted) return;                      // the host's own client: the server's copy rules
    Session.Rules = SessionRulesCheck.ClampTuning(msg.Rules);  // a value from the wire is input too
}
```

## Rule presets and a rules hash [rec]

Not built. A shape that fits the rest:

- A preset is a named JSON object of rule fields, shipped in both the server package and the client
  (`standard`, `arcade`, `duel`). The config names one (`"preset": "arcade"`) and may override single fields.
- The server computes a hash of the effective rule set: a canonical text of every field in a fixed order, numbers
  with the invariant culture, SHA-256, the first 16 hex digits. The status carries `preset`, `rulesHash` and
  `modified` (the effective rules differ from the named preset).
- The browser shows the preset name and a "modified" mark; the info panel lists only the rules that differ from
  `standard`. The loading screen repeats that short list after the begin message arrives.
- A ranked queue (rung 4 only) accepts only `standard` with `modified: false`.

## Making a protocol-fixed number configurable [rec]

Not built. Steps for one number (a round's speed, a fuse):

1. Move it from the asset into `SessionRules` with a range, a default equal to the asset's value, and a clamp.
2. Send it in the begin message; make every predicted read (owner prediction, the client's copy of other players'
   rounds, the lethal-hit check) read the session value, never the asset.
3. Bump the protocol once for the new field; after that, changing the value needs no new build.
4. Show it in the status and the rules hash.
5. Test with a non-default value: owner and server must predict the same path and the same contact tick. A test at
   the default proves nothing, because the asset and the session agree there.
