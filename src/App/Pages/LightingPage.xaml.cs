using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using KeyboardMapper.Core.Model;
using KeyboardMapper.Platform;
using KeyboardDevice = KeyboardMapper.Platform.KeyboardDevice;

namespace KeyboardMapper.App.Pages
{
    public partial class LightingPage : UserControl, IPage
    {
        private readonly App _app = (App)Application.Current;
        private readonly DispatcherTimer _previewTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
        private readonly DispatcherTimer _saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
        private string _selectedKey, _lampsShownFor;
        private Rgb _paint = new Rgb(255, 255, 255);
        private bool _loading;

        private static readonly KeyValuePair<LightEffect, string>[] Effects =
        {
            new KeyValuePair<LightEffect, string>(LightEffect.Static, "Static – one colour"),
            new KeyValuePair<LightEffect, string>(LightEffect.Breathing, "Breathing"),
            new KeyValuePair<LightEffect, string>(LightEffect.Spectrum, "Spectrum cycling"),
            new KeyValuePair<LightEffect, string>(LightEffect.Wave, "Rainbow wave"),
            new KeyValuePair<LightEffect, string>(LightEffect.Gradient, "Gradient of my colours"),
            new KeyValuePair<LightEffect, string>(LightEffect.Flow, "Flow of my colours"),
            new KeyValuePair<LightEffect, string>(LightEffect.Starlight, "Starlight"),
            new KeyValuePair<LightEffect, string>(LightEffect.Off, "Dark – only painted keys and typing")
        };

        private static readonly Dictionary<LightEffect, string> Hints = new Dictionary<LightEffect, string>
        {
            { LightEffect.Static, "Every light in the first colour." },
            { LightEffect.Breathing, "Fades in and out, one colour after the other." },
            { LightEffect.Spectrum, "The whole keyboard runs through the rainbow." },
            { LightEffect.Wave, "A rainbow travels across the keyboard." },
            { LightEffect.Gradient, "Your colours spread across the keyboard, standing still." },
            { LightEffect.Flow, "Your colours travel across the keyboard." },
            { LightEffect.Starlight, "Keys twinkle at random in your colours." },
            { LightEffect.Off, "No base effect." }
        };

        private static readonly KeyValuePair<int, string>[] Directions =
        {
            new KeyValuePair<int, string>(0, "→  left to right"), new KeyValuePair<int, string>(180, "←  right to left"),
            new KeyValuePair<int, string>(90, "↓  top to bottom"), new KeyValuePair<int, string>(270, "↑  bottom to top"),
            new KeyValuePair<int, string>(45, "↘  diagonal down"), new KeyValuePair<int, string>(315, "↗  diagonal up"),
            new KeyValuePair<int, string>(135, "↙  diagonal down, leftwards"), new KeyValuePair<int, string>(225, "↖  diagonal up, leftwards")
        };

        private static readonly KeyValuePair<ReactiveMode, string>[] Reactives =
        {
            new KeyValuePair<ReactiveMode, string>(ReactiveMode.None, "Nothing"),
            new KeyValuePair<ReactiveMode, string>(ReactiveMode.Key, "The pressed key flashes and fades"),
            new KeyValuePair<ReactiveMode, string>(ReactiveMode.Ripple, "A ripple spreads from the pressed key")
        };

        public LightingPage()
        {
            InitializeComponent();
            _loading = true;
            EffectCombo.ItemsSource = Effects;
            DirectionCombo.ItemsSource = Directions;
            ReactiveCombo.ItemsSource = Reactives;
            _loading = false;
            Lamps.LampPainted += OnLampPainted;
            _previewTimer.Tick += (s, e) => UpdatePreview();
            _saveTimer.Tick += (s, e) => { _saveTimer.Stop(); _app.Profiles.Save(); };
            Loaded += (s, e) => { _previewTimer.Start(); UpdatePreview(); };
            Unloaded += (s, e) =>
            {
                _previewTimer.Stop();
                if (_saveTimer.IsEnabled) { _saveTimer.Stop(); _app.Profiles.Save(); }
            };
        }

        private KeyboardDevice Device =>
            _app.Engine.Devices.FirstOrDefault(d => d.HasLighting && !_app.IsHidden(d) && string.Equals(d.Key, _selectedKey, StringComparison.OrdinalIgnoreCase));

        private LightingConfig Config
        {
            get
            {
                var d = Device;
                return d == null ? null : _app.ProfileFor(d).Lighting;
            }
        }

        public void RefreshView()
        {
            _loading = true;
            var devices = _app.Engine.Devices.Where(d => d.HasLighting && !_app.IsHidden(d)).ToList();
            var items = devices.Select(d => new KeyValuePair<string, string>(d.Key, _app.DisplayName(d))).ToList();
            var current = KeyboardCombo.ItemsSource as List<KeyValuePair<string, string>>;
            if (current == null || !current.SequenceEqual(items)) KeyboardCombo.ItemsSource = items;
            if (!items.Any(i => string.Equals(i.Key, _selectedKey, StringComparison.OrdinalIgnoreCase))) _selectedKey = items.Count > 0 ? items[0].Key : null;
            KeyboardCombo.SelectedItem = items.Cast<object>().FirstOrDefault(i => ((KeyValuePair<string, string>)i).Key == _selectedKey);
            KeyboardCombo.Visibility = items.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
            _loading = false;
            ShowSelected();
        }

        private void Keyboard_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (_loading || !(KeyboardCombo.SelectedItem is KeyValuePair<string, string>)) return;
            _selectedKey = ((KeyValuePair<string, string>)KeyboardCombo.SelectedItem).Key;
            ShowSelected();
        }

        private void ShowSelected()
        {
            var device = Device;
            var info = device == null ? null : _app.Lighting.GetInfo(device.Key);
            bool usable = info != null && info.Error == null;
            Editor.Visibility = usable ? Visibility.Visible : Visibility.Collapsed;

            if (device == null)
            {
                int keyboards = _app.Engine.Devices.Count(d => !_app.IsHidden(d));
                StatusText.Text = (keyboards == 0 ? "No keyboard detected." : "None of the connected keyboards offers per-key lighting through the open HID lighting standard (LampArray).") +
                                  "\n\nKeyboards that only work with their maker's own lighting protocol cannot be lit by keyboard-mapper; their own software keeps working as before. " +
                                  "Recent keyboards from many brands support the standard – sometimes after a firmware update.";
                _lampsShownFor = null;
                return;
            }
            if (!usable)
            {
                StatusText.Text = _app.DisplayName(device) + ": " + (info?.Error ?? "Reading the lights of this keyboard…");
                _lampsShownFor = null;
                return;
            }

            var config = _app.ProfileFor(device).Lighting;
            string shownFor = device.Key + "|" + info.Lamps.Count;
            if (_lampsShownFor != shownFor)
            {
                Lamps.SetLamps(info.Lamps, info.Width, info.Height);
                _lampsShownFor = shownFor;
            }

            var status = _app.DisplayName(device) + " – " + info.Lamps.Count + " lights, " + info.Lamps.Count(l => l.KeyUsage != 0) + " of them under keys. ";
            if (!_app.Settings.LightingEnabled) status += "Lighting control is switched off in Settings, so the keyboard shows its own lighting.";
            else if (!config.Enabled) status += "Not switched on: the keyboard shows its own lighting. The picture below previews what you set up.";
            else status += info.Active ? "keyboard-mapper is lighting this keyboard now." : "Starting…";
            if (config.Enabled && KeyboardInfo.WindowsDynamicLightingOnFor(device.LightingPath))
                status += "\n\nWindows Dynamic Lighting is switched on and may overrule these colours. If the keyboard does not follow the picture below, open " +
                          "Windows Settings › Personalisation › Dynamic Lighting, choose this keyboard and switch Dynamic Lighting off for it. The keyboard maker's own lighting software can interfere in the same way.";
            StatusText.Text = status;
            AboutText.Text = info.Summary + ".";

            _loading = true;
            EnableBox.IsChecked = config.Enabled;
            EffectCombo.SelectedItem = Effects.Cast<object>().First(p => ((KeyValuePair<LightEffect, string>)p).Key == config.Effect);
            DirectionCombo.SelectedItem = Directions.Cast<object>().OrderBy(p => AngleDistance(((KeyValuePair<int, string>)p).Key, config.Angle)).First();
            ReactiveCombo.SelectedItem = Reactives.Cast<object>().First(p => ((KeyValuePair<ReactiveMode, string>)p).Key == config.Reactive);
            BrightnessSlider.Value = config.Brightness;
            SpeedSlider.Value = config.Speed;
            _loading = false;
            UpdateControls(config);
        }

        private static int AngleDistance(int a, int b)
        {
            int d = Math.Abs(a - b) % 360;
            return d > 180 ? 360 - d : d;
        }

        internal static Brush BrushOf(Rgb c) => new SolidColorBrush(Color.FromRgb(c.R, c.G, c.B));

        private void UpdateControls(LightingConfig config)
        {
            BrightnessText.Text = config.Brightness + " %";
            SpeedText.Text = config.Speed.ToString();
            EffectHint.Text = Hints[config.Effect];
            bool palette = config.Effect != LightEffect.Spectrum && config.Effect != LightEffect.Wave && config.Effect != LightEffect.Off;
            bool directional = config.Effect == LightEffect.Wave || config.Effect == LightEffect.Gradient || config.Effect == LightEffect.Flow;
            bool animated = LightingRenderer.IsAnimated(config);
            PaletteRow.Visibility = palette ? Visibility.Visible : Visibility.Collapsed;
            DirectionLabel.Visibility = DirectionCombo.Visibility = directional ? Visibility.Visible : Visibility.Collapsed;
            SpeedLabel.Opacity = SpeedSlider.Opacity = SpeedText.Opacity = animated ? 1 : 0.4;
            SpeedSlider.IsEnabled = animated;
            PaintSwatch.Background = BrushOf(_paint);
            ReactiveSwatch.Background = BrushOf(config.ReactiveColor);
            ReactiveSwatch.Opacity = config.Reactive == ReactiveMode.None ? 0.4 : 1;

            PalettePanel.Children.Clear();
            bool single = config.Effect == LightEffect.Static;
            for (int i = 0; i < config.Colors.Count && (!single || i == 0); i++)
            {
                int index = i;
                var swatch = new Border
                {
                    Width = 34, Height = 26, CornerRadius = new CornerRadius(5), BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 6, 4),
                    Background = BrushOf(config.Colors[i]), Cursor = Cursors.Hand, ToolTip = config.Colors[i].ToHex()
                };
                swatch.SetResourceReference(Border.BorderBrushProperty, "ControlBorderBrush");
                swatch.MouseLeftButtonUp += (s, e) =>
                {
                    Rgb picked;
                    if (!PickColor(config.Colors[index], out picked)) return;
                    config.Colors[index] = picked;
                    Changed(config);
                };
                swatch.MouseRightButtonUp += (s, e) =>
                {
                    if (config.Colors.Count <= 1) return;
                    config.Colors.RemoveAt(index);
                    Changed(config);
                };
                PalettePanel.Children.Add(swatch);
            }
            if (!single && config.Colors.Count < LightingConfig.MaxColors)
            {
                var add = new Button { Content = "+ Add colour", Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(0, 0, 0, 4) };
                add.Click += (s, e) =>
                {
                    Rgb picked;
                    if (!PickColor(config.Colors.Count > 0 ? config.Colors[config.Colors.Count - 1] : Rgb.White, out picked)) return;
                    config.Colors.Add(picked);
                    Changed(config);
                };
                PalettePanel.Children.Add(add);
            }
            PaletteHint.Visibility = single ? Visibility.Collapsed : Visibility.Visible;
        }

        internal static bool PickColor(Rgb start, out Rgb picked)
        {
            picked = start;
            using (var dialog = new System.Windows.Forms.ColorDialog { FullOpen = true, AnyColor = true, Color = System.Drawing.Color.FromArgb(start.R, start.G, start.B) })
            {
                if (dialog.ShowDialog() != System.Windows.Forms.DialogResult.OK) return false;
                picked = new Rgb(dialog.Color.R, dialog.Color.G, dialog.Color.B);
                return true;
            }
        }

        /// <summary>The configuration was edited: show it, send it to the keyboard and save it soon.</summary>
        private void Changed(LightingConfig config)
        {
            var device = Device;
            if (device == null) return;
            UpdateControls(config);
            _app.Lighting.SetConfig(device.Key, config);
            _saveTimer.Stop();
            _saveTimer.Start();
        }

        private void UpdatePreview()
        {
            if (!IsVisible || Editor.Visibility != Visibility.Visible) return;
            var device = Device;
            if (device == null) return;
            var config = _app.ProfileFor(device).Lighting;
            ICollection<int> marked = DimModeBox.IsChecked == true ? (ICollection<int>)config.KeyBrightness.Keys : config.KeyColors.Keys;
            Lamps.SetColors(_app.Lighting.Preview(device.Key, config), marked);
        }

        private void Enable_Click(object sender, RoutedEventArgs e)
        {
            var config = Config;
            if (_loading || config == null) return;
            bool on = EnableBox.IsChecked == true;
            if (on && !_app.Settings.LightingConsentAsked)
            {
                var answer = MessageBox.Show(Window.GetWindow(this),
                    "keyboard-mapper will now send lighting commands to this keyboard, using the open HID lighting standard.\n\n" +
                    "• Nothing is stored in the keyboard. Switch this off or exit keyboard-mapper and the keyboard goes back to its own lighting.\n" +
                    "• Lighting runs only while keyboard-mapper is running (it stays in the notification area).\n" +
                    "• Windows Dynamic Lighting or the keyboard maker's software may fight over the lights; switch one of them off if colours flicker.\n\n" +
                    "Light this keyboard with keyboard-mapper?",
                    "keyboard-mapper – lighting", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.Yes);
                if (answer != MessageBoxResult.Yes) { EnableBox.IsChecked = false; return; }
                _app.Settings.LightingConsentAsked = true;
            }
            if (on && !_app.Settings.LightingEnabled) _app.Settings.LightingEnabled = true;
            _app.Settings.Save();
            config.Enabled = on;
            _app.Profiles.Save();
            _app.ApplyLighting();
            ShowSelected();
        }

        private void Effect_Changed(object sender, SelectionChangedEventArgs e)
        {
            var config = Config;
            if (_loading || config == null || !(EffectCombo.SelectedItem is KeyValuePair<LightEffect, string>)) return;
            config.Effect = ((KeyValuePair<LightEffect, string>)EffectCombo.SelectedItem).Key;
            // Effects that blend colours need at least two to show anything.
            if ((config.Effect == LightEffect.Gradient || config.Effect == LightEffect.Flow) && config.Colors.Count < 2)
                config.Colors.Add(config.Colors.Count > 0 && config.Colors[0].Equals(new Rgb(255, 0, 128)) ? new Rgb(0, 200, 255) : new Rgb(255, 0, 128));
            Changed(config);
        }

        private void Direction_Changed(object sender, SelectionChangedEventArgs e)
        {
            var config = Config;
            if (_loading || config == null || !(DirectionCombo.SelectedItem is KeyValuePair<int, string>)) return;
            config.Angle = ((KeyValuePair<int, string>)DirectionCombo.SelectedItem).Key;
            Changed(config);
        }

        private void Reactive_Changed(object sender, SelectionChangedEventArgs e)
        {
            var config = Config;
            if (_loading || config == null || !(ReactiveCombo.SelectedItem is KeyValuePair<ReactiveMode, string>)) return;
            config.Reactive = ((KeyValuePair<ReactiveMode, string>)ReactiveCombo.SelectedItem).Key;
            Changed(config);
        }

        private void Slider_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            var config = Config;
            if (_loading || config == null) return;
            config.Brightness = (int)Math.Round(BrightnessSlider.Value);
            config.Speed = Math.Max(1, (int)Math.Round(SpeedSlider.Value));
            BrightnessText.Text = config.Brightness + " %";
            SpeedText.Text = config.Speed.ToString();
            var device = Device;
            if (device == null) return;
            _app.Lighting.SetConfig(device.Key, config);
            _saveTimer.Stop();
            _saveTimer.Start();
        }

        private void PaintSwatch_Click(object sender, MouseButtonEventArgs e)
        {
            Rgb picked;
            if (!PickColor(_paint, out picked)) return;
            _paint = picked;
            PaintSwatch.Background = BrushOf(_paint);
        }

        private void ReactiveSwatch_Click(object sender, MouseButtonEventArgs e)
        {
            var config = Config;
            Rgb picked;
            if (config == null || !PickColor(config.ReactiveColor, out picked)) return;
            config.ReactiveColor = picked;
            Changed(config);
        }

        private void OnLampPainted(int index, bool paint)
        {
            var config = Config;
            var device = Device;
            if (config == null || device == null) return;
            if (DimModeBox.IsChecked == true)
            {
                int percent = (int)Math.Round(DimSlider.Value);
                if (paint && percent < 100) config.KeyBrightness[index] = percent;
                else if (!config.KeyBrightness.Remove(index)) return;
            }
            else if (paint) config.KeyColors[index] = _paint;
            else if (!config.KeyColors.Remove(index)) return;
            _app.Lighting.SetConfig(device.Key, config);
            _saveTimer.Stop();
            _saveTimer.Start();
        }

        private void PaintAll_Click(object sender, RoutedEventArgs e)
        {
            var config = Config;
            var device = Device;
            var info = device == null ? null : _app.Lighting.GetInfo(device.Key);
            if (config == null || info == null) return;
            foreach (var lamp in info.Lamps) config.KeyColors[lamp.Index] = _paint;
            Changed(config);
        }

        private void DimMode_Click(object sender, RoutedEventArgs e) => UpdatePreview();

        private void DimSlider_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (DimText != null) DimText.Text = (int)Math.Round(DimSlider.Value) + " %";
        }

        private void ClearDim_Click(object sender, RoutedEventArgs e)
        {
            var config = Config;
            if (config == null || config.KeyBrightness.Count == 0) return;
            config.KeyBrightness.Clear();
            Changed(config);
        }

        private void ClearPaint_Click(object sender, RoutedEventArgs e)
        {
            var config = Config;
            if (config == null || config.KeyColors.Count == 0) return;
            config.KeyColors.Clear();
            Changed(config);
        }
    }
}
