using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;

namespace VoicemeeterMuteWidget
{
    internal enum TargetKind
    {
        Strip = 0,
        MacroButton = 1
    }

    /// <summary>One thing a widget follows: Strip[n].Mute or the status of Macro Button n.</summary>
    internal readonly struct TargetKey : IEquatable<TargetKey>
    {
        public TargetKind Kind { get; }
        public int Index { get; }

        public TargetKey(TargetKind kind, int index)
        {
            Kind = kind;
            Index = index;
        }

        public string ParameterName => Kind == TargetKind.Strip ? "Strip[" + Index + "].Mute" : null;

        public bool Equals(TargetKey other) => Kind == other.Kind && Index == other.Index;
        public override bool Equals(object obj) => obj is TargetKey k && Equals(k);
        public override int GetHashCode() => ((int)Kind * 397) ^ Index;
        public override string ToString() => Kind == TargetKind.Strip ? "Strip[" + Index + "]" : "MacroButton[" + Index + "]";
    }

    internal enum ConnectionState
    {
        Starting,
        NotInstalled,
        NotRunning,
        Connected
    }

    /// <summary>Last known value of one target.</summary>
    internal readonly struct TargetStatus
    {
        public bool Known { get; }   // false until the first good read
        public bool Valid { get; }   // false if Voicemeeter reports "unknown parameter" (e.g. strip 7 on Banana)
        public bool On { get; }      // Strip: true = muted. Macro Button: true = button ON.

        public TargetStatus(bool known, bool valid, bool on)
        {
            Known = known;
            Valid = valid;
            On = on;
        }

        public static readonly TargetStatus Unknown = new TargetStatus(false, true, false);
    }

    /// <summary>
    /// Process-wide Voicemeeter connection, shared by all widget instances.
    ///
    /// Why one shared object:
    ///  - VoicemeeterRemote is loaded once per process, and VBVMR_Login must be called once
    ///    (a second Login returns -2 "logout was expected before").
    ///  - VBVMR_IsParametersDirty and VBVMR_MacroButton_IsDirty "must be called from one
    ///    thread only", and each dirty flag is consumed by the call.
    ///
    /// So ONE worker thread does every API call: load, login, poll (about every 20 ms),
    /// read, write (toggle requests are queued to it) and logout.
    /// </summary>
    internal sealed class VoicemeeterClient
    {
        // ---- Shared instance with reference count ----
        private static readonly object InstanceGate = new object();
        private static VoicemeeterClient _instance;
        private static int _refCount;
        private static bool _processExitHooked;

        // Serializes worker lifetimes: a new worker waits until an old worker has logged out,
        // so two threads never call the API at the same time.
        private static readonly object ApiLifetimeGate = new object();

        public static VoicemeeterClient Acquire()
        {
            lock (InstanceGate)
            {
                if (_instance == null)
                {
                    _instance = new VoicemeeterClient();
                    _instance.Start();
                    if (!_processExitHooked)
                    {
                        // Try to log out cleanly if WigiDash Manager exits without disposing widgets.
                        AppDomain.CurrentDomain.ProcessExit += (s, e) => ShutdownAll();
                        AppDomain.CurrentDomain.DomainUnload += (s, e) => ShutdownAll();
                        _processExitHooked = true;
                    }
                }
                _refCount++;
                return _instance;
            }
        }

        public static void Release(VoicemeeterClient client)
        {
            VoicemeeterClient toStop = null;
            lock (InstanceGate)
            {
                if (client == null || client != _instance) return;
                _refCount--;
                if (_refCount <= 0)
                {
                    toStop = _instance;
                    _instance = null;
                    _refCount = 0;
                }
            }
            toStop?.Stop();
        }

        /// <summary>Stop the worker (it logs out) even if references remain. Used on unload / process exit.</summary>
        public static void ShutdownAll()
        {
            VoicemeeterClient toStop;
            lock (InstanceGate)
            {
                toStop = _instance;
                _instance = null;
                _refCount = 0;
            }
            toStop?.Stop();
        }

        // ---- Timing ----
        private const int PollIntervalMs = 20;            // SDK: "typically every 10 or 20ms"
        private const int NotRunningPollMs = 500;
        private const int RetryLoadMs = 3000;
        private const int ReloginAfterMs = 5000;          // re-login while Voicemeeter is not running
        private const int OptimisticHoldMs = 250;         // keep the new value after a toggle while Voicemeeter applies it
        private const int RecheckAfterMs = 1000;          // one more read after a toggle, in case the first read was early

        // ---- State shared with other threads (guarded by _stateGate) ----
        private readonly object _stateGate = new object();
        private readonly Dictionary<TargetKey, int> _watchCounts = new Dictionary<TargetKey, int>();
        private readonly Dictionary<TargetKey, TargetStatus> _status = new Dictionary<TargetKey, TargetStatus>();
        private ConnectionState _connection = ConnectionState.Starting;
        private string _lastError;
        private bool _watchListChanged;

        private readonly ConcurrentQueue<TargetKey> _toggleRequests = new ConcurrentQueue<TargetKey>();
        private readonly AutoResetEvent _wake = new AutoResetEvent(false);
        private volatile bool _stopRequested;
        private Thread _thread;

        // ---- Worker-thread-only state ----
        private readonly IVoicemeeterApi _api;
        private readonly Dictionary<TargetKey, long> _holdUntil = new Dictionary<TargetKey, long>();
        private readonly Dictionary<TargetKey, long> _recheckAt = new Dictionary<TargetKey, long>();
        private bool _loggedIn;

        /// <summary>Raised on the worker thread when the connection state or any target value changes.</summary>
        public event Action StateChanged;

        private VoicemeeterClient() : this(new VoicemeeterRemote()) { }

        /// <summary>For tests: use a fake API. Production code uses <see cref="Acquire"/>.</summary>
        internal VoicemeeterClient(IVoicemeeterApi api)
        {
            _api = api ?? throw new ArgumentNullException(nameof(api));
        }

        public ConnectionState Connection
        {
            get { lock (_stateGate) return _connection; }
        }

        public string LastError
        {
            get { lock (_stateGate) return _lastError; }
        }

        public TargetStatus GetStatus(TargetKey key)
        {
            lock (_stateGate)
            {
                return _status.TryGetValue(key, out TargetStatus s) ? s : TargetStatus.Unknown;
            }
        }

        public void Watch(TargetKey key)
        {
            lock (_stateGate)
            {
                _watchCounts.TryGetValue(key, out int n);
                _watchCounts[key] = n + 1;
                _watchListChanged = true;
            }
            _wake.Set();
        }

        public void Unwatch(TargetKey key)
        {
            lock (_stateGate)
            {
                if (!_watchCounts.TryGetValue(key, out int n)) return;
                if (n <= 1)
                {
                    _watchCounts.Remove(key);
                    _status.Remove(key);
                }
                else
                {
                    _watchCounts[key] = n - 1;
                }
            }
        }

        /// <summary>Queue a toggle. The worker thread reads the current value and writes the opposite value.</summary>
        public void RequestToggle(TargetKey key)
        {
            _toggleRequests.Enqueue(key);
            _wake.Set();
        }

        // ---- Thread control ----
        internal void Start()
        {
            _thread = new Thread(WorkerLoop)
            {
                IsBackground = true,
                Name = "Voicemeeter Remote (WigiDash mute widget)"
            };
            _thread.Start();
        }

        internal void Stop()
        {
            _stopRequested = true;
            _wake.Set();
            Thread t = _thread;
            if (t != null && t != Thread.CurrentThread)
            {
                // The worker logs out before it exits.
                t.Join(1000);
            }
        }

        // ---- Worker ----
        private void WorkerLoop()
        {
            long notRunningSince = 0;

            lock (ApiLifetimeGate)
            try
            {
                while (!_stopRequested)
                {
                    // 1. Load the DLL.
                    if (!_api.IsLoaded)
                    {
                        if (!_api.TryLoad(out string loadError))
                        {
                            SetConnection(ConnectionState.NotInstalled, loadError);
                            DropPendingToggles();
                            Sleep(RetryLoadMs);
                            continue;
                        }
                    }

                    // 2. Log in.
                    if (!_loggedIn)
                    {
                        int rep = SafeCall(() => _api.Login());
                        if (rep == VoicemeeterRemote.LoginUnexpected)
                        {
                            // Somebody in this process is already logged in. Reset and try again.
                            SafeCall(() => _api.Logout());
                            rep = SafeCall(() => _api.Login());
                        }

                        if (rep < 0)
                        {
                            SetConnection(ConnectionState.NotRunning, "VBVMR_Login returned " + rep + ".");
                            DropPendingToggles();
                            Sleep(RetryLoadMs);
                            continue;
                        }

                        _loggedIn = true;
                        notRunningSince = 0;
                        lock (_stateGate) _watchListChanged = true;
                    }

                    // 3. Poll the dirty flags (this also refreshes the API's parameter cache).
                    int paramDirty = SafeCall(() => _api.IsParametersDirty());
                    int buttonDirty = _api.HasMacroButtonApi ? SafeCall(() => _api.MacroButtonIsDirty()) : 0;

                    if (paramDirty < 0)
                    {
                        // -2: no server (Voicemeeter is not running). -1: unexpected error.
                        SetConnection(ConnectionState.NotRunning,
                            paramDirty == VoicemeeterRemote.NoServer ? null : "VBVMR_IsParametersDirty returned " + paramDirty + ".");
                        DropPendingToggles();

                        long now = Stopwatch.GetTimestamp();
                        if (notRunningSince == 0) notRunningSince = now;
                        if (ElapsedMs(notRunningSince, now) > ReloginAfterMs)
                        {
                            // Log out and in again, so a newly started Voicemeeter is found for sure.
                            SafeCall(() => _api.Logout());
                            _loggedIn = false;
                            notRunningSince = 0;
                        }
                        Sleep(NotRunningPollMs);
                        continue;
                    }

                    notRunningSince = 0;
                    bool changed = false;
                    bool forceRefresh = false;

                    if (Connection != ConnectionState.Connected)
                    {
                        SetConnection(ConnectionState.Connected, null, raise: false);
                        changed = true;
                        forceRefresh = true;
                    }

                    lock (_stateGate)
                    {
                        if (_watchListChanged)
                        {
                            _watchListChanged = false;
                            forceRefresh = true;
                        }
                    }

                    // 4. Apply queued toggles.
                    while (_toggleRequests.TryDequeue(out TargetKey key))
                    {
                        if (ApplyToggle(key)) changed = true;
                    }

                    // 5. Read values when something changed (or a hold time ended).
                    if (paramDirty > 0 || buttonDirty != 0 || forceRefresh || HoldExpired())
                    {
                        if (RefreshAll()) changed = true;
                    }

                    if (changed) RaiseStateChanged();

                    Sleep(PollIntervalMs);
                }
            }
            finally
            {
                if (_loggedIn)
                {
                    SafeCall(() => _api.Logout());
                    _loggedIn = false;
                }
            }
        }

        /// <summary>Read the current value and write the opposite value. Worker thread only.</summary>
        private bool ApplyToggle(TargetKey key)
        {
            TargetStatus current = GetStatus(key);
            bool on;

            if (current.Known)
            {
                on = current.On; // includes an optimistic value from a previous fast tap
            }
            else if (!TryRead(key, out on, out bool valid) || !valid)
            {
                return false;
            }

            bool target = !on;
            int rep;
            if (key.Kind == TargetKind.Strip)
            {
                rep = SafeCall(() => _api.SetParameterFloat(key.ParameterName, target ? 1f : 0f));
            }
            else
            {
                // DEFAULT mode = PUSH (1.0) / RELEASE (0.0). For a "2 Position" Macro Button this
                // sets the button ON or OFF and runs its "Request for Button ON/OFF" script.
                rep = SafeCall(() => _api.MacroButtonSetStatus(key.Index, target ? 1f : 0f, VoicemeeterRemote.MacroButtonModeDefault));
            }

            if (rep != VoicemeeterRemote.ResultOk)
            {
                lock (_stateGate) _lastError = "Toggle of " + key + " failed (code " + rep + ").";
                return false;
            }

            // Show the new value at once; confirm it with a real read after a short hold.
            SetStatus(key, new TargetStatus(true, true, target));
            long now = Stopwatch.GetTimestamp();
            _holdUntil[key] = now + Stopwatch.Frequency * OptimisticHoldMs / 1000;
            _recheckAt[key] = now + Stopwatch.Frequency * RecheckAfterMs / 1000;
            return true;
        }

        /// <summary>True when a hold time or a recheck time has ended (then all targets are read again).</summary>
        private bool HoldExpired()
        {
            long now = Stopwatch.GetTimestamp();
            bool a = RemoveExpired(_holdUntil, now);
            bool b = RemoveExpired(_recheckAt, now);
            return a || b;
        }

        private static bool RemoveExpired(Dictionary<TargetKey, long> timers, long now)
        {
            if (timers.Count == 0) return false;
            List<TargetKey> done = null;
            foreach (KeyValuePair<TargetKey, long> kv in timers)
            {
                if (now >= kv.Value) (done ??= new List<TargetKey>()).Add(kv.Key);
            }
            if (done == null) return false;
            foreach (TargetKey k in done) timers.Remove(k);
            return true;
        }

        /// <summary>Read every watched target. Returns true if a value changed. Worker thread only.</summary>
        private bool RefreshAll()
        {
            TargetKey[] keys;
            lock (_stateGate)
            {
                keys = new TargetKey[_watchCounts.Count];
                _watchCounts.Keys.CopyTo(keys, 0);
            }

            long now = Stopwatch.GetTimestamp();
            bool changed = false;
            foreach (TargetKey key in keys)
            {
                // During the hold time after a toggle, Voicemeeter can still report the old value.
                if (_holdUntil.TryGetValue(key, out long until) && now < until) continue;

                TargetStatus next;
                if (TryRead(key, out bool on, out bool valid))
                    next = new TargetStatus(true, valid, on);
                else
                    continue; // transient error: keep the last value

                TargetStatus prev = GetStatus(key);
                if (!prev.Known || prev.Valid != next.Valid || prev.On != next.On)
                {
                    SetStatus(key, next);
                    changed = true;
                }
            }
            return changed;
        }

        /// <summary>Read one target. Worker thread only.</summary>
        private bool TryRead(TargetKey key, out bool on, out bool valid)
        {
            on = false;
            valid = true;
            float value = 0f;
            int rep;

            if (key.Kind == TargetKind.Strip)
            {
                rep = SafeCall(() => _api.GetParameterFloat(key.ParameterName, out value));
            }
            else
            {
                if (!_api.HasMacroButtonApi)
                {
                    valid = false;
                    return true;
                }
                rep = SafeCall(() => _api.MacroButtonGetStatus(key.Index, out value, VoicemeeterRemote.MacroButtonModeDefault));
            }

            if (rep == VoicemeeterRemote.UnknownParameter)
            {
                valid = false;
                return true;
            }
            if (rep != VoicemeeterRemote.ResultOk) return false;

            on = value >= 0.5f;
            return true;
        }

        // ---- Helpers ----
        private void SetStatus(TargetKey key, TargetStatus status)
        {
            lock (_stateGate)
            {
                // Only keep values for targets that some widget still watches.
                if (_watchCounts.ContainsKey(key)) _status[key] = status;
            }
        }

        private void SetConnection(ConnectionState state, string error, bool raise = true)
        {
            bool changed;
            lock (_stateGate)
            {
                changed = _connection != state || (error != null && error != _lastError);
                _connection = state;
                if (error != null || state == ConnectionState.Connected) _lastError = error;
                if (state != ConnectionState.Connected)
                {
                    // Values are not trusted while disconnected; read them again on reconnect.
                    _status.Clear();
                }
            }
            if (state != ConnectionState.Connected)
            {
                _holdUntil.Clear();
                _recheckAt.Clear();
            }
            if (changed && raise) RaiseStateChanged();
        }

        private void DropPendingToggles()
        {
            while (_toggleRequests.TryDequeue(out _)) { }
        }

        private void RaiseStateChanged()
        {
            Action handlers = StateChanged;
            if (handlers == null) return;
            foreach (Action h in handlers.GetInvocationList())
            {
                try { h(); }
                catch { /* A widget error must not stop the worker. */ }
            }
        }

        private void Sleep(int ms)
        {
            if (_stopRequested) return;
            _wake.WaitOne(ms);
        }

        private int SafeCall(Func<int> call)
        {
            try
            {
                return call();
            }
            catch (Exception ex)
            {
                lock (_stateGate) _lastError = ex.GetType().Name + ": " + ex.Message;
                return -1;
            }
        }

        private static long ElapsedMs(long from, long to) => (to - from) * 1000 / Stopwatch.Frequency;
    }
}
