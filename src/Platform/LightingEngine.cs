using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using KeyboardMapper.Core.Model;
using KeyboardMapper.Core.Storage;
using Microsoft.Win32;

namespace KeyboardMapper.Platform
{
    /// <summary>Layout names and codes that depend on the Windows keyboard layout.</summary>
    public static class KeyboardInfo
    {
        /// <summary>The key code (see <see cref="Signal.Key"/>) the key with this HID usage sends on the current layout; 0 when unknown.</summary>
        public static int CodeForUsage(int usage)
        {
            var key = KeyCatalog.ByUsage(usage);
            if (key == null) return 0;
            if (key.FixedCode != 0) return key.FixedCode;
            int vk = (int)NativeMethods.MapVirtualKey((uint)key.Scan, 1 /* scan code → virtual key */);
            return vk > 0 && vk < 0xFF ? vk : 0;
        }

        /// <summary>What is printed on the key on the current layout (falls back to the US legend).</summary>
        public static string LabelForUsage(int usage)
        {
            var key = KeyCatalog.ByUsage(usage);
            if (key == null) return "?";
            if (key.FixedCode != 0) return key.Label;
            int vk = CodeForUsage(usage);
            uint ch = vk == 0 ? 0 : NativeMethods.MapVirtualKey((uint)vk, 2 /* virtual key → character */) & 0x7FFF;
            return ch > 32 ? char.ToUpperInvariant((char)ch).ToString() : key.Label;
        }

        /// <summary>True when Windows' own Dynamic Lighting is switched on; it then also wants to drive the lights.</summary>
        public static bool WindowsDynamicLightingOn
        {
            get
            {
                try
                {
                    using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Lighting"))
                        return key?.GetValue("AmbientLightingEnabled") is int value && value != 0;
                }
                catch { return false; }
            }
        }

        /// <summary>
        /// True when Windows Dynamic Lighting drives the lights of this particular keyboard: it is switched on as a whole
        /// and not switched off for the device (Settings › Personalisation › Dynamic Lighting lists every device).
        /// </summary>
        public static bool WindowsDynamicLightingOnFor(string lightingPath)
        {
            if (!WindowsDynamicLightingOn) return false;
            try
            {
                if (string.IsNullOrEmpty(lightingPath)) return true;
                string name = lightingPath.StartsWith(@"\\?\") ? lightingPath.Substring(4) : lightingPath;
                using (var devices = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Lighting\Devices"))
                {
                    if (devices == null) return true;
                    foreach (var sub in devices.GetSubKeyNames())
                    {
                        if (!string.Equals(sub, name, StringComparison.OrdinalIgnoreCase)) continue;
                        using (var key = devices.OpenSubKey(sub))
                            return !(key?.GetValue("AmbientLightingEnabled") is int value) || value != 0;
                    }
                }
                return true;
            }
            catch { return true; }
        }
    }

    /// <summary>What the UI needs to know about the lights of one keyboard.</summary>
    public sealed class LightingInfo
    {
        public IReadOnlyList<Lamp> Lamps { get; internal set; } = new List<Lamp>();
        public int Width { get; internal set; }
        public int Height { get; internal set; }
        /// <summary>Why the lights cannot be used; null when they can.</summary>
        public string Error { get; internal set; }
        public string Summary { get; internal set; }
        /// <summary>The app is driving the lights right now.</summary>
        public bool Active { get; internal set; }
    }

    /// <summary>
    /// Drives per-key lighting on its own thread: opens the lighting channel of every keyboard that has one and,
    /// for keyboards the user switched on, renders the chosen effect about 30 times a second. Lights are handed
    /// back to the keyboard when an effect is switched off and when the app exits. Nothing is stored in the keyboard.
    /// </summary>
    public sealed class LightingEngine : IDisposable
    {
        private sealed class Entry
        {
            public string Key, Path, Error, LoggedError;
            public long FailedMs, ControlMs, SharedCheckMs = -100000;
            public bool Shared;
            public LampArrayDevice Device;
            public LightingConfig Config = new LightingConfig();
            public List<LampPoint> Points = new List<LampPoint>();
            public Dictionary<int, int> LampByCode = new Dictionary<int, int>();
            public List<LampHit> Hits = new List<LampHit>();
            public List<SequencePlay> Triggered = new List<SequencePlay>();
            public List<SequencePlay> Plays = new List<SequencePlay>();
            public SequencePlay Audition;
            public Rgb[] Frame = new Rgb[0], Sent;
            public long LastSendMs = -100000;
            public int PlayCount;
            public bool Dirty = true;
        }

        private const int RetryMs = 3000, RenewControlMs = 1500;
        private readonly object _gate = new object();
        private readonly Dictionary<string, Entry> _entries = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private readonly AutoResetEvent _wake = new AutoResetEvent(false);
        private Thread _thread;
        private volatile bool _disposed, _enabled = true;
        private double _lastKeySeconds;

        /// <summary>A keyboard's lighting information became available or changed. Raised on the lighting thread.</summary>
        public event Action Changed;

        public void Start()
        {
            if (_thread != null) return;
            _thread = new Thread(Run) { IsBackground = true, Name = "keyboard-mapper lighting", Priority = ThreadPriority.BelowNormal };
            _thread.Start();
        }

        /// <summary>Master switch. When false every keyboard keeps its own lighting.</summary>
        public bool Enabled
        {
            get { return _enabled; }
            set { _enabled = value; _wake.Set(); }
        }

        /// <summary>Tells the engine which keyboards are connected and how each should be lit.</summary>
        public void SetDevices(IEnumerable<KeyboardDevice> devices, Func<KeyboardDevice, LightingConfig> configFor)
        {
            lock (_gate)
            {
                var present = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var d in devices.Where(d => d.HasLighting))
                {
                    present.Add(d.Key);
                    Entry e;
                    if (!_entries.TryGetValue(d.Key, out e) || !string.Equals(e.Path, d.LightingPath, StringComparison.OrdinalIgnoreCase))
                    {
                        if (e != null) Close(e);
                        _entries[d.Key] = e = new Entry { Key = d.Key, Path = d.LightingPath };
                    }
                    e.Config = (configFor(d) ?? new LightingConfig()).Clone();
                    e.Triggered.Clear();
                    e.Dirty = true;
                }
                foreach (var gone in _entries.Keys.Where(k => !present.Contains(k)).ToList())
                {
                    Close(_entries[gone]);
                    _entries.Remove(gone);
                }
            }
            _wake.Set();
        }

        /// <summary>Changes how one keyboard is lit, effective on the next frame.</summary>
        public void SetConfig(string deviceKey, LightingConfig config)
        {
            lock (_gate)
            {
                Entry e;
                if (deviceKey == null || !_entries.TryGetValue(deviceKey, out e)) return;
                e.Config = config.Clone();
                e.Triggered.Clear(); // they point into the previous copy
                e.Dirty = true;
            }
            _wake.Set();
        }

        public LightingInfo GetInfo(string deviceKey)
        {
            lock (_gate)
            {
                Entry e;
                if (deviceKey == null || !_entries.TryGetValue(deviceKey, out e)) return null;
                if (e.Device == null) return new LightingInfo { Error = e.Error ?? "Reading the lights of this keyboard…" };
                return new LightingInfo
                {
                    Lamps = e.Device.Lamps, Width = e.Device.Width, Height = e.Device.Height, Summary = e.Device.Describe(),
                    Active = e.Device.IsControlling
                };
            }
        }

        /// <summary>The colours shown right now (or that would be shown), one per lamp, for the on-screen preview.</summary>
        public Rgb[] Preview(string deviceKey, LightingConfig config)
        {
            lock (_gate)
            {
                Entry e;
                if (deviceKey == null || !_entries.TryGetValue(deviceKey, out e) || e.Device == null) return null;
                var frame = new Rgb[e.Points.Count];
                double now = _clock.Elapsed.TotalSeconds;
                var plays = new List<SequencePlay>();
                BuildPlays(e, config ?? e.Config, now, plays);
                LightingRenderer.Render(config ?? e.Config, e.Points, now, e.Hits, plays, frame);
                return frame;
            }
        }

        /// <summary>
        /// Shows one sequence instead of what the rules would play, for editing: running from <paramref name="position"/>
        /// or standing still there. Pass null to go back to the rules.
        /// </summary>
        public void SetAudition(string deviceKey, LightSequence sequence, double position, bool playing)
        {
            lock (_gate)
            {
                Entry e;
                if (deviceKey == null || !_entries.TryGetValue(deviceKey, out e)) return;
                if (sequence == null) e.Audition = default(SequencePlay);
                else if (playing) e.Audition = new SequencePlay(sequence.Clone(), _clock.Elapsed.TotalSeconds - Math.Max(0, position), false);
                else e.Audition = SequencePlay.Frozen(sequence.Clone(), position);
                e.Dirty = true;
            }
            _wake.Set();
        }

        /// <summary>Where the sequence being edited is right now, in seconds; negative when none is shown.</summary>
        public double AuditionPosition(string deviceKey)
        {
            lock (_gate)
            {
                Entry e;
                if (deviceKey == null || !_entries.TryGetValue(deviceKey, out e)) return -1;
                return e.Audition.Position(_clock.Elapsed.TotalSeconds);
            }
        }

        private static bool LockOn(RuleTrigger trigger)
        {
            int vk = trigger == RuleTrigger.CapsLock ? 0x14 : trigger == RuleTrigger.NumLock ? 0x90 : 0x91;
            return (NativeMethods.GetKeyState(vk) & 1) != 0;
        }

        /// <summary>Works out which sequences run right now. Call with the gate held.</summary>
        private void BuildPlays(Entry e, LightingConfig config, double now, List<SequencePlay> plays)
        {
            plays.Clear();
            if (e.Audition.Sequence != null) { plays.Add(e.Audition); return; }
            for (int i = e.Triggered.Count - 1; i >= 0; i--) // the newest press on top
                if (e.Triggered[i].Position(now) >= 0) plays.Add(e.Triggered[i]);
            foreach (var rule in config.Rules)
            {
                if (rule.Trigger == RuleTrigger.KeyPressed) continue;
                var sequence = config.FindSequence(rule.SequenceId);
                if (sequence == null) continue;
                double started = 0;
                if (rule.Trigger == RuleTrigger.Idle)
                {
                    started = _lastKeySeconds + rule.Seconds;
                    if (now < started) continue;
                }
                else if (rule.Trigger != RuleTrigger.Always && !LockOn(rule.Trigger)) continue;
                plays.Add(new SequencePlay(sequence, started, false));
            }
        }

        /// <summary>A key of a keyboard went down; feeds the reactive layer and the rules. Safe to call from any thread.</summary>
        public void SignalPressed(string deviceKey, Signal signal)
        {
            if (signal == null) return;
            bool wake = false;
            lock (_gate)
            {
                double now = _clock.Elapsed.TotalSeconds;
                // Sequences that wait for a pause in typing stop on every keyboard.
                bool wasIdle = _entries.Values.Any(x => x.Config.Rules.Any(r => r.Trigger == RuleTrigger.Idle && now - _lastKeySeconds >= r.Seconds));
                _lastKeySeconds = now;
                wake = wasIdle;
                Entry e;
                if (deviceKey != null && _entries.TryGetValue(deviceKey, out e))
                {
                    string id = signal.Id;
                    foreach (var rule in e.Config.Rules)
                    {
                        if (rule.Trigger != RuleTrigger.KeyPressed || rule.Key != id) continue;
                        var sequence = e.Config.FindSequence(rule.SequenceId);
                        if (sequence == null) continue;
                        e.Triggered.RemoveAll(p => p.Sequence == sequence); // pressing again starts it over
                        if (e.Triggered.Count > 32) e.Triggered.RemoveRange(0, 16);
                        e.Triggered.Add(new SequencePlay(sequence, now, true));
                        wake = true;
                    }
                }
            }
            if (wake) _wake.Set();
            if (signal.Kind == SignalKind.Key) KeyPressed(deviceKey, signal.Code);
        }

        /// <summary>A key went down on a keyboard; feeds the reactive layer. Safe to call from any thread.</summary>
        public void KeyPressed(string deviceKey, int code)
        {
            lock (_gate)
            {
                Entry e;
                int lamp;
                if (deviceKey == null || !_entries.TryGetValue(deviceKey, out e) || e.Config.Reactive == ReactiveMode.None) return;
                if (!e.LampByCode.TryGetValue(code, out lamp)) return;
                if (e.Hits.Count > 64) e.Hits.RemoveRange(0, 32);
                e.Hits.Add(new LampHit { Lamp = lamp, Time = _clock.Elapsed.TotalSeconds });
            }
            _wake.Set();
        }

        private static void Close(Entry e)
        {
            try { e.Device?.Dispose(); } catch { }
            e.Device = null;
        }

        private void Run()
        {
            while (!_disposed)
            {
                int wait = 1000;
                bool changed = false;
                try
                {
                    List<Entry> entries;
                    lock (_gate) entries = _entries.Values.ToList();
                    foreach (var e in entries)
                    {
                        // A keyboard that was unplugged and plugged back in, or was busy, gets another try after a while.
                        if (e.Device == null && e.Error != null && _clock.ElapsedMilliseconds - e.FailedMs >= RetryMs) e.Error = null;
                        if (e.Device == null && e.Error == null) changed |= Open(e);
                        if (e.Device == null) continue;
                        int next = Step(e, ref changed);
                        if (next < wait) wait = next;
                    }
                }
                catch (Exception ex) { Log.Error("Lighting loop", ex); }
                if (changed) Changed?.Invoke();
                _wake.WaitOne(wait);
            }

            lock (_gate)
            {
                foreach (var e in _entries.Values) Close(e);
                _entries.Clear();
            }
        }

        private bool Open(Entry e)
        {
            string error;
            var device = LampArrayDevice.Open(e.Path, out error); // slow: asks the keyboard about every lamp
            lock (_gate)
            {
                if (device == null)
                {
                    e.Error = error ?? "The lighting channel could not be opened.";
                    e.FailedMs = _clock.ElapsedMilliseconds;
                    if (e.Error != e.LoggedError) Log.Write("Lighting unavailable for " + e.Key + ": " + e.Error);
                    e.LoggedError = e.Error;
                    return true;
                }
                e.Device = device;
                if (device.UseVendorPath(e.Key)) Log.Write("Lighting of " + e.Key + " uses the keyboard maker's own command.");
                if (e.LoggedError != null) Log.Write("Lighting works again for " + e.Key + ".");
                e.LoggedError = null;
                double width = Math.Max(1, device.Width);
                e.Points = device.Lamps.Select(l => new LampPoint(l.X / width, l.Y / width)).ToList();
                e.LampByCode = new Dictionary<int, int>();
                foreach (var lamp in device.Lamps.Where(l => l.KeyUsage != 0))
                {
                    int code = KeyboardInfo.CodeForUsage(lamp.KeyUsage);
                    if (code != 0 && !e.LampByCode.ContainsKey(code)) e.LampByCode[code] = lamp.Index;
                }
                e.Frame = new Rgb[device.Lamps.Count];
                e.Dirty = true;
            }
            return true;
        }

        /// <summary>Renders and sends one frame if needed. Returns how many milliseconds may pass before the next look.</summary>
        private int Step(Entry e, ref bool changed)
        {
            LightingConfig config;
            bool dirty, hitsActive;
            double now = _clock.Elapsed.TotalSeconds;
            lock (_gate)
            {
                config = e.Config;
                dirty = e.Dirty;
                e.Dirty = false;
                e.Hits.RemoveAll(h => now - h.Time > LightingRenderer.RippleSeconds);
                hitsActive = e.Hits.Count > 0 && config.Reactive != ReactiveMode.None;
                e.Triggered.RemoveAll(p => p.Position(now) < 0);
                BuildPlays(e, config, now, e.Plays);
            }
            // Lock keys and pauses in typing are looked at a few times a second while a rule waits for them.
            bool watching = config.Rules.Any(r => r.Trigger != RuleTrigger.Always && r.Trigger != RuleTrigger.KeyPressed);

            bool want = _enabled && config.Enabled;
            if (!want)
            {
                if (e.Device.IsControlling) { e.Device.EndControl(); e.Sent = null; changed = true; }
                return 1000;
            }
            if (!e.Device.IsControlling)
            {
                if (!e.Device.BeginControl()) { Fail(e, "The keyboard refused to hand over its lights."); changed = true; return 1000; }
                changed = true;
                dirty = true;
            }

            int interval = Math.Max(33, (e.Device.MinUpdateIntervalMicroseconds + 999) / 1000);
            long nowMs = _clock.ElapsedMilliseconds;
            bool playing = e.Plays.Count > 0 && !(e.Plays.Count == 1 && e.Plays[0].FrozenAt >= 0);
            bool animated = LightingRenderer.IsAnimated(config) || hitsActive || playing;
            // The last picture of a sequence that just ended has to be wiped once.
            if (e.Plays.Count != e.PlayCount) { dirty = true; e.PlayCount = e.Plays.Count; }
            // A still picture is repeated now and then, in case something else changed the lights meanwhile; much more
            // often while Windows Dynamic Lighting also writes to this keyboard, so its colour does not stay.
            if (nowMs - e.SharedCheckMs > 5000)
            {
                e.Shared = KeyboardInfo.WindowsDynamicLightingOnFor(e.Path);
                e.SharedCheckMs = nowMs;
            }
            int still = e.Shared ? 250 : watching ? 150 : 1500;
            if (!dirty && !animated && nowMs - e.LastSendMs < still) return (int)Math.Max(1, still - (nowMs - e.LastSendMs));
            if (nowMs - e.LastSendMs < interval)
            {
                if (dirty) lock (_gate) e.Dirty = true;
                return (int)Math.Max(1, interval - (nowMs - e.LastSendMs));
            }

            // Something else (Windows Dynamic Lighting, a mode change of the keyboard) may have handed the lights back to
            // the keyboard's own effect; saying "host controls the lights" again costs one small report.
            if (nowMs - e.ControlMs >= RenewControlMs)
            {
                e.Device.RenewControl();
                e.ControlMs = nowMs;
            }
            lock (_gate) LightingRenderer.Render(config, e.Points, now, e.Hits, e.Plays, e.Frame);
            if (!e.Device.SetColors(e.Frame)) { Fail(e, "The keyboard stopped answering lighting commands."); changed = true; return 1000; }
            e.LastSendMs = _clock.ElapsedMilliseconds;
            return animated ? interval : still;
        }

        private void Fail(Entry e, string error)
        {
            if (error != e.LoggedError) Log.Write("Lighting stopped for " + e.Key + ": " + error);
            lock (_gate)
            {
                Close(e);
                e.Error = error;
                e.LoggedError = error;
                e.FailedMs = _clock.ElapsedMilliseconds;
                e.Sent = null;
            }
        }

        /// <summary>Tries again on keyboards whose lighting failed earlier.</summary>
        public void Retry()
        {
            lock (_gate) foreach (var e in _entries.Values.Where(e => e.Device == null)) e.Error = null;
            _wake.Set();
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _wake.Set();
            if (_thread != null && _thread.IsAlive) _thread.Join(3000);
        }
    }
}
