using System;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using MouseDetector.Core.Model;
using MouseDetector.Core.Storage;

namespace MouseDetector.App.Pages
{
    public partial class DiagnosticsPage : UserControl, IPage
    {
        private readonly App _app = (App)Application.Current;

        public DiagnosticsPage()
        {
            InitializeComponent();
        }

        public void RefreshView() => ReportBox.Text = BuildReport(HidePaths.IsChecked == true);

        private string BuildReport(bool hidePaths)
        {
            var sb = new StringBuilder();
            var engine = _app.Engine;
            sb.AppendLine("mouse-detector " + App.Version + (AppPaths.IsPortable ? " (portable)" : string.Empty));
            sb.AppendLine("Windows: " + Environment.OSVersion.VersionString + (Environment.Is64BitOperatingSystem ? ", 64-bit" : ", 32-bit"));
            sb.AppendLine("Input hooks: " + (engine.HooksInstalled ? "installed" : "NOT installed – remapping unavailable"));
            sb.AppendLine("Remapping: " + (!_app.Settings.RemappingEnabled ? "switched off" : engine.Paused ? "paused" : "on") + ", " + _app.MappedButtonCount + " button(s) remapped");
            sb.AppendLine("Device matching: " + engine.DescribeCorrelation());
            sb.AppendLine();

            var devices = engine.Devices;
            sb.AppendLine(devices.Count + " mouse device(s) detected");
            foreach (var d in devices)
            {
                sb.AppendLine();
                sb.AppendLine("■ " + d.Name + (_app.IsHidden(d) ? "   [hidden]" : string.Empty));
                var alias = _app.DisplayName(d);
                if (alias != d.Name) sb.AppendLine("  Your name:     " + alias);
                sb.AppendLine("  Manufacturer:  " + (d.Manufacturer ?? "not reported"));
                sb.AppendLine("  Hardware id:   " + d.IdText);
                sb.AppendLine("  Connection:    " + d.Connection);
                sb.AppendLine("  Buttons:       " + (d.ButtonCount > 0 ? d.ButtonCount.ToString() : "not reported") + (d.HasHorizontalWheel ? ", horizontal wheel" : string.Empty));
                sb.AppendLine("  Channels:");
                foreach (var i in d.Interfaces)
                {
                    sb.AppendLine("    - " + i.Describe() + "  [page 0x" + i.UsagePage.ToString("X4") + ", usage 0x" + i.Usage.ToString("X2") + "]");
                    if (!hidePaths) sb.AppendLine("      " + i.Path);
                }
                var profile = _app.Profiles.Find(d.Key);
                if (profile == null) continue;
                sb.AppendLine("  Buttons in profile:");
                foreach (var b in profile.Buttons)
                    sb.AppendLine("    - " + b.DisplayName.PadRight(30) + " " + b.Signal.Id.PadRight(12) + " → " + (b.Action.IsDefault ? "unchanged" : b.Action.Describe()) + (b.Learned ? "   (mapped by you)" : string.Empty));
            }

            var offline = _app.Profiles.All.Where(p => p.MappedCount > 0 || p.Buttons.Any(b => b.Learned))
                .Where(p => !devices.Any(d => string.Equals(d.Key, p.DeviceKey, StringComparison.OrdinalIgnoreCase))).ToList();
            if (offline.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("Saved profiles for mice that are not connected:");
                foreach (var p in offline)
                    sb.AppendLine("  - " + (p.DeviceName ?? "Mouse") + "  [" + p.DeviceKey + "]  " + p.MappedCount + " button(s) remapped");
            }
            return sb.ToString();
        }

        private void Refresh_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button) _app.Engine.Refresh();
            RefreshView();
        }

        private void Copy_Click(object sender, RoutedEventArgs e)
        {
            try { Clipboard.SetText(ReportBox.Text); }
            catch (Exception ex) { Log.Error("Copying report", ex); }
        }
    }
}
