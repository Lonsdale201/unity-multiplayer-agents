# Admin channel: commands, answers, the listener, the client script

From a FishNet 4.7.5 dedicated server whose admin channel ran on every public instance. Read `SKILL.md`, section
"Admin channel", first. The C# and Python are written for this page and were not run here; the shapes are the ones
that ran.

## Commands built and used [proven]

Every path starts with `/admin/`. Every answer is one JSON object with `ok` and `message`; reads add their data.

| Command | Method | Arguments | Effect | Refused when |
|---|---|---|---|---|
| `status` | GET | - | name, map, next map, rotation, queued map, restart queued, build label, protocol, players, max players, bots, round, match over, round over, seconds to the next match, outcome, password set, uptime, admin port | never |
| `players` | GET | - | one row per player and bot: id (-1 for bots), name, craft, phase, speed, hull, kills, deaths, bot, address | never |
| `maps` | GET | - | one row per map in the build: id, name, spawn points, fits the player cap, current, in rotation | never |
| `kick` | POST | `id` (id or a unique name), `reason` | reason broadcast, flushed disconnect, a feed line to everyone | no such player, name not unique, a bot |
| `map` | POST | `arena` (map id or `next`) | end screen now, that map after the countdown | unknown map, too few spawn points, `next` without a rotation, a map still loading |
| `restart` | POST | - | end screen now, the same map again from a clean start | a map still loading |
| `end` | POST | - | end screen now, then whatever comes next | a map still loading (already over: ok, says what comes next) |
| `say` | POST | `text` | one cleaned line in every player's feed, marked as from the server | empty after cleaning |
| game action | POST | its own | the dogfight: start a slow-motion moment now, seconds and scale clamped like the config | one already running |

The end screen holds every craft still, players and bots, and refuses damage. A round fired before the whistle still
flies in the break: the freeze must refuse its push too, or a held craft is flung (measured at 90 u/s).

## The listener: queue on its thread, act on the main thread

```csharp
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Net;
using System.Text;
using System.Threading;
using UnityEngine;

public sealed class AdminChannel : MonoBehaviour
{
    sealed class Request
    {
        public string Verb = "", Path = "", Answer = "";
        public Dictionary<string, string> Query = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public readonly ManualResetEventSlim Done = new ManualResetEventSlim(false);
    }
    [Serializable] sealed class Reply { public bool ok; public string message = ""; }

    readonly ConcurrentQueue<Request> _queue = new ConcurrentQueue<Request>();
    HttpListener _listener;
    volatile bool _running;

    public void Begin(int port)
    {
        if (port <= 0) { Debug.Log("[admin] off"); return; }
        try
        {
            _listener = new HttpListener();
            _listener.Prefixes.Add("http://127.0.0.1:" + port + "/");   // loopback only: never "+"
            _listener.Start();
        }
        catch (Exception e) { Debug.LogWarning("[admin] not listening: " + e.Message); return; }   // not fatal
        _running = true;
        new Thread(Serve) { IsBackground = true, Name = "admin" }.Start();
    }

    void Serve()   // never touches Unity, FishNet or the match
    {
        while (_running)
        {
            HttpListenerContext ctx;
            try { ctx = _listener.GetContext(); } catch { return; }
            try
            {
                string answer; int code = 200;
                var from = ctx.Request.RemoteEndPoint;
                if (from == null || !IPAddress.IsLoopback(from.Address)) { code = 403; answer = Fail("loopback only"); }
                else
                {
                    var r = new Request { Verb = ctx.Request.HttpMethod ?? "", Path = ctx.Request.Url.AbsolutePath };
                    ParseQuery(ctx.Request.Url.Query, r.Query);              // percent-decoded UTF-8, '+' = space
                    _queue.Enqueue(r);
                    answer = r.Done.Wait(TimeSpan.FromSeconds(5)) ? r.Answer : Fail("the main thread did not answer in 5 s");
                }
                byte[] body = Encoding.UTF8.GetBytes(answer);
                ctx.Response.StatusCode = code;
                ctx.Response.ContentType = "application/json; charset=utf-8";
                ctx.Response.ContentLength64 = body.Length;
                ctx.Response.OutputStream.Write(body, 0, body.Length);
                ctx.Response.OutputStream.Close();
            }
            catch { /* the caller hung up */ }
        }
    }

    void Update()   // the only place that acts
    {
        while (_queue.TryDequeue(out var r))
        {
            try { r.Answer = Handle(r); }
            catch (Exception e) { Debug.LogWarning("[admin] " + r.Path + " failed: " + e); r.Answer = Fail("error: " + e.Message); }
            r.Done.Set();
        }
    }

    string Handle(Request r)
    {
        string cmd = r.Path.StartsWith("/admin/") ? r.Path.Substring(7).Trim('/').ToLowerInvariant() : "";
        bool post = string.Equals(r.Verb, "POST", StringComparison.OrdinalIgnoreCase);
        switch (cmd)
        {
            case "status": return Status();
            case "players": return Players();
            case "kick": return post ? Kick(Arg(r, "id"), Arg(r, "reason")) : NeedsPost(cmd);
            case "map": return post ? ChangeMap(Arg(r, "arena")) : NeedsPost(cmd);
            case "say": return post ? Say(Arg(r, "text")) : NeedsPost(cmd);
            default: return Fail("unknown command '" + cmd + "': status, players, maps (GET); kick, map, restart, end, say (POST)");
        }
    }

    static string NeedsPost(string cmd) => Fail(cmd + " changes the game: send it as POST");
    static string Ok(string m) => JsonUtility.ToJson(new Reply { ok = true, message = m });
    static string Fail(string m) => JsonUtility.ToJson(new Reply { ok = false, message = m });
    static string Arg(Request r, string key) => r.Query.TryGetValue(key, out var v) ? v ?? "" : "";

    void OnDestroy() { _running = false; try { _listener?.Close(); } catch { } }
    // Status, Players, Kick, ChangeMap, Say, ParseQuery: the game's own code. Each action logs "[admin] ...".
}
```

Kick, as it ran:

```csharp
string Kick(string who, string reasonText)
{
    var target = FindByIdOrUniqueName(who, out string refusal);      // bots are not connections: never found
    if (target == null) return Fail(refusal);
    string reason = AdminText.Clean(reasonText, 60);
    _manager.ServerManager.Broadcast(target, new KickNotice { Reason = reason }, requireAuthenticated: false);
    target.Disconnect(false);                                         // flush the notice, then close
    Feed.Say("server", Display(target) + " was kicked" + (reason.Length > 0 ? ": " + reason : ""));
    Debug.Log("[admin] kicked " + Display(target) + " (id " + target.ClientId + ")" + (reason.Length > 0 ? ": " + reason : ""));
    return Ok("kicked " + Display(target));
}
```

The client shows the reason on its menu as a refusal, not as a lost connection. In the dogfight the kick notice is
the same message the password door uses for its verdicts (`KICKED|reason`), so one client path handles both.

## The client script [proven]

The operator runs it on the build machine. It runs `curl` on the box over ssh, prints a table, and exits 0 when the
server said ok, 1 when it refused, 2 when it could not be asked.

```python
import subprocess, urllib.parse

POST = {"kick", "map", "restart", "end", "say"}

def ask(ssh_alias, admin_port, command, query):
    url = "http://127.0.0.1:%d/admin/%s" % (admin_port, command)
    if query:
        url += "?" + urllib.parse.urlencode(query, quote_via=urllib.parse.quote)
    method = "POST" if command in POST else "GET"
    body = " --data ''" if method == "POST" else ""     # no body: curl sends no Content-Length, the server says 411
    remote = "curl -s -m 8 -X %s%s '%s'" % (method, body, url.replace("'", "%27"))
    run = subprocess.run(["ssh", "-o", "BatchMode=yes", "-o", "ConnectTimeout=8", ssh_alias, remote],
                         capture_output=True, text=True, timeout=40)
    return run.stdout.strip() or None                   # judge stdout: ssh prints harmless warnings on stderr
```

- A named list of servers (alias, admin port, label) lives in the script, not in the game. `--server all` runs a read
  on every server in turn; an action on `all` is refused, one server at a time.
- `--local PORT` asks a server on this machine directly; `--json` prints the raw answer.
- Unity's `JsonUtility` writes floats at full precision (`1.7999999523162842`): round them where a person reads them.
- After a deploy, `status` on every server is the quickest check that all run the new build.

A local forward does the same without running curl remotely **[rec]**:

```bash
ssh -N -L 7870:127.0.0.1:7870 game-box &      # the admin port of the instance on game port 7770
curl -s http://127.0.0.1:7870/admin/status
curl -s -X POST --data '' 'http://127.0.0.1:7870/admin/say?text=restart%20in%205%20minutes'
```

## Commands the source game does not have [rec]

Not built, not measured. Shapes that fit the rules above:

| Command | Method | Suggested behaviour |
|---|---|---|
| `rules` | GET | the active rule set as the server applies it, including the server-only numbers the public status leaves out (input buffer, push delay, slow-motion numbers) |
| `reload` | POST | read the config file again, run the same validator as at boot, refuse it whole on any error; apply at the next match start, never mid-match |
| `rules` | POST | change one rule; same validator; applied at the next match start through the session message every client receives |
| `bots` | POST | a new bot count for the next match, checked against free spawn points and the hard maximum |
| `ban` | POST | add an id or address to a file beside the config; the authenticator refuses it at the door |

Rules that clients also read (anything the client's prediction uses) can change only where every client receives the
new value with a new match edition. The dogfight already sends a fresh session message on every rematch, so a
`reload` would ride on it. Fields that need a restart (port, admin port) are refused by `reload` with that reason.
