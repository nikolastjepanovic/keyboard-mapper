using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using KeyboardMapper.Core.Model;
using KeyboardMapper.Platform;

namespace KeyboardMapper.App.Controls
{
    /// <summary>A picture of a full-size keyboard. Keys are labelled for the current Windows layout and can be clicked.</summary>
    public sealed class KeyboardView : Viewbox
    {
        private const double Unit = 46, Gap = 4;

        private sealed class KeyCell
        {
            public int Code;
            public Border Border;
            public TextBlock Sub;
            public bool Mapped, Pressed;
        }

        private readonly Dictionary<int, KeyCell> _cells = new Dictionary<int, KeyCell>();

        /// <summary>A key was clicked; the argument is its key code.</summary>
        public event Action<int> KeyClicked;

        public KeyboardView()
        {
            Stretch = Stretch.Uniform;
            StretchDirection = StretchDirection.Both;
            MaxHeight = 330;
            HorizontalAlignment = HorizontalAlignment.Left;
            var canvas = new Canvas();
            double y = 0, width = 0;
            for (int r = 0; r < KeyCatalog.FullSize.Length; r++)
            {
                double x = 0;
                foreach (var key in KeyCatalog.FullSize[r])
                {
                    if (key.Usage != 0) AddKey(canvas, key, x, y);
                    x += key.Width * Unit;
                }
                width = Math.Max(width, x);
                y += Unit + (r == 0 ? Unit * 0.3 : 0);
            }
            canvas.Width = width;
            canvas.Height = y;
            Child = canvas;
        }

        private void AddKey(Canvas canvas, LayoutKey key, double x, double y)
        {
            int code = KeyboardInfo.CodeForUsage(key.Usage);
            if (code == 0 || _cells.ContainsKey(code)) return;
            var label = new TextBlock
            {
                Text = KeyboardInfo.LabelForUsage(key.Usage), FontSize = 12.5, FontWeight = FontWeights.SemiBold,
                TextTrimming = TextTrimming.CharacterEllipsis, HorizontalAlignment = HorizontalAlignment.Left
            };
            var sub = new TextBlock { FontSize = 8.5, TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap, Margin = new Thickness(0, 1, 0, 0) };
            sub.SetResourceReference(TextBlock.ForegroundProperty, "AccentBrush");
            var stack = new StackPanel { Margin = new Thickness(5, 3, 3, 2) };
            stack.Children.Add(label);
            stack.Children.Add(sub);
            var border = new Border
            {
                Width = key.Width * Unit - Gap, Height = Unit - Gap, CornerRadius = new CornerRadius(6), Child = stack,
                Cursor = Cursors.Hand, SnapsToDevicePixels = true
            };
            Canvas.SetLeft(border, x);
            Canvas.SetTop(border, y);
            var cell = new KeyCell { Code = code, Border = border, Sub = sub };
            border.MouseLeftButtonUp += (s, e) => KeyClicked?.Invoke(code);
            border.MouseEnter += (s, e) => { if (!cell.Mapped && !cell.Pressed) border.SetResourceReference(Border.BackgroundProperty, "ControlHoverBrush"); };
            border.MouseLeave += (s, e) => Paint(cell);
            _cells[code] = cell;
            Paint(cell);
            canvas.Children.Add(border);
        }

        private static void Paint(KeyCell cell)
        {
            var b = cell.Border;
            b.BorderThickness = new Thickness(cell.Mapped || cell.Pressed ? 2 : 1);
            b.SetResourceReference(Border.BorderBrushProperty, cell.Pressed ? "OkBrush" : cell.Mapped ? "AccentBrush" : "ControlBorderBrush");
            b.SetResourceReference(Border.BackgroundProperty, cell.Pressed || cell.Mapped ? "SelectedCardBrush" : "ControlBrush");
        }

        /// <summary>Key codes of every key in the picture.</summary>
        public IEnumerable<int> Codes => _cells.Keys;

        public bool Contains(int code) => _cells.ContainsKey(code);

        /// <summary>Marks a key as changed (or not) and sets the small text and tooltip that say what it does.</summary>
        public void SetKey(int code, bool mapped, string sub, string tip)
        {
            KeyCell cell;
            if (!_cells.TryGetValue(code, out cell)) return;
            cell.Mapped = mapped;
            cell.Sub.Text = sub ?? string.Empty;
            cell.Border.ToolTip = tip;
            Paint(cell);
        }

        public void SetPressed(int code, bool pressed)
        {
            KeyCell cell;
            if (!_cells.TryGetValue(code, out cell) || cell.Pressed == pressed) return;
            cell.Pressed = pressed;
            Paint(cell);
        }

        public void ReleaseAll()
        {
            foreach (var cell in _cells.Values.Where(c => c.Pressed)) { cell.Pressed = false; Paint(cell); }
        }
    }
}
