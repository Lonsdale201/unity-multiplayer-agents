# Deploy layout, install steps and the status endpoint

Generic shapes that ran a FishNet dedicated server on Linux with systemd through weeks of public playtests.
Placeholders: `GAME`, `INSTANCE`, `PORT`. Adapt the paths; keep the order of the steps.

## Folders

```
/opt/GAME-INSTANCE/
  releases/
    20261201-120000/          one folder per deploy (UTC tag)
      Server.x86_64
      GameAssembly.so         IL2CPP only; check with ldd
      Server_Data/
      server.json             map, max players, bots, rule switches, port
      diagnostics/            logs and recordings written by this release
      deployed-archive.sha256
      deployment-status.json  the /status answer that accepted this release
    20261202-090000/
  current -> releases/20261202-090000
```

One root, one unit, one game port and one status port per match instance on the box.

## systemd unit

```ini
[Unit]
Description=GAME dedicated server (INSTANCE)
After=network-online.target
Wants=network-online.target

[Service]
User=GAME                      # system user, no login shell
WorkingDirectory=/opt/GAME-INSTANCE/current
ExecStart=/opt/GAME-INSTANCE/current/Server.x86_64 -batchmode -nographics -config /opt/GAME-INSTANCE/current/server.json -logFile -
Restart=always
RestartSec=5

[Install]
WantedBy=multi-user.target
```

`-logFile -` sends the Unity log to stdout, so `journalctl -u GAME-INSTANCE` holds it. `Restart=always` restarts a
crashed server; it does not notice a server that runs but does not listen. Only `/status` proves that.

## Install script, run on the box

```bash
set -euo pipefail
tag=$1; expected_sha=$2; protocol=$3; map=$4; port=$5
root=/opt/GAME-INSTANCE; release=$root/releases/$tag; archive=/tmp/GAME-$tag.tar.gz

fail() { echo "$1" >&2; exit 1; }   # note: set -e ignores "! cmd", so test explicitly

[[ $(sha256sum "$archive" | cut -d' ' -f1) == "${expected_sha,,}" ]] || fail "archive hash"   # 1. the archive you meant
mkdir -p "$release" && tar -xzf "$archive" -C "$release"                                     # 2. new release folder
if ldd "$release/Server.x86_64" | grep -q 'not found'; then fail "missing library"; fi      # 3. libraries resolve
write_config "$release/server.json"                                                          # 4. map, players, port...
if ss -lunpt | grep -E ":($port|$((port + 1)))\b" | grep -vq "Server.x86_64"; then          # 5. nobody else on our ports
  fail "port held by another process"
fi

previous=$(readlink -f "$root/current" || true)
rollback() { [[ -n "$previous" ]] && ln -sfn "$previous" "$root/current"; systemctl restart GAME-INSTANCE; }
trap rollback ERR

ln -sfn "$release" "$root/current"                                             # 6. swap atomically
systemctl restart GAME-INSTANCE
for i in $(seq 1 30); do                                                       # 7. wait for the real answer
  if curl -fsS --max-time 2 "http://127.0.0.1:$((port + 1))/status" > "$release/deployment-status.json" &&
     python3 -c 'import json,sys; s=json.load(open(sys.argv[1])); assert s["protocol"]==int(sys.argv[2]) and s["map"]==sys.argv[3]' \
       "$release/deployment-status.json" "$protocol" "$map"; then
    echo "$expected_sha" > "$release/deployed-archive.sha256"; trap - ERR; exit 0
  fi
  sleep 1
done
false                                                                          # 8. timed out: rollback runs
```

Before running it, the deploy script on the build machine checks the build report (fresh `Succeeded`, right target,
Server subtarget), uploads the archive, runs the script, then hashes `GameAssembly.so` (or the managed DLLs) on the
box and compares them with the local build. It writes a receipt: release tag, archive hash, binary hashes, protocol,
config, the accepted `/status`. The operator reads `/status` by hand before the deploy and starts it only at zero
players; the deploy script itself does not refuse a busy server. Making it refuse is the obvious next step **[rec]**.

After it: the smoke run (batch clients join, move, fire, leave; PASS or FAIL to a log). The smoke script does refuse
a server that has players, or the wrong protocol or map. Its PASS rule: `fishnet-server-tools`.

## Status endpoint sketch

```csharp
using System.Net;
using System.Text;
using System.Threading;
using UnityEngine;

public sealed class ServerStatus : MonoBehaviour
{
    HttpListener _listener;
    volatile string _json = "{}";
    volatile bool _running;
    float _next;

    public void Begin(int statusPort)
    {
        Snapshot();
        try
        {
            _listener = new HttpListener();
            _listener.Prefixes.Add("http://+:" + statusPort + "/");   // all interfaces; Windows needs admin for "+"
            _listener.Start();
        }
        catch (System.Exception e)
        {
            Debug.LogWarning("[server] status not listening: " + e.Message);   // the game server still runs
            return;
        }
        _running = true;
        new Thread(Serve) { IsBackground = true, Name = "status" }.Start();
    }

    void Update()   // main thread: the only place that reads game state
    {
        if (!_running || Time.unscaledTime < _next) return;
        _next = Time.unscaledTime + 1f;
        Snapshot();
    }

    void Snapshot() => _json = JsonUtility.ToJson(StatusSnapshot.Take());   // protocol, build hash, map, players, bots, uptime

    void Serve()   // listener thread: hands out the last string, reads nothing from the request
    {
        while (_running)
        {
            HttpListenerContext ctx;
            try { ctx = _listener.GetContext(); } catch { return; }
            try
            {
                byte[] body = Encoding.UTF8.GetBytes(_json);
                ctx.Response.ContentType = "application/json";
                ctx.Response.ContentLength64 = body.Length;
                ctx.Response.OutputStream.Write(body, 0, body.Length);
                ctx.Response.OutputStream.Close();
            }
            catch { /* client hung up */ }
        }
    }

    void OnDestroy() { _running = false; try { _listener?.Close(); } catch { } }
}
```

Keep it read-only: no route changes anything, no request value reaches the game. The port is open to the internet on a
box nobody watches. Open it in the firewall as TCP; the game port is UDP.
