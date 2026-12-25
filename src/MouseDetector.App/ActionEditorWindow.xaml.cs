using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using MouseDetector.App.Pages;
using MouseDetector.Core.Model;

namespace MouseDetector.App
{
    /// <summary>Lets the user pick the function of one button. Nothing is applied until OK.</summary>
    public partial class ActionEditorWindow : Window
    {
        private readonly Signal _signal;
        private int _vk;
        private bool _loading = true;

        public ButtonAction Result { get; private set; }

        public ActionEditorWindow(MappedButton button, string mouseName)
        {
            InitializeComponent();
            _signal = button.Signal;
            ButtonName.Text = button.DisplayName;
            SendsText.Text = "On " + mouseName + " · sends: " + button.Signal.Describe();
            CurrentText.Text = "Does now: " + (button.Action.IsDefault ? "unchanged – " + ButtonRow.NaturalFunction(button.Signal) : button.Action.Describe());

            MouseCombo.ItemsSource = Enumerable.Range(1, 5).Select(i => new KeyValuePair<int, string>(i, Signal.ButtonName(i))).ToList();
            ScrollCombo.ItemsSource = Enumerable.Range(1, 4).Select(i => new KeyValuePair<int, string>(i, Signal.WheelName(i))).ToList();
            SpecialCombo.ItemsSource = KeyNames.SpecialKeys().ToList();
            MouseCombo.SelectedIndex = 2;
            ScrollCombo.SelectedIndex = 0;

            var a = button.Action;
            switch (a.Kind)
            {
                case ActionKind.MouseButton:
                    KindMouse.IsChecked = true;
                    MouseCombo.SelectedIndex = a.Button - 1;
                    break;
                case ActionKind.Scroll:
                    KindScroll.IsChecked = true;
                    ScrollCombo.SelectedIndex = a.Scroll - 1;
                    break;
                case ActionKind.Keys:
                    KindKeys.IsChecked = true;
                    ModCtrl.IsChecked = a.Ctrl;
                    ModShift.IsChecked = a.Shift;
                    ModAlt.IsChecked = a.Alt;
                    ModWin.IsChecked = a.Win;
                    _vk = a.Vk;
                    break;
                case ActionKind.Disabled:
                    KindDisabled.IsChecked = true;
                    break;
                default:
                    KindDefault.IsChecked = true;
                    break;
            }

            if (!_signal.CanBeBlocked)
            {
                NoteText.Text = "This button talks to the mouse's own software instead of Windows. mouse-detector can add a function to it, " +
                                "but cannot stop what the mouse software already does with it.";
                KindDisabled.IsEnabled = false;
            }
            else if (_signal.Kind == SignalKind.Key)
            {
                NoteText.Text = "This button sends the key " + KeyNames.Name(_signal.Code) + ". Only presses coming from this mouse are changed; the same key on your keyboard keeps working.";
            }
            else if (_signal.IsMomentary)
            {
                NoteText.Text = "The wheel has no “held down” state: the function runs once for every wheel step.";
            }
            else NoteText.Visibility = Visibility.Collapsed;

            _loading = false;
            ShowKey();
            UpdateResult();
        }

        public static ButtonAction Show(Window owner, MappedButton button, string mouseName)
        {
            var w = new ActionEditorWindow(button, mouseName) { Owner = owner };
            return w.ShowDialog() == true ? w.Result : null;
        }

        private ButtonAction Build()
        {
            if (KindMouse.IsChecked == true)
                return new ButtonAction { Kind = ActionKind.MouseButton, Button = MouseCombo.SelectedIndex + 1 };
            if (KindScroll.IsChecked == true)
                return new ButtonAction { Kind = ActionKind.Scroll, Scroll = ScrollCombo.SelectedIndex + 1 };
            if (KindDisabled.IsChecked == true)
                return new ButtonAction { Kind = ActionKind.Disabled };
            if (KindKeys.IsChecked == true)
                return new ButtonAction
                {
                    Kind = ActionKind.Keys,
                    Vk = _vk,
                    Ctrl = ModCtrl.IsChecked == true,
                    Shift = ModShift.IsChecked == true,
                    Alt = ModAlt.IsChecked == true,
                    Win = ModWin.IsChecked == true
                };
            return ButtonAction.None;
        }

        private void UpdateResult()
        {
            if (_loading) return;
            var action = Build();
            bool valid = action.IsValid;
            // Mapping a button to exactly what it already sends would only add delay.
            bool same = (action.Kind == ActionKind.MouseButton && _signal.Kind == SignalKind.MouseButton && action.Button == _signal.Code) ||
                        (action.Kind == ActionKind.Scroll && _signal.Kind == SignalKind.Wheel && action.Scroll == _signal.Code) ||
                        (action.Kind == ActionKind.Keys && _signal.Kind == SignalKind.Key && action.Vk == _signal.Code && !action.Ctrl && !action.Shift && !action.Alt && !action.Win);
            OkButton.IsEnabled = valid;
            ResultText.Text = !valid ? "Choose a key first"
                : same || action.IsDefault ? "Will stay unchanged"
                : "Will do: " + action.Describe();
            Result = same ? ButtonAction.None : action;
        }

        private void ShowKey()
        {
            KeyBox.Text = KeyBox.IsKeyboardFocused ? "Press a key…" : _vk > 0 ? KeyNames.Name(_vk) : "Click here, then press a key";
            _loading = true;
            SpecialCombo.SelectedItem = SpecialCombo.Items.Cast<KeyValuePair<int, string>>().Where(p => p.Key == _vk).Cast<object>().FirstOrDefault();
            _loading = false;
        }

        private void Kind_Changed(object sender, RoutedEventArgs e) => UpdateResult();

        private void Detail_Changed(object sender, RoutedEventArgs e)
        {
            if (_loading) return;
            if (sender == MouseCombo) KindMouse.IsChecked = true;
            else if (sender == ScrollCombo) KindScroll.IsChecked = true;
            else KindKeys.IsChecked = true;
            UpdateResult();
        }

        private void Special_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (_loading || !(SpecialCombo.SelectedItem is KeyValuePair<int, string>)) return;
            _vk = ((KeyValuePair<int, string>)SpecialCombo.SelectedItem).Key;
            KindKeys.IsChecked = true;
            ShowKey();
            UpdateResult();
        }

        private void KeyBox_GotFocus(object sender, KeyboardFocusChangedEventArgs e) => ShowKey();
        private void KeyBox_LostFocus(object sender, KeyboardFocusChangedEventArgs e) => ShowKey();

        private void KeyBox_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            var key = e.Key == Key.System ? e.SystemKey : e.Key == Key.ImeProcessed ? e.ImeProcessedKey : e.Key;
            if (key == Key.Tab && Keyboard.Modifiers == ModifierKeys.None) return; // keep keyboard navigation working
            e.Handled = true;
            int vk = KeyInterop.VirtualKeyFromKey(key);
            if (vk <= 0 || vk >= 255 || KeyNames.IsModifier(vk)) return;
            _vk = vk;
            var mods = Keyboard.Modifiers;
            if (mods != ModifierKeys.None)
            {
                ModCtrl.IsChecked = (mods & ModifierKeys.Control) != 0;
                ModShift.IsChecked = (mods & ModifierKeys.Shift) != 0;
                ModAlt.IsChecked = (mods & ModifierKeys.Alt) != 0;
                ModWin.IsChecked = (mods & ModifierKeys.Windows) != 0;
            }
            KindKeys.IsChecked = true;
            OkButton.Focus();
            ShowKey();
            UpdateResult();
        }

        private void Ok_Click(object sender, RoutedEventArgs e)
        {
            UpdateResult();
            if (!OkButton.IsEnabled) return;
            DialogResult = true;
        }
    }
}
