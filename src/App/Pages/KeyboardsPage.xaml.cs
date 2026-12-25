using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using KeyboardMapper.Core.Model;
using KeyboardMapper.Platform;
using KeyboardDevice = KeyboardMapper.Platform.KeyboardDevice;

namespace KeyboardMapper.App.Pages
{
    public abstract class Observable : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;
        protected void Raise(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    public sealed class KeyboardCard : Observable
    {
        private bool _isActive;
        public KeyboardDevice Device { get; set; }
        public string Name { get; set; }
        public string Maker { get; set; }
        public string Details { get; set; }
        public string Badge { get; set; }
        public Brush BadgeBrush { get; set; }
        public bool IsActive
        {
            get { return _isActive; }
            set { if (_isActive != value) { _isActive = value; Raise(nameof(IsActive)); } }
        }
    }

    public sealed class ButtonRow : Observable
    {
        private bool _isPressed;
        public MappedKey Button { get; set; }
        public string Name => Button.DisplayName;
        public string Sends => "Sends: " + Button.Signal.Describe();
        public bool IsLearned => Button.Learned;
        public string ActionText => Button.Action.IsDefault ? "Unchanged – " + NaturalFunction(Button.Signal) : Button.Action.Describe();
        public Brush ActionBrush { get; set; }
        public string ResetText => Button.Learned ? "Remove" : "Reset";
        public string ResetTip => Button.Learned ? "Remove this key from the list and drop its mapping." : "Give this key its normal function and name back.";
        public bool CanReset => Button.Learned || !Button.Action.IsDefault || !string.IsNullOrWhiteSpace(Button.Name);
        public bool IsPressed
        {
            get { return _isPressed; }
            set { if (_isPressed != value) { _isPressed = value; Raise(nameof(IsPressed)); } }
        }

        /// <summary>What the key does when keyboard-mapper leaves it alone.</summary>
        public static string NaturalFunction(Signal s) =>
            s.Kind == SignalKind.Key ? "works as " + KeyNames.Name(s.Code) : "whatever Windows or the keyboard software does with it";
    }

    public partial class KeyboardsPage : UserControl, IPage
    {
        private readonly App _app = (App)Application.Current;
        private readonly DispatcherTimer _activityTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        private readonly Dictionary<string, DispatcherTimer> _flashTimers = new Dictionary<string, DispatcherTimer>();
        private List<KeyboardCard> _cards = new List<KeyboardCard>();
        private List<ButtonRow> _rows = new List<ButtonRow>();
        private string _selectedKey;
        private bool _refreshing;

        public KeyboardsPage()
        {
            InitializeComponent();
            _app.Engine.Input += OnEngineInput;
            KeyView.KeyClicked += OnKeyClicked;
            _activityTimer.Tick += (s, e) => UpdateActivity();
            Loaded += (s, e) => _activityTimer.Start();
            Unloaded += (s, e) => _activityTimer.Stop();
        }

        private KeyboardCard Selected => KeyboardList.SelectedItem as KeyboardCard;

        private Brush Res(string key) => TryFindResource(key) as Brush ?? Brushes.Gray; // resources can be gone while the app is closing

        public void RefreshView()
        {
            _refreshing = true;
            var devices = _app.Engine.Devices.Where(d => !_app.IsHidden(d)).ToList();
            _cards = devices.Select(d =>
            {
                var profile = _app.ProfileFor(d);
                int mapped = profile.MappedCount;
                var details = new List<string> { d.Connection };
                if (d.HasLighting) details.Add("per-key lighting");
                return new KeyboardCard
                {
                    Device = d,
                    Name = _app.DisplayName(d),
                    Maker = d.Manufacturer ?? "Unknown manufacturer",
                    Details = string.Join(" · ", details),
                    Badge = !_app.Settings.RemappingEnabled && mapped > 0 ? "remapping is off"
                        : mapped == 0 ? "no key remapped" : mapped + (mapped == 1 ? " key remapped" : " keys remapped"),
                    BadgeBrush = mapped == 0 || !_app.Settings.RemappingEnabled ? Res("MutedBrush") : Res("OkBrush")
                };
            }).ToList();
            KeyboardList.ItemsSource = _cards;
            var mice = _app.Engine.Devices.Where(d => _app.IsAutoHidden(d))
                .Select(d => new KeyValuePair<string, string>(d.Key, _app.DisplayName(d) + " is not shown: it looks like a mouse that only reports a keyboard to Windows for its extra buttons. ")).ToList();
            AutoHiddenList.ItemsSource = mice;
            AutoHiddenList.Visibility = mice.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            var select = _cards.FirstOrDefault(c => c.Device.Key == _selectedKey) ?? _cards.FirstOrDefault();
            KeyboardList.SelectedItem = select;
            _refreshing = false;
            ShowSelected();
            UpdateActivity();
        }

        private void KeyboardList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_refreshing) return;
            ShowSelected();
        }

        private void ShowSelected()
        {
            var card = Selected;
            _selectedKey = card?.Device.Key ?? _selectedKey;
            bool any = card != null;
            EmptyText.Visibility = any ? Visibility.Collapsed : Visibility.Visible;
            KeysCard.Visibility = ButtonsCard.Visibility = InterfacesCard.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
            RenameButton.IsEnabled = HideButton.IsEnabled = MapButton.IsEnabled = any;
            if (!any)
            {
                StatusText.Text = "Waiting for a keyboard…";
                ButtonList.ItemsSource = null;
                return;
            }

            var d = card.Device;
            var profile = _app.ProfileFor(d);
            var listed = profile.Keys.Where(k => !k.IsUntouched).ToList();
            _rows = listed.Select(b => new ButtonRow
            {
                Button = b,
                ActionBrush = b.Action.IsDefault ? Res("SubtleTextBrush") : Res("AccentBrush")
            }).ToList();
            ButtonList.ItemsSource = _rows;
            NoChangesText.Visibility = _rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

            KeyView.ReleaseAll();
            foreach (int code in KeyView.Codes)
            {
                var key = profile.Find(Signal.Key(code));
                bool mapped = key != null && !key.Action.IsDefault;
                string name = key != null && !string.IsNullOrWhiteSpace(key.Name) ? key.Name + " (" + KeyNames.Name(code) + ")" : KeyNames.Name(code);
                KeyView.SetKey(code, mapped, mapped ? ShortAction(key.Action) : null,
                    name + (mapped ? " → " + key.Action.Describe() : " – unchanged") + "\nClick to change");
            }

            int extra = profile.Keys.Count(b => b.Learned);
            var status = card.Name + " – " + (profile.MappedCount == 0 ? "no key remapped" : profile.MappedCount == 1 ? "1 key remapped" : profile.MappedCount + " keys remapped");
            if (extra > 0) status += ", " + extra + (extra == 1 ? " extra key found by you" : " extra keys found by you");
            status += ".";
            if (!_app.Engine.HooksInstalled) status += "\nWindows did not allow keyboard-mapper to intercept input, so remapping is unavailable. Detection still works.";
            else if (!_app.Settings.RemappingEnabled) status += "\nRemapping is switched off in Settings; key functions below are saved but not applied.";
            else if (_app.Engine.Paused) status += "\nRemapping is paused. Press " + App.PauseHotkey + " or use the tray icon to resume.";
            else if (profile.MappedCount > 0) status += "\nPress " + App.PauseHotkey + " at any time to pause all remapping.";
            StatusText.Text = status;

            var info = new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>("Name reported by the device", d.Name),
                new KeyValuePair<string, string>("Manufacturer", d.Manufacturer ?? "not reported"),
                new KeyValuePair<string, string>("Hardware id", d.IdText),
                new KeyValuePair<string, string>("Connection", d.Connection),
                new KeyValuePair<string, string>("Keys reported to Windows", d.KeyCount > 0 ? d.KeyCount + (d.FunctionKeyCount > 0 ? " (" + d.FunctionKeyCount + " function keys)" : string.Empty) : "not reported"),
                new KeyValuePair<string, string>("Per-key lighting", d.HasLighting ? "yes – open the Lighting page" : "no standard lighting channel reported"),
                new KeyValuePair<string, string>("Channels", string.Join("\n", d.Interfaces.Select(i => i.Describe()).GroupBy(x => x).Select(g => g.Count() > 1 ? g.Key + " ×" + g.Count() : g.Key)))
            };
            InfoList.ItemsSource = info;
        }

        private static string ShortAction(KeyAction a)
        {
            switch (a.Kind)
            {
                case ActionKind.Disabled: return "off";
                case ActionKind.Text: return "text";
                case ActionKind.Launch: return "opens";
                default: return a.Describe();
            }
        }

        private void UpdateActivity()
        {
            var active = _app.Engine.LastActiveAgeMs < 1200 ? _app.Engine.LastActiveDevice : null;
            foreach (var card in _cards) card.IsActive = active != null && string.Equals(card.Device.Key, active, StringComparison.OrdinalIgnoreCase);
        }

        // Raised on the input thread.
        private void OnEngineInput(InputEvent e)
        {
            if (!string.Equals(e.DeviceKey, _selectedKey, StringComparison.OrdinalIgnoreCase)) return;
            Dispatcher.BeginInvoke(new Action(() => Flash(e)));
        }

        private void Flash(InputEvent e)
        {
            if (!IsVisible) return;
            if (e.Signal.Kind == SignalKind.Key) KeyView.SetPressed(e.Signal.Code, e.Down);
            var id = e.Signal.Id;
            var row = _rows.FirstOrDefault(r => r.Button.Signal.Id == id);
            if (row == null) return;
            bool momentary = e.Signal.Kind == SignalKind.Hid;
            row.IsPressed = e.Down || momentary;
            if (!momentary) return;

            DispatcherTimer timer;
            if (!_flashTimers.TryGetValue(id, out timer))
            {
                timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
                timer.Tick += (s, a) =>
                {
                    timer.Stop();
                    var current = _rows.FirstOrDefault(r => r.Button.Signal.Id == id);
                    if (current != null) current.IsPressed = false;
                };
                _flashTimers[id] = timer;
            }
            timer.Stop();
            timer.Start();
        }

        /// <summary>A key in the picture was clicked: choose its function.</summary>
        private void OnKeyClicked(int code)
        {
            var card = Selected;
            if (card == null) return;
            var profile = _app.ProfileFor(card.Device);
            var signal = Signal.Key(code);
            Edit(card, profile, profile.Find(signal) ?? new MappedKey { Signal = signal });
        }

        private void Edit(KeyboardCard card, KeyboardProfile profile, MappedKey key)
        {
            var action = ActionEditorWindow.Show(Window.GetWindow(this), key, card.Name);
            if (action == null) return;
            if (!action.IsDefault)
            {
                if (!ConfirmFirstRemap()) return;
                if (key.Signal.Kind == SignalKind.Key && IsEssential(key.Signal.Code) && !ConfirmEssential(card, key)) return;
            }
            if (profile.Find(key.Signal) == null) profile.Keys.Add(key);
            key.Action = action;
            profile.Prune();
            _app.SaveProfiles();
        }

        /// <summary>Keys people get stuck without.</summary>
        private static bool IsEssential(int code) =>
            code == 0x0D || code == 0x1B || code == 0x08 || code == 0x20 || code == 0x09 || KeyNames.IsModifier(code) || code == 0x7B;

        private bool ConfirmEssential(KeyboardCard card, MappedKey key)
        {
            var answer = MessageBox.Show(Window.GetWindow(this),
                KeyNames.Name(key.Signal.Code) + " is a key most programs rely on" + (key.Signal.Code == 0x7B ? " and part of the pause shortcut" : string.Empty) + ".\n\n" +
                "After this change it no longer does its normal job on “" + card.Name + "”. If you get stuck, press " + App.PauseHotkey +
                " (it always works) or use the tray icon to pause all remapping, then change it back.\n\nContinue?",
                "keyboard-mapper", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
            return answer == MessageBoxResult.Yes;
        }

        private void Refresh_Click(object sender, RoutedEventArgs e) => _app.Engine.Refresh();

        /// <summary>The mouse guess was wrong for this device: list it as a keyboard from now on.</summary>
        private void IsKeyboard_Click(object sender, RoutedEventArgs e)
        {
            if (!((sender as FrameworkContentElement)?.DataContext is KeyValuePair<string, string>)) return;
            var key = ((KeyValuePair<string, string>)((FrameworkContentElement)sender).DataContext).Key;
            _app.ConfirmKeyboard(key);
            _selectedKey = key;
            _app.ApplyMappings();
        }

        private void Rename_Click(object sender, RoutedEventArgs e)
        {
            var card = Selected;
            if (card == null) return;
            var name = InputDialog.Show(Window.GetWindow(this), "Rename keyboard", "Name for this keyboard (leave empty to use the name it reports):", card.Name);
            if (name == null) return;
            if (string.IsNullOrWhiteSpace(name)) _app.Settings.DeviceAliases.Remove(card.Device.Key);
            else _app.Settings.DeviceAliases[card.Device.Key] = name.Trim();
            _app.Settings.Save();
            RefreshView();
        }

        private void Hide_Click(object sender, RoutedEventArgs e)
        {
            var card = Selected;
            if (card == null) return;
            var profile = _app.Profiles.Find(card.Device.Key);
            var text = "Hide “" + card.Name + "”?\n\nUse this for devices that are not really a keyboard. You can bring it back in Settings.";
            if (profile != null && profile.MappedCount > 0) text += "\n\nIts key mappings keep working while it is hidden.";
            if (MessageBox.Show(Window.GetWindow(this), text, "keyboard-mapper", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
            _app.Settings.ConfirmedKeyboards.RemoveAll(k => string.Equals(k, card.Device.Key, StringComparison.OrdinalIgnoreCase));
            // A device the mouse guess already leaves out needs no entry of its own.
            if (!_app.IsAutoHidden(card.Device)) _app.Settings.HiddenDevices.Add(card.Device.Key);
            _app.Settings.Save();
            _app.ApplyMappings();
        }

        private void Map_Click(object sender, RoutedEventArgs e)
        {
            var card = Selected;
            if (card == null) return;
            var profile = _app.ProfileFor(card.Device);
            var window = new LearnWindow(card.Device, card.Name, profile, new HashSet<int>(KeyView.Codes)) { Owner = Window.GetWindow(this) };
            if (window.ShowDialog() == true && window.Added.Count > 0)
            {
                foreach (var key in window.Added)
                    if (profile.Find(key.Signal) == null) profile.Keys.Add(key);
                if (window.Added.Any(b => !b.Action.IsDefault) && !ConfirmFirstRemap()) foreach (var b in window.Added) b.Action = KeyAction.None;
                _app.SaveProfiles();
            }
            else RefreshView();
        }

        private static ButtonRow RowOf(object sender) => (sender as FrameworkElement)?.DataContext as ButtonRow;

        private void Change_Click(object sender, RoutedEventArgs e)
        {
            var row = RowOf(sender);
            var card = Selected;
            if (row == null || card == null) return;
            Edit(card, _app.ProfileFor(card.Device), row.Button);
        }

        /// <summary>Explains once how remapping works before the first mapping is switched on.</summary>
        private bool ConfirmFirstRemap()
        {
            if (_app.Settings.RemapConsentAsked) return true;
            var answer = MessageBox.Show(Window.GetWindow(this),
                "To change what a key does, keyboard-mapper watches keyboard input while it is running and replaces the keys you remapped. " +
                "Nothing is recorded or sent anywhere, and no driver is installed.\n\n" +
                "• Mappings only work while keyboard-mapper is running (it stays in the notification area).\n" +
                "• " + App.PauseHotkey + " pauses all remapping at any time.\n" +
                "• Some games with anti-cheat ignore remapped keys.\n\n" +
                "Turn on key remapping?",
                "keyboard-mapper – first mapping", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.Yes);
            if (answer != MessageBoxResult.Yes) return false;
            _app.Settings.RemapConsentAsked = true;
            _app.Settings.RemappingEnabled = true;
            _app.Settings.Save();
            return true;
        }

        private void RenameButton_Click(object sender, RoutedEventArgs e)
        {
            var row = RowOf(sender);
            if (row == null) return;
            var name = InputDialog.Show(Window.GetWindow(this), "Rename key",
                "Name for this key (leave empty to use “" + row.Button.Signal.Describe() + "”):", row.Button.Name ?? string.Empty);
            if (name == null) return;
            row.Button.Name = string.IsNullOrWhiteSpace(name) ? null : name.Trim();
            var card = Selected;
            if (card != null) _app.ProfileFor(card.Device).Prune();
            _app.SaveProfiles();
        }

        private void Reset_Click(object sender, RoutedEventArgs e)
        {
            var row = RowOf(sender);
            var card = Selected;
            if (row == null || card == null) return;
            var profile = _app.ProfileFor(card.Device);
            if (row.Button.Learned)
            {
                if (MessageBox.Show(Window.GetWindow(this), "Remove “" + row.Name + "” from this keyboard?\n\nYou can add it again with “Find extra keys…”.",
                        "keyboard-mapper", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
                profile.Keys.Remove(row.Button);
            }
            else
            {
                row.Button.Action = KeyAction.None;
                row.Button.Name = null;
                profile.Prune();
            }
            _app.SaveProfiles();
        }
    }
}
