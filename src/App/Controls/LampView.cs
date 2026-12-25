using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using KeyboardMapper.Core.Model;
using KeyboardMapper.Platform;

namespace KeyboardMapper.App.Controls
{
    /// <summary>
    /// Shows every lamp of a keyboard where the keyboard says it is, in the colour it has right now.
    /// Drag with the left button to paint lamps, with the right button to erase the paint.
    /// </summary>
    public sealed class LampView : Viewbox
    {
        private const double Scale = 2.4; // pixels per millimetre before the Viewbox scales it
        private readonly Canvas _canvas = new Canvas();
        private readonly List<Border> _cells = new List<Border>();
        private readonly List<Rectangle> _marks = new List<Rectangle>();
        private IReadOnlyList<Lamp> _lamps = new List<Lamp>();
        private int _lastPainted = -1;

        /// <summary>The user painted (true) or erased (false) the lamp with this index.</summary>
        public event Action<int, bool> LampPainted;

        public LampView()
        {
            Stretch = Stretch.Uniform;
            MaxHeight = 380;
            HorizontalAlignment = HorizontalAlignment.Left;
            Child = _canvas;
            _canvas.Background = Brushes.Transparent;
            _canvas.MouseLeave += (s, e) => _lastPainted = -1;
            MouseUp += (s, e) => _lastPainted = -1;
        }

        public void SetLamps(IReadOnlyList<Lamp> lamps, int widthMicrometres, int heightMicrometres)
        {
            _lamps = lamps ?? new List<Lamp>();
            _canvas.Children.Clear();
            _cells.Clear();
            _marks.Clear();
            if (_lamps.Count == 0) return;

            // Key size: the usual distance between neighbouring lamps in a row, a little smaller so gaps show.
            var gaps = _lamps.GroupBy(l => l.Y).SelectMany(row =>
            {
                var xs = row.Select(l => l.X).OrderBy(x => x).ToList();
                return xs.Skip(1).Zip(xs, (a, b) => a - b);
            }).Where(g => g > 2000).OrderBy(g => g).ToList();
            double pitchMm = gaps.Count > 0 ? gaps[gaps.Count / 4] / 1000.0 : 19;
            pitchMm = Math.Max(8, Math.Min(24, pitchMm));
            double size = pitchMm * Scale - 4;

            double maxX = Math.Max(widthMicrometres, _lamps.Max(l => l.X)) / 1000.0, maxY = Math.Max(heightMicrometres, _lamps.Max(l => l.Y)) / 1000.0;
            _canvas.Width = maxX * Scale + size;
            _canvas.Height = maxY * Scale + size;

            foreach (var lamp in _lamps)
            {
                bool underKey = lamp.KeyUsage != 0;
                double w = underKey ? size : size * 0.62, h = w;
                var text = new TextBlock
                {
                    Text = underKey ? KeyboardInfo.LabelForUsage(lamp.KeyUsage) : string.Empty, FontSize = 10.5, FontWeight = FontWeights.SemiBold,
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
                    IsHitTestVisible = false
                };
                var mark = new Rectangle { Width = 6, Height = 6, RadiusX = 3, RadiusY = 3, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
                    Margin = new Thickness(0, 2, 2, 0), Fill = Brushes.White, Stroke = Brushes.Black, StrokeThickness = 1, Visibility = Visibility.Collapsed, IsHitTestVisible = false };
                var grid = new Grid();
                grid.Children.Add(text);
                grid.Children.Add(mark);
                var cell = new Border
                {
                    Width = w, Height = h, CornerRadius = new CornerRadius(underKey ? 5 : w / 2), BorderThickness = new Thickness(1), Child = grid,
                    Background = Brushes.Black, Cursor = Cursors.Pen, Tag = lamp.Index,
                    ToolTip = (underKey ? "Key " + KeyboardInfo.LabelForUsage(lamp.KeyUsage) : "Light without a key (edge, logo or extra key)") + " · lamp " + lamp.Index
                };
                cell.SetResourceReference(Border.BorderBrushProperty, "ControlBorderBrush");
                Canvas.SetLeft(cell, lamp.X / 1000.0 * Scale + (size - w) / 2);
                Canvas.SetTop(cell, lamp.Y / 1000.0 * Scale + (size - h) / 2);
                int index = lamp.Index;
                cell.MouseDown += (s, e) => PaintAt(index, e.ChangedButton == MouseButton.Left, e.ChangedButton == MouseButton.Right);
                cell.MouseEnter += (s, e) => PaintAt(index, e.LeftButton == MouseButtonState.Pressed, e.RightButton == MouseButtonState.Pressed);
                _canvas.Children.Add(cell);
                _cells.Add(cell);
                _marks.Add(mark);
            }
        }

        private void PaintAt(int index, bool left, bool right)
        {
            if (!left && !right) return;
            int token = left ? index : -2 - index;
            if (token == _lastPainted) return;
            _lastPainted = token;
            LampPainted?.Invoke(index, left);
        }

        /// <summary>Updates the colours; <paramref name="painted"/> are the lamps that carry the user's own colour.</summary>
        public void SetColors(Rgb[] colors, ICollection<int> painted)
        {
            if (colors == null) return;
            for (int i = 0; i < _cells.Count && i < colors.Length; i++)
            {
                var c = colors[i];
                var brush = _cells[i].Background as SolidColorBrush;
                var color = Color.FromRgb(c.R, c.G, c.B);
                if (brush == null || brush.IsFrozen || brush.Color != color)
                {
                    _cells[i].Background = new SolidColorBrush(color);
                    var text = ((Grid)_cells[i].Child).Children[0] as TextBlock;
                    if (text != null) text.Foreground = c.R * 0.3 + c.G * 0.59 + c.B * 0.11 > 140 ? Brushes.Black : Brushes.White;
                }
                var visible = painted != null && painted.Contains(i) ? Visibility.Visible : Visibility.Collapsed;
                if (_marks[i].Visibility != visible) _marks[i].Visibility = visible;
            }
        }
    }
}
