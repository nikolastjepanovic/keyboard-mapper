using System;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using MouseDetector.App.Pages;

namespace MouseDetector.App
{
    public interface IPage
    {
        /// <summary>Re-reads state from the app (no hardware access).</summary>
        void RefreshView();
    }

    public partial class MainWindow : Window
    {
        private readonly App _app = (App)Application.Current;
        private MicePage _mice;
        private DiagnosticsPage _diagnostics;
        private SettingsPage _settings;
        private bool _closeHintShown;

        public MainWindow()
        {
            InitializeComponent();
            VersionText.Text = "Version " + App.Version + " · MIT License";
            _app.StateChanged += (s, e) =>
            {
                UpdateSidebarStatus();
                RefreshCurrentPage();
            };
            ShowPage(NavMice);
            UpdateSidebarStatus();
        }

        private void UpdateSidebarStatus()
        {
            int mice = _app.Engine.Devices.Count(d => !_app.IsHidden(d));
            int mapped = _app.MappedButtonCount;
            var s = mice + (mice == 1 ? " mouse detected" : " mice detected");
            if (!_app.Settings.RemappingEnabled) s += "\nRemapping is off";
            else if (_app.Engine.Paused) s += "\nRemapping paused";
            else if (mapped > 0) s += "\n" + mapped + " button" + (mapped == 1 ? string.Empty : "s") + " remapped";
            SidebarStatus.Text = s;
        }

        private void Link_RequestNavigate(object sender, System.Windows.Navigation.RequestNavigateEventArgs e)
        {
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true }); } catch { }
            e.Handled = true;
        }

        public void RefreshCurrentPage() => (PageHost.Content as IPage)?.RefreshView();

        public void Navigate(string page)
        {
            if (string.Equals(page, "diagnostics", StringComparison.OrdinalIgnoreCase)) NavDiagnostics.IsChecked = true;
            else if (string.Equals(page, "settings", StringComparison.OrdinalIgnoreCase)) NavSettings.IsChecked = true;
            else NavMice.IsChecked = true;
        }

        private void Nav_Checked(object sender, RoutedEventArgs e)
        {
            if (!IsInitialized || PageHost == null) return;
            ShowPage(sender as RadioButton);
        }

        private void ShowPage(RadioButton nav)
        {
            UserControl page;
            if (nav == NavDiagnostics) page = _diagnostics ?? (_diagnostics = new DiagnosticsPage());
            else if (nav == NavSettings) page = _settings ?? (_settings = new SettingsPage());
            else page = _mice ?? (_mice = new MicePage());
            PageHost.Content = page;
            (page as IPage)?.RefreshView();
        }

        protected override void OnClosing(CancelEventArgs e)
        {
            if (_app.Settings.CloseToTray)
            {
                e.Cancel = true;
                Hide();
                if (!_closeHintShown)
                {
                    _closeHintShown = true;
                    _app.Tray?.ShowBalloon("mouse-detector is still running", "Button mappings keep working. Right-click the tray icon to exit.");
                }
                return;
            }
            base.OnClosing(e);
            _app.ExitApplication();
        }
    }
}
