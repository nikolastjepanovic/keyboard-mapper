using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using KeyboardMapper.Core.Storage;

namespace KeyboardMapper.App.Pages
{
    public partial class SettingsPage : UserControl, IPage
    {
        private readonly App _app = (App)Application.Current;
        private bool _loading;

        public SettingsPage()
        {
            InitializeComponent();
        }

        public void RefreshView()
        {
            _loading = true;
            var s = _app.Settings;
            ThemeSystem.IsChecked = s.Theme != ThemeModes.Light && s.Theme != ThemeModes.Dark;
            ThemeLight.IsChecked = s.Theme == ThemeModes.Light;
            ThemeDark.IsChecked = s.Theme == ThemeModes.Dark;
            StartWithWindows.IsChecked = s.StartWithWindows;
            StartMinimized.IsChecked = s.StartMinimized;
            CloseToTray.IsChecked = s.CloseToTray;
            RemappingEnabled.IsChecked = s.RemappingEnabled;
            ShowMice.IsChecked = s.ShowMouseLikeDevices;
            LightingEnabled.IsChecked = s.LightingEnabled;
            VendorMacroKeys.IsChecked = s.VendorMacroKeys;
            RemapNote.Text = "Mappings work only while keyboard-mapper is running. " + App.PauseHotkey + " pauses and resumes all remapping at any time, " +
                             "also when a mapping went wrong and the keyboard is hard to use.";

            var hidden = s.HiddenDevices.Select(key =>
            {
                var device = _app.Engine.Devices.FirstOrDefault(d => string.Equals(d.Key, key, StringComparison.OrdinalIgnoreCase));
                var name = device != null ? _app.DisplayName(device) : (_app.Profiles.Find(key)?.DeviceName ?? "Not connected");
                return new KeyValuePair<string, string>(key, name + "  ·  hidden by you");
            }).ToList();
            hidden.AddRange(_app.Engine.Devices.Where(d => _app.IsAutoHidden(d) && !hidden.Any(h => string.Equals(h.Key, d.Key, StringComparison.OrdinalIgnoreCase)))
                .Select(d => new KeyValuePair<string, string>(d.Key, _app.DisplayName(d) + "  ·  looks like a mouse")));
            HiddenList.ItemsSource = hidden;
            HiddenCard.Visibility = hidden.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

            AboutText.Text = "keyboard-mapper " + App.Version + " · © 2026 Nikola Stjepanovic\nFree and open source under the MIT License – use, change and share it however you like.\n" +
                             "Detects every connected keyboard, lets you give any key a new function and lights each key the way you like, whatever the brand.";
            DataFolderText.Text = "Settings and keyboard profiles are stored in: " + AppPaths.DataDirectory + (AppPaths.IsPortable ? " (portable mode)" : string.Empty);
            _loading = false;
        }

        private void Theme_Click(object sender, RoutedEventArgs e)
        {
            if (_loading) return;
            var s = _app.Settings;
            s.Theme = ThemeDark.IsChecked == true ? ThemeModes.Dark : ThemeLight.IsChecked == true ? ThemeModes.Light : ThemeModes.System;
            s.Save();
            ThemeManager.Apply(s.Theme);
        }

        private void Changed(object sender, RoutedEventArgs e)
        {
            if (_loading) return;
            var s = _app.Settings;
            s.StartWithWindows = StartWithWindows.IsChecked == true;
            s.StartMinimized = StartMinimized.IsChecked == true;
            s.CloseToTray = CloseToTray.IsChecked == true;
            s.RemappingEnabled = RemappingEnabled.IsChecked == true;
            s.ShowMouseLikeDevices = ShowMice.IsChecked == true;
            s.LightingEnabled = LightingEnabled.IsChecked == true;
            s.VendorMacroKeys = VendorMacroKeys.IsChecked == true;
            s.Save();
            StartupManager.Sync(s.StartWithWindows);
            _app.ApplyMacroKeys();
            _app.ApplyLighting();
            _app.ApplyMappings();
        }

        private void Unhide_Click(object sender, RoutedEventArgs e)
        {
            if (!((sender as FrameworkElement)?.DataContext is KeyValuePair<string, string>)) return;
            var key = ((KeyValuePair<string, string>)((FrameworkElement)sender).DataContext).Key;
            _app.ConfirmKeyboard(key);
            _app.ApplyLighting();
            _app.ApplyMappings();
        }

        private void Link_RequestNavigate(object sender, System.Windows.Navigation.RequestNavigateEventArgs e)
        {
            try { Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true }); } catch { }
            e.Handled = true;
        }

        private void OpenData_Click(object sender, RoutedEventArgs e)
        {
            try { Process.Start(new ProcessStartInfo(AppPaths.DataDirectory) { UseShellExecute = true }); }
            catch (Exception ex) { Log.Error("Opening data folder", ex); }
        }
    }
}
