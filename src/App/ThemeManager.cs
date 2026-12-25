using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Microsoft.Win32;
using KeyboardMapper.Core.Storage;

namespace KeyboardMapper.App
{
    public static class ThemeModes
    {
        public const string System = "system";
        public const string Light = "light";
        public const string Dark = "dark";
    }

    /// <summary>
    /// Light / dark theme. "system" follows the Windows app theme (Settings → Personalisation → Colours) and
    /// updates live when it changes. Title bars follow the theme on Windows 10 1809+ and Windows 11.
    /// </summary>
    public static class ThemeManager
    {
        private static string _mode = ThemeModes.System;
        private static bool _initialized;

        public static bool IsDark { get; private set; }
        public static event EventHandler ThemeChanged;

        public static void Initialize(string mode)
        {
            if (!_initialized)
            {
                _initialized = true;
                // Every window (main, editor, dialogs) gets the right title bar when it appears.
                EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent, new RoutedEventHandler((s, e) => ApplyTitleBar(s as Window)));
                SystemEvents.UserPreferenceChanged += (s, e) =>
                {
                    if (_mode == ThemeModes.System && (e.Category == UserPreferenceCategory.General || e.Category == UserPreferenceCategory.Color))
                        Application.Current?.Dispatcher.BeginInvoke(new Action(() => Apply(_mode)));
                };
            }
            Apply(mode);
        }

        public static void Apply(string mode)
        {
            _mode = mode == ThemeModes.Light || mode == ThemeModes.Dark ? mode : ThemeModes.System;
            bool dark = _mode == ThemeModes.Dark || (_mode == ThemeModes.System && WindowsUsesDarkTheme());
            bool changed = dark != IsDark;
            IsDark = dark;

            var dictionaries = Application.Current.Resources.MergedDictionaries;
            var palette = new ResourceDictionary
            {
                Source = new Uri("pack://application:,,,/Themes/" + (dark ? "Dark" : "Light") + ".xaml", UriKind.Absolute)
            };
            var old = dictionaries.FirstOrDefault(d => d.Source != null && d.Source.OriginalString.Contains("/Themes/"));
            if (old != null) dictionaries[dictionaries.IndexOf(old)] = palette;
            else dictionaries.Insert(0, palette);

            foreach (Window w in Application.Current.Windows) ApplyTitleBar(w);
            if (changed) ThemeChanged?.Invoke(null, EventArgs.Empty);
        }

        /// <summary>Reads HKCU\...\Themes\Personalize\AppsUseLightTheme (0 = dark). Missing on Windows 7/8 → light.</summary>
        public static bool WindowsUsesDarkTheme()
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                    return key?.GetValue("AppsUseLightTheme") is int v && v == 0;
            }
            catch { return false; }
        }

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

        private static void ApplyTitleBar(Window w)
        {
            if (w == null) return;
            try
            {
                var hwnd = new WindowInteropHelper(w).Handle;
                if (hwnd == IntPtr.Zero) return;
                int value = IsDark ? 1 : 0;
                // 20 = DWMWA_USE_IMMERSIVE_DARK_MODE (Windows 10 2004+ / 11); 19 on Windows 10 1809–1909.
                if (DwmSetWindowAttribute(hwnd, 20, ref value, sizeof(int)) != 0)
                    DwmSetWindowAttribute(hwnd, 19, ref value, sizeof(int));
            }
            catch (DllNotFoundException) { }
            catch (EntryPointNotFoundException) { }
            catch (Exception ex) { Log.Error("Title bar theme", ex); }
        }
    }
}
