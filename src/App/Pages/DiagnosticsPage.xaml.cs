using System;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using KeyboardMapper.Core.Model;
using KeyboardMapper.Core.Storage;

namespace KeyboardMapper.App.Pages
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
            sb.AppendLine("keyboard-mapper " + App.Version + (AppPaths.IsPortable ? " (portable)" : string.Empty));
            sb.AppendLine("Windows: " + Environment.OSVersion.VersionString + (Environment.Is64BitOperatingSystem ? ", 64-bit" : ", 32-bit"));
            sb.AppendLine("Input hooks: " + (engine.HooksInstalled ? "installed" : "NOT installed – remapping unavailable"));
            sb.AppendLine("Remapping: " + (!_app.Settings.RemappingEnabled ? "switched off" : engine.Paused ? "paused" : "on") + ", " + _app.MappedKeyCount + " key(s) remapped");
            sb.AppendLine("Device matching: " + engine.DescribeCorrelation());
            sb.AppendLine("Extra key channels read directly: " + engine.DirectChannels);
            sb.AppendLine("Lighting: " + (_app.Settings.LightingEnabled ? "allowed" : "switched off in Settings") +
                          (KeyboardMapper.Platform.KeyboardInfo.WindowsDynamicLightingOn ? "; Windows Dynamic Lighting is ON (it may overrule keyboard-mapper)" : "; Windows Dynamic Lighting is off"));
            sb.AppendLine();

            var devices = engine.Devices;
            sb.AppendLine(devices.Count + " keyboard device(s) detected");
            foreach (var d in devices)
            {
                sb.AppendLine();
                sb.AppendLine("■ " + d.Name + (_app.IsHidden(d) ? "   [hidden]" : string.Empty));
                var alias = _app.DisplayName(d);
                if (alias != d.Name) sb.AppendLine("  Your name:     " + alias);
                sb.AppendLine("  Manufacturer:  " + (d.Manufacturer ?? "not reported"));
                sb.AppendLine("  Hardware id:   " + d.IdText);
                sb.AppendLine("  Connection:    " + d.Connection);
                sb.AppendLine("  Keys:          " + (d.KeyCount > 0 ? d.KeyCount.ToString() : "not reported") + (d.LooksLikeMouse ? "   (looks like a mouse)" : string.Empty));
                var light = _app.Lighting.GetInfo(d.Key);
                sb.AppendLine("  Lighting:      " + (!d.HasLighting ? "no LampArray channel" : light == null ? "LampArray channel (not opened)" :
                    light.Error != null ? "LampArray channel – " + light.Error : light.Summary + (light.Active ? " – controlled by keyboard-mapper" : string.Empty)));
                sb.AppendLine("  Channels:");
                foreach (var i in d.Interfaces)
                {
                    sb.AppendLine("    - " + i.Describe() + "  [page 0x" + i.UsagePage.ToString("X4") + ", usage 0x" + i.Usage.ToString("X2") + "]");
                    if (!hidePaths) sb.AppendLine("      " + i.Path);
                }
                var profile = _app.Profiles.Find(d.Key);
                if (profile == null) continue;
                if (profile.Keys.Count == 0) continue;
                sb.AppendLine("  Keys in profile:");
                foreach (var b in profile.Keys)
                    sb.AppendLine("    - " + b.DisplayName.PadRight(30) + " " + b.Signal.Id.PadRight(12) + " → " + (b.Action.IsDefault ? "unchanged" : b.Action.Kind == ActionKind.Text ? "types a text" : b.Action.Describe()) + (b.Learned ? "   (extra key)" : string.Empty));
            }

            var offline = _app.Profiles.All.Where(p => p.MappedCount > 0 || p.Keys.Any(b => b.Learned))
                .Where(p => !devices.Any(d => string.Equals(d.Key, p.DeviceKey, StringComparison.OrdinalIgnoreCase))).ToList();
            if (offline.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("Saved profiles for keyboards that are not connected:");
                foreach (var p in offline)
                    sb.AppendLine("  - " + (p.DeviceName ?? "Keyboard") + "  [" + p.DeviceKey + "]  " + p.MappedCount + " key(s) remapped");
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
