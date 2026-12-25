using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using KeyboardMapper.Core.Model;
using KeyboardMapper.Core.Storage;

namespace KeyboardMapper.Platform
{
    public sealed class InputEvent
    {
        public string DeviceKey { get; internal set; }
        public Signal Signal { get; internal set; }
        public bool Down { get; internal set; }
        /// <summary>What is printed on the key, when the keyboard's code for it is a known one; otherwise null.</summary>
        public string SuggestedName { get; internal set; }
    }

    /// <summary>
    /// Watches every keyboard and applies key mappings.
    ///
    /// Two Windows mechanisms are combined, because neither is enough alone:
    ///  • Raw Input says WHICH keyboard sent a key, but cannot stop it from reaching applications.
    ///  • A low-level hook can stop or replace a key, but does not say which keyboard it came from.
    /// A key that has a mapping on some keyboard is held back in the hook until Raw Input reports the device
    /// (about a millisecond). It is then replaced by the mapped action, or sent on unchanged when it came from
    /// a keyboard that has no mapping for it. Keys without any mapping are never touched.
    ///
    /// Everything runs on one dedicated thread with its own message loop, so a busy UI can never delay input.
    /// </summary>
    public sealed class InputEngine : IDisposable
    {
        private const int MsgRefresh = NativeMethods.WM_APP + 1;
        private const int MsgQuit = NativeMethods.WM_APP + 2;
        private const int MsgHidReport = NativeMethods.WM_APP + 3;
        private const int MsgWheel = NativeMethods.WM_APP + 4;
        private const int WheelWaitMs = 35, WheelKeepMs = 150;
        private static readonly UIntPtr TimerWheel = (UIntPtr)3;
        private static readonly UIntPtr TimerPending = (UIntPtr)1, TimerDevices = (UIntPtr)2;
        private const int PendingTimeoutMs = 40, RecentRawMs = 150;
        public const string InjectedTestDevice = "TEST_INJECTED";

        private sealed class MappingTable
        {
            public static readonly MappingTable Empty = new MappingTable(new Dictionary<string, Dictionary<string, KeyAction>>());
            public readonly Dictionary<string, Dictionary<string, KeyAction>> ByDevice;
            public readonly HashSet<string> Signals = new HashSet<string>(StringComparer.Ordinal);

            public MappingTable(Dictionary<string, Dictionary<string, KeyAction>> byDevice)
            {
                ByDevice = byDevice;
                foreach (var map in byDevice.Values)
                    foreach (var id in map.Keys) Signals.Add(id);
            }

            public KeyAction Lookup(string deviceKey, string signalId)
            {
                Dictionary<string, KeyAction> map;
                KeyAction action;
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
            public int Vk;
            public ushort Scan;
            public bool Extended, Up;

            public void Send() => InputSender.Key(Vk, Scan, Extended, !Up);
        }

        private enum Mode { None, Pending, Mapped, Passed }

        private sealed class SignalState
        {
            public Mode Mode;
            public KeyAction Action;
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

        private static readonly string[] KeyIds = Enumerable.Range(0, 512).Select(Signal.KeyId).ToArray();

        private readonly bool _acceptInjected = Environment.GetEnvironmentVariable("KEYBOARD_MAPPER_TEST_INJECTED") == "1";
        /// <summary>Support aid, off unless a file named hid-trace.txt is next to the exe: writes the reports of the extra
        /// (non-typing) channels to the log, so an unknown key format can be worked out. Ordinary typing is never written.</summary>
        private readonly bool _trace = System.IO.File.Exists(System.IO.Path.Combine(AppPaths.ExeDirectory, "hid-trace.txt"));
        private readonly ManualResetEventSlim _ready = new ManualResetEventSlim();
        private readonly Dictionary<IntPtr, string> _handleKeys = new Dictionary<IntPtr, string>();
        private readonly Dictionary<string, SignalState> _states = new Dictionary<string, SignalState>(StringComparer.Ordinal);
        private readonly List<PendingEvent> _pending = new List<PendingEvent>();
        private readonly List<RecentRaw> _recentRaw = new List<RecentRaw>();
        private readonly Dictionary<IntPtr, KeyAction> _activeHid = new Dictionary<IntPtr, KeyAction>();
        private readonly Dictionary<IntPtr, byte[]> _lastKeyList = new Dictionary<IntPtr, byte[]>();
        private readonly HashSet<uint> _registeredUsages = new HashSet<uint>(), _failedUsages = new HashSet<uint>();
        private readonly Dictionary<string, HidReader> _readers = new Dictionary<string, HidReader>(StringComparer.OrdinalIgnoreCase);
        private readonly System.Collections.Concurrent.ConcurrentQueue<KeyValuePair<HidReader, byte[]>> _hidQueue =
            new System.Collections.Concurrent.ConcurrentQueue<KeyValuePair<HidReader, byte[]>>();
        // Volume roller of keyboards whose macro-key mode turns it into a scroll wheel (see SetVolumeWheelDevices).
        private volatile HashSet<string> _wheelKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly List<int[]> _rawWheel = new List<int[]>();      // { tick, 1 if from a roller keyboard }
        private readonly List<int[]> _heldWheel = new List<int[]>();     // { tick, delta } swallowed, waiting for its device
        private NativeMethods.HookProc _mouseProc;
        private IntPtr _mouseHook;
        private bool _rawMouse;
        private Thread _thread;
        private EngineWindow _window;
        private NativeMethods.HookProc _keyProc;
        private IntPtr _keyHook, _buffer;
        private int _bufferSize;
        private bool _timerRunning, _swallowHotkeyUp;
        private volatile MappingTable _table = MappingTable.Empty;
        private volatile List<KeyboardDevice> _devices = new List<KeyboardDevice>();
        private volatile HashSet<string> _deviceKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private volatile bool _learnMode, _paused, _fallback, _disposed;
        private volatile string _lastActiveKey;
        private volatile int _lastActiveTick;
        private int _hookFirst, _rawFirst, _timeouts, _fallbackTick;
        private string _fallbackId;

        /// <summary>A key event from a real device. Raised on the engine thread: return quickly.</summary>
        public event Action<InputEvent> Input;
        public event Action DevicesChanged;
        public event Action PausedChanged;

        public IReadOnlyList<KeyboardDevice> Devices => _devices;

        /// <summary>While true nothing is remapped, so "Find extra keys" sees what the keys really send.</summary>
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

        public bool HooksInstalled => _keyHook != IntPtr.Zero;

        /// <summary>
        /// Keyboards whose roller arrives as mouse scrolling while their macro keys are switched on. Their scrolling is
        /// turned back into volume up / down; scrolling of every other device is passed on untouched.
        /// </summary>
        public void SetVolumeWheelDevices(IEnumerable<string> deviceKeys)
        {
            _wheelKeys = new HashSet<string>(deviceKeys ?? new string[0], StringComparer.OrdinalIgnoreCase);
            var w = _window;
            if (w != null) NativeMethods.PostMessage(w.Handle, MsgWheel, IntPtr.Zero, IntPtr.Zero);
        }

        private void SyncWheel()
        {
            bool wanted = _wheelKeys.Count > 0;
            uint size = (uint)Marshal.SizeOf(typeof(NativeMethods.RAWINPUTDEVICE));
            if (wanted != _rawMouse)
            {
                var mouse = new NativeMethods.RAWINPUTDEVICE
                {
                    usUsagePage = 1, usUsage = 2,
                    dwFlags = wanted ? NativeMethods.RIDEV_INPUTSINK : 0x00000001 /* RIDEV_REMOVE */,
                    hwndTarget = wanted ? _window.Handle : IntPtr.Zero
                };
                if (NativeMethods.RegisterRawInputDevices(new[] { mouse }, 1, size)) _rawMouse = wanted;
            }
            if (wanted && _mouseHook == IntPtr.Zero)
            {
                _mouseProc = MouseHook;
                _mouseHook = NativeMethods.SetWindowsHookEx(NativeMethods.WH_MOUSE_LL, _mouseProc, NativeMethods.GetModuleHandle(null), 0);
            }
            else if (!wanted && _mouseHook != IntPtr.Zero)
            {
                NativeMethods.UnhookWindowsHookEx(_mouseHook);
                _mouseHook = IntPtr.Zero;
                FlushHeldWheel(true);
                _rawWheel.Clear();
            }
        }

        private static void SendVolume(int delta)
        {
            int vk = delta > 0 ? 0xAF : 0xAE;
            InputSender.Key(vk, true);
            InputSender.Key(vk, false);
        }

        private void FlushHeldWheel(bool all)
        {
            int now = Environment.TickCount;
            while (_heldWheel.Count > 0 && (all || unchecked(now - _heldWheel[0][0]) >= WheelWaitMs))
            {
                // No device report came for it: treat it as ordinary scrolling.
                InputSender.Mouse(NativeMethods.MOUSEEVENTF_WHEEL, unchecked((uint)_heldWheel[0][1]));
                _heldWheel.RemoveAt(0);
            }
            if (_heldWheel.Count == 0 && _window != null) NativeMethods.KillTimer(_window.Handle, TimerWheel);
        }

        /// <summary>Raw Input saw a wheel step and knows the device.</summary>
        private void OnRawWheel(bool roller)
        {
            if (_heldWheel.Count > 0)
            {
                int delta = _heldWheel[0][1];
                _heldWheel.RemoveAt(0);
                if (roller) { if (!_paused) SendVolume(delta); else InputSender.Mouse(NativeMethods.MOUSEEVENTF_WHEEL, unchecked((uint)delta)); }
                else InputSender.Mouse(NativeMethods.MOUSEEVENTF_WHEEL, unchecked((uint)delta));
                if (_heldWheel.Count == 0) NativeMethods.KillTimer(_window.Handle, TimerWheel);
                return;
            }
            int now = Environment.TickCount;
            _rawWheel.RemoveAll(r => unchecked(now - r[0]) > WheelKeepMs);
            _rawWheel.Add(new[] { now, roller ? 1 : 0 });
        }

        private IntPtr MouseHook(int code, IntPtr wParam, IntPtr lParam)
        {
            if (code >= 0 && (int)wParam == NativeMethods.WM_MOUSEWHEEL && _wheelKeys.Count > 0)
            {
                try
                {
                    var d = Marshal.PtrToStructure<NativeMethods.MSLLHOOKSTRUCT>(lParam);
                    if ((d.flags & NativeMethods.LLMHF_INJECTED) == 0)
                    {
                        int delta = (short)(d.mouseData >> 16);
                        // Device reports that are already waiting tell which device this step belongs to.
                        NativeMethods.MSG msg;
                        while (NativeMethods.PeekMessage(out msg, _window.Handle, NativeMethods.WM_INPUT, NativeMethods.WM_INPUT, 1 /* remove */))
                            OnRawInput(msg.lParam);
                        int now = Environment.TickCount;
                        _rawWheel.RemoveAll(r => unchecked(now - r[0]) > WheelKeepMs);
                        if (_rawWheel.Count > 0)
                        {
                            bool roller = _rawWheel[0][1] == 1;
                            _rawWheel.RemoveAt(0);
                            if (roller && !_paused)
                            {
                                SendVolume(delta);
                                return (IntPtr)1;
                            }
                        }
                        else
                        {
                            _heldWheel.Add(new[] { now, delta });
                            NativeMethods.SetTimer(_window.Handle, TimerWheel, 15, IntPtr.Zero);
                            return (IntPtr)1;
                        }
                    }
                }
                catch (Exception ex) { Log.Error("Mouse hook", ex); }
            }
            return NativeMethods.CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
        }

        /// <summary>Device key of the keyboard that was typed on last, and how long ago.</summary>
        public string LastActiveDevice => _lastActiveKey;
        public int LastActiveAgeMs => _lastActiveKey == null ? int.MaxValue : unchecked(Environment.TickCount - _lastActiveTick);

        public string DescribeCorrelation()
        {
            if (_fallback) return "Fallback: Windows did not report the device for held-back keys; the most recently used keyboard decides. (" + _timeouts + " timed out)";
            if (_hookFirst == 0 && _rawFirst == 0) return "No mapped key pressed yet.";
            return "Device matched for " + (_hookFirst + _rawFirst) + " press(es) (" + _hookFirst + " held back briefly, " + _rawFirst + " instant), " + _timeouts + " timed out.";
        }

        public void SetMappings(Dictionary<string, Dictionary<string, KeyAction>> byDevice) =>
            _table = byDevice == null || byDevice.Count == 0 ? MappingTable.Empty : new MappingTable(byDevice);

        public void Start()
        {
            if (_thread != null) return;
            _thread = new Thread(Run) { IsBackground = true, Name = "keyboard-mapper input" };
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
                _keyProc = KeyboardHook;
                var module = NativeMethods.GetModuleHandle(null);
                _keyHook = NativeMethods.SetWindowsHookEx(NativeMethods.WH_KEYBOARD_LL, _keyProc, module, 0);
                if (!HooksInstalled) Log.Write("The low-level keyboard hook could not be installed (error " + Marshal.GetLastWin32Error() + "); remapping is unavailable.");
            }
            catch (Exception ex) { Log.Error("Starting input engine", ex); }
            finally { _ready.Set(); }

            try { Application.Run(); }
            catch (Exception ex) { Log.Error("Input engine loop", ex); }
            finally
            {
                if (_acceptInjected) Log.Write("Test mode summary: " + DescribeCorrelation());
                ReleaseEverything();
                foreach (var reader in _readers.Values) reader.Dispose();
                _readers.Clear();
                if (_mouseHook != IntPtr.Zero) NativeMethods.UnhookWindowsHookEx(_mouseHook);
                _mouseHook = IntPtr.Zero;
                if (_keyHook != IntPtr.Zero) NativeMethods.UnhookWindowsHookEx(_keyHook);
                _keyHook = IntPtr.Zero;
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
            List<KeyboardDevice> devices;
            try { devices = DeviceEnumerator.Enumerate(); }
            catch (Exception ex)
            {
                Log.Error("Enumerating devices", ex);
                devices = new List<KeyboardDevice>();
            }
            _handleKeys.Clear();
            foreach (var d in devices)
                foreach (var itf in d.Interfaces) _handleKeys[itf.Handle] = d.Key;
            _deviceKeys = new HashSet<string>(devices.Select(d => d.Key), StringComparer.OrdinalIgnoreCase);
            _devices = devices;
            RegisterRawInput(devices);
            SyncReaders(devices);
            DevicesChanged?.Invoke();
        }

        private void RegisterRawInput(List<KeyboardDevice> devices)
        {
            var wanted = new List<uint> { 0x00010006 };
            foreach (var itf in devices.SelectMany(d => d.Interfaces).Where(i => i.Kind == InterfaceKind.Hid))
            {
                // Touchpads and pens flood with reports and are not keys; the lighting channel is not input at all.
                if (itf.UsagePage == 0x0D || itf.UsagePage == LampArrayDevice.UsagePage || itf.UsagePage == 0 || itf.Usage == 0 || (itf.UsagePage == 1 && (itf.Usage == 2 || itf.Usage == 6))) continue;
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
                else if (_failedUsages.Add(usage)) Log.Write("Raw input registration failed for usage 0x" + usage.ToString("X8") + " (error " + Marshal.GetLastWin32Error() + "); it is read directly instead.");
            }
        }

        /// <summary>
        /// Every channel of every keyboard is listened to, whatever the brand. Raw Input covers most of them; a channel it
        /// cannot deliver (top-level usage 0, or a registration Windows refused) is read directly instead. Macro keys of
        /// several brands arrive on such channels.
        /// </summary>
        private void SyncReaders(List<KeyboardDevice> devices)
        {
            var wanted = new Dictionary<string, KeyValuePair<DeviceInterface, string>>(StringComparer.OrdinalIgnoreCase);
            foreach (var d in devices)
                foreach (var itf in d.Interfaces)
                    if (itf.Kind == InterfaceKind.Hid && itf.UsagePage != 0 && itf.UsagePage != 0x0D &&
                        (itf.Usage == 0 || _failedUsages.Contains((uint)(itf.UsagePage << 16 | itf.Usage))) &&
                        itf.UsagePage != LampArrayDevice.UsagePage && !string.IsNullOrEmpty(itf.Path))
                        wanted[itf.Path] = new KeyValuePair<DeviceInterface, string>(itf, d.Key);

            foreach (var path in _readers.Keys.Where(p => !wanted.ContainsKey(p)).ToList())
            {
                _readers[path].Dispose();
                _readers.Remove(path);
            }
            foreach (var w in wanted)
            {
                if (_readers.ContainsKey(w.Key)) continue;
                var window = _window;
                var reader = HidReader.Open(w.Value.Key, w.Value.Value, (r, bytes) =>
                {
                    _hidQueue.Enqueue(new KeyValuePair<HidReader, byte[]>(r, bytes));
                    if (window != null) NativeMethods.PostMessage(window.Handle, MsgHidReport, IntPtr.Zero, IntPtr.Zero);
                });
                if (reader == null) continue;
                _readers[w.Key] = reader;
                Log.Write("Reading channel page 0x" + reader.UsagePage.ToString("X4") + " usage 0x" + reader.Usage.ToString("X2") + " of " + reader.DeviceKey + " directly.");
            }
        }

        /// <summary>How many extra channels are read directly (shown in Diagnostics).</summary>
        public int DirectChannels => _readers.Count;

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
                    else if (m.WParam == (IntPtr)3) FlushHeldWheel(false);
                    else if (m.WParam == (IntPtr)2)
                    {
                        NativeMethods.KillTimer(_window.Handle, TimerDevices);
                        RefreshDevices();
                    }
                    break;
                case MsgRefresh:
                    RefreshDevices();
                    break;
                case MsgWheel:
                    SyncWheel();
                    break;
                case MsgHidReport:
                    KeyValuePair<HidReader, byte[]> item;
                    while (_hidQueue.TryDequeue(out item))
                        if (_deviceKeys.Contains(item.Key.DeviceKey))
                            OnHidReport(item.Key.Source, item.Key.DeviceKey, item.Key.UsagePage, item.Key.Usage, item.Value, item.Value.Length, true);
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
                ushort buttons = (ushort)Marshal.ReadInt16(_buffer, data + 4);
                if ((buttons & NativeMethods.RI_MOUSE_WHEEL) == 0 || _wheelKeys.Count == 0) return;
                var owner = KeyForHandle(device);
                OnRawWheel(owner != null && _wheelKeys.Contains(owner));
            }
            else if (type == NativeMethods.RIM_TYPEKEYBOARD)
            {
                var key = KeyForHandle(device);
                if (key == null) return;
                _lastActiveKey = key;
                _lastActiveTick = Environment.TickCount;
                ushort makeCode = (ushort)Marshal.ReadInt16(_buffer, data);
                ushort flags = (ushort)Marshal.ReadInt16(_buffer, data + 2);
                int vk = (ushort)Marshal.ReadInt16(_buffer, data + 6);
                if (vk == 0 || vk >= 0xFF) return;
                bool e0 = (flags & NativeMethods.RI_KEY_E0) != 0;
                // Raw input reports generic modifiers; the hook reports left/right ones.
                if (vk == KeyNames.VkShift) vk = makeCode == 0x36 ? KeyNames.VkRShift : KeyNames.VkLShift;
                else if (vk == KeyNames.VkControl) vk = e0 ? KeyNames.VkRControl : KeyNames.VkLControl;
                else if (vk == KeyNames.VkMenu) vk = e0 ? KeyNames.VkRMenu : KeyNames.VkLMenu;
                else if (vk == 0x0D && e0) vk = KeyNames.NumpadEnter;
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
            if (key == null || !_deviceKeys.Contains(key)) return;
            int reportSize = Marshal.ReadInt32(_buffer, data);
            int count = Marshal.ReadInt32(_buffer, data + 4);
            if (reportSize <= 0 || reportSize > 64 || count <= 0 || data + 8 + (long)reportSize * count > _bufferSize) return;

            var itf = _devices.SelectMany(d => d.Interfaces).FirstOrDefault(i => i.Handle == device);
            int page = itf?.UsagePage ?? 0, usage = itf?.Usage ?? 0;
            var bytes = new byte[reportSize];
            for (int r = 0; r < count; r++)
            {
                Marshal.Copy(_buffer + data + 8 + r * reportSize, bytes, 0, reportSize);
                OnHidReport(device, key, page, usage, bytes, reportSize, false);
            }
        }

        /// <summary>
        /// Channels read directly report "the keys held right now" as a list of codes. Two keys held together would look
        /// like a third, new key; instead every code that was just added is reported as its own single-key report, so a
        /// key is the same key whether it is pressed alone, after another one or together with it.
        /// </summary>
        private void OnKeyListReport(IntPtr device, string key, int page, int usage, byte[] bytes, int reportSize)
        {
            byte[] previous;
            _lastKeyList.TryGetValue(device, out previous);
            var current = new byte[reportSize];
            Array.Copy(bytes, current, reportSize);
            _lastKeyList[device] = current;

            var added = KeyListReport.NewlyPressed(previous, bytes, reportSize);
            // Razer keyboards in the mode that reports macro keys also hand over Fn and their media keys this way.
            bool razer = bytes[0] == RazerKeys.ReportId && VendorKeyMode.IsSwitched(key);
            if (razer) added.Remove(RazerKeys.Fn); // a modifier of the keyboard itself, not a key to map
            foreach (var code in added)
            {
                var single = KeyListReport.Single(bytes[0], code, reportSize);
                _hidName = razer ? RazerKeys.Name(code) : null;
                bool handled = OnHidReport(device, key, page, usage, single, reportSize, false);
                _hidName = null;
                // The keyboard no longer acts on its media keys itself; keep them working unless the user gave them a function.
                int vk = razer ? RazerKeys.DefaultVirtualKey(code) : 0;
                if (vk != 0 && !handled && !_learnMode && !_paused)
                {
                    InputSender.Key(vk, true);
                    InputSender.Key(vk, false);
                }
            }
            bool allUp = KeyListReport.AllReleased(bytes, reportSize), any = added.Count > 0;
            if (!any && (allUp || razer && KeyListReport.NewlyPressed(new byte[] { 0, RazerKeys.Fn }, bytes, reportSize).Count == 0))
                OnHidReport(device, key, page, usage, new byte[reportSize], reportSize, false); // everything released
        }

        private string _hidName;

        /// <summary>Returns true when the report triggered a function the user chose.</summary>
        private bool OnHidReport(IntPtr device, string key, int page, int usage, byte[] bytes, int reportSize, bool keyList)
        {
            if (keyList && reportSize >= 2)
            {
                OnKeyListReport(device, key, page, usage, bytes, reportSize);
                return false;
            }
            if (_trace) Log.Write("HID " + page.ToString("X4") + ":" + usage.ToString("X4") + " " + BitConverter.ToString(bytes, 0, reportSize));
            // First byte is the report id; a report whose payload is all zero means "everything released".
            bool idle = true;
            for (int i = 1; i < reportSize; i++) if (bytes[i] != 0) { idle = false; break; }
            var signal = Signal.Hid(page, usage, bytes, 0, reportSize);

            KeyAction active;
            if (_activeHid.TryGetValue(device, out active))
            {
                InputSender.Release(active);
                _activeHid.Remove(device);
            }
            if (idle) return false;

            Input?.Invoke(new InputEvent { DeviceKey = key, Signal = signal, Down = true, SuggestedName = _hidName });
            if (_learnMode || _paused) return false;
            var action = _table.Lookup(key, signal.Id);
            if (action == null) return false;
            if (action.Kind == ActionKind.Disabled) return true;
            InputSender.Press(action);
            _activeHid[device] = action;
            return true;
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
                Log.Write("Raw input arrived for a hooked key; exact device matching resumed.");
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
            return LastActiveAgeMs < 5000 ? _lastActiveKey : _table.OnlyDeviceFor(id);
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
                    Log.Write("Raw input did not arrive for held-back keys; switching to most-recently-used-keyboard matching.");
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

                    // Scan code 0x21D is the Ctrl that Windows itself adds for AltGr; no keyboard sent it.
                    if (d.dwExtraInfo != InputSender.Tag && (!injected || _acceptInjected) && vk > 0 && vk < 0xFF && d.scanCode != 0x21D)
                    {
                        bool extended = (d.flags & NativeMethods.LLKHF_EXTENDED) != 0;
                        var replay = new Replay { Vk = vk, Scan = (ushort)d.scanCode, Extended = extended, Up = !down };
                        int keyCode = vk == 0x0D && extended ? KeyNames.NumpadEnter : vk;
                        if (OnHook(KeyIds[keyCode], down, false, replay)) return (IntPtr)1;
                    }
                }
                catch (Exception ex) { Log.Error("Keyboard hook", ex); }
            }
            return NativeMethods.CallNextHookEx(_keyHook, code, wParam, lParam);
        }
    }
}
