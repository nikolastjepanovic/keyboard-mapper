using System.Windows;
using System.Windows.Controls;

namespace KeyboardMapper.App
{
    /// <summary>Minimal text input dialog.</summary>
    public static class InputDialog
    {
        public static string Show(Window owner, string title, string prompt, string initial)
        {
            var box = new TextBox { Text = initial ?? string.Empty, Margin = new Thickness(0, 8, 0, 14), MinWidth = 340 };
            var ok = new Button { Content = "OK", IsDefault = true, Style = (Style)Application.Current.FindResource("PrimaryButton"), MinWidth = 80 };
            var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 80, Margin = new Thickness(0) };
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            buttons.Children.Add(ok);
            buttons.Children.Add(cancel);
            var panel = new StackPanel { Margin = new Thickness(18) };
            panel.Children.Add(new TextBlock { Text = prompt, TextWrapping = TextWrapping.Wrap, MaxWidth = 420 });
            panel.Children.Add(box);
            panel.Children.Add(buttons);
            var w = new Window
            {
                Title = title,
                Content = panel,
                SizeToContent = SizeToContent.WidthAndHeight,
                ResizeMode = ResizeMode.NoResize,
                WindowStartupLocation = owner != null ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen,
                Owner = owner,
                ShowInTaskbar = false,
                FontFamily = new System.Windows.Media.FontFamily("Segoe UI"),
                FontSize = 13
            };
            w.SetResourceReference(Window.BackgroundProperty, "PageBrush");
            w.SetResourceReference(Window.ForegroundProperty, "TextBrush");
            ok.Click += (s, e) => w.DialogResult = true;
            w.Loaded += (s, e) => { box.Focus(); box.SelectAll(); };
            return w.ShowDialog() == true ? box.Text : null;
        }
    }
}
