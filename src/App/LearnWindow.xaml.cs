using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using KeyboardMapper.App.Pages;
using KeyboardMapper.Core.Model;
using KeyboardMapper.Platform;
using KeyboardDevice = KeyboardMapper.Platform.KeyboardDevice;

namespace KeyboardMapper.App
{
    public sealed class LearnRow : Observable
    {
        private bool _isPressed;
        private string _name;
        public MappedKey Button { get; set; }
        public string Name
        {
            get { return _name; }
            set { _name = value; Raise(nameof(Name)); }
        }
        public string Sends => "Sends: " + Button.Signal.Describe();
        public string ActionText => Button.Action.IsDefault ? "Unchanged – " + ButtonRow.NaturalFunction(Button.Signal) : Button.Action.Describe();
        public bool IsPressed
        {
            get { return _isPressed; }
            set { if (_isPressed != value) { _isPressed = value; Raise(nameof(IsPressed)); } }
        }
        public void ActionChanged() => Raise(nameof(ActionText));
    }

    /// <summary>
    /// "Find extra keys": the user presses keys and every signal the selected keyboard sends that is neither a
    /// standard key nor in its profile yet is offered as a new key. Remapping is suspended meanwhile so the real signals are seen.
    /// </summary>
    public partial class LearnWindow : Window
    {
        private const int MaxNewButtons = 40;
        private readonly App _app = (App)Application.Current;
        private readonly KeyboardDevice _device;
        private readonly string _keyboardName;
        private readonly KeyboardProfile _profile;
        private readonly HashSet<int> _standardCodes;
        private readonly ObservableCollection<LearnRow> _rows = new ObservableCollection<LearnRow>();
        private readonly DispatcherTimer _dotTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        private int _nextNumber;

        /// <summary>Keys to add to the profile when the dialog was confirmed.</summary>
        public List<MappedKey> Added { get; } = new List<MappedKey>();

        public LearnWindow(KeyboardDevice device, string keyboardName, KeyboardProfile profile, HashSet<int> standardCodes)
        {
            InitializeComponent();
            _device = device;
            _keyboardName = keyboardName;
            _profile = profile;
            _standardCodes = standardCodes ?? new HashSet<int>();
            _nextNumber = profile.Keys.Count(b => b.Learned) + 1;
            Title = "Find extra keys – " + keyboardName;
            TitleText.Text = "Extra keys of " + keyboardName;
            FoundList.ItemsSource = _rows;
            _dotTimer.Tick += (s, e) =>
            {
                _dotTimer.Stop();
                LiveDot.SetResourceReference(Shape_Fill, "TrackBrush");
                foreach (var row in _rows) row.IsPressed = false;
            };
            Loaded += (s, e) =>
            {
                _app.Engine.LearnMode = true;
                _app.Engine.Input += OnEngineInput;
            };
            Closed += (s, e) =>
            {
                _app.Engine.Input -= OnEngineInput;
                _app.Engine.LearnMode = false;
                _dotTimer.Stop();
            };
            UpdateSummary();
        }

        private static readonly DependencyProperty Shape_Fill = System.Windows.Shapes.Shape.FillProperty;

        /// <summary>Keys pressed for detection (Enter, Space, Esc…) must not press the dialog's own buttons.</summary>
        protected override void OnPreviewKeyDown(KeyEventArgs e)
        {
            if (!(Keyboard.FocusedElement is TextBox)) e.Handled = true;
            base.OnPreviewKeyDown(e);
        }

        // Raised on the input thread.
        private void OnEngineInput(InputEvent e)
        {
            if (!e.Down) return;
            Dispatcher.BeginInvoke(new Action(() => OnSignal(e)));
        }

        private void OnSignal(InputEvent e)
        {
            if (!IsLoaded) return;
            bool fromThisKeyboard = string.Equals(e.DeviceKey, _device.Key, StringComparison.OrdinalIgnoreCase);
            // While a name is being typed, those keys must not become entries.
            bool typing = Keyboard.FocusedElement is TextBox;
            if (e.Signal.Kind == SignalKind.Key && (typing || !fromThisKeyboard)) return;

            if (!fromThisKeyboard)
            {
                var other = _app.Engine.Devices.FirstOrDefault(d => string.Equals(d.Key, e.DeviceKey, StringComparison.OrdinalIgnoreCase));
                if (other == null) return;
                Blink("WarnBrush");
                LastText.Text = e.Signal.Describe() + " came from a different device (" + _app.DisplayName(other) + "), so it was ignored. " +
                                "Press the keys on " + _keyboardName + ".";
                return;
            }

            var known = _profile.Find(e.Signal);
            if (known != null && !known.IsUntouched)
            {
                Blink("OkBrush");
                LastText.Text = "“" + known.DisplayName + "” – already in the list" +
                                (known.Action.IsDefault ? "." : " (its function is " + known.Action.Describe() + " when this window is closed).");
                return;
            }
            if (e.Signal.Kind == SignalKind.Key && _standardCodes.Contains(e.Signal.Code))
            {
                Blink("OkBrush");
                LastText.Text = KeyNames.Name(e.Signal.Code) + " is a standard key. Close this window and click it in the keyboard picture to change it.";
                return;
            }

            var row = _rows.FirstOrDefault(r => r.Button.Signal.Equals(e.Signal));
            if (row == null)
            {
                if (_rows.Count >= MaxNewButtons)
                {
                    LastText.Text = "That is a lot of new signals. Remove the ones that are not keys before adding more.";
                    return;
                }
                row = new LearnRow
                {
                    Button = new MappedKey { Signal = e.Signal, Learned = true },
                    Name = e.Signal.Kind == SignalKind.Key ? KeyNames.Name(e.Signal.Code) : e.SuggestedName ?? "Extra key " + _nextNumber++
                };
                _rows.Add(row);
                LastText.Text = "New key found: sends " + e.Signal.Describe() + ". It was added below as “" + row.Name + "”.";
                UpdateSummary();
            }
            else LastText.Text = "“" + row.Name + "” – found earlier, it is in the list below.";
            Blink("OkBrush");
            row.IsPressed = true;
        }

        private void Blink(string brushKey)
        {
            LiveDot.SetResourceReference(Shape_Fill, brushKey);
            _dotTimer.Stop();
            _dotTimer.Start();
        }

        private void UpdateSummary()
        {
            EmptyText.Visibility = _rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            if (KeyboardMapper.Platform.VendorKeyMode.Applies(_device) && !_app.Settings.VendorMacroKeys)
                EmptyText.Text = "No new key yet. Razer keyboards keep their macro keys (M1, M2…) silent unless Razer Synapse is running: " +
                                 "to use them without it, tick “Switch on the macro keys of Razer keyboards” in Settings.";
            DoneButton.Content = _rows.Count == 0 ? "Done" : _rows.Count == 1 ? "Add 1 key" : "Add " + _rows.Count + " keys";
        }

        private static LearnRow RowOf(object sender) => (sender as FrameworkElement)?.DataContext as LearnRow;

        private void Choose_Click(object sender, RoutedEventArgs e)
        {
            var row = RowOf(sender);
            if (row == null) return;
            row.Button.Name = string.IsNullOrWhiteSpace(row.Name) ? null : row.Name.Trim();
            var action = ActionEditorWindow.Show(this, row.Button, _keyboardName);
            if (action == null) return;
            row.Button.Action = action;
            row.ActionChanged();
        }

        private void Remove_Click(object sender, RoutedEventArgs e)
        {
            var row = RowOf(sender);
            if (row == null) return;
            _rows.Remove(row);
            UpdateSummary();
        }

        private void Done_Click(object sender, RoutedEventArgs e)
        {
            foreach (var row in _rows)
            {
                row.Button.Name = string.IsNullOrWhiteSpace(row.Name) ? null : row.Name.Trim();
                Added.Add(row.Button);
            }
            DialogResult = true;
        }
    }
}
