# Server config: schema, loader, checks, launch arguments

Generic shapes from a FishNet 4.7.5 dedicated server that ran three public instances from one binary. Read
`SKILL.md`, section "One binary, one config", first. The C# is written for this page and was not compiled here;
check it against your project.

## The file

`server.json` beside the binary, or the path after `-config`. Every field is optional; a missing one keeps its
default.

```json
{
  "name": "Example Server",
  "port": 7770,
  "map": "map_a",
  "rotation": "map_a,map_b",
  "maxPlayers": 6,
  "bots": true,
  "botCount": 5,
  "respawnSeconds": 5.0,
  "powerUps": true,
  "unlimitedAmmo": false,
  "noFuelBurn": true,
  "slowMotion": false,
  "inputBuffer": 0,
  "pushDelayTicks": 0,
  "password": "",
  "adminPort": 0
}
```

## Fields and their checks

| Field | Default | Check at boot | Kind |
|---|---|---|---|
| `name` | a playable name | empty -> default | refuse nothing |
| `port` | 7770 | 0 or missing -> default; not a valid port -> refuse (the deploy scripts allow 1024-65000) | identity |
| `map` | a map that exists | unknown in the build's map catalog -> refuse | identity |
| `rotation` | empty | each id: unknown or too few spawn points -> left out with a warning | skip and warn |
| `maxPlayers` | 8 | 0 -> default; above the map's spawn points -> lowered with a warning | cap and warn |
| `bots`, `botCount` | on, 2 | count below 1 with bots on, above a hard maximum (7) or above free spawn points -> refuse | identity |
| `respawnSeconds` | 5 | below 0 or above 30 -> refuse (0 = wait for the respawn key) | identity |
| rule switches | off on a dedicated server | booleans | none |
| slow-motion numbers | 4.5 s, 0.35, 0.15, 20 s | clamp: 1-15 s, 0.1-0.9, 0-1, up to 600 s; 0 or missing -> default | clamp |
| `inputBuffer` | 0 (prefab value) | clamp 2-15 when above 0 | clamp |
| `pushDelayTicks` | 0 | clamp 0-10 | clamp |
| `password` | empty (open) | trimmed, cut at 32 characters; the deploy script allows `[A-Za-z0-9._-]` only | clamp |
| `adminPort` | 0 (= port + 100) | above 65535 or below 0 -> admin channel off | none |

Why the dogfight's dedicated defaults keep power-ups and slow motion off: a measured test fixture must never meet a
random refill or a slowed world. A listen host from the menu starts with both on.

## Loader

```csharp
using System;
using System.IO;
using UnityEngine;

[Serializable]
public sealed class ServerConfig
{
    public string name = "Example Server";
    public int port = 7770;
    public string map = "map_a";
    public string rotation = "";
    public int maxPlayers = 8;
    public bool bots = true;
    public int botCount = 2;
    public float respawnSeconds = 5f;
    public bool powerUps, unlimitedAmmo, noFuelBurn;
    public int inputBuffer;          // 0 = keep the NetworkManager prefab's value
    public int pushDelayTicks;
    public string password = "";     // never logged, never on /status
    public int adminPort;            // 0 = port + 100, above 0 as written, -1 off

    public const string FileName = "server.json";

    public override string ToString() =>
        $"'{name}' on {map}, port {port}, up to {maxPlayers} players, " + (bots ? botCount + " bot(s)" : "no bots")
        + (powerUps ? ", power-ups" : "") + (password.Length > 0 ? ", password set" : "")
        + (inputBuffer > 0 ? ", input buffer " + inputBuffer : "")
        + (rotation.Length > 0 ? ", rotation " + rotation : "");
}

public static class ServerConfigLoader
{
    public enum Outcome { Loaded, Defaults, Unreadable }

    public static Outcome TryRead(string path, out ServerConfig config, out string problem)
    {
        config = new ServerConfig();                      // a fresh default object, every time
        problem = "";
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return Outcome.Defaults;
        try
        {
            string text = File.ReadAllText(path);
            if (!string.IsNullOrWhiteSpace(text))
                JsonUtility.FromJsonOverwrite(text, config); // overlay: unnamed fields keep their defaults
        }
        catch (Exception e)
        {
            problem = "could not read " + path + ": " + e.Message;
            return Outcome.Unreadable;                     // an edit that did not take: refuse, do not default
        }
        var d = new ServerConfig();
        if (string.IsNullOrWhiteSpace(config.name)) config.name = d.name;
        if (string.IsNullOrWhiteSpace(config.map)) config.map = d.map;
        if (config.port <= 0) config.port = d.port;
        if (config.maxPlayers <= 0) config.maxPlayers = d.maxPlayers;
        config.password = (config.password ?? "").Trim();
        return Outcome.Loaded;
    }

    /// Tuning numbers into range; the player cap down to the map. Identity checks are a separate validator
    /// (the same one a listen host's menu uses: see fishnet-community-servers).
    public static void Clamp(ServerConfig c, int mapSpawnPoints, Action<string> warn)
    {
        if (mapSpawnPoints > 0 && c.maxPlayers > mapSpawnPoints)
        {
            warn($"{c.maxPlayers} players asked, {c.map} has {mapSpawnPoints} spawn points: admitting {mapSpawnPoints}");
            c.maxPlayers = mapSpawnPoints;
        }
        if (c.inputBuffer > 0) c.inputBuffer = Mathf.Clamp(c.inputBuffer, 2, 15);
        c.pushDelayTicks = Mathf.Clamp(c.pushDelayTicks, 0, 10);
    }
}
```

`JsonUtility.FromJsonOverwrite` writes into a class instance in place. With a struct, box it first
(`object box = config; JsonUtility.FromJsonOverwrite(text, box); config = (MyStruct)box;`), or the values land in a
temporary copy.

## Boot order

```csharp
[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
static void Boot()
{
    var request = LaunchArgs.Parse(Environment.GetCommandLineArgs());
    if (request.Role != LaunchRole.Dedicated) return;      // a player double-clicking the exe gets the menu

    Application.runInBackground = true;
    string path = request.ConfigPath.Length > 0
        ? request.ConfigPath
        : Path.Combine(Directory.GetCurrentDirectory(), ServerConfig.FileName);

    var outcome = ServerConfigLoader.TryRead(path, out var config, out string problem);
    if (outcome == ServerConfigLoader.Outcome.Unreadable) { Debug.LogError("[server] " + problem); Application.Quit(2); return; }
    if (request.Port > 0) config.port = request.Port;      // the command line wins: a second instance needs it

    Debug.Log("[server] " + (outcome == ServerConfigLoader.Outcome.Defaults ? "no config at " + path + ", defaults" : "config " + path)
              + ": " + config);
    // One frame later (the NetworkManager exists by then): validate against the map catalog, clamp, start the
    // transport, then add the status and admin listeners. A refused start logs the reason and quits with 1.
}
```

Apply the input buffer only when the config names one, after the server started:

```csharp
if (config.inputBuffer > 0)
    predictionManager.SetMaximumServerReplicates((byte)config.inputBuffer);   // FishNet itself clamps to 2-255
```

FishNet's serialized default is 15 (`Runtime/Managing/Prediction/PredictionManager.cs`); a prefab may carry another
value (the dogfight's said 2). What a buffer tick costs and buys is in `fishnet-community-servers`.

## Launch arguments

```csharp
public enum LaunchRole { None, Host, Join, Dedicated }

public static LaunchRequest Parse(string[] args)
{
    string host = "", join = "", config = ""; bool dedicated = false; int port = 0;
    for (int i = 0; i < args.Length; i++)                   // args[0] is a path and never equals a flag
    {
        string a = args[i];
        if (Is(a, "-dedicated")) { dedicated = true; continue; }
        bool h = Is(a, "-host"), j = Is(a, "-join"), c = Is(a, "-config"), p = Is(a, "-port");
        if (!h && !j && !c && !p) continue;                 // Unity's own switches pass through
        string v = i + 1 < args.Length ? args[i + 1].Trim() : "";
        if (v.Length == 0 || v.StartsWith("-")) return LaunchRequest.Refused(a + " needs a value");
        if (h) host = v; else if (j) join = v; else if (c) config = v;
        else if (!int.TryParse(v, out port) || port < 1024 || port > 65000)
            return LaunchRequest.Refused(a + " " + v + " is not a usable port");
        i++;                                                // the value is consumed, never read as a flag
    }
    int roles = (host.Length > 0 ? 1 : 0) + (join.Length > 0 ? 1 : 0) + (dedicated ? 1 : 0);
    if (roles > 1) return LaunchRequest.Refused("more than one of -host, -join and -dedicated");
    ...
}

static bool Is(string a, string flag) => string.Equals(a, flag, StringComparison.OrdinalIgnoreCase);
```

The same parser serves the lab and smoke clients (`-join HOST:PORT`, `-password`), so a scripted client and a
person take the same path into a match.

## Exit codes and systemd

| Code | Meaning | systemd with `Restart=always` |
|---|---|---|
| 0 | the process ended normally | restarted (a `systemctl stop` is not) |
| 1 | start refused: bad settings, port bind failed, no network service in the build | restarted every `RestartSec` |
| 2 | config file unreadable or unparseable | restarted every `RestartSec`, forever |

Adding `RestartPreventExitStatus=2` to the unit keeps a broken config down until someone fixes it **[rec]**; the
journal then shows one clear error instead of a loop.
