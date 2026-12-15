# The bot input loop: spawn, tick order, one input struct

A generic sketch of how the worked example (a 2D physics dogfight, 50 Hz tick, client prediction with server-final
combat) drives a bot through the same `[Replicate]` as a player. It is written against FishNet 4.7.5 (free) and Unity
6000.6 and was not compiled in this form; the shapes match the source game.

## 1. Spawn: the player's prefab, no owner [docs + proven]

```csharp
using FishNet.Object;
using UnityEngine;

public sealed class BotSpawner : MonoBehaviour
{
    [SerializeField] private NetworkObject _craftPrefab;   // the same networked craft a player gets
    [SerializeField] private int _firstBotIndex = 16;      // above the human range

    // Server only. Called once the match scene is loaded and the settings were validated.
    public void SpawnBots(FishNet.Managing.NetworkManager manager, int count, SpawnPads pads)
    {
        for (int made = 0; made < count; made++)
        {
            Transform pad = pads.TakeFree();               // claim a free pad; never "pad by index"
            if (pad == null) break;                        // the arena is full: stop, do not stack bots
            NetworkObject nob = Instantiate(_craftPrefab, pad.position, pad.rotation);
            var craft = nob.GetComponent<NetworkedCraft>();
            craft.PlayerIndex = _firstBotIndex + made;     // never shares a number with a connection
            craft.IsBot = true;
            manager.ServerManager.Spawn(nob);              // no owner connection: the server controls it
        }
    }
}
```

- `ServerManager.Spawn(NetworkObject nob, NetworkConnection ownerConnection = null, Scene scene = default)` in
  `Runtime/Managing/Server/ServerManager.QOL.cs`. With no owner, `IsController` is true on the server
  (`Runtime/Object/NetworkBehaviour/NetworkBehaviour.QOL.cs`). **[docs]**
- Take a free pad, not the pad at an index: a fallback to the first pad put every bot on top of each other. Give bots
  player indices above the human range, so a colour, a scoreboard row or a kill credit keyed by index never matches a
  connection's number. **[proven]**
- Instantiate into the match scene. If another scene is still active (a menu during a load), move the object or pass
  the scene to `Spawn`, because `Instantiate` puts it in the active scene. **[proven]**

## 2. The tick: pilot first, then the same replicate [docs + proven]

```csharp
using FishNet.Object;
using FishNet.Object.Prediction;
using FishNet.Transporting;
using FishNet.Utility.Template;

public struct CraftInput : IReplicateData
{
    public sbyte Turn;                  // -100..100, quantised stick
    public bool Thrust, Brake;
    public byte FireCount, SecondaryCount, SpecialCount;   // cumulative press counters
    public ushort Life;                 // the craft's life version; an input from another life is ignored

    private uint _tick;
    public uint GetTick() => _tick;
    public void SetTick(uint value) => _tick = value;
    public void Dispose() { }
}

public sealed class NetworkedCraft : TickNetworkBehaviour
{
    public int PlayerIndex;
    public bool IsBot;

    private CraftInputSource _input;    // the one place an input is assembled: device OR pilot
    private BotPilot _pilot;            // present on the prefab, enabled only for server bots
    private CraftRule _rule;            // motor + weapons, shared with the offline game

    public override void OnStartNetwork()
    {
        _input = GetComponent<CraftInputSource>();
        _pilot = GetComponent<BotPilot>();
        bool serverPilot = IsServerInitialized && !Owner.IsValid;
        if (_pilot != null) _pilot.enabled = serverPilot;
        _input.enabled = IsOwner || serverPilot;
        SetTickCallbacks(TickCallback.Tick | TickCallback.PostTick);
    }

    protected override void TimeManager_OnTick()
    {
        if (IsServerInitialized && !Owner.IsValid && _pilot != null)
            _pilot.Step();                       // writes turn, thrust, brake and press counters into _input
        RunInput(BuildInput());                  // owner: its device; server bot: the pilot; others: default
    }

    private CraftInput BuildInput()
    {
        if (!IsController) return default;       // FishNet fills in the received input for non-controllers
        return _input.Snapshot(_rule.Life);
    }

    [Replicate]
    private void RunInput(CraftInput input, ReplicateState state = ReplicateState.Invalid,
                          Channel channel = Channel.Unreliable)
    {
        _rule.Step(input, state.ContainsReplayed());   // the same motor and weapon rule for every pilot
    }
}
```

- `TickNetworkBehaviour` and its `TimeManager_OnTick` / `SetTickCallbacks` are in
  `Runtime/Utility/Template/TickNetworkBehaviour.cs`; `IReplicateData` in `Runtime/Object/Prediction/Interfaces.cs`.
  **[docs]**
- For a controller the replicate runs on the tick it is called (`Replicate_Current` ->
  `Replicate_Authoritative` in `Runtime/Object/NetworkBehaviour/NetworkBehaviour.Prediction.cs`). For an ownerless
  object on the server that means: no wire delay and no wait in the server's replicate queue. The server then sends
  the input to clients with its redundancy resends, if state forwarding is on. **[docs]**
- The reconcile is not shown; it is the same as a player's (`fishnet-client-prediction`). **[proven]**

## 3. The pilot writes input, nothing else [proven]

```csharp
public sealed class BotPilot : UnityEngine.MonoBehaviour
{
    private CraftInputSource _input;
    private BotBrain _brain;            // targets, route, tactics: reads the world, returns an intent

    private void Awake() { _input = GetComponent<CraftInputSource>(); _brain = new BotBrain(this); }

    public void Step()
    {
        BotIntent intent = _brain.Think();                 // heading, wanted speed, which weapon, may fire
        float error = UnityEngine.Mathf.DeltaAngle(intent.Heading, _brain.CurrentHeading);
        _input.SetTurn(UnityEngine.Mathf.Clamp(-error / 45f, -1f, 1f));   // proportional steering
        _input.SetThrust(intent.ThrustOn);                 // a switch, as for a player (see below)
        _input.SetBrake(intent.Brake);
        if (intent.Fire) _input.PressFire();               // counts a press, like a device callback would
    }
}
```

- The pilot has no reference to the weapon, the body or the spawner. If a tactic needs something only the server
  rule can do, add it to the input (and thus to the player's controls), or drop the tactic. **[proven]**
- A match break, a respawn freeze or a pad visit stops the bot through the same input path: the pilot writes a
  neutral input; the rule refuses what the state refuses. **[proven]**
- Steering is proportional (`-error / 45 deg`, clamped). The nose points along the thrust the manoeuvre needs:
  `need = (vWanted - v) / tau + gravityUp + damping * v`, tau 0.45 s. The engine is a switch, as it is for a player
  (the motor eases it over a third of a second, so pulsing it for part thrust does not work): on when slower than a
  speed band, off when faster, always on when the demand is near full thrust, and only within 75 deg of `need`. Brake
  when moving the wrong way fast or well over the wanted speed. **[proven]**
- Proportional steering and a switched engine change the input often, and a client that guesses a remote input by
  holding the last one is wrong more often for a bot; that is part of the open picture problem in SKILL.md.
  **[experimental]**

## 4. Where the bot's life ends [proven]

- Death, respawn and despawn go through the player's code. The bot keeps its index and name across lives; a new
  loadout is rolled per life and chosen on the pad through the player's own switch rule.
- When the server stops (a dedicated restart, or a listen host leaving) every bot is despawned with the scene. Nothing
  persists a bot; the next session spawns new ones from its settings.
