// Match-wide slow motion under FishNet client-side prediction: a generic reference sample (MIT).
// Written against FishNet 4.7.5. Wire it into your own round manager; it is not a drop-in package.
//
// The rule it implements: the tick stays real time, only the physics step shrinks. The speed is a pure
// function of one announced event and a SERVER tick, so the server, the predicting owner and every replay
// compute the same step for the same tick.

using System;
using FishNet.Broadcast;
using FishNet.Connection;
using FishNet.Managing;
using FishNet.Managing.Predicting;
using FishNet.Managing.Timing;
using FishNet.Transporting;
using UnityEngine;

namespace SlowMotionSample
{
    /// <summary>One slow-motion window, in server ticks.</summary>
    [Serializable]
    public struct SlowMotionEvent
    {
        public ushort Id;    // counts up per server session; 0 = none
        public uint Start;   // first slowed server tick
        public uint End;     // first server tick back at full speed
        public float Depth;  // speed at the bottom: 0.35 = 35 %
        public bool Valid => Id != 0 && End > Start && Depth > 0f && Depth < 1f;
    }

    public struct SlowMotionAnnounce : IBroadcast { public uint Epoch; public SlowMotionEvent Event; }

    /// <summary>The speed curve and its integral, as arithmetic of a (fractional) server tick.</summary>
    public static class SlowMotionCurve
    {
        public const double RampSeconds = 0.3;

        static double Clamp01(double u) => u < 0 ? 0 : u > 1 ? 1 : u;
        static double Smooth(double u) { u = Clamp01(u); return u * u * (3 - 2 * u); }
        static double SmoothArea(double u) { u = Clamp01(u); return u * u * u - 0.5 * u * u * u * u; } // integral of Smooth

        static void Shape(in SlowMotionEvent e, double dt, out double length, out double ramp)
        {
            length = Math.Max(0, ((double)e.End - e.Start) * dt);
            ramp = Math.Min(RampSeconds, length * 0.5);
        }

        /// <summary>World speed at a server tick: 1 outside, Depth at the bottom, smoothstep ramps.</summary>
        public static float ScaleAt(in SlowMotionEvent e, double tick, double dt)
        {
            if (!e.Valid || dt <= 0) return 1f;
            Shape(e, dt, out double length, out double ramp);
            double tau = (tick - e.Start) * dt;
            if (tau <= 0 || tau >= length) return 1f;
            double depth = 1 - e.Depth;
            if (tau < ramp) return (float)(1 - depth * Smooth(tau / ramp));
            if (tau > length - ramp) return (float)(e.Depth + depth * Smooth((tau - (length - ramp)) / ramp));
            return e.Depth;
        }

        /// <summary>Real seconds minus world seconds from before the event up to a server tick.</summary>
        public static double LostSeconds(in SlowMotionEvent e, double tick, double dt)
        {
            if (!e.Valid || dt <= 0) return 0;
            Shape(e, dt, out double length, out double ramp);
            double tau = Math.Min((tick - e.Start) * dt, length);
            if (tau <= 0) return 0;
            double lost = ramp > 0 ? ramp * SmoothArea(Math.Min(tau, ramp) / ramp) : 0;
            if (tau > ramp) lost += Math.Min(tau, length - ramp) - ramp;
            if (tau > length - ramp && ramp > 0)
            {
                double v = (tau - (length - ramp)) / ramp;
                lost += ramp * (v - SmoothArea(v));
            }
            return (1 - e.Depth) * lost;
        }
    }

    /// <summary>The world clock every simulating step and every flight timer reads.</summary>
    public static class WorldClock
    {
        static SlowMotionEvent _newest, _older; // keep the previous one: a replay or a timer can still span it

        public static double TickDelta = 1.0 / 50.0;
        /// <summary>Server tick minus local tick on this machine (0 on the server and the host).</summary>
        public static double LocalToServer;
        /// <summary>Speed of the tick being stepped now (set by Enter).</summary>
        public static float Scale { get; private set; } = 1f;
        public static SlowMotionEvent Current => _newest;

        public static bool Accept(in SlowMotionEvent e)
        {
            if (!e.Valid || e.Id == _newest.Id || e.Id == _older.Id) return false; // each event once
            _older = _newest;
            _newest = e;
            return true;
        }

        public static void Clear() { _newest = _older = default; Scale = 1f; LocalToServer = 0; }

        public static float ScaleAt(double serverTick)
            => Mathf.Min(SlowMotionCurve.ScaleAt(_newest, serverTick, TickDelta),
                         SlowMotionCurve.ScaleAt(_older, serverTick, TickDelta));

        public static void Enter(double serverTick) => Scale = ScaleAt(serverTick);

        public static bool Free(uint serverTick) => !_newest.Valid || serverTick >= _newest.End;

        /// <summary>Real ticks of full speed since the last window ended.</summary>
        public static bool CooledDown(uint now, float cooldownSeconds)
        {
            if (!_newest.Valid) return true;
            uint gap = (uint)Math.Ceiling(Math.Max(0f, cooldownSeconds) / TickDelta - 1e-6);
            return now >= _newest.End + gap;
        }

        static bool AnyBetween(double from, double to)
            => (_newest.Valid && to >= _newest.Start && from < _newest.End)
               || (_older.Valid && to >= _older.Start && from < _older.End);

        /// <summary>World seconds between two server ticks.</summary>
        public static double Seconds(double fromTick, double toTick)
            => (toTick - fromTick) * TickDelta
               - (SlowMotionCurve.LostSeconds(_newest, toTick, TickDelta) - SlowMotionCurve.LostSeconds(_newest, fromTick, TickDelta))
               - (SlowMotionCurve.LostSeconds(_older, toTick, TickDelta) - SlowMotionCurve.LostSeconds(_older, fromTick, TickDelta));

        /// <summary>
        /// World seconds since a stamp of THIS machine's tick clock (LocalTick * TickDelta): what a fuse, an
        /// arming delay or a lifetime reads. Exactly the real difference when no window is in the span.
        /// </summary>
        public static double WorldSince(double stampSeconds, double nowSeconds)
        {
            double real = nowSeconds - stampSeconds;
            double from = stampSeconds / TickDelta + LocalToServer, to = nowSeconds / TickDelta + LocalToServer;
            return AnyBetween(from, to) ? Seconds(from, to) : real;
        }
    }

    /// <summary>Lives on the NetworkManager object. Server rolls and announces; every machine steps physics.</summary>
    [RequireComponent(typeof(NetworkManager))]
    public sealed class SlowMotionDirector : MonoBehaviour
    {
        [SerializeField] float _leadSeconds = 0.1f, _seconds = 4.5f, _depth = 0.35f, _chance = 0.15f, _cooldownSeconds = 20f;

        public event Action<float, bool> BeforePhysics, AfterPhysics; // (world step, replayed)

        NetworkManager _nm;
        TimeManager _tm;
        PredictionManager _pm;
        uint _epoch;
        ushort _nextId;
        bool _hasOffset;
        double _offset, _pictureTick;
        bool _hasPicture;
        readonly System.Random _roll = new System.Random();

        /// <summary>Call BEFORE the server or client starts, so these handlers run ahead of every spawned object.</summary>
        public void BeginSession(uint epoch)
        {
            _nm = GetComponent<NetworkManager>();
            _tm = _nm.TimeManager;
            _pm = GetComponent<PredictionManager>(); // NetworkManager.PredictionManager is internal in 4.7.5
            _epoch = epoch;
            WorldClock.Clear();
            WorldClock.TickDelta = _tm.TickDelta;
            _tm.SetPhysicsMode(PhysicsMode.TimeManager); // Script simulation mode
            _tm.SetPhysicsTimeScale(0f);                 // FishNet's tick and replay skip their Simulate
            _tm.OnPreTick += EnterPresent;
            _tm.OnPostTick += StepLive;
            _pm.OnPreReplicateReplay += EnterReplay;
            _pm.OnPostReplicateReplay += StepReplay;
            _pm.OnPostReconcile += AfterReconcile;
            _nm.ClientManager.RegisterBroadcast<SlowMotionAnnounce>(OnAnnounce);
        }

        public void EndSession(PhysicsMode offlineMode)
        {
            if (_tm == null) return;
            _tm.OnPreTick -= EnterPresent;
            _tm.OnPostTick -= StepLive;
            _pm.OnPreReplicateReplay -= EnterReplay;
            _pm.OnPostReplicateReplay -= StepReplay;
            _pm.OnPostReconcile -= AfterReconcile;
            _nm.ClientManager.UnregisterBroadcast<SlowMotionAnnounce>(OnAnnounce);
            _tm.SetPhysicsTimeScale(1f);
            _tm.SetPhysicsMode(offlineMode);
            Time.timeScale = 1f; // or the menu runs slowed
            WorldClock.Clear();
            _hasOffset = _hasPicture = false;
            _tm = null;
        }

        // ---- server: decide and announce ----

        /// <summary>Server: call where the trigger is decided (a kill resolved). True when a window starts.</summary>
        public bool TryRoll(bool eligibleCause)
        {
            if (_tm == null || !_nm.IsServerStarted || !eligibleCause) return false;
            uint now = _tm.Tick;
            if (!WorldClock.Free(now) || !WorldClock.CooledDown(now, _cooldownSeconds)) return false;
            return _roll.NextDouble() < _chance && Force(_seconds, _depth);
        }

        /// <summary>Server: start one now (test or admin command). Skips roll and cooldown; never stacks.</summary>
        public bool Force(float seconds, float depth)
        {
            if (_tm == null || !_nm.IsServerStarted || !WorldClock.Free(_tm.Tick)) return false;
            unchecked { _nextId++; if (_nextId == 0) _nextId = 1; }
            uint now = _tm.Tick;
            uint lead = (uint)Math.Ceiling(_leadSeconds / _tm.TickDelta - 1e-6);
            uint length = (uint)Math.Max(1, Math.Round(Mathf.Clamp(seconds, 1f, 15f) / _tm.TickDelta));
            var e = new SlowMotionEvent { Id = _nextId, Start = now + lead, End = now + lead + length,
                                          Depth = Mathf.Clamp(depth, 0.1f, 0.9f) };
            WorldClock.Accept(e);
            _nm.ServerManager.Broadcast(new SlowMotionAnnounce { Epoch = _epoch, Event = e }); // Channel.Reliable by default
            return true;
        }

        /// <summary>Server: the running window for a client that has just been admitted.</summary>
        public void SendRunning(NetworkConnection connection)
        {
            var e = WorldClock.Current;
            if (_tm != null && e.Valid && _tm.Tick < e.End)
                _nm.ServerManager.Broadcast(connection, new SlowMotionAnnounce { Epoch = _epoch, Event = e });
        }

        void OnAnnounce(SlowMotionAnnounce message, Channel channel)
        {
            if (message.Epoch != _epoch) return; // a message from an earlier round
            WorldClock.Accept(message.Event);     // the host's own client dedupes by id
        }

        // ---- every machine: which server tick, and the step ----

        double Offset() => _nm.IsServerStarted ? 0
                         : _hasOffset ? Math.Floor(_offset + 0.5)
                         : (double)_tm.Tick - _tm.LocalTick; // the estimate before the first reconcile

        void EnterPresent()
        {
            WorldClock.LocalToServer = Offset();
            WorldClock.Enter(_tm.LocalTick + WorldClock.LocalToServer);
        }

        void EnterReplay(uint clientTick, uint serverTick) => WorldClock.Enter(serverTick);

        void AfterReconcile(uint clientTick, uint serverTick)
        {
            // The raw mapping for simulation: snap on a jump above 3 ticks, otherwise follow slowly.
            double offset = (double)serverTick - clientTick;
            if (!_hasOffset || Math.Abs(offset - _offset) > 3) { _offset = offset; _hasOffset = true; }
            else _offset += (offset - _offset) * 0.05;
            EnterPresent(); // back to the present before OnTick
        }

        void StepLive() => Step((float)_tm.TickDelta * WorldClock.Scale, replayed: false);

        void StepReplay(uint clientTick, uint serverTick)
            => Step((float)_tm.TickDelta * WorldClock.ScaleAt(serverTick), replayed: true);

        void Step(float dt, bool replayed)
        {
            if (dt <= 0f) return;
            BeforePhysics?.Invoke(dt, replayed); // FishNet's OnPrePhysicsSimulation is not raised at scale 0
            Physics2D.Simulate(dt);              // 3D: Physics.Simulate(dt), or PhysicsScene.Simulate per scene
            AfterPhysics?.Invoke(dt, replayed);  // a cosmetic world (debris) steps here only when !replayed
        }

        // ---- the look: Time.timeScale follows a monotonic picture tick ----

        void Update()
        {
            if (_tm == null) return;
            float scale = WorldClock.ScaleAt(PictureTick());
            if (!Mathf.Approximately(Time.timeScale, scale)) Time.timeScale = scale;
        }

        double PictureTick()
        {
            double raw = _tm.LocalTick + _tm.GetTickPercentAsDouble() + Offset();
            if (_nm.IsServerStarted) return raw; // the server's tick does not jump
            double real = Time.unscaledDeltaTime, perTick = Math.Max(1e-4, _tm.TickDelta);
            double predicted = _pictureTick + real / perTick;
            if (!_hasPicture || Math.Abs(raw - predicted) > 0.5 / perTick) { _pictureTick = raw; _hasPicture = true; return raw; }
            double next = predicted + (raw - predicted) * (1 - Math.Exp(-real / 0.25)); // slew over ~0.25 s
            if (next > _pictureTick) _pictureTick = next;                                // never back
            return _pictureTick;
        }
    }
}
