using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using KeyboardMapper.App.Pages;
using KeyboardMapper.Core.Model;

namespace KeyboardMapper.App
{
    /// <summary>Lets the user pick the function of one key. Nothing is applied until OK.</summary>
    public partial class ActionEditorWindow : Window
    {
        private readonly Signal _signal;
        private int _vk;
        private bool _loading = true;

        public KeyAction Result { get; private set; }

        public ActionEditorWindow(MappedKey button, string keyboardName)
        {
            InitializeComponent();
            _signal = button.Signal;
            ButtonName.Text = button.DisplayName;
            SendsText.Text = "On " + keyboardName + " · sends: " + button.Signal.Describe();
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
                case ActionKind.Text:
                    KindText.IsChecked = true;
                    TextBox1.Text = a.Text ?? string.Empty;
                    break;
                case ActionKind.Launch:
                    KindLaunch.IsChecked = true;
                    LaunchBox.Text = a.Text ?? string.Empty;
                    ArgumentsBox.Text = a.Arguments ?? string.Empty;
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
                NoteText.Text = "This key does not send a normal key press; it talks to Windows or to the keyboard's own software over a separate channel. " +
                                "keyboard-mapper can add a function to it, but cannot stop what it already does.";
                KindDisabled.IsEnabled = false;
            }
            else
            {
                NoteText.Text = "Only presses coming from " + keyboardName + " are changed; the same key on another keyboard keeps working. " +
                                "Holding the key repeats keys and scrolling; text is typed and programs are opened once per press.";
            }

            _loading = false;
            ShowKey();
            UpdateResult();
        }

        public static KeyAction Show(Window owner, MappedKey button, string keyboardName)
        {
            var w = new ActionEditorWindow(button, keyboardName) { Owner = owner };
            return w.ShowDialog() == true ? w.Result : null;
        }

        private KeyAction Build()
        {
            if (KindMouse.IsChecked == true)
                return new KeyAction { Kind = ActionKind.MouseButton, Button = MouseCombo.SelectedIndex + 1 };
            if (KindScroll.IsChecked == true)
                return new KeyAction { Kind = ActionKind.Scroll, Scroll = ScrollCombo.SelectedIndex + 1 };
            if (KindDisabled.IsChecked == true)
                return new KeyAction { Kind = ActionKind.Disabled };
            if (KindText.IsChecked == true)
                return new KeyAction { Kind = ActionKind.Text, Text = TextBox1.Text };
            if (KindLaunch.IsChecked == true)
                return new KeyAction { Kind = ActionKind.Launch, Text = LaunchBox.Text.Trim(), Arguments = string.IsNullOrWhiteSpace(ArgumentsBox.Text) ? null : ArgumentsBox.Text.Trim() };
            if (KindKeys.IsChecked == true)
                return new KeyAction
                {
                    Kind = ActionKind.Keys,
                    Vk = _vk,
                    Ctrl = ModCtrl.IsChecked == true,
                    Shift = ModShift.IsChecked == true,
                    Alt = ModAlt.IsChecked == true,
                    Win = ModWin.IsChecked == true
                };
            return KeyAction.None;
        }

        private void UpdateResult()
        {
            if (_loading) return;
            var action = Build();
            bool valid = action.IsValid;
            // Mapping a key to exactly what it already sends would only add delay.
            bool same = action.Kind == ActionKind.Keys && _signal.Kind == SignalKind.Key && action.Vk == (_signal.Code & 0xFF) && !action.Ctrl && !action.Shift && !action.Alt && !action.Win;
            OkButton.IsEnabled = valid;
            ResultText.Text = !valid ? (action.Kind == ActionKind.Text ? "Write the text first" : action.Kind == ActionKind.Launch ? "Choose what to open first" : "Choose a key first")
                : same || action.IsDefault ? "Will stay unchanged"
                : "Will do: " + action.Describe();
            Result = same ? KeyAction.None : action;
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

        private void Text_Changed(object sender, TextChangedEventArgs e)
        {
            if (_loading) return;
            if (sender == TextBox1) KindText.IsChecked = true;
            else KindLaunch.IsChecked = true;
            UpdateResult();
        }

        private void Browse_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new Microsoft.Win32.OpenFileDialog { Title = "Choose a program or file", Filter = "Programs|*.exe;*.bat;*.cmd;*.lnk|All files|*.*", CheckFileExists = true };
            if (dialog.ShowDialog(this) != true) return;
            LaunchBox.Text = dialog.FileName;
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
