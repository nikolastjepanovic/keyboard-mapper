using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using KeyboardMapper.Core.Model;
using KeyboardMapper.Core.Storage;
using KeyboardMapper.Platform;

namespace KeyboardMapper.App
{
    public partial class App : Application
    {
        private const string InstanceName = "keyboard-mapper.single-instance";
        public const string PauseHotkey = "Ctrl + Alt + Shift + F12";
        private Mutex _mutex;
        private EventWaitHandle _showSignal;
        private bool _exiting;

        public AppSettings Settings { get; private set; }
        public ProfileStore Profiles { get; private set; }
        public InputEngine Engine { get; private set; }
        public LightingEngine Lighting { get; private set; }
        public TrayIcon Tray { get; private set; }
        public static string Version => Assembly.GetExecutingAssembly().GetName().Version.ToString(3);

        /// <summary>Raised on the UI thread when devices, mappings or the paused state changed.</summary>
        public event EventHandler StateChanged;

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            bool createdNew;
            _mutex = new Mutex(true, InstanceName, out createdNew);
            bool exitRequest = e.Args.Any(a => a.Equals("--exit", StringComparison.OrdinalIgnoreCase));
            if (!createdNew)
            {
                // Another copy is running: ask it to show its window (or to exit) and quit.
                try { EventWaitHandle.OpenExisting(InstanceName + (exitRequest ? ".exit" : ".show")).Set(); } catch { }
                if (exitRequest)
                {
                    // Our own handle would keep the mutex alive and make the wait below always run to its end.
                    _mutex.Dispose();
                    _mutex = null;
                    // Wait until the running copy has removed its hooks and closed (used by the uninstaller).
                    for (int i = 0; i < 50; i++)
                    {
                        try { using (Mutex.OpenExisting(InstanceName)) { } } catch (WaitHandleCannotBeOpenedException) { break; }
                        Thread.Sleep(100);
                    }
                }
                Shutdown();
                return;
            }
            if (exitRequest) { Shutdown(); return; }
            var exitSignal = new EventWaitHandle(false, EventResetMode.AutoReset, InstanceName + ".exit");
            new Thread(() =>
            {
                if (exitSignal.WaitOne()) Dispatcher.BeginInvoke(new Action(ExitApplication));
            }) { IsBackground = true }.Start();
            _showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, InstanceName + ".show");
            var listener = new Thread(() =>
            {
                while (_showSignal.WaitOne())
                    Dispatcher.BeginInvoke(new Action(ShowMainWindow));
            }) { IsBackground = true };
            listener.Start();

            DispatcherUnhandledException += (s, ex) =>
            {
                Log.Error("Unhandled UI exception", ex.Exception);
                MessageBox.Show("Something went wrong:\n\n" + ex.Exception.Message + "\n\nDetails were written to the log file.", "keyboard-mapper",
                    MessageBoxButton.OK, MessageBoxImage.Error);
                ex.Handled = true;
            };
            TaskScheduler.UnobservedTaskException += (s, ex) => { Log.Error("Background task", ex.Exception); ex.SetObserved(); };

            Settings = AppSettings.Load();
            Profiles = ProfileStore.Load();
            ThemeManager.Initialize(Settings.Theme);
            ThemeManager.ThemeChanged += (s2, e2) => (MainWindow as MainWindow)?.RefreshCurrentPage();
            StartupManager.Sync(Settings.StartWithWindows);

            Engine = new InputEngine();
            Engine.DevicesChanged += () => Dispatcher.BeginInvoke(new Action(OnDevicesChanged));
            Engine.PausedChanged += () => Dispatcher.BeginInvoke(new Action(RaiseStateChanged));
            Lighting = new LightingEngine();
            Lighting.Changed += () => Dispatcher.BeginInvoke(new Action(RaiseStateChanged));
            Engine.Input += e => { if (e.Down && e.Signal.Kind == SignalKind.Key) Lighting.KeyPressed(e.DeviceKey, e.Signal.Code); };
            ApplyMappings();
            Engine.Start();
            Lighting.Start();
            ApplyLighting();

            Tray = new TrayIcon(this);
            int shot = Array.FindIndex(e.Args, a => a.Equals("--screenshot", StringComparison.OrdinalIgnoreCase));
            var startHidden = shot < 0 && (e.Args.Any(a => a.Equals("--tray", StringComparison.OrdinalIgnoreCase)) || Settings.StartMinimized);
            MainWindow = new MainWindow();
            if (!startHidden) MainWindow.Show();
            if (shot >= 0 && shot + 1 < e.Args.Length) ScheduleScreenshot(e.Args[shot + 1], shot + 2 < e.Args.Length ? e.Args[shot + 2] : null);
        }

        private void OnDevicesChanged()
        {
            ApplyMacroKeys();
            ApplyLighting();
            RaiseStateChanged();
        }

        private void RaiseStateChanged() => StateChanged?.Invoke(this, EventArgs.Empty);

        public KeyboardProfile ProfileFor(KeyboardDevice device) => Profiles.GetOrCreate(device.Key, DisplayName(device));

        /// <summary>Switches the macro keys of keyboards that need asking on or off, following the setting.</summary>
        public void ApplyMacroKeys()
        {
            var devices = Engine.Devices.ToList();
            bool wanted = Settings.VendorMacroKeys && !_exiting;
            System.Threading.Tasks.Task.Run(() =>
            {
                VendorKeyMode.Apply(devices, wanted);
                // In that mode the keyboard's volume roller arrives as scrolling; the engine turns it back into volume.
                Engine.SetVolumeWheelDevices(VendorKeyMode.SwitchedKeys());
            });
        }

        /// <summary>Hands the lighting choices to the lighting engine. Call after devices or lighting settings changed.</summary>
        public void ApplyLighting()
        {
            Lighting.Enabled = Settings.LightingEnabled;
            Lighting.SetDevices(Engine.Devices.Where(d => !IsHidden(d)), d => Profiles.Find(d.Key)?.Lighting);
        }

        public string DisplayName(KeyboardDevice device)
        {
            string alias;
            return Settings.DeviceAliases.TryGetValue(device.Key, out alias) && !string.IsNullOrWhiteSpace(alias) ? alias : device.Name;
        }

        public bool IsHidden(KeyboardDevice device) => IsAutoHidden(device) || Settings.HiddenDevices.Contains(device.Key, StringComparer.OrdinalIgnoreCase);

        /// <summary>Mice that merely report a keyboard for their extra buttons are left out unless the user asks for them.</summary>
        public bool IsAutoHidden(KeyboardDevice device) => device.LooksLikeMouse && !Settings.ShowMouseLikeDevices &&
                                                        !Settings.ConfirmedKeyboards.Contains(device.Key, StringComparer.OrdinalIgnoreCase);

        /// <summary>The user says this device is a keyboard: undo both the mouse guess and a manual Hide.</summary>
        public void ConfirmKeyboard(string deviceKey)
        {
            Settings.HiddenDevices.RemoveAll(k => string.Equals(k, deviceKey, StringComparison.OrdinalIgnoreCase));
            if (!Settings.ConfirmedKeyboards.Contains(deviceKey, StringComparer.OrdinalIgnoreCase)) Settings.ConfirmedKeyboards.Add(deviceKey);
            Settings.Save();
        }

        /// <summary>Hands the current profiles to the input engine. Call after every change to a mapping.</summary>
        public void ApplyMappings()
        {
            Engine.SetMappings(Settings.RemappingEnabled ? Profiles.BuildMappingTable() : null);
            RaiseStateChanged();
        }

        public void SaveProfiles()
        {
            Profiles.Save();
            ApplyMappings();
        }

        public int MappedKeyCount => Profiles.All.Sum(p => p.MappedCount);

        public void ShowMainWindow()
        {
            if (MainWindow == null) MainWindow = new MainWindow();
            MainWindow.Show();
            if (MainWindow.WindowState == WindowState.Minimized) MainWindow.WindowState = WindowState.Normal;
            MainWindow.Activate();
        }

        public void ExitApplication()
        {
            if (_exiting) return;
            _exiting = true;
            try
            {
                Lighting?.Dispose(); // hands the lights back to the keyboards
                if (Engine != null) VendorKeyMode.Apply(Engine.Devices.ToList(), false); // and the macro keys
                Engine?.Dispose();
                Settings?.Save();
                Tray?.Dispose();
            }
            catch (Exception ex) { Log.Error("Exit", ex); }
            Shutdown();
        }

        /// <summary>Developer helper for README images: keyboard-mapper --screenshot file.png [keyboards|lighting|diagnostics|settings|function]</summary>
        private void ScheduleScreenshot(string file, string page)
        {
            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.5) };
            timer.Tick += (s, e) =>
            {
                timer.Stop();
                try
                {
                    Window window = MainWindow;
                    ((MainWindow)MainWindow).Navigate(page);
                    var device = Engine.Devices.FirstOrDefault(d => !IsHidden(d));
                    if (device != null && page == "function")
                    {
                        window = new ActionEditorWindow(new MappedKey { Signal = Signal.Key(0x14) }, DisplayName(device)) { Owner = MainWindow };
                        window.Show();
                    }
                    window.UpdateLayout();
                    Dispatcher.Invoke(new Action(() => { }), DispatcherPriority.ApplicationIdle);
                    var root = (FrameworkElement)window.Content;
                    var dpi = VisualTreeHelper.GetDpi(root);
                    var bitmap = new RenderTargetBitmap((int)(root.ActualWidth * dpi.DpiScaleX), (int)(root.ActualHeight * dpi.DpiScaleY),
                        dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
                    var background = new DrawingVisual();
                    using (var dc = background.RenderOpen())
                        dc.DrawRectangle(window.Background, null, new Rect(0, 0, root.ActualWidth, root.ActualHeight));
                    bitmap.Render(background);
                    bitmap.Render(root);
                    var encoder = new PngBitmapEncoder();
                    encoder.Frames.Add(BitmapFrame.Create(bitmap));
                    using (var stream = File.Create(file)) encoder.Save(stream);
                }
                catch (Exception ex) { Log.Error("Screenshot", ex); }
                ExitApplication();
            };
            timer.Start();
        }

        protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
        {
            ExitApplication();
            base.OnSessionEnding(e);
        }

        protected override void OnExit(ExitEventArgs e)
        {
            try { _mutex?.ReleaseMutex(); } catch { }
            base.OnExit(e);
        }
    }
}
