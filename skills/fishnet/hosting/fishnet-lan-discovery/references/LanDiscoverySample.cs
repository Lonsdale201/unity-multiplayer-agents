// LAN game discovery beside FishNet's Tugboat: a generic reference sample (MIT).
// Written against FishNet 4.7.5 and Unity 6000.6 (System.Net.Sockets; not WebGL).
// Ports are examples. The discovery port is a constant of the build; the game port travels in the reply.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using FishNet.Managing;
using FishNet.Transporting.Multipass;
using FishNet.Transporting.Tugboat;
using UnityEngine;

namespace LanDiscoverySample
{
    /// <summary>What a host says about itself. The same JSON a dedicated server's status page serves.</summary>
    [Serializable]
    public class GameStatus
    {
        public string name, map, version;
        public int players, maxPlayers;
        public int protocol;               // the GAME's wire version; 0 = not sent
        [NonSerialized] public int pingMs;
    }

    public struct LanAnswer { public string Instance, Host; public ushort Port; public GameStatus Status; }

    /// <summary>The discovery format. Its tag version changes only when THIS format changes.</summary>
    public static class LanFormat
    {
        public const int DiscoveryPort = 47770;          // example; far from the game ports
        public const string ProbeTag = "MYGAME-LAN?1", ReplyTag = "MYGAME-LAN!1";
        public const int ProbeBytes = 64, MaxReplyBytes = 1200, MaxRepliesPerSecond = 30, ScanMs = 700;

        public static byte[] Probe(int nonce)
        {
            string text = ProbeTag + "|" + nonce.ToString(CultureInfo.InvariantCulture) + "|";
            var bytes = new byte[Math.Max(ProbeBytes, text.Length)];
            for (int i = 0; i < bytes.Length; i++) bytes[i] = (byte)'.';
            Encoding.ASCII.GetBytes(text, 0, text.Length, bytes, 0);
            return bytes;
        }

        public static bool TryReadProbe(byte[] data, out int nonce)
        {
            nonce = 0;
            if (data == null || data.Length < ProbeBytes) return false;   // too short: the reply must not dwarf it
            string text = Encoding.ASCII.GetString(data, 0, Math.Min(data.Length, 128));
            if (!text.StartsWith(ProbeTag + "|", StringComparison.Ordinal)) return false;
            int start = ProbeTag.Length + 1, end = text.IndexOf('|', start);
            return end > start && int.TryParse(text.Substring(start, end - start), NumberStyles.Integer,
                                               CultureInfo.InvariantCulture, out nonce);
        }

        /// <summary>Null when it would not fit one datagram (drop optional fields and try again).</summary>
        public static byte[] Reply(int nonce, string instance, ushort gamePort, string statusJson)
        {
            var bytes = Encoding.UTF8.GetBytes(ReplyTag + "|" + nonce.ToString(CultureInfo.InvariantCulture) + "|"
                                               + instance + "|" + gamePort.ToString(CultureInfo.InvariantCulture) + "|" + statusJson);
            return bytes.Length <= MaxReplyBytes ? bytes : null;
        }

        public static bool TryReadReply(byte[] data, int nonce, string fromHost, out LanAnswer answer)
        {
            answer = default;
            if (data == null || data.Length > MaxReplyBytes) return false;
            string text = Encoding.UTF8.GetString(data);
            if (!text.StartsWith(ReplyTag + "|", StringComparison.Ordinal)) return false;
            var parts = text.Split(new[] { '|' }, 5);
            if (parts.Length != 5 || !SafeInstance(parts[2])) return false;
            if (!int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int echoed) || echoed != nonce) return false;
            if (!ushort.TryParse(parts[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out ushort port) || port == 0) return false;
            GameStatus status;
            try { status = JsonUtility.FromJson<GameStatus>(parts[4]); } catch { return false; } // lenient: unknown fields ignored
            if (status == null || status.maxPlayers <= 0) return false;
            answer = new LanAnswer { Instance = parts[2], Host = fromHost, Port = port, Status = status };
            return true;
        }

        public static bool SafeInstance(string s)
        {
            if (string.IsNullOrEmpty(s) || s.Length > 16) return false;
            foreach (char c in s) if (!((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f'))) return false;
            return true;
        }

        /// <summary>Loopback, RFC 1918, link-local, carrier-grade NAT. Never a public address, never IPv6.</summary>
        public static bool MayAnswer(IPAddress source)
        {
            if (source == null) return false;
            if (source.IsIPv4MappedToIPv6) source = source.MapToIPv4();
            if (source.AddressFamily != AddressFamily.InterNetwork) return false;
            byte[] b = source.GetAddressBytes();
            return b[0] == 127 || b[0] == 10
                || (b[0] == 172 && b[1] >= 16 && b[1] <= 31)
                || (b[0] == 192 && b[1] == 168)
                || (b[0] == 169 && b[1] == 254)
                || (b[0] == 100 && b[1] >= 64 && b[1] <= 127);
        }

        /// <summary>255.255.255.255, loopback, and every up interface's directed broadcast (skip /31 and /32).</summary>
        public static List<IPAddress> Targets()
        {
            var targets = new List<IPAddress> { IPAddress.Broadcast, IPAddress.Loopback };
            try
            {
                foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (nic.OperationalStatus != OperationalStatus.Up || nic.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    foreach (var unicast in nic.GetIPProperties().UnicastAddresses)
                    {
                        if (unicast.Address.AddressFamily != AddressFamily.InterNetwork || unicast.IPv4Mask == null) continue;
                        byte[] a = unicast.Address.GetAddressBytes(), m = unicast.IPv4Mask.GetAddressBytes(), r = new byte[4];
                        int hostBits = 0;
                        for (int i = 0; i < 4; i++) { r[i] = (byte)(a[i] | ~m[i]); for (int bit = 0; bit < 8; bit++) if ((m[i] & (1 << bit)) == 0) hostBits++; }
                        var broadcast = new IPAddress(r);
                        if (hostBits >= 2 && !targets.Contains(broadcast)) targets.Add(broadcast);
                    }
                }
            }
            catch { /* adapters cannot be listed: the limited broadcast still goes out */ }
            return targets;
        }

        /// <summary>Windows reports ICMP port-unreachable as a reset on the NEXT Receive. Turn that off.</summary>
        public static void IgnoreUnreachable(Socket socket)
        {
            const int SioUdpConnReset = -1744830452;
            try { socket.IOControl((IOControlCode)SioUdpConnReset, new byte[] { 0, 0, 0, 0 }, null); } catch { }
        }
    }

    /// <summary>The host's answering thread. It never touches Unity; the main thread hands it a string.</summary>
    public sealed class LanResponder : IDisposable
    {
        public volatile string StatusJson = "";
        public volatile int GamePort;
        public readonly string Instance;
        UdpClient _socket;
        volatile bool _running;
        int _second, _count;

        public LanResponder()
        {
            var bytes = new byte[6];
            new System.Random().NextBytes(bytes);
            Instance = BitConverter.ToString(bytes).Replace("-", "").ToLowerInvariant(); // 12 hex digits
        }

        /// <summary>False when the port cannot be bound. Not fatal: the game is still joinable by address.</summary>
        public bool Begin(int port, out string why)
        {
            why = "";
            try
            {
                _socket = new UdpClient(AddressFamily.InterNetwork);
                _socket.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                _socket.Client.Bind(new IPEndPoint(IPAddress.Any, port));
                _socket.Client.ReceiveTimeout = 500;
                LanFormat.IgnoreUnreachable(_socket.Client);
            }
            catch (Exception e) { why = e.Message; _socket?.Close(); _socket = null; return false; }
            _running = true;
            new Thread(Serve) { IsBackground = true, Name = "lan-discovery" }.Start();
            return true;
        }

        void Serve()
        {
            var socket = _socket;
            while (_running)
            {
                var from = new IPEndPoint(IPAddress.Any, 0);
                byte[] data;
                try { data = socket.Receive(ref from); }
                catch (SocketException) { continue; }   // the timeout
                catch { return; }                        // closed by Dispose
                if (!LanFormat.MayAnswer(from.Address) || !LanFormat.TryReadProbe(data, out int nonce)) continue;
                int second = Environment.TickCount / 1000;
                if (second != _second) { _second = second; _count = 0; }
                if (++_count > LanFormat.MaxRepliesPerSecond) continue;
                string status = StatusJson;
                if (status.Length == 0) continue;
                byte[] reply = LanFormat.Reply(nonce, Instance, (ushort)GamePort, status);
                if (reply == null) continue;
                try { socket.Send(reply, reply.Length, from); } catch { }
            }
        }

        public void Dispose() { _running = false; try { _socket?.Close(); } catch { } _socket = null; }
    }

    /// <summary>The browser's scan: blocking, run it on a worker thread.</summary>
    public static class LanScanner
    {
        public static List<LanAnswer> Scan(int port = LanFormat.DiscoveryPort, int waitMs = LanFormat.ScanMs)
        {
            var found = new Dictionary<string, LanAnswer>();
            var random = new System.Random();
            int[] nonces = { random.Next(1, int.MaxValue), random.Next(1, int.MaxValue) };
            long[] sentAt = { -1, -1 };
            try
            {
                using var socket = new UdpClient(new IPEndPoint(IPAddress.Any, 0)) { EnableBroadcast = true };
                LanFormat.IgnoreUnreachable(socket.Client);
                var targets = LanFormat.Targets();
                var clock = Stopwatch.StartNew();
                long second = Math.Max(50, waitMs / 3);
                Send(socket, targets, port, nonces[0]); sentAt[0] = clock.ElapsedMilliseconds;
                while (clock.ElapsedMilliseconds < waitMs)
                {
                    if (sentAt[1] < 0 && clock.ElapsedMilliseconds >= second) { Send(socket, targets, port, nonces[1]); sentAt[1] = clock.ElapsedMilliseconds; }
                    long until = sentAt[1] < 0 ? second : waitMs;
                    if (!socket.Client.Poll((int)Math.Max(1000, (until - clock.ElapsedMilliseconds) * 1000), SelectMode.SelectRead)) continue;
                    var from = new IPEndPoint(IPAddress.Any, 0);
                    byte[] data;
                    try { data = socket.Receive(ref from); } catch (SocketException) { continue; }
                    string host = (from.Address.IsIPv4MappedToIPv6 ? from.Address.MapToIPv4() : from.Address).ToString();
                    for (int k = 0; k < 2; k++)
                    {
                        if (sentAt[k] < 0 || !LanFormat.TryReadReply(data, nonces[k], host, out var answer)) continue;
                        answer.Status.pingMs = (int)(clock.ElapsedMilliseconds - sentAt[k]); // this reply's own round trip
                        Keep(found, answer);
                        break;
                    }
                }
            }
            catch { /* no socket at all: a scan that finds nothing */ }
            return new List<LanAnswer>(found.Values);
        }

        static void Send(UdpClient socket, List<IPAddress> targets, int port, int nonce)
        {
            byte[] probe = LanFormat.Probe(nonce);
            foreach (var target in targets)
                try { socket.Send(probe, probe.Length, new IPEndPoint(target, port)); } catch { /* one refusing network */ }
        }

        /// <summary>One host heard on loopback and on the LAN is one game: the LAN address wins, the lower ping stays.</summary>
        static void Keep(Dictionary<string, LanAnswer> found, LanAnswer answer)
        {
            if (!found.TryGetValue(answer.Instance, out var kept)) { found[answer.Instance] = answer; return; }
            int ping = Math.Min(kept.Status.pingMs, answer.Status.pingMs);
            if (IPAddress.IsLoopback(IPAddress.Parse(kept.Host)) && !IPAddress.IsLoopback(IPAddress.Parse(answer.Host))) kept = answer;
            kept.Status.pingMs = ping;
            found[answer.Instance] = kept;
        }
    }

    /// <summary>Main-thread glue on the NetworkManager object: host side and browser side.</summary>
    public sealed class LanDiscovery : MonoBehaviour
    {
        public const float RefreshSeconds = 5f, ForgetSeconds = 12.5f; // forget after two and a half refreshes
        public const int OurProtocol = 1;                                // your game's wire version

        public sealed class Row { public LanAnswer Answer; public float SeenAt; }
        public readonly Dictionary<string, Row> Rows = new Dictionary<string, Row>(); // by instance id
        public string JoiningInstance = "";                                            // never expire this row

        LanResponder _responder;
        GameStatus _status;
        float _nextStatus;

        // ---- host ----

        /// <summary>Call when the Tugboat server is up. Not for a Relay-hosted game: nobody listens on that address.</summary>
        public void BeginAnswering(string gameName, string map, int maxPlayers)
        {
            EndAnswering();
            var tugboat = GetComponent<NetworkManager>().TransportManager.GetTransport<Tugboat>();
            _status = new GameStatus { name = gameName, map = map, maxPlayers = maxPlayers, version = Application.version, protocol = OurProtocol };
            _responder = new LanResponder { GamePort = tugboat.GetPort() };
            RefreshStatus();
            if (!_responder.Begin(LanFormat.DiscoveryPort, out string why))
            {
                UnityEngine.Debug.LogWarning("LAN discovery not answering: " + why + ". The game is still joinable by address.");
                EndAnswering();
            }
        }

        /// <summary>Call where the server stops, before ServerManager.StopConnection.</summary>
        public void EndAnswering() { _responder?.Dispose(); _responder = null; }

        void Update()
        {
            if (_responder == null || Time.unscaledTime < _nextStatus) return;
            RefreshStatus();
        }

        void RefreshStatus()
        {
            _nextStatus = Time.unscaledTime + 1f;
            _status.players = GetComponent<NetworkManager>().ServerManager.Clients.Count; // the host's own client counts
            string json = JsonUtility.ToJson(_status);
            if (LanFormat.Reply(int.MinValue, _responder.Instance, ushort.MaxValue, json) != null) _responder.StatusJson = json;
        }

        void OnDestroy() => EndAnswering();

        // ---- browser ----

        public IEnumerator Browse()
        {
            var wait = new WaitForSecondsRealtime(RefreshSeconds);
            while (true)
            {
                var scan = Task.Run(() => LanScanner.Scan());
                while (!scan.IsCompleted) yield return null;
                if (scan.Status == TaskStatus.RanToCompletion) Merge(scan.Result, Time.realtimeSinceStartup);
                yield return wait;
            }
        }

        void Merge(List<LanAnswer> answers, float now)
        {
            foreach (var answer in answers)
            {
                if (!Rows.TryGetValue(answer.Instance, out var row)) Rows[answer.Instance] = row = new Row();
                row.Answer = answer;
                row.SeenAt = now;
            }
            var gone = new List<string>();
            foreach (var pair in Rows)
                if (now - pair.Value.SeenAt > ForgetSeconds && pair.Key != JoiningInstance) gone.Add(pair.Key);
            foreach (var key in gone) Rows.Remove(key);
        }

        /// <summary>Label from the GAME protocol inside the status, never from the discovery tag.</summary>
        public static string Label(GameStatus s)
            => s.protocol > OurProtocol ? "NEWER VERSION - UPDATE YOUR GAME"
             : s.protocol != 0 && s.protocol < OurProtocol ? "OLDER VERSION - CANNOT JOIN"
             : s.players >= s.maxPlayers ? "FULL" : s.players + "/" + s.maxPlayers + "  " + s.pingMs + " ms";

        /// <summary>The ordinary address path. Set Tugboat directly: Multipass.SetPort would set every transport.</summary>
        public bool Join(LanAnswer answer)
        {
            var nm = GetComponent<NetworkManager>();
            var tugboat = nm.TransportManager.GetTransport<Tugboat>();
            JoiningInstance = answer.Instance;
            tugboat.SetClientAddress(answer.Host);
            tugboat.SetPort(answer.Port);
            var multipass = nm.GetComponent<Multipass>();
            if (multipass != null) multipass.SetClientTransport(tugboat);
            return nm.ClientManager.StartConnection();
        }
    }
}
