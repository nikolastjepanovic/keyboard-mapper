using System;
using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using KeyboardMapper.Core.Model;

namespace KeyboardMapper.App.Controls
{
    /// <summary>
    /// The timeline of one light sequence: a ruler, one row per track and the clips as blocks.
    /// Drag a block to move it (also to another row), drag its ends to change its length, drag on the ruler to move
    /// the playhead, double-click an empty spot to add a clip there.
    /// </summary>
    public sealed class TimelineView : FrameworkElement
    {
        private const double Gutter = 96, Ruler = 24, Row = 36, Grip = 7, Snap = 0.05;
        private enum Drag { None, Playhead, Move, Left, Right }

        private LightSequence _sequence;
        private LightClip _selected;
        private double _playhead;
        private Drag _drag;
        private double _grabOffset;
        private bool _dragChanged;
        private static readonly Typeface Face = new Typeface("Segoe UI");

        /// <summary>Another clip (or none) was selected.</summary>
        public event Action SelectionChanged;
        /// <summary>A clip was moved, resized or added.</summary>
        public event Action Edited;
        /// <summary>The user moved the playhead.</summary>
        public event Action<double> PlayheadMoved;

        public TimelineView()
        {
            Focusable = true;
            ClipToBounds = true;
            MinHeight = Ruler + Row;
        }

        public LightSequence Sequence
        {
            get { return _sequence; }
            set { _sequence = value; _selected = null; _drag = Drag.None; InvalidateMeasure(); InvalidateVisual(); }
        }

        public LightClip SelectedClip
        {
            get { return _selected; }
            set { if (_selected == value) return; _selected = value; InvalidateVisual(); }
        }

        public int SelectedTrack { get; private set; }

        public double Playhead
        {
            get { return _playhead; }
            set { if (Math.Abs(_playhead - value) < 1e-4) return; _playhead = value; InvalidateVisual(); }
        }

        /// <summary>Redraws after the sequence was changed from outside.</summary>
        public void Refresh()
        {
            if (_sequence != null && SelectedTrack >= _sequence.Tracks.Count) SelectedTrack = Math.Max(0, _sequence.Tracks.Count - 1);
            InvalidateMeasure();
            InvalidateVisual();
        }

        public void SelectTrack(int index) { SelectedTrack = Math.Max(0, index); InvalidateVisual(); }

        private double Duration => _sequence == null ? 1 : Math.Max(LightSequence.MinDuration, _sequence.Duration);
        private double PixelsPerSecond => Math.Max(1, (ActualWidth - Gutter - 8) / Duration);
        private double X(double seconds) => Gutter + seconds * PixelsPerSecond;
        private double Seconds(double x) => (x - Gutter) / PixelsPerSecond;
        private static double Snapped(double seconds) => Math.Round(seconds / Snap) * Snap;

        protected override Size MeasureOverride(Size available)
        {
            int rows = _sequence == null ? 1 : Math.Max(1, _sequence.Tracks.Count);
            double width = double.IsInfinity(available.Width) ? 600 : available.Width;
            return new Size(width, Ruler + rows * Row + 2);
        }

        private Brush Res(string key, Brush fallback) => TryFindResource(key) as Brush ?? fallback;

        private FormattedText Text(string text, Brush brush, double size = 11.5) =>
            new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, Face, size, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip);

        protected override void OnRender(DrawingContext dc)
        {
            var text = Res("TextBrush", Brushes.White);
            var subtle = Res("SubtleTextBrush", Brushes.Gray);
            var line = Res("ControlBorderBrush", Brushes.DimGray);
            var back = Res("ControlBrush", Brushes.Black);
            var rowSelected = Res("SelectedCardBrush", Brushes.DarkSlateBlue);
            var accent = Res("AccentBrush", Brushes.DodgerBlue);
            var pen = new Pen(line, 1);
            double w = ActualWidth, h = ActualHeight;

            dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h)); // makes the whole area clickable
            if (_sequence == null) return;

            // Rows
            for (int r = 0; r < _sequence.Tracks.Count; r++)
            {
                double top = Ruler + r * Row;
                dc.DrawRectangle(r == SelectedTrack ? rowSelected : back, null, new Rect(0, top + 1, w, Row - 2));
                var track = _sequence.Tracks[r];
                var name = Text((track.Muted ? "(off) " : string.Empty) + track.Name, track.Muted ? subtle : text);
                name.MaxTextWidth = Gutter - 12;
                name.MaxLineCount = 1;
                name.Trimming = TextTrimming.CharacterEllipsis;
                dc.DrawText(name, new Point(8, top + (Row - name.Height) / 2));
            }

            // Ruler: a tick every "step" seconds, chosen so labels do not crowd.
            double pps = PixelsPerSecond;
            double[] steps = { 0.1, 0.25, 0.5, 1, 2, 5, 10, 30, 60, 120 };
            double step = steps[steps.Length - 1];
            foreach (var s in steps) if (s * pps >= 46) { step = s; break; }
            for (double t = 0; t <= Duration + 1e-6; t += step)
            {
                double x = Math.Round(X(t)) + 0.5;
                dc.DrawLine(pen, new Point(x, Ruler - 6), new Point(x, h));
                dc.DrawText(Text(t.ToString(step < 1 ? "0.##" : "0", CultureInfo.InvariantCulture) + " s", subtle, 10.5), new Point(x + 3, 2));
            }
            dc.DrawLine(pen, new Point(Gutter, Ruler - 0.5), new Point(w, Ruler - 0.5));
            dc.DrawLine(pen, new Point(Gutter - 0.5, 0), new Point(Gutter - 0.5, h));
            double end = Math.Round(X(Duration)) + 0.5;
            dc.DrawLine(new Pen(subtle, 1.5), new Point(end, 0), new Point(end, h));

            // Clips
            dc.PushClip(new RectangleGeometry(new Rect(Gutter, Ruler, Math.Max(0, w - Gutter), Math.Max(0, h - Ruler))));
            for (int r = 0; r < _sequence.Tracks.Count; r++)
            {
                var track = _sequence.Tracks[r];
                foreach (var clip in track.Clips)
                {
                    var rect = ClipRect(clip, r);
                    Brush fill;
                    var a = Color.FromRgb(clip.Color.R, clip.Color.G, clip.Color.B);
                    var b = Color.FromRgb(clip.Color2.R, clip.Color2.G, clip.Color2.B);
                    if (clip.Style == ClipStyle.Rainbow)
                    {
                        var g = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
                        for (int i = 0; i <= 6; i++)
                        {
                            var c = Rgb.FromHsv(i / 6.0, 1, 1);
                            g.GradientStops.Add(new GradientStop(Color.FromRgb(c.R, c.G, c.B), i / 6.0));
                        }
                        fill = g;
                    }
                    else if (clip.Style == ClipStyle.Solid || clip.Style == ClipStyle.Blink || clip.Style == ClipStyle.Pulse) fill = new SolidColorBrush(a);
                    else fill = new LinearGradientBrush(a, b, 0);
                    dc.PushOpacity(track.Muted ? 0.35 : 1);
                    dc.DrawRoundedRectangle(fill, clip == _selected ? new Pen(text, 2) : pen, rect, 4, 4);
                    dc.Pop();
                    if (rect.Width > 30)
                    {
                        double lum = clip.Color.R * 0.3 + clip.Color.G * 0.59 + clip.Color.B * 0.11;
                        var label = Text(clip.Style.ToString(), clip.Style != ClipStyle.Rainbow && lum < 140 ? Brushes.White : Brushes.Black, 11);
                        label.MaxTextWidth = rect.Width - 10;
                        label.MaxLineCount = 1;
                        label.Trimming = TextTrimming.CharacterEllipsis;
                        dc.DrawText(label, new Point(rect.X + 6, rect.Y + (rect.Height - label.Height) / 2));
                    }
                }
            }
            dc.Pop();

            // Playhead
            double px = Math.Round(X(Math.Max(0, Math.Min(Duration, _playhead)))) + 0.5;
            dc.DrawLine(new Pen(accent, 2), new Point(px, 0), new Point(px, h));
            dc.DrawGeometry(accent, null, Geometry.Parse(string.Format(CultureInfo.InvariantCulture, "M {0},0 L {1},0 L {2},9 Z", px - 6, px + 6, px)));
        }

        private Rect ClipRect(LightClip clip, int row) =>
            new Rect(X(clip.Start), Ruler + row * Row + 4, Math.Max(3, clip.Length * PixelsPerSecond), Row - 8);

        private LightClip Hit(Point p, out int row, out Drag part)
        {
            part = Drag.None;
            row = (int)Math.Floor((p.Y - Ruler) / Row);
            if (_sequence == null || p.Y < Ruler || row < 0 || row >= _sequence.Tracks.Count) { row = -1; return null; }
            var clips = _sequence.Tracks[row].Clips;
            for (int i = clips.Count - 1; i >= 0; i--)
            {
                var rect = ClipRect(clips[i], row);
                if (p.X < rect.Left - 2 || p.X > rect.Right + 2) continue;
                bool narrow = rect.Width < Grip * 3;
                part = !narrow && p.X <= rect.Left + Grip ? Drag.Left : p.X >= rect.Right - Grip ? Drag.Right : Drag.Move;
                return clips[i];
            }
            return null;
        }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            if (_sequence == null) return;
            Focus();
            var p = e.GetPosition(this);
            if (p.Y < Ruler && p.X >= Gutter - 4)
            {
                _drag = Drag.Playhead;
                CaptureMouse();
                MovePlayhead(p.X);
                return;
            }
            int row;
            Drag part;
            var clip = Hit(p, out row, out part);
            if (row >= 0 && row != SelectedTrack) { SelectedTrack = row; InvalidateVisual(); }
            if (clip == null && row >= 0 && p.X >= Gutter && e.ClickCount == 2)
            {
                clip = AddClip(row, Snapped(Seconds(p.X)));
                Edited?.Invoke();
                part = Drag.None;
            }
            bool changed = clip != _selected;
            _selected = clip;
            InvalidateVisual();
            SelectionChanged?.Invoke(); // also when only the row changed
            if (clip != null && part != Drag.None && p.X >= Gutter - 2)
            {
                _drag = part;
                _dragChanged = false;
                _grabOffset = Seconds(p.X) - clip.Start;
                CaptureMouse();
            }
            if (changed) e.Handled = true;
        }

        /// <summary>Adds a one-second clip (shorter when the sequence is) to a track and returns it.</summary>
        public LightClip AddClip(int row, double start)
        {
            if (_sequence == null || row < 0 || row >= _sequence.Tracks.Count) return null;
            double length = Math.Min(1, Duration);
            var clip = new LightClip { Start = Math.Max(0, Math.Min(Duration - length, start)), Length = length };
            _sequence.Tracks[row].Clips.Add(clip);
            _selected = clip;
            SelectedTrack = row;
            InvalidateVisual();
            return clip;
        }

        private void MovePlayhead(double x)
        {
            double t = Math.Max(0, Math.Min(Duration, Seconds(x)));
            _playhead = t;
            InvalidateVisual();
            PlayheadMoved?.Invoke(t);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            var p = e.GetPosition(this);
            if (_drag == Drag.None)
            {
                int row;
                Drag part;
                Hit(p, out row, out part);
                Cursor = part == Drag.Left || part == Drag.Right ? Cursors.SizeWE : part == Drag.Move ? Cursors.SizeAll : p.Y < Ruler && p.X >= Gutter ? Cursors.Hand : Cursors.Arrow;
                return;
            }
            if (_drag == Drag.Playhead) { MovePlayhead(p.X); return; }
            if (_selected == null || _sequence == null) return;

            double t = Seconds(p.X);
            double start = _selected.Start, length = _selected.Length;
            if (_drag == Drag.Move)
            {
                start = Math.Max(0, Math.Min(Duration - length, Snapped(t - _grabOffset)));
                int row = (int)Math.Floor((p.Y - Ruler) / Row);
                if (row >= 0 && row < _sequence.Tracks.Count && !_sequence.Tracks[row].Clips.Contains(_selected))
                {
                    foreach (var track in _sequence.Tracks) track.Clips.Remove(_selected);
                    _sequence.Tracks[row].Clips.Add(_selected);
                    SelectedTrack = row;
                    _dragChanged = true;
                }
            }
            else if (_drag == Drag.Left)
            {
                double end = _selected.End;
                start = Math.Max(0, Math.Min(end - LightClip.MinLength, Snapped(t)));
                length = end - start;
            }
            else
            {
                length = Math.Max(LightClip.MinLength, Math.Min(Duration, Snapped(t)) - start);
            }
            if (Math.Abs(start - _selected.Start) > 1e-6 || Math.Abs(length - _selected.Length) > 1e-6)
            {
                _selected.Start = start;
                _selected.Length = length;
                _dragChanged = true;
            }
            if (_dragChanged) { _dragChanged = false; InvalidateVisual(); Edited?.Invoke(); }
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            if (_drag == Drag.None) return;
            _drag = Drag.None;
            ReleaseMouseCapture();
        }

        protected override void OnLostMouseCapture(MouseEventArgs e) { _drag = Drag.None; }
    }
}
