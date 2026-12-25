using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using MouseDetector.Core.Model;
using MouseDetector.Platform;

namespace MouseDetector.App.Pages
{
    public abstract class Observable : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;
        protected void Raise(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    public sealed class MouseCard : Observable
    {
        private bool _isActive;
        public MouseDevice Device { get; set; }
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
        public MappedButton Button { get; set; }
        public string Name => Button.DisplayName;
        public string Sends => "Sends: " + Button.Signal.Describe();
        public bool IsLearned => Button.Learned;
        public string ActionText => Button.Action.IsDefault ? "Unchanged – " + NaturalFunction(Button.Signal) : Button.Action.Describe();
        public Brush ActionBrush { get; set; }
        public string ResetText => Button.Learned ? "Remove" : "Reset";
        public string ResetTip => Button.Learned ? "Remove this button from the list and drop its mapping." : "Give this button its normal function and name back.";
        public bool CanReset => Button.Learned || !Button.Action.IsDefault || !string.IsNullOrWhiteSpace(Button.Name);
        public bool IsPressed
        {
            get { return _isPressed; }
            set { if (_isPressed != value) { _isPressed = value; Raise(nameof(IsPressed)); } }
        }

        /// <summary>What the button does when mouse-detector leaves it alone.</summary>
        public static string NaturalFunction(Signal s)
        {
            switch (s.Kind)
            {
                case SignalKind.MouseButton:
                    switch (s.Code)
                    {
                        case 1: return "left click";
                        case 2: return "right click";
                        case 3: return "middle click";
                        case 4: return "Back";
                        default: return "Forward";
                    }
                case SignalKind.Wheel: return s.Code <= 2 ? "scrolls" : "scrolls sideways";
                case SignalKind.Key: return "types " + KeyNames.Name(s.Code);
                default: return "whatever the mouse software decides";
            }
        }
    }

    public partial class MicePage : UserControl, IPage
    {
        private readonly App _app = (App)Application.Current;
        private readonly DispatcherTimer _activityTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        private readonly Dictionary<string, DispatcherTimer> _flashTimers = new Dictionary<string, DispatcherTimer>();
        private List<MouseCard> _cards = new List<MouseCard>();
        private List<ButtonRow> _rows = new List<ButtonRow>();
        private string _selectedKey;
        private bool _refreshing;

        public MicePage()
        {
            InitializeComponent();
            _app.Engine.Input += OnEngineInput;
            _activityTimer.Tick += (s, e) => UpdateActivity();
            Loaded += (s, e) => _activityTimer.Start();
            Unloaded += (s, e) => _activityTimer.Stop();
        }

        private MouseCard Selected => MouseList.SelectedItem as MouseCard;

        private Brush Res(string key) => (Brush)FindResource(key);

        public void RefreshView()
        {
            _refreshing = true;
            var devices = _app.Engine.Devices.Where(d => !_app.IsHidden(d)).ToList();
            _cards = devices.Select(d =>
            {
                var profile = _app.ProfileFor(d);
                int mapped = profile.MappedCount;
                var details = new List<string> { d.Connection };
                if (d.ButtonCount > 0) details.Add(d.ButtonCount + " buttons");
                return new MouseCard
                {
                    Device = d,
                    Name = _app.DisplayName(d),
                    Maker = d.Manufacturer ?? "Unknown manufacturer",
                    Details = string.Join(" · ", details),
                    Badge = !_app.Settings.RemappingEnabled && mapped > 0 ? "remapping is off"
                        : mapped == 0 ? "no button remapped" : mapped + (mapped == 1 ? " button remapped" : " buttons remapped"),
                    BadgeBrush = mapped == 0 || !_app.Settings.RemappingEnabled ? Res("MutedBrush") : Res("OkBrush")
                };
            }).ToList();
            MouseList.ItemsSource = _cards;
            var keyboards = _app.Engine.Devices.Where(d => _app.IsAutoHidden(d))
                .Select(d => new KeyValuePair<string, string>(d.Key, _app.DisplayName(d) + " is not shown: it looks like a keyboard that only reports a mouse to Windows. ")).ToList();
            AutoHiddenList.ItemsSource = keyboards;
            AutoHiddenList.Visibility = keyboards.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            var select = _cards.FirstOrDefault(c => c.Device.Key == _selectedKey) ?? _cards.FirstOrDefault();
            MouseList.SelectedItem = select;
            _refreshing = false;
            ShowSelected();
            UpdateActivity();
        }

        private void MouseList_SelectionChanged(object sender, SelectionChangedEventArgs e)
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
            ButtonsCard.Visibility = InterfacesCard.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
            RenameButton.IsEnabled = HideButton.IsEnabled = MapButton.IsEnabled = any;
            if (!any)
            {
                StatusText.Text = "Waiting for a mouse…";
                ButtonList.ItemsSource = null;
                return;
            }

            var d = card.Device;
            var profile = _app.ProfileFor(d);
            _rows = profile.Buttons.Select(b => new ButtonRow
            {
                Button = b,
                ActionBrush = b.Action.IsDefault ? Res("SubtleTextBrush") : Res("AccentBrush")
            }).ToList();
            ButtonList.ItemsSource = _rows;

            var status = card.Name + " – " + profile.Buttons.Count + " buttons and wheel directions listed";
            int learned = profile.Buttons.Count(b => b.Learned);
            if (learned > 0) status += ", " + learned + " of them mapped by you";
            status += ".";
            if (!_app.Engine.HooksInstalled) status += "\nWindows did not allow mouse-detector to intercept input, so remapping is unavailable. Detection still works.";
            else if (!_app.Settings.RemappingEnabled) status += "\nRemapping is switched off in Settings; button functions below are saved but not applied.";
            else if (_app.Engine.Paused) status += "\nRemapping is paused. Press " + App.PauseHotkey + " or use the tray icon to resume.";
            else if (profile.MappedCount > 0) status += "\nPress " + App.PauseHotkey + " at any time to pause all remapping.";
            StatusText.Text = status;

            var info = new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>("Name reported by the device", d.Name),
                new KeyValuePair<string, string>("Manufacturer", d.Manufacturer ?? "not reported"),
                new KeyValuePair<string, string>("Hardware id", d.IdText),
                new KeyValuePair<string, string>("Connection", d.Connection),
                new KeyValuePair<string, string>("Buttons reported to Windows", d.ButtonCount > 0 ? d.ButtonCount.ToString() : "not reported"),
                new KeyValuePair<string, string>("Horizontal wheel", d.HasHorizontalWheel ? "yes" : "not reported"),
                new KeyValuePair<string, string>("Channels", string.Join("\n", d.Interfaces.Select(i => i.Describe()).GroupBy(x => x).Select(g => g.Count() > 1 ? g.Key + " ×" + g.Count() : g.Key)))
            };
            InfoList.ItemsSource = info;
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
            var id = e.Signal.Id;
            var row = _rows.FirstOrDefault(r => r.Button.Signal.Id == id);
            if (row == null) return;
            bool momentary = e.Signal.IsMomentary || e.Signal.Kind == SignalKind.Hid;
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

        private void Refresh_Click(object sender, RoutedEventArgs e) => _app.Engine.Refresh();

        /// <summary>The keyboard guess was wrong for this device: list it as a mouse from now on.</summary>
        private void IsMouse_Click(object sender, RoutedEventArgs e)
        {
            if (!((sender as FrameworkContentElement)?.DataContext is KeyValuePair<string, string>)) return;
            var key = ((KeyValuePair<string, string>)((FrameworkContentElement)sender).DataContext).Key;
            _app.ConfirmMouse(key);
            _selectedKey = key;
            _app.ApplyMappings();
        }

        private void Rename_Click(object sender, RoutedEventArgs e)
        {
            var card = Selected;
            if (card == null) return;
            var name = InputDialog.Show(Window.GetWindow(this), "Rename mouse", "Name for this mouse (leave empty to use the name it reports):", card.Name);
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
            var text = "Hide “" + card.Name + "”?\n\nUse this for devices that are not really a mouse. You can bring it back in Settings.";
            if (profile != null && profile.MappedCount > 0) text += "\n\nIts button mappings keep working while it is hidden.";
            if (MessageBox.Show(Window.GetWindow(this), text, "mouse-detector", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
            _app.Settings.ConfirmedMice.RemoveAll(k => string.Equals(k, card.Device.Key, StringComparison.OrdinalIgnoreCase));
            // A device the keyboard guess already leaves out needs no entry of its own.
            if (!_app.IsAutoHidden(card.Device)) _app.Settings.HiddenDevices.Add(card.Device.Key);
            _app.Settings.Save();
            _app.ApplyMappings();
        }

        private void Map_Click(object sender, RoutedEventArgs e)
        {
            var card = Selected;
            if (card == null) return;
            var profile = _app.ProfileFor(card.Device);
            var window = new LearnWindow(card.Device, card.Name, profile) { Owner = Window.GetWindow(this) };
            if (window.ShowDialog() == true && window.Added.Count > 0)
            {
                foreach (var button in window.Added)
                    if (profile.Find(button.Signal) == null) profile.Buttons.Add(button);
                if (window.Added.Any(b => !b.Action.IsDefault) && !ConfirmFirstRemap()) foreach (var b in window.Added) b.Action = ButtonAction.None;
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
            var action = ActionEditorWindow.Show(Window.GetWindow(this), row.Button, card.Name);
            if (action == null) return;

            if (!action.IsDefault)
            {
                if (!ConfirmFirstRemap()) return;
                var profile = _app.ProfileFor(card.Device);
                bool leftStillAvailable = profile.Buttons.Any(b => b != row.Button &&
                    ((b.Signal.Kind == SignalKind.MouseButton && b.Signal.Code == 1 && b.Action.IsDefault) ||
                     (b.Action.Kind == ActionKind.MouseButton && b.Action.Button == 1)));
                bool isLeft = row.Button.Signal.Kind == SignalKind.MouseButton && row.Button.Signal.Code == 1;
                bool becomesLeft = action.Kind == ActionKind.MouseButton && action.Button == 1;
                if (isLeft && !becomesLeft && !leftStillAvailable)
                {
                    var answer = MessageBox.Show(Window.GetWindow(this),
                        "After this change no button on “" + card.Name + "” does a left click.\n\n" +
                        "If you get stuck, press " + App.PauseHotkey + " to pause all remapping, then change it back.\n\nContinue?",
                        "mouse-detector", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
                    if (answer != MessageBoxResult.Yes) return;
                }
            }
            row.Button.Action = action;
            _app.SaveProfiles();
        }

        /// <summary>Explains once how remapping works before the first mapping is switched on.</summary>
        private bool ConfirmFirstRemap()
        {
            if (_app.Settings.RemapConsentAsked) return true;
            var answer = MessageBox.Show(Window.GetWindow(this),
                "To change what a button does, mouse-detector watches mouse and keyboard input while it is running and replaces the buttons you remapped. " +
                "Nothing is recorded or sent anywhere, and no driver is installed.\n\n" +
                "• Mappings only work while mouse-detector is running (it stays in the notification area).\n" +
                "• " + App.PauseHotkey + " pauses all remapping at any time.\n" +
                "• Some games with anti-cheat ignore remapped buttons.\n\n" +
                "Turn on button remapping?",
                "mouse-detector – first mapping", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.Yes);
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
            var name = InputDialog.Show(Window.GetWindow(this), "Rename button",
                "Name for this button (leave empty to use “" + row.Button.Signal.Describe() + "”):", row.Button.Name ?? string.Empty);
            if (name == null) return;
            row.Button.Name = string.IsNullOrWhiteSpace(name) ? null : name.Trim();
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
                if (MessageBox.Show(Window.GetWindow(this), "Remove “" + row.Name + "” from this mouse?\n\nYou can add it again with “Map mouse…”.",
                        "mouse-detector", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
                profile.Buttons.Remove(row.Button);
            }
            else
            {
                row.Button.Action = ButtonAction.None;
                row.Button.Name = null;
            }
            _app.SaveProfiles();
        }
    }
}
