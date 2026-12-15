# A FishNet network handler for Multiplayer Services sessions

Written against FishNet 4.7.5, FishyUnityTransport 2.0.0-pre.2, Multiplayer Services 2.5.1 and Authentication 3.9.1.
The shape ran in the dogfight in both directions (built player hosts / editor joins and the reverse). Names are
generic; adapt the error handling to your menu.

Assumed NetworkManager prefab: `Multipass` with `Tugboat` at index 0 and `UnityTransport` at index 1,
`TransportManager.Transport` set to the Multipass.

## Sign-in, one profile per process

```csharp
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Unity.Services.Authentication;
using Unity.Services.Core;
using UnityEngine;

static class ServicesSignIn
{
    public static async Task EnsureAsync(string playerName)
    {
        if (UnityServices.State == ServicesInitializationState.Uninitialized)
            await UnityServices.InitializeAsync(new InitializationOptions().SetProfile(Profile(playerName)));
        if (!AuthenticationService.Instance.IsSignedIn)
            await AuthenticationService.Instance.SignInAnonymouslyAsync();
    }

    // Authentication 3.9.1 accepts ^[a-zA-Z0-9_-]{1,30}$. Player name plus a hash of the install path:
    // two copies from two folders are two players; a lab's second copy from the same folder passes its own
    // profile on the command line instead.
    static string Profile(string playerName)
    {
        string name = Regex.Replace(playerName ?? "", "[^a-zA-Z0-9_-]", "");
        string where = ((uint)Application.dataPath.GetHashCode()).ToString("x8");
        string p = (name.Length > 0 ? name : "player") + "-" + where;
        return p.Length <= 30 ? p : p.Substring(p.Length - 30);
    }
}
```

`string.GetHashCode` is stable within one runtime but not guaranteed across .NET versions; use your own hash if the
profile must survive an engine upgrade.

## Session calls with an attempt counter

```csharp
using System;
using System.Threading.Tasks;
using Unity.Services.Multiplayer;

static class JoinCodeSession
{
    static int _attempt;
    internal static FishNetSessionHandler LiveHandler;
    public static ISession Current { get; private set; }

    public static async Task<string> HostAsync(string name, int maxPlayers, string playerName)
    {
        int attempt = ++_attempt;
        await ServicesSignIn.EnsureAsync(playerName);
        if (attempt != _attempt) return "CANCELLED";
        var options = new SessionOptions { Name = name, MaxPlayers = maxPlayers, IsPrivate = true }
            .WithRelayNetwork()
            .WithNetworkHandler(new FishNetSessionHandler(maxPlayers));
        IHostSession session = await MultiplayerService.Instance.CreateSessionAsync(options);
        if (attempt != _attempt) { _ = CloseAsync(session); return "CANCELLED"; }   // user backed out meanwhile
        Current = session;
        return "";
    }

    public static async Task<string> JoinAsync(string code, string playerName)
    {
        int attempt = ++_attempt;
        await ServicesSignIn.EnsureAsync(playerName);
        if (attempt != _attempt) return "CANCELLED";
        var options = new JoinSessionOptions().WithNetworkHandler(new FishNetSessionHandler(0));
        ISession session = await MultiplayerService.Instance.JoinSessionByCodeAsync(code.Trim().ToUpperInvariant(), options);
        if (attempt != _attempt) { _ = CloseAsync(session); return "CANCELLED"; }
        Current = session;
        return "";
    }

    public static async Task LeaveAsync()
    {
        _attempt++;                 // a host or join still signing in is abandoned
        LiveHandler = null;         // a StopAsync arriving later must not touch the next game
        NetStart.Stop();                 // stop FishNet now, ourselves
        var s = Current; Current = null;
        if (s != null) await CloseAsync(s);
    }

    static async Task CloseAsync(ISession s)
    {
        try
        {
            if (s.IsHost) await s.AsHost().DeleteAsync();   // the code dies at once
            else await s.LeaveAsync();
        }
        catch (Exception) { /* already gone */ }
    }

    public static string Classify(Exception e)
    {
        if (e is SessionException se)
            switch (se.Error)
            {
                case SessionError.SessionNotFound:
                case SessionError.SessionDeleted:
                case SessionError.InvalidSessionIdentifier:
                    return "CODE_NOT_FOUND";            // the game ended, or a typo
            }
        for (var inner = e; inner != null; inner = inner.InnerException)
        {
            string text = (inner.Message ?? "").ToLowerInvariant();
            if (text.Contains("invalid character")) return "NOT_A_CODE";
            if (text.Contains("full")) return "FULL";
            if (text.Contains("not found")) return "CODE_NOT_FOUND";
        }
        return "RELAY_FAILED";                          // show it with the code the player typed
    }
}
```

## The handler

```csharp
using System;
using System.Threading.Tasks;
using Unity.Networking.Transport.Relay;
using Unity.Services.Multiplayer;

sealed class FishNetSessionHandler : INetworkHandler
{
    const float StartTimeoutSeconds = 15f;
    readonly int _maxPlayers;

    public FishNetSessionHandler(int maxPlayers) { _maxPlayers = maxPlayers; }

    public async Task StartAsync(NetworkConfiguration c)
    {
        bool host = c.Role != NetworkRole.Client;
        JoinCodeSession.LiveHandler = this;

        // Multiplayer Services 2.5.1 puts the guest's allocation in RelayServerData; RelayClientData is
        // filled only under Netcode for Entities, whatever its doc comment says.
        RelayServerData relay = c.RelayServerData;
        if (!host && relay.Equals(default(RelayServerData))) relay = c.RelayClientData;

        bool started = host ? NetStart.StartRelayHost(relay, _maxPlayers) : NetStart.StartRelayClient(relay);
        if (!started) throw new InvalidOperationException(NetStart.LastReason);

        // The session contract: return when listening (host) or connected (guest); throw to fail.
        string failure = await NetStart.WaitForStart(host, StartTimeoutSeconds);
        if (failure.Length > 0) throw new InvalidOperationException(failure);
    }

    public Task StopAsync()
    {
        if (JoinCodeSession.LiveHandler == this) NetStart.Stop();   // only the session this handler started
        return Task.CompletedTask;
    }
}
```

## Start helpers

```csharp
using System.Reflection;
using System.Threading.Tasks;
using FishNet.Managing;
using FishNet.Transporting;
using FishNet.Transporting.Multipass;
using FishNet.Transporting.UTP;
using Unity.Networking.Transport.Relay;
using UnityEngine;

static class NetStart
{
    public static NetworkManager Manager;   // set by your bootstrap
    public static string LastReason = "";

    public static bool StartRelayHost(RelayServerData relay, int maxPlayers)
    {
        if (!PrepareRelay(out var utp)) return false;
        if (maxPlayers > 0) utp.SetMaximumClients(maxPlayers);   // refused once the server runs
        utp.SetRelayServerData(relay);                           // also switches the protocol to Relay
        Manager.GetComponent<Multipass>().SetClientTransport(utp);
        if (!utp.StartConnection(true)) { LastReason = "RELAY_HOST_FAILED"; return false; }
        if (!utp.StartConnection(false))                         // client host: waits for the Relay bind
        {
            utp.StopConnection(true);
            LastReason = "HOST_LOCAL_CLIENT_FAILED";
            return false;
        }
        return true;
    }

    public static bool StartRelayClient(RelayServerData relay)
    {
        if (!PrepareRelay(out var utp)) return false;
        utp.SetRelayServerData(relay);
        Manager.GetComponent<Multipass>().SetClientTransport(utp);
        if (!utp.StartConnection(false)) { LastReason = "RELAY_UNREACHABLE"; return false; }
        return true;
    }

    static bool PrepareRelay(out UnityTransport utp)
    {
        utp = Manager != null ? Manager.GetComponent<UnityTransport>() : null;
        if (utp == null) { LastReason = "RELAY_NOT_SET_UP"; return false; }
        Manager.ServerManager.SetStartOnHeadless(false);  // our code starts every server, by transport
        CloseStaleDriver(utp);
        utp.DisconnectTimeoutMS = 20000;                  // your silence rule; SetTimeout does nothing here
        utp.MaxPacketQueueSize = Mathf.Max(utp.MaxPacketQueueSize, 1024);   // default 128 overflows
        return true;
    }

    // FishyUnityTransport 2.0.0-pre.2 keeps its driver after a join that never connected, and the next
    // StartClient returns false while m_Driver.IsCreated. Private members, so reflection; log if they move.
    static void CloseStaleDriver(UnityTransport utp)
    {
        if (utp.GetConnectionState(true) != LocalConnectionState.Stopped
            || utp.GetConnectionState(false) != LocalConnectionState.Stopped) return;
        const BindingFlags Own = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        object driver = typeof(UnityTransport).GetField("m_Driver", Own)?.GetValue(utp);
        bool? open = driver?.GetType().GetProperty("IsCreated")?.GetValue(driver) as bool?;
        MethodInfo shut = typeof(UnityTransport).GetMethod("ShutdownInternals", Own, null, System.Type.EmptyTypes, null);
        if (open == null || shut == null) { Debug.LogWarning("[net] cannot check the Relay driver; transport changed?"); return; }
        if (open.Value) shut.Invoke(utp, null);
    }

    public static async Task<string> WaitForStart(bool host, float timeoutSeconds)
    {
        float until = Time.realtimeSinceStartup + timeoutSeconds;
        while (Time.realtimeSinceStartup < until)
        {
            bool server = !host || Manager.ServerManager.Started;
            if (server && Manager.ClientManager.Started) return "";
            if (Manager.GetComponent<UnityTransport>().GetConnectionState(false) == LocalConnectionState.Stopped
                && !host) return "RELAY_CONNECT_FAILED";
            await Task.Yield();
        }
        return "RELAY_TIMEOUT";
    }

    public static void Stop()
    {
        if (Manager == null) return;
        if (Manager.ClientManager.Started) Manager.ClientManager.StopConnection();
        if (Manager.ServerManager.Started) Manager.ServerManager.StopConnection(true);
    }
}
```

`Task.Yield` continues on Unity's synchronization context in the player loop, so the loop polls once a frame on the
main thread. If your handler code runs off the main thread, marshal to it before touching FishNet.

A direct LAN or dedicated join uses the same `Multipass.SetClientTransport(tugboat)` before its own
`tugboat.StartConnection(false)`; a dedicated server starts only `tugboat.StartConnection(true)`.

## Join watcher

Seed any "did the join succeed" watcher from the current state, not only from events:

```csharp
bool sawStarted = Manager.ClientManager.Started;   // a Relay join returns after Started already fired
Manager.ClientManager.OnClientConnectionState += args =>
{
    if (args.ConnectionState == LocalConnectionState.Started) sawStarted = true;
    if (args.ConnectionState == LocalConnectionState.Stopped)
        ShowMenu(sawStarted ? "CONNECTION_LOST" : "JOIN_FAILED");
};
```

Unsubscribe in `OnDestroy` of the menu: the NetworkManager outlives the menu scene.
