using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using MouseDetector.Core.Model;
using MouseDetector.Core.Storage;

namespace MouseDetector.Platform
{
    public sealed class InputEvent
    {
        public string DeviceKey { get; internal set; }
        public Signal Signal { get; internal set; }
        public bool Down { get; internal set; }
    }

    /// <summary>
    /// Watches every mouse and applies button mappings.
    ///
    /// Two Windows mechanisms are combined, because neither is enough alone:
    ///  • Raw Input says WHICH device sent a button, but cannot stop it from reaching applications.
    ///  • Low-level hooks can stop or replace a button, but do not say which device it came from.
    /// A button that has a mapping on some mouse is held back in the hook until Raw Input reports the device
    /// (about a millisecond). It is then replaced by the mapped action, or sent on unchanged when it came from
    /// a device that has no mapping for it. Buttons without any mapping are never touched.
    ///
    /// Everything runs on one dedicated thread with its own message loop, so a busy UI can never delay input.
    /// </summary>
    public sealed class InputEngine : IDisposable
    {
        private const int MsgRefresh = NativeMethods.WM_APP + 1;
        private const int MsgQuit = NativeMethods.WM_APP + 2;
        private static readonly UIntPtr TimerPending = (UIntPtr)1, TimerDevices = (UIntPtr)2;
        private const int PendingTimeoutMs = 40, RecentRawMs = 150;
        public const string InjectedTestDevice = "TEST_INJECTED";

        private sealed class MappingTable
        {
            public static readonly MappingTable Empty = new MappingTable(new Dictionary<string, Dictionary<string, ButtonAction>>());
            public readonly Dictionary<string, Dictionary<string, ButtonAction>> ByDevice;
            public readonly HashSet<string> Signals = new HashSet<string>(StringComparer.Ordinal);

            public MappingTable(Dictionary<string, Dictionary<string, ButtonAction>> byDevice)
            {
                ByDevice = byDevice;
                foreach (var map in byDevice.Values)
                    foreach (var id in map.Keys) Signals.Add(id);
            }

            public ButtonAction Lookup(string deviceKey, string signalId)
            {
                Dictionary<string, ButtonAction> map;
                ButtonAction action;
                return deviceKey != null && ByDevice.TryGetValue(deviceKey, out map) && map.TryGetValue(signalId, out action) ? action : null;
            }

            public string OnlyDeviceFor(string signalId)
            {
                string found = null;
                foreach (var pair in ByDevice)
                {
                    if (!pair.Value.ContainsKey(signalId)) continue;
                    if (found != null) return null;
                    found = pair.Key;
                }
                return found;
            }
        }

        private struct Replay
        {
            public bool IsKey;
            public uint Flags, Data;
            public int Vk;
            public ushort Scan;
            public bool Extended;

            public void Send()
            {
                if (IsKey) InputSender.Key(Vk, Scan, Extended, Flags == 0);
                else InputSender.Mouse(Flags, Data);
            }
        }

        private enum Mode { None, Pending, Mapped, Passed }

        private sealed class SignalState
        {
            public Mode Mode;
            public ButtonAction Action;
        }

        private sealed class PendingEvent
        {
            public string Id;
            public bool Momentary, UpSeen;
            public Replay Down, Up;
            public int Tick;
        }

        private struct RecentRaw
        {
            public string Id, DeviceKey;
            public int Tick;
        }

        private sealed class EngineWindow : NativeWindow
        {
            private readonly InputEngine _engine;
            public EngineWindow(InputEngine engine)
            {
                _engine = engine;
                CreateHandle(new CreateParams { Parent = new IntPtr(-3) /* HWND_MESSAGE */ });
            }

            protected override void WndProc(ref Message m)
            {
                try { _engine.OnMessage(ref m); }
                catch (Exception ex) { Log.Error("Input engine message", ex); }
                base.WndProc(ref m);
            }
        }

        private static readonly string[] ButtonIds = { null, "mouse:1", "mouse:2", "mouse:3", "mouse:4", "mouse:5" };
        private static readonly string[] WheelIds = { null, "wheel:1", "wheel:2", "wheel:3", "wheel:4" };
        private static readonly string[] KeyIds = Enumerable.Range(0, 256).Select(i => "key:" + i.ToString("X2")).ToArray();

        private readonly bool _acceptInjected = Environment.GetEnvironmentVariable("MOUSE_DETECTOR_TEST_INJECTED") == "1";
        private readonly ManualResetEventSlim _ready = new ManualResetEventSlim();
        private readonly Dictionary<IntPtr, string> _handleKeys = new Dictionary<IntPtr, string>();
        private readonly Dictionary<string, SignalState> _states = new Dictionary<string, SignalState>(StringComparer.Ordinal);
        private readonly List<PendingEvent> _pending = new List<PendingEvent>();
        private readonly List<RecentRaw> _recentRaw = new List<RecentRaw>();
        private readonly Dictionary<IntPtr, ButtonAction> _activeHid = new Dictionary<IntPtr, ButtonAction>();
        private readonly HashSet<uint> _registeredUsages = new HashSet<uint>();
        private Thread _thread;
        private EngineWindow _window;
        private NativeMethods.HookProc _mouseProc, _keyProc;
        private IntPtr _mouseHook, _keyHook, _buffer;
        private int _bufferSize;
        private bool _timerRunning, _swallowHotkeyUp;
        private volatile MappingTable _table = MappingTable.Empty;
        private volatile List<MouseDevice> _devices = new List<MouseDevice>();
        private volatile HashSet<string> _mouseKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private volatile bool _learnMode, _paused, _fallback, _disposed;
        private volatile string _lastActiveKey;
        private volatile int _lastActiveTick;
        private int _hookFirst, _rawFirst, _timeouts, _fallbackTick;
        private string _fallbackId;

        /// <summary>A button or wheel event from a real device. Raised on the engine thread: return quickly.</summary>
        public event Action<InputEvent> Input;
        public event Action DevicesChanged;
        public event Action PausedChanged;

        public IReadOnlyList<MouseDevice> Devices => _devices;

        /// <summary>While true nothing is remapped, so "Map mouse" sees what the buttons really send.</summary>
        public bool LearnMode { get { return _learnMode; } set { _learnMode = value; } }

        /// <summary>Temporarily stops all remapping (also toggled with Ctrl + Alt + Shift + F12).</summary>
        public bool Paused
        {
            get { return _paused; }
            set
            {
                if (_paused == value) return;
                _paused = value;
                PausedChanged?.Invoke();
            }
        }

        public bool HooksInstalled => _mouseHook != IntPtr.Zero && _keyHook != IntPtr.Zero;

        /// <summary>Key of the mouse that last moved or clicked, and how long ago.</summary>
        public string LastActiveDevice => _lastActiveKey;
        public int LastActiveAgeMs => _lastActiveKey == null ? int.MaxValue : unchecked(Environment.TickCount - _lastActiveTick);

        public string DescribeCorrelation()
        {
            if (_fallback) return "Fallback: Windows did not report the device for held-back buttons; the most recently used mouse decides. (" + _timeouts + " timed out)";
            if (_hookFirst == 0 && _rawFirst == 0) return "No mapped button pressed yet.";
            return "Device matched for " + (_hookFirst + _rawFirst) + " press(es) (" + _hookFirst + " held back briefly, " + _rawFirst + " instant), " + _timeouts + " timed out.";
        }

        public void SetMappings(Dictionary<string, Dictionary<string, ButtonAction>> byDevice) =>
            _table = byDevice == null || byDevice.Count == 0 ? MappingTable.Empty : new MappingTable(byDevice);

        public void Start()
        {
            if (_thread != null) return;
            _thread = new Thread(Run) { IsBackground = true, Name = "mouse-detector input" };
            _thread.SetApartmentState(ApartmentState.STA);
            _thread.Start();
            _ready.Wait(5000);
        }

        /// <summary>Detects devices again (asynchronously; <see cref="DevicesChanged"/> follows).</summary>
        public void Refresh()
        {
            var w = _window;
            if (w != null) NativeMethods.PostMessage(w.Handle, MsgRefresh, IntPtr.Zero, IntPtr.Zero);
        }

        private void Run()
        {
            try
            {
                _bufferSize = 1024;
                _buffer = Marshal.AllocHGlobal(_bufferSize);
                _window = new EngineWindow(this);
                RefreshDevices();
                _mouseProc = MouseHook;
                _keyProc = KeyboardHook;
                var module = NativeMethods.GetModuleHandle(null);
                _mouseHook = NativeMethods.SetWindowsHookEx(NativeMethods.WH_MOUSE_LL, _mouseProc, module, 0);
                _keyHook = NativeMethods.SetWindowsHookEx(NativeMethods.WH_KEYBOARD_LL, _keyProc, module, 0);
                if (!HooksInstalled) Log.Write("Low-level hooks could not be installed (error " + Marshal.GetLastWin32Error() + "); remapping is unavailable.");
            }
            catch (Exception ex) { Log.Error("Starting input engine", ex); }
            finally { _ready.Set(); }

            try { Application.Run(); }
            catch (Exception ex) { Log.Error("Input engine loop", ex); }
            finally
            {
                if (_acceptInjected) Log.Write("Test mode summary: " + DescribeCorrelation());
                ReleaseEverything();
                if (_mouseHook != IntPtr.Zero) NativeMethods.UnhookWindowsHookEx(_mouseHook);
                if (_keyHook != IntPtr.Zero) NativeMethods.UnhookWindowsHookEx(_keyHook);
                _mouseHook = _keyHook = IntPtr.Zero;
                try { _window?.DestroyHandle(); } catch { }
                if (_buffer != IntPtr.Zero) Marshal.FreeHGlobal(_buffer);
                _buffer = IntPtr.Zero;
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            var w = _window;
            if (w != null && _thread != null && _thread.IsAlive)
            {
                NativeMethods.PostMessage(w.Handle, MsgQuit, IntPtr.Zero, IntPtr.Zero);
                _thread.Join(2000);
            }
        }

        // ───────────────────────── devices ─────────────────────────

        private void RefreshDevices()
        {
            List<MouseDevice> devices;
            try { devices = DeviceEnumerator.Enumerate(); }
            catch (Exception ex)
            {
                Log.Error("Enumerating devices", ex);
                devices = new List<MouseDevice>();
            }
            _handleKeys.Clear();
            foreach (var d in devices)
                foreach (var itf in d.Interfaces) _handleKeys[itf.Handle] = d.Key;
            _mouseKeys = new HashSet<string>(devices.Select(d => d.Key), StringComparer.OrdinalIgnoreCase);
            _devices = devices;
            RegisterRawInput(devices);
            DevicesChanged?.Invoke();
        }

        private void RegisterRawInput(List<MouseDevice> devices)
        {
            var wanted = new List<uint> { 0x00010002, 0x00010006 };
            foreach (var itf in devices.SelectMany(d => d.Interfaces).Where(i => i.Kind == InterfaceKind.Hid))
            {
                // Touchpads and pens flood with reports and are not buttons.
                if (itf.UsagePage == 0x0D || itf.UsagePage == 0 || itf.Usage == 0 || (itf.UsagePage == 1 && (itf.Usage == 2 || itf.Usage == 6))) continue;
                wanted.Add((uint)(itf.UsagePage << 16 | itf.Usage));
            }
            var fresh = wanted.Distinct().Where(u => !_registeredUsages.Contains(u)).ToList();
            if (fresh.Count == 0) return;

            Func<uint, NativeMethods.RAWINPUTDEVICE> make = u => new NativeMethods.RAWINPUTDEVICE
            {
                usUsagePage = (ushort)(u >> 16),
                usUsage = (ushort)(u & 0xFFFF),
                dwFlags = NativeMethods.RIDEV_INPUTSINK | ((u >> 16) == 1 ? NativeMethods.RIDEV_DEVNOTIFY : 0),
                hwndTarget = _window.Handle
            };
            uint size = (uint)Marshal.SizeOf(typeof(NativeMethods.RAWINPUTDEVICE));
            // One at a time: a collection another program holds exclusively must not block the others.
            foreach (var usage in fresh)
            {
                if (NativeMethods.RegisterRawInputDevices(new[] { make(usage) }, 1, size)) _registeredUsages.Add(usage);
                else Log.Write("Raw input registration failed for usage 0x" + usage.ToString("X8") + " (error " + Marshal.GetLastWin32Error() + ")");
            }
        }

        private string KeyForHandle(IntPtr handle)
        {
            if (handle == IntPtr.Zero) return _acceptInjected ? InjectedTestDevice : null;
            string key;
            if (_handleKeys.TryGetValue(handle, out key)) return key;
            key = DeviceIdentity.FromPath(DeviceEnumerator.GetDeviceName(handle)).Key;
            _handleKeys[handle] = key;
            return key;
        }

        // ───────────────────────── messages ─────────────────────────

        private void OnMessage(ref Message m)
        {
            switch (m.Msg)
            {
                case NativeMethods.WM_INPUT:
                    OnRawInput(m.LParam);
                    break;
                case NativeMethods.WM_INPUT_DEVICE_CHANGE:
                    // Several interfaces arrive or leave together; wait until it settles.
                    NativeMethods.SetTimer(_window.Handle, TimerDevices, 700, IntPtr.Zero);
                    break;
                case NativeMethods.WM_TIMER:
                    if (m.WParam == (IntPtr)1) OnPendingTimer();
                    else if (m.WParam == (IntPtr)2)
                    {
                        NativeMethods.KillTimer(_window.Handle, TimerDevices);
                        RefreshDevices();
                    }
                    break;
                case MsgRefresh:
                    RefreshDevices();
                    break;
                case MsgQuit:
                    Application.ExitThread();
                    break;
            }
        }

        private void OnRawInput(IntPtr lParam)
        {
            uint headerSize = (uint)(8 + 2 * IntPtr.Size);
            uint size = 0;
            NativeMethods.GetRawInputData(lParam, NativeMethods.RID_INPUT, IntPtr.Zero, ref size, headerSize);
            if (size == 0 || size > 65536) return;
            if (size > _bufferSize)
            {
                Marshal.FreeHGlobal(_buffer);
                _bufferSize = (int)size;
                _buffer = Marshal.AllocHGlobal(_bufferSize);
            }
            if (NativeMethods.GetRawInputData(lParam, NativeMethods.RID_INPUT, _buffer, ref size, headerSize) != size) return;

            uint type = (uint)Marshal.ReadInt32(_buffer, 0);
            IntPtr device = Marshal.ReadIntPtr(_buffer, 8);
            int data = (int)headerSize;

            if (type == NativeMethods.RIM_TYPEMOUSE)
            {
                var key = KeyForHandle(device);
                if (key == null) return;
                _lastActiveKey = key;
                _lastActiveTick = Environment.TickCount;
                ushort flags = (ushort)Marshal.ReadInt16(_buffer, data + 4);
                if (flags == 0) return; // movement only
                short wheel = Marshal.ReadInt16(_buffer, data + 6);
                for (int button = 1; button <= 5; button++)
                {
                    int downBit = 1 << ((button - 1) * 2);
                    if ((flags & downBit) != 0) OnRaw(key, ButtonIds[button], Signal.Button(button), true);
                    if ((flags & (downBit << 1)) != 0) OnRaw(key, ButtonIds[button], Signal.Button(button), false);
                }
                if ((flags & NativeMethods.RI_MOUSE_WHEEL) != 0 && wheel != 0)
                {
                    int dir = wheel > 0 ? 1 : 2;
                    OnRaw(key, WheelIds[dir], Signal.Wheel(dir), true);
                }
                if ((flags & NativeMethods.RI_MOUSE_HWHEEL) != 0 && wheel != 0)
                {
                    int dir = wheel > 0 ? 4 : 3;
                    OnRaw(key, WheelIds[dir], Signal.Wheel(dir), true);
                }
            }
            else if (type == NativeMethods.RIM_TYPEKEYBOARD)
            {
                var key = KeyForHandle(device);
                if (key == null) return;
                ushort makeCode = (ushort)Marshal.ReadInt16(_buffer, data);
                ushort flags = (ushort)Marshal.ReadInt16(_buffer, data + 2);
                int vk = (ushort)Marshal.ReadInt16(_buffer, data + 6);
                if (vk == 0 || vk >= 0xFF) return;
                bool e0 = (flags & NativeMethods.RI_KEY_E0) != 0;
                // Raw input reports generic modifiers; the hook reports left/right ones.
                if (vk == KeyNames.VkShift) vk = makeCode == 0x36 ? KeyNames.VkRShift : KeyNames.VkLShift;
                else if (vk == KeyNames.VkControl) vk = e0 ? KeyNames.VkRControl : KeyNames.VkLControl;
                else if (vk == KeyNames.VkMenu) vk = e0 ? KeyNames.VkRMenu : KeyNames.VkLMenu;
                OnRaw(key, KeyIds[vk], Signal.Key(vk), (flags & NativeMethods.RI_KEY_BREAK) == 0);
            }
            else if (type == NativeMethods.RIM_TYPEHID)
            {
                OnRawHid(device, data);
            }
        }

        private void OnRawHid(IntPtr device, int data)
        {
            var key = KeyForHandle(device);
            if (key == null || !_mouseKeys.Contains(key)) return;
            int reportSize = Marshal.ReadInt32(_buffer, data);
            int count = Marshal.ReadInt32(_buffer, data + 4);
            if (reportSize <= 0 || reportSize > 64 || count <= 0 || data + 8 + (long)reportSize * count > _bufferSize) return;

            var itf = _devices.SelectMany(d => d.Interfaces).FirstOrDefault(i => i.Handle == device);
            int page = itf?.UsagePage ?? 0, usage = itf?.Usage ?? 0;
            var bytes = new byte[reportSize];
            for (int r = 0; r < count; r++)
            {
                Marshal.Copy(_buffer + data + 8 + r * reportSize, bytes, 0, reportSize);
                // First byte is the report id; a report whose payload is all zero means "everything released".
                bool idle = true;
                for (int i = 1; i < reportSize; i++) if (bytes[i] != 0) { idle = false; break; }
                var signal = Signal.Hid(page, usage, bytes, 0, reportSize);

                ButtonAction active;
                if (_activeHid.TryGetValue(device, out active))
                {
                    InputSender.Release(active);
                    _activeHid.Remove(device);
                }
                if (idle) continue;

                Input?.Invoke(new InputEvent { DeviceKey = key, Signal = signal, Down = true });
                if (_learnMode || _paused) continue;
                var action = _table.Lookup(key, signal.Id);
                if (action == null || action.Kind == ActionKind.Disabled) continue;
                InputSender.Press(action);
                _activeHid[device] = action;
            }
        }

        // ───────────────────────── correlation ─────────────────────────

        private SignalState State(string id)
        {
            SignalState s;
            if (!_states.TryGetValue(id, out s)) _states[id] = s = new SignalState();
            return s;
        }

        /// <summary>Raw Input saw a button on a known device.</summary>
        private void OnRaw(string deviceKey, string id, Signal signal, bool down)
        {
            Input?.Invoke(new InputEvent { DeviceKey = deviceKey, Signal = signal, Down = down });
            if (!down) return; // releases follow whatever was decided for the press

            for (int i = 0; i < _pending.Count; i++)
            {
                if (_pending[i].Id != id) continue;
                _hookFirst++;
                Resolve(_pending[i], deviceKey);
                return;
            }
            if (!_table.Signals.Contains(id)) return;
            if (_fallback && _fallbackId == id && unchecked(Environment.TickCount - _fallbackTick) < PendingTimeoutMs)
            {
                // The device report did arrive after the hook, so exact matching works after all.
                _fallback = false;
                _fallbackId = null;
                _hookFirst++;
                Log.Write("Raw input arrived for a hooked button; exact device matching resumed.");
                return;
            }
            SignalState state;
            if (_states.TryGetValue(id, out state) && state.Mode == Mode.Mapped) return; // auto-repeat of a held button
            _recentRaw.Add(new RecentRaw { Id = id, DeviceKey = deviceKey, Tick = Environment.TickCount });
            if (_recentRaw.Count > 64) _recentRaw.RemoveRange(0, 32);
        }

        private void DrainRawInput()
        {
            NativeMethods.MSG msg;
            for (int i = 0; i < 256 && NativeMethods.PeekMessage(out msg, _window.Handle, NativeMethods.WM_INPUT, NativeMethods.WM_INPUT, NativeMethods.PM_REMOVE); i++)
            {
                OnRawInput(msg.lParam);
                NativeMethods.DefWindowProc(msg.hwnd, msg.message, msg.wParam, msg.lParam);
            }
        }

        private string TakeRecentRaw(string id)
        {
            int now = Environment.TickCount;
            string found = null;
            for (int i = _recentRaw.Count - 1; i >= 0; i--)
            {
                if (unchecked(now - _recentRaw[i].Tick) > RecentRawMs) { _recentRaw.RemoveAt(i); continue; }
                if (found == null && _recentRaw[i].Id == id)
                {
                    found = _recentRaw[i].DeviceKey;
                    _recentRaw.RemoveAt(i);
                }
            }
            return found;
        }

        private string FallbackDevice(string id)
        {
            if (id.StartsWith("key:", StringComparison.Ordinal)) return _table.OnlyDeviceFor(id);
            return LastActiveAgeMs < 5000 ? _lastActiveKey : null;
        }

        /// <summary>A hook saw a button. Returns true when the event must not reach applications.</summary>
        private bool OnHook(string id, bool down, bool momentary, Replay replay)
        {
            var state = State(id);
            if (!down)
            {
                if (state.Mode == Mode.Mapped)
                {
                    InputSender.Release(state.Action);
                    state.Mode = Mode.None;
                    state.Action = null;
                    return true;
                }
                if (state.Mode == Mode.Pending)
                {
                    var p = _pending.FirstOrDefault(x => x.Id == id);
                    if (p != null)
                    {
                        p.UpSeen = true;
                        p.Up = replay;
                        return true;
                    }
                }
                state.Mode = Mode.None;
                return false;
            }

            if (state.Mode == Mode.Mapped)
            {
                InputSender.Repeat(state.Action);
                return true;
            }
            if (state.Mode == Mode.Pending) return true;

            var table = _table;
            if (_learnMode || _paused || !table.Signals.Contains(id)) return false;

            // For real devices Windows has normally queued the Raw Input report already; read it now so the
            // decision is immediate and nothing has to be held back.
            DrainRawInput();
            string deviceKey = TakeRecentRaw(id);
            bool viaFallback = false;
            if (deviceKey != null) _rawFirst++;
            else if (_fallback)
            {
                deviceKey = FallbackDevice(id);
                viaFallback = true;
            }
            else
            {
                // The device is not known yet: hold the event back until Raw Input reports it.
                _pending.Add(new PendingEvent { Id = id, Momentary = momentary, Down = replay, Tick = Environment.TickCount });
                if (!momentary) state.Mode = Mode.Pending;
                if (!_timerRunning)
                {
                    NativeMethods.SetTimer(_window.Handle, TimerPending, 15, IntPtr.Zero);
                    _timerRunning = true;
                }
                return true;
            }

            var action = table.Lookup(deviceKey, id);
            if (action == null) return false;
            if (viaFallback)
            {
                // If a device report still shows up for this blocked press, exact matching works after all.
                _fallbackId = id;
                _fallbackTick = Environment.TickCount;
            }
            if (momentary) InputSender.Tap(action);
            else
            {
                InputSender.Press(action);
                state.Mode = Mode.Mapped;
                state.Action = action;
            }
            return true;
        }

        private void Resolve(PendingEvent p, string deviceKey)
        {
            _pending.Remove(p);
            var state = State(p.Id);
            var action = _learnMode || _paused ? null : _table.Lookup(deviceKey, p.Id);
            if (action == null)
            {
                // Not a mapped button of that device: put the original input back.
                p.Down.Send();
                if (p.UpSeen) p.Up.Send();
                state.Mode = p.Momentary || p.UpSeen ? Mode.None : Mode.Passed;
            }
            else if (p.Momentary)
            {
                InputSender.Tap(action);
            }
            else
            {
                InputSender.Press(action);
                if (p.UpSeen)
                {
                    InputSender.Release(action);
                    state.Mode = Mode.None;
                }
                else
                {
                    state.Mode = Mode.Mapped;
                    state.Action = action;
                }
            }
        }

        private void OnPendingTimer()
        {
            int now = Environment.TickCount;
            foreach (var p in _pending.ToList())
            {
                if (unchecked(now - p.Tick) < PendingTimeoutMs) continue;
                _timeouts++;
                // If Windows never reports devices for held-back input on this system, stop waiting for it.
                if (_hookFirst == 0 && _rawFirst == 0 && _timeouts >= 2 && !_fallback)
                {
                    _fallback = true;
                    Log.Write("Raw input did not arrive for held-back buttons; switching to most-recently-used-mouse matching.");
                }
                Resolve(p, _fallback ? FallbackDevice(p.Id) : null);
            }
            if (_pending.Count == 0 && _timerRunning)
            {
                NativeMethods.KillTimer(_window.Handle, TimerPending);
                _timerRunning = false;
            }
        }

        private void ReleaseEverything()
        {
            foreach (var p in _pending.ToList()) Resolve(p, null);
            foreach (var state in _states.Values)
            {
                if (state.Mode == Mode.Mapped && state.Action != null) InputSender.Release(state.Action);
                state.Mode = Mode.None;
                state.Action = null;
            }
            foreach (var action in _activeHid.Values) InputSender.Release(action);
            _activeHid.Clear();
        }

        // ───────────────────────── hooks ─────────────────────────

        private IntPtr MouseHook(int code, IntPtr wParam, IntPtr lParam)
        {
            if (code >= 0)
            {
                try
                {
                    int msg = (int)wParam;
                    if (msg != 0x0200 /* WM_MOUSEMOVE */)
                    {
                        var d = Marshal.PtrToStructure<NativeMethods.MSLLHOOKSTRUCT>(lParam);
                        bool injected = (d.flags & NativeMethods.LLMHF_INJECTED) != 0;
                        if (d.dwExtraInfo != InputSender.Tag && (!injected || _acceptInjected))
                        {
                            int high = (short)(d.mouseData >> 16);
                            string id = null;
                            bool down = true, momentary = false;
                            var replay = new Replay();
                            switch (msg)
                            {
                                case NativeMethods.WM_LBUTTONDOWN: id = ButtonIds[1]; replay.Flags = NativeMethods.MOUSEEVENTF_LEFTDOWN; break;
                                case NativeMethods.WM_LBUTTONUP: id = ButtonIds[1]; down = false; replay.Flags = NativeMethods.MOUSEEVENTF_LEFTUP; break;
                                case NativeMethods.WM_RBUTTONDOWN: id = ButtonIds[2]; replay.Flags = NativeMethods.MOUSEEVENTF_RIGHTDOWN; break;
                                case NativeMethods.WM_RBUTTONUP: id = ButtonIds[2]; down = false; replay.Flags = NativeMethods.MOUSEEVENTF_RIGHTUP; break;
                                case NativeMethods.WM_MBUTTONDOWN: id = ButtonIds[3]; replay.Flags = NativeMethods.MOUSEEVENTF_MIDDLEDOWN; break;
                                case NativeMethods.WM_MBUTTONUP: id = ButtonIds[3]; down = false; replay.Flags = NativeMethods.MOUSEEVENTF_MIDDLEUP; break;
                                case NativeMethods.WM_XBUTTONDOWN:
                                case NativeMethods.WM_XBUTTONUP:
                                    if (high == 1 || high == 2)
                                    {
                                        id = ButtonIds[3 + high];
                                        down = msg == NativeMethods.WM_XBUTTONDOWN;
                                        replay.Flags = down ? NativeMethods.MOUSEEVENTF_XDOWN : NativeMethods.MOUSEEVENTF_XUP;
                                        replay.Data = (uint)high;
                                    }
                                    break;
                                case NativeMethods.WM_MOUSEWHEEL:
                                    if (high != 0)
                                    {
                                        id = WheelIds[high > 0 ? 1 : 2];
                                        momentary = true;
                                        replay.Flags = NativeMethods.MOUSEEVENTF_WHEEL;
                                        replay.Data = unchecked((uint)high);
                                    }
                                    break;
                                case NativeMethods.WM_MOUSEHWHEEL:
                                    if (high != 0)
                                    {
                                        id = WheelIds[high > 0 ? 4 : 3];
                                        momentary = true;
                                        replay.Flags = NativeMethods.MOUSEEVENTF_HWHEEL;
                                        replay.Data = unchecked((uint)high);
                                    }
                                    break;
                            }
                            if (id != null && OnHook(id, down, momentary, replay)) return (IntPtr)1;
                        }
                    }
                }
                catch (Exception ex) { Log.Error("Mouse hook", ex); }
            }
            return NativeMethods.CallNextHookEx(_mouseHook, code, wParam, lParam);
        }

        private static bool IsDown(int vk) => (NativeMethods.GetAsyncKeyState(vk) & 0x8000) != 0;

        private IntPtr KeyboardHook(int code, IntPtr wParam, IntPtr lParam)
        {
            if (code >= 0)
            {
                try
                {
                    int msg = (int)wParam;
                    var d = Marshal.PtrToStructure<NativeMethods.KBDLLHOOKSTRUCT>(lParam);
                    bool down = msg == NativeMethods.WM_KEYDOWN || msg == NativeMethods.WM_SYSKEYDOWN;
                    bool injected = (d.flags & NativeMethods.LLKHF_INJECTED) != 0;
                    int vk = (int)d.vkCode;

                    // Emergency switch: Ctrl + Alt + Shift + F12 pauses or resumes all remapping.
                    if (vk == 0x7B && !injected)
                    {
                        if (down && IsDown(KeyNames.VkControl) && IsDown(KeyNames.VkMenu) && IsDown(KeyNames.VkShift))
                        {
                            if (!_swallowHotkeyUp) Paused = !Paused;
                            _swallowHotkeyUp = true;
                            return (IntPtr)1;
                        }
                        if (!down && _swallowHotkeyUp)
                        {
                            _swallowHotkeyUp = false;
                            return (IntPtr)1;
                        }
                    }

                    if (d.dwExtraInfo != InputSender.Tag && (!injected || _acceptInjected) && vk > 0 && vk < 0xFF)
                    {
                        var replay = new Replay
                        {
                            IsKey = true,
                            Vk = vk,
                            Scan = (ushort)d.scanCode,
                            Extended = (d.flags & NativeMethods.LLKHF_EXTENDED) != 0,
                            Flags = down ? 0u : 1u
                        };
                        if (OnHook(KeyIds[vk], down, false, replay)) return (IntPtr)1;
                    }
                }
                catch (Exception ex) { Log.Error("Keyboard hook", ex); }
            }
            return NativeMethods.CallNextHookEx(_keyHook, code, wParam, lParam);
        }
    }
}
