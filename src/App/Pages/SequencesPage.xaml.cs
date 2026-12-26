using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using KeyboardMapper.Core.Json;
using KeyboardMapper.Core.Model;
using KeyboardMapper.Core.Storage;
using KeyboardMapper.Platform;
using KeyboardDevice = KeyboardMapper.Platform.KeyboardDevice;

namespace KeyboardMapper.App.Pages
{
    /// <summary>The editor for light sequences: a timeline of clips, a live preview and the rules that say when each sequence plays.</summary>
    public partial class SequencesPage : UserControl, IPage
    {
        private readonly App _app = (App)Application.Current;
        private readonly DispatcherTimer _previewTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(40) };
        private readonly DispatcherTimer _saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
        private string _selectedKey, _sequenceId, _lampsShownFor, _auditionKey;
        private bool _loading, _playing;
        private LightRule _capturing;
        private static readonly HashSet<int> NoLamps = new HashSet<int>();

        private static readonly KeyValuePair<ClipStyle, string>[] Styles =
        {
            new KeyValuePair<ClipStyle, string>(ClipStyle.Solid, "Solid – one colour"),
            new KeyValuePair<ClipStyle, string>(ClipStyle.Fade, "Fade – from one colour into another"),
            new KeyValuePair<ClipStyle, string>(ClipStyle.Blink, "Blink – on and off"),
            new KeyValuePair<ClipStyle, string>(ClipStyle.Pulse, "Pulse – swells and fades"),
            new KeyValuePair<ClipStyle, string>(ClipStyle.Twinkle, "Twinkle – every light on its own"),
            new KeyValuePair<ClipStyle, string>(ClipStyle.Sweep, "Sweep – a band of light travels"),
            new KeyValuePair<ClipStyle, string>(ClipStyle.Rainbow, "Rainbow – travels across")
        };

        private static readonly KeyValuePair<int, string>[] Directions =
        {
            new KeyValuePair<int, string>(0, "→  left to right"), new KeyValuePair<int, string>(180, "←  right to left"),
            new KeyValuePair<int, string>(90, "↓  top to bottom"), new KeyValuePair<int, string>(270, "↑  bottom to top"),
            new KeyValuePair<int, string>(45, "↘  diagonal down"), new KeyValuePair<int, string>(315, "↗  diagonal up"),
            new KeyValuePair<int, string>(135, "↙  diagonal down, leftwards"), new KeyValuePair<int, string>(225, "↖  diagonal up, leftwards")
        };

        private static readonly KeyValuePair<ClipEase, string>[] Eases =
        {
            new KeyValuePair<ClipEase, string>(ClipEase.Linear, "At a steady pace"),
            new KeyValuePair<ClipEase, string>(ClipEase.Smooth, "Smoothly – gentle start and end"),
            new KeyValuePair<ClipEase, string>(ClipEase.EaseIn, "Gentle start, quick end"),
            new KeyValuePair<ClipEase, string>(ClipEase.EaseOut, "Quick start, gentle end")
        };

        private static readonly KeyValuePair<ClipBlend, string>[] Blends =
        {
            new KeyValuePair<ClipBlend, string>(ClipBlend.Normal, "Covers it"),
            new KeyValuePair<ClipBlend, string>(ClipBlend.Add, "Adds light to it"),
            new KeyValuePair<ClipBlend, string>(ClipBlend.Multiply, "Darkens or tints it")
        };

        private static readonly KeyValuePair<RuleTrigger, string>[] Triggers =
        {
            new KeyValuePair<RuleTrigger, string>(RuleTrigger.Always, "All the time"),
            new KeyValuePair<RuleTrigger, string>(RuleTrigger.KeyPressed, "When I press a key"),
            new KeyValuePair<RuleTrigger, string>(RuleTrigger.CapsLock, "While Caps Lock is on"),
            new KeyValuePair<RuleTrigger, string>(RuleTrigger.NumLock, "While Num Lock is on"),
            new KeyValuePair<RuleTrigger, string>(RuleTrigger.ScrollLock, "While Scroll Lock is on"),
            new KeyValuePair<RuleTrigger, string>(RuleTrigger.Idle, "When I have not typed for")
        };

        public SequencesPage()
        {
            InitializeComponent();
            _loading = true;
            StyleCombo.ItemsSource = Styles;
            DirectionCombo.ItemsSource = Directions;
            EaseCombo.ItemsSource = Eases;
            BlendCombo.ItemsSource = Blends;
            _loading = false;
            Lamps.LampPainted += OnLampPainted;
            Timeline.SelectionChanged += () => ShowClip();
            Timeline.Edited += () => { ShowClip(); Changed(false); };
            Timeline.PlayheadMoved += t => { _playing = false; UpdatePlayButton(); PushAudition(); UpdateTime(); };
            Timeline.KeyDown += (s, e) => { if (e.Key == Key.Delete) { DeleteClip_Click(s, null); e.Handled = true; } };
            _previewTimer.Tick += (s, e) => UpdatePreview();
            _saveTimer.Tick += (s, e) => { _saveTimer.Stop(); _app.Profiles.Save(); };
            Loaded += (s, e) => { _previewTimer.Start(); PushAudition(); UpdatePreview(); };
            Unloaded += (s, e) =>
            {
                _previewTimer.Stop();
                StopCapture();
                _playing = false;
                UpdatePlayButton();
                ClearAudition();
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

        private LightSequence Current
        {
            get
            {
                var config = Config;
                if (config == null || config.Sequences.Count == 0) return null;
                return config.FindSequence(_sequenceId) ?? config.Sequences[0];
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
            ClearAudition();
            _selectedKey = ((KeyValuePair<string, string>)KeyboardCombo.SelectedItem).Key;
            _sequenceId = null;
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
                StatusText.Text = keyboards == 0 ? "No keyboard detected." : "None of the connected keyboards has lights keyboard-mapper can control, so there is nothing to build a sequence for.";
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

            var status = _app.DisplayName(device) + " – " + config.Sequences.Count + (config.Sequences.Count == 1 ? " sequence, " : " sequences, ") +
                         config.Rules.Count + (config.Rules.Count == 1 ? " rule. " : " rules. ");
            if (!_app.Settings.LightingEnabled) status += "Lighting control is switched off in Settings, so the keyboard itself does not show them; the picture below does.";
            else if (!config.Enabled) status += "This keyboard is not switched on on the Lighting page, so the keyboard itself does not show them; the picture below does.";
            else status += info.Active ? "The keyboard shows what you build here." : "Starting…";
            StatusText.Text = status;

            var sequence = Current;
            _sequenceId = sequence?.Id;
            _loading = true;
            var names = config.Sequences.Select(q => new KeyValuePair<string, string>(q.Id, q.Name)).ToList();
            SequenceCombo.ItemsSource = names;
            SequenceCombo.SelectedItem = names.Cast<object>().FirstOrDefault(i => ((KeyValuePair<string, string>)i).Key == _sequenceId);
            SequenceCombo.IsEnabled = names.Count > 0;
            DurationBox.Text = sequence == null ? string.Empty : Number(sequence.Duration);
            _loading = false;

            bool has = sequence != null;
            SequenceEditor.Visibility = LengthRow.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
            RenameButton.IsEnabled = DuplicateButton.IsEnabled = ExportButton.IsEnabled = DeleteButton.IsEnabled = has;
            if (Timeline.Sequence != sequence)
            {
                Timeline.Sequence = sequence;
                Timeline.Playhead = 0;
                _playing = false;
                UpdatePlayButton();
            }
            else Timeline.Refresh();
            ShowClip();
            BuildRules();
            UpdateTime();
            if (IsLoaded) PushAudition();
        }

        // ───── helpers ─────

        private static string Number(double v) => Math.Round(v, 2).ToString("0.##", CultureInfo.InvariantCulture);

        private static bool TryNumber(string text, out double value) =>
            double.TryParse((text ?? string.Empty).Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out value) && !double.IsNaN(value) && !double.IsInfinity(value);

        /// <summary>Something was edited: redraw, send it to the keyboard and save it soon.</summary>
        private void Changed(bool refreshTimeline = true)
        {
            var device = Device;
            var config = Config;
            if (device == null || config == null) return;
            if (refreshTimeline) Timeline.Refresh();
            _app.Lighting.SetConfig(device.Key, config);
            PushAudition();
            _saveTimer.Stop();
            _saveTimer.Start();
        }

        /// <summary>Tells the lighting engine to show the sequence being edited at the playhead.</summary>
        private void PushAudition()
        {
            var device = Device;
            var sequence = Current;
            if (device == null || sequence == null || !IsVisible) { ClearAudition(); return; }
            if (_auditionKey != null && !string.Equals(_auditionKey, device.Key, StringComparison.OrdinalIgnoreCase)) ClearAudition();
            _auditionKey = device.Key;
            _app.Lighting.SetAudition(device.Key, sequence, Timeline.Playhead, _playing);
        }

        private void ClearAudition()
        {
            if (_auditionKey != null) _app.Lighting.SetAudition(_auditionKey, null, 0, false);
            _auditionKey = null;
        }

        private void UpdatePreview()
        {
            if (!IsVisible || Editor.Visibility != Visibility.Visible) return;
            var device = Device;
            if (device == null) return;
            var sequence = Current;
            if (_playing && sequence != null)
            {
                double at = _app.Lighting.AuditionPosition(device.Key);
                if (at >= 0) { Timeline.Playhead = at; UpdateTime(); }
            }
            var clip = Timeline.SelectedClip;
            Lamps.SetColors(_app.Lighting.Preview(device.Key, _app.ProfileFor(device).Lighting), clip == null ? NoLamps : (ICollection<int>)clip.Lamps);
        }

        private void UpdateTime()
        {
            var sequence = Current;
            TimeText.Text = sequence == null ? string.Empty
                : Timeline.Playhead.ToString("0.00", CultureInfo.InvariantCulture) + " / " + sequence.Duration.ToString("0.00", CultureInfo.InvariantCulture) + " s";
        }

        private void UpdatePlayButton() => PlayButton.Content = _playing ? "⏸  Pause" : "▶  Play";

        private string UniqueName(string wanted)
        {
            var config = Config;
            string name = wanted;
            for (int n = 2; config != null && config.Sequences.Any(q => string.Equals(q.Name, name, StringComparison.OrdinalIgnoreCase)); n++) name = wanted + " " + n;
            return name;
        }

        // ───── sequence ─────

        private void Sequence_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (_loading || !(SequenceCombo.SelectedItem is KeyValuePair<string, string>)) return;
            _sequenceId = ((KeyValuePair<string, string>)SequenceCombo.SelectedItem).Key;
            ShowSelected();
        }

        private void AddSequence(LightSequence sequence)
        {
            var config = Config;
            if (config == null) return;
            if (config.Sequences.Count >= LightingConfig.MaxSequences)
            {
                MessageBox.Show(Window.GetWindow(this), "This keyboard already has " + LightingConfig.MaxSequences + " sequences. Delete one first.", "keyboard-mapper");
                return;
            }
            bool first = config.Sequences.Count == 0 && config.Rules.Count == 0;
            config.Sequences.Add(sequence);
            // The very first sequence plays right away, so there is something to see outside this page.
            if (first) config.Rules.Add(new LightRule { Trigger = RuleTrigger.Always, SequenceId = sequence.Id });
            _sequenceId = sequence.Id;
            Changed();
            ShowSelected();
        }

        private void New_Click(object sender, RoutedEventArgs e)
        {
            if (Config == null) return;
            var sequence = new LightSequence { Name = UniqueName("Sequence") };
            sequence.Tracks.Add(new LightTrack { Name = "Track 1" });
            sequence.Tracks[0].Clips.Add(new LightClip { Start = 0, Length = 1, Style = ClipStyle.Pulse, Color = new Rgb(0x2F, 0x7B, 0xF5), Rate = 1 });
            AddSequence(sequence);
        }

        private void Rename_Click(object sender, RoutedEventArgs e)
        {
            var sequence = Current;
            if (sequence == null) return;
            var name = InputDialog.Show(Window.GetWindow(this), "Rename sequence", "Name of this sequence:", sequence.Name);
            if (string.IsNullOrWhiteSpace(name)) return;
            sequence.Name = name.Trim().Length > 60 ? name.Trim().Substring(0, 60) : name.Trim();
            Changed();
            ShowSelected();
        }

        private void Duplicate_Click(object sender, RoutedEventArgs e)
        {
            var sequence = Current;
            if (sequence == null) return;
            var copy = sequence.Clone();
            copy.Id = LightSequence.NewId();
            copy.Name = UniqueName(sequence.Name + " copy");
            AddSequence(copy);
        }

        private void Delete_Click(object sender, RoutedEventArgs e)
        {
            var config = Config;
            var sequence = Current;
            if (config == null || sequence == null) return;
            int rules = config.Rules.Count(r => r.SequenceId == sequence.Id);
            var answer = MessageBox.Show(Window.GetWindow(this),
                "Delete the sequence “" + sequence.Name + "”" + (rules > 0 ? " and the " + rules + (rules == 1 ? " rule that plays it" : " rules that play it") : string.Empty) + "?\n\nThis cannot be undone.",
                "keyboard-mapper", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
            if (answer != MessageBoxResult.Yes) return;
            config.Sequences.Remove(sequence);
            config.Rules.RemoveAll(r => r.SequenceId == sequence.Id);
            _sequenceId = null;
            Changed();
            ShowSelected();
        }

        private void Export_Click(object sender, RoutedEventArgs e)
        {
            var sequence = Current;
            if (sequence == null) return;
            var dialog = new Microsoft.Win32.SaveFileDialog
            {
                Filter = "keyboard-mapper sequence (*.kmseq.json)|*.kmseq.json", FileName = string.Concat(sequence.Name.Split(Path.GetInvalidFileNameChars())) + ".kmseq.json"
            };
            if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
            try
            {
                var o = new JsonObject();
                o["format"] = "keyboard-mapper sequence";
                o["version"] = 1.0;
                o["sequence"] = sequence.ToJson();
                File.WriteAllText(dialog.FileName, Json.Serialize(o));
            }
            catch (Exception ex)
            {
                Log.Error("Export sequence", ex);
                MessageBox.Show(Window.GetWindow(this), "The file could not be written:\n" + ex.Message, "keyboard-mapper", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void Import_Click(object sender, RoutedEventArgs e)
        {
            if (Config == null) return;
            var dialog = new Microsoft.Win32.OpenFileDialog { Filter = "keyboard-mapper sequence (*.kmseq.json;*.json)|*.kmseq.json;*.json" };
            if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
            try
            {
                if (new FileInfo(dialog.FileName).Length > 4 * 1024 * 1024) throw new FormatException("The file is too large to be a sequence.");
                var o = Json.ParseObject(File.ReadAllText(dialog.FileName));
                var inner = o?.GetObject("sequence");
                if (inner == null || inner.GetArray("tracks") == null) throw new FormatException("This file does not contain a keyboard-mapper sequence.");
                var sequence = LightSequence.FromJson(inner);
                sequence.Id = LightSequence.NewId();
                sequence.Name = UniqueName(string.IsNullOrWhiteSpace(sequence.Name) ? "Imported" : sequence.Name);
                AddSequence(sequence);
            }
            catch (Exception ex)
            {
                MessageBox.Show(Window.GetWindow(this), "The sequence could not be loaded:\n" + ex.Message, "keyboard-mapper", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void Duration_Commit(object sender, RoutedEventArgs e)
        {
            var sequence = Current;
            double value;
            if (_loading || sequence == null) return;
            if (TryNumber(DurationBox.Text, out value))
            {
                value = Math.Max(LightSequence.MinDuration, Math.Min(LightSequence.MaxDuration, value));
                if (Math.Abs(value - sequence.Duration) > 1e-6)
                {
                    sequence.Duration = value;
                    if (Timeline.Playhead > value) Timeline.Playhead = 0;
                    Changed();
                    UpdateTime();
                }
            }
            DurationBox.Text = Number(sequence.Duration);
        }

        private void Box_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Enter) return;
            if (sender == DurationBox) Duration_Commit(sender, null); else Clip_Commit(sender, null);
            (sender as TextBox)?.SelectAll();
            e.Handled = true;
        }

        // ───── transport ─────

        private void Play_Click(object sender, RoutedEventArgs e)
        {
            var sequence = Current;
            if (sequence == null) return;
            _playing = !_playing;
            if (_playing && Timeline.Playhead >= sequence.Duration - 0.01) Timeline.Playhead = 0;
            UpdatePlayButton();
            PushAudition();
        }

        private void ToStart_Click(object sender, RoutedEventArgs e)
        {
            Timeline.Playhead = 0;
            UpdateTime();
            PushAudition();
        }

        // ───── tracks and clips ─────

        private LightTrack SelectedTrack
        {
            get
            {
                var sequence = Current;
                if (sequence == null || sequence.Tracks.Count == 0) return null;
                return sequence.Tracks[Math.Max(0, Math.Min(sequence.Tracks.Count - 1, Timeline.SelectedTrack))];
            }
        }

        private void AddTrack_Click(object sender, RoutedEventArgs e)
        {
            var sequence = Current;
            if (sequence == null || sequence.Tracks.Count >= LightSequence.MaxTracks) return;
            sequence.Tracks.Insert(0, new LightTrack { Name = "Track " + (sequence.Tracks.Count + 1) });
            Timeline.SelectTrack(0);
            Changed();
        }

        private void RenameTrack_Click(object sender, RoutedEventArgs e)
        {
            var track = SelectedTrack;
            if (track == null) return;
            var name = InputDialog.Show(Window.GetWindow(this), "Rename track", "Name of this track:", track.Name);
            if (string.IsNullOrWhiteSpace(name)) return;
            track.Name = name.Trim().Length > 40 ? name.Trim().Substring(0, 40) : name.Trim();
            Changed();
        }

        private void MuteTrack_Click(object sender, RoutedEventArgs e)
        {
            var track = SelectedTrack;
            if (track == null) return;
            track.Muted = !track.Muted;
            Changed();
        }

        private void MoveTrack(int by)
        {
            var sequence = Current;
            var track = SelectedTrack;
            if (sequence == null || track == null) return;
            int from = sequence.Tracks.IndexOf(track), to = from + by;
            if (to < 0 || to >= sequence.Tracks.Count) return;
            sequence.Tracks.RemoveAt(from);
            sequence.Tracks.Insert(to, track);
            Timeline.SelectTrack(to);
            Changed();
        }

        private void TrackUp_Click(object sender, RoutedEventArgs e) => MoveTrack(-1);
        private void TrackDown_Click(object sender, RoutedEventArgs e) => MoveTrack(1);

        private void DeleteTrack_Click(object sender, RoutedEventArgs e)
        {
            var sequence = Current;
            var track = SelectedTrack;
            if (sequence == null || track == null) return;
            if (track.Clips.Count > 0 && MessageBox.Show(Window.GetWindow(this), "Delete the track “" + track.Name + "” with its " + track.Clips.Count + (track.Clips.Count == 1 ? " clip?" : " clips?"),
                    "keyboard-mapper", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
            if (track.Clips.Contains(Timeline.SelectedClip)) Timeline.SelectedClip = null;
            sequence.Tracks.Remove(track);
            if (sequence.Tracks.Count == 0) sequence.Tracks.Add(new LightTrack { Name = "Track 1" });
            Changed();
            ShowClip();
        }

        private void AddClip_Click(object sender, RoutedEventArgs e)
        {
            var sequence = Current;
            if (sequence == null) return;
            if (sequence.Tracks.Count == 0) sequence.Tracks.Add(new LightTrack { Name = "Track 1" });
            Timeline.Refresh();
            var previous = Timeline.SelectedClip;
            var clip = Timeline.AddClip(Math.Max(0, Math.Min(sequence.Tracks.Count - 1, Timeline.SelectedTrack)), Math.Round(Timeline.Playhead / 0.05) * 0.05);
            if (clip == null) return;
            if (previous != null)
            {
                // A new clip starts out like the one that was selected, so building a pattern goes quickly.
                clip.Style = previous.Style; clip.Color = previous.Color; clip.Color2 = previous.Color2; clip.Rate = previous.Rate; clip.Angle = previous.Angle;
                clip.Ease = previous.Ease; clip.Blend = previous.Blend; clip.BandWidth = previous.BandWidth; clip.OnShare = previous.OnShare; clip.Density = previous.Density;
                clip.Lamps.AddRange(previous.Lamps);
                clip.LampsChanged();
            }
            Changed();
            ShowClip();
        }

        private void DuplicateClip_Click(object sender, RoutedEventArgs e)
        {
            var sequence = Current;
            var clip = Timeline.SelectedClip;
            if (sequence == null || clip == null) return;
            var track = sequence.Tracks.FirstOrDefault(t => t.Clips.Contains(clip));
            if (track == null) return;
            var copy = clip.Clone();
            copy.Start = Math.Max(0, Math.Min(sequence.Duration - copy.Length, clip.End));
            track.Clips.Add(copy);
            Timeline.SelectedClip = copy;
            Changed();
            ShowClip();
        }

        private void DeleteClip_Click(object sender, RoutedEventArgs e)
        {
            var sequence = Current;
            var clip = Timeline.SelectedClip;
            if (sequence == null || clip == null) return;
            foreach (var track in sequence.Tracks) track.Clips.Remove(clip);
            Timeline.SelectedClip = null;
            Changed();
            ShowClip();
        }

        /// <summary>Fills the "Selected clip" card from the clip that is selected on the timeline.</summary>
        private void ShowClip()
        {
            var clip = Timeline.SelectedClip;
            ClipCard.Visibility = clip != null ? Visibility.Visible : Visibility.Collapsed;
            DuplicateClipButton.IsEnabled = DeleteClipButton.IsEnabled = clip != null;
            LampHint.Text = clip == null
                ? "This is what the keyboard shows at the playhead. Select a clip on the timeline to choose its lights here."
                : "Drag over lights with the left mouse button to add them to the selected clip, with the right button to take them out. Lights of the clip carry a small dot.";
            if (clip == null) return;
            _loading = true;
            StyleCombo.SelectedItem = Styles.Cast<object>().First(p => ((KeyValuePair<ClipStyle, string>)p).Key == clip.Style);
            DirectionCombo.SelectedItem = Directions.Cast<object>().OrderBy(p => Math.Min(Math.Abs(((KeyValuePair<int, string>)p).Key - clip.Angle), 360 - Math.Abs(((KeyValuePair<int, string>)p).Key - clip.Angle))).First();
            if (!StartBox.IsKeyboardFocused) StartBox.Text = Number(clip.Start);
            if (!LengthBox.IsKeyboardFocused) LengthBox.Text = Number(clip.Length);
            if (!FadeInBox.IsKeyboardFocused) FadeInBox.Text = Number(clip.FadeIn);
            if (!FadeOutBox.IsKeyboardFocused) FadeOutBox.Text = Number(clip.FadeOut);
            if (!RateBox.IsKeyboardFocused) RateBox.Text = Number(clip.Rate);
            if (!BrightStartBox.IsKeyboardFocused) BrightStartBox.Text = clip.Brightness.ToString(CultureInfo.InvariantCulture);
            if (!BrightEndBox.IsKeyboardFocused) BrightEndBox.Text = clip.BrightnessEnd.ToString(CultureInfo.InvariantCulture);
            if (!OpacityBox.IsKeyboardFocused) OpacityBox.Text = clip.Opacity.ToString(CultureInfo.InvariantCulture);
            if (!BandWidthBox.IsKeyboardFocused) BandWidthBox.Text = clip.BandWidth.ToString(CultureInfo.InvariantCulture);
            if (!OnShareBox.IsKeyboardFocused) OnShareBox.Text = clip.OnShare.ToString(CultureInfo.InvariantCulture);
            if (!DensityBox.IsKeyboardFocused) DensityBox.Text = clip.Density.ToString(CultureInfo.InvariantCulture);
            EaseCombo.SelectedItem = Eases.Cast<object>().First(p => ((KeyValuePair<ClipEase, string>)p).Key == clip.Ease);
            BlendCombo.SelectedItem = Blends.Cast<object>().First(p => ((KeyValuePair<ClipBlend, string>)p).Key == clip.Blend);
            BandWidthPanel.Visibility = clip.Style == ClipStyle.Sweep ? Visibility.Visible : Visibility.Collapsed;
            OnSharePanel.Visibility = clip.Style == ClipStyle.Blink ? Visibility.Visible : Visibility.Collapsed;
            DensityPanel.Visibility = clip.Style == ClipStyle.Twinkle ? Visibility.Visible : Visibility.Collapsed;
            _loading = false;
            ColorSwatch.Background = LightingPage.BrushOf(clip.Color);
            Color2Swatch.Background = LightingPage.BrushOf(clip.Color2);
            bool second = clip.Style == ClipStyle.Fade || clip.Style == ClipStyle.Twinkle || clip.Style == ClipStyle.Sweep;
            bool repeats = clip.Style != ClipStyle.Solid && clip.Style != ClipStyle.Fade;
            bool directional = clip.Style == ClipStyle.Sweep || clip.Style == ClipStyle.Rainbow;
            ColorPanel.Visibility = clip.Style == ClipStyle.Rainbow ? Visibility.Collapsed : Visibility.Visible;
            Color2Panel.Visibility = second ? Visibility.Visible : Visibility.Collapsed;
            RatePanel.Visibility = repeats ? Visibility.Visible : Visibility.Collapsed;
            DirectionPanel.Visibility = directional ? Visibility.Visible : Visibility.Collapsed;
            LampsText.Text = clip.Lamps.Count == 0 ? "Lights: the whole keyboard" : "Lights: " + clip.Lamps.Count + " chosen";
        }

        private void Style_Changed(object sender, SelectionChangedEventArgs e)
        {
            var clip = Timeline.SelectedClip;
            if (_loading || clip == null || !(StyleCombo.SelectedItem is KeyValuePair<ClipStyle, string>)) return;
            clip.Style = ((KeyValuePair<ClipStyle, string>)StyleCombo.SelectedItem).Key;
            Changed();
            ShowClip();
        }

        private void Direction_Changed(object sender, SelectionChangedEventArgs e)
        {
            var clip = Timeline.SelectedClip;
            if (_loading || clip == null || !(DirectionCombo.SelectedItem is KeyValuePair<int, string>)) return;
            clip.Angle = ((KeyValuePair<int, string>)DirectionCombo.SelectedItem).Key;
            Changed();
        }

        private void Ease_Changed(object sender, SelectionChangedEventArgs e)
        {
            var clip = Timeline.SelectedClip;
            if (_loading || clip == null || !(EaseCombo.SelectedItem is KeyValuePair<ClipEase, string>)) return;
            clip.Ease = ((KeyValuePair<ClipEase, string>)EaseCombo.SelectedItem).Key;
            Changed();
        }

        private void Blend_Changed(object sender, SelectionChangedEventArgs e)
        {
            var clip = Timeline.SelectedClip;
            if (_loading || clip == null || !(BlendCombo.SelectedItem is KeyValuePair<ClipBlend, string>)) return;
            clip.Blend = ((KeyValuePair<ClipBlend, string>)BlendCombo.SelectedItem).Key;
            Changed();
        }

        private void Color_Click(object sender, MouseButtonEventArgs e)
        {
            var clip = Timeline.SelectedClip;
            Rgb picked;
            if (clip == null || !LightingPage.PickColor(clip.Color, out picked)) return;
            clip.Color = picked;
            Changed();
            ShowClip();
        }

        private void Color2_Click(object sender, MouseButtonEventArgs e)
        {
            var clip = Timeline.SelectedClip;
            Rgb picked;
            if (clip == null || !LightingPage.PickColor(clip.Color2, out picked)) return;
            clip.Color2 = picked;
            Changed();
            ShowClip();
        }

        private void Clip_Commit(object sender, RoutedEventArgs e)
        {
            var sequence = Current;
            var clip = Timeline.SelectedClip;
            if (_loading || sequence == null || clip == null) return;
            double v;
            if (TryNumber(StartBox.Text, out v)) clip.Start = Math.Max(0, Math.Min(sequence.Duration - LightClip.MinLength, v));
            if (TryNumber(LengthBox.Text, out v)) clip.Length = Math.Max(LightClip.MinLength, Math.Min(LightSequence.MaxDuration, v));
            if (TryNumber(FadeInBox.Text, out v)) clip.FadeIn = Math.Max(0, Math.Min(clip.Length, v));
            if (TryNumber(FadeOutBox.Text, out v)) clip.FadeOut = Math.Max(0, Math.Min(clip.Length, v));
            if (TryNumber(RateBox.Text, out v)) clip.Rate = Math.Max(0.05, Math.Min(30, v));
            if (TryNumber(BrightStartBox.Text, out v)) clip.Brightness = (int)Math.Round(Math.Max(0, Math.Min(100, v)));
            if (TryNumber(BrightEndBox.Text, out v)) clip.BrightnessEnd = (int)Math.Round(Math.Max(0, Math.Min(100, v)));
            if (TryNumber(OpacityBox.Text, out v)) clip.Opacity = (int)Math.Round(Math.Max(0, Math.Min(100, v)));
            if (TryNumber(BandWidthBox.Text, out v)) clip.BandWidth = (int)Math.Round(Math.Max(2, Math.Min(100, v)));
            if (TryNumber(OnShareBox.Text, out v)) clip.OnShare = (int)Math.Round(Math.Max(1, Math.Min(99, v)));
            if (TryNumber(DensityBox.Text, out v)) clip.Density = (int)Math.Round(Math.Max(1, Math.Min(100, v)));
            BrightStartBox.Text = clip.Brightness.ToString(CultureInfo.InvariantCulture);
            BrightEndBox.Text = clip.BrightnessEnd.ToString(CultureInfo.InvariantCulture);
            OpacityBox.Text = clip.Opacity.ToString(CultureInfo.InvariantCulture);
            BandWidthBox.Text = clip.BandWidth.ToString(CultureInfo.InvariantCulture);
            OnShareBox.Text = clip.OnShare.ToString(CultureInfo.InvariantCulture);
            DensityBox.Text = clip.Density.ToString(CultureInfo.InvariantCulture);
            StartBox.Text = Number(clip.Start);
            LengthBox.Text = Number(clip.Length);
            FadeInBox.Text = Number(clip.FadeIn);
            FadeOutBox.Text = Number(clip.FadeOut);
            RateBox.Text = Number(clip.Rate);
            Changed();
        }

        private void OnLampPainted(int index, bool add)
        {
            var clip = Timeline.SelectedClip;
            if (clip == null) return;
            if (add) { if (clip.Lamps.Contains(index)) return; clip.Lamps.Add(index); }
            else if (!clip.Lamps.Remove(index)) return;
            clip.LampsChanged();
            Changed(false);
            ShowClip();
        }

        private void SetLamps(Func<Lamp, bool> which)
        {
            var clip = Timeline.SelectedClip;
            var device = Device;
            var info = device == null ? null : _app.Lighting.GetInfo(device.Key);
            if (clip == null || info == null) return;
            clip.Lamps.Clear();
            if (which != null) clip.Lamps.AddRange(info.Lamps.Where(which).Select(l => l.Index));
            clip.LampsChanged();
            Changed(false);
            ShowClip();
        }

        private void AllLamps_Click(object sender, RoutedEventArgs e) => SetLamps(null);
        private void KeyLamps_Click(object sender, RoutedEventArgs e) => SetLamps(l => l.KeyUsage != 0);
        private void EdgeLamps_Click(object sender, RoutedEventArgs e) => SetLamps(l => l.KeyUsage == 0);

        // ───── rules ─────

        private void BuildRules()
        {
            var config = Config;
            RulesPanel.Children.Clear();
            if (config == null) return;
            AddRuleButton.IsEnabled = config.Sequences.Count > 0 && config.Rules.Count < LightingConfig.MaxRules;
            RulesHint.Text = config.Sequences.Count == 0 ? "Make a sequence first; then you can say here when it plays."
                : config.Rules.Count == 0 ? "No rule yet, so no sequence plays outside this page. Add a rule to say when a sequence plays."
                : "When this happens, play that sequence:";
            var names = config.Sequences.Select(q => new KeyValuePair<string, string>(q.Id, q.Name)).ToList();

            foreach (var rule in config.Rules)
            {
                var r = rule;
                var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };

                var when = new ComboBox { ItemsSource = Triggers, DisplayMemberPath = "Value", MinWidth = 210, Margin = new Thickness(0, 0, 8, 0) };
                when.SelectedItem = Triggers.Cast<object>().First(p => ((KeyValuePair<RuleTrigger, string>)p).Key == r.Trigger);
                when.SelectionChanged += (s, e) =>
                {
                    if (!(when.SelectedItem is KeyValuePair<RuleTrigger, string>)) return;
                    StopCapture();
                    r.Trigger = ((KeyValuePair<RuleTrigger, string>)when.SelectedItem).Key;
                    Changed(false);
                    BuildRules();
                };
                row.Children.Add(when);

                if (r.Trigger == RuleTrigger.KeyPressed)
                {
                    var key = new Button
                    {
                        Content = _capturing == r ? "Press the key now…" : r.Key == null ? "Choose key…" : (string.IsNullOrEmpty(r.KeyName) ? r.Key : r.KeyName),
                        Padding = new Thickness(12, 4, 12, 4), MinWidth = 130, ToolTip = "Click, then press the key on this keyboard. Macro keys work too."
                    };
                    key.Click += (s, e) => { if (_capturing == r) StopCapture(); else StartCapture(r); BuildRules(); };
                    row.Children.Add(key);
                }
                else if (r.Trigger == RuleTrigger.Idle)
                {
                    var seconds = new TextBox { Text = r.Seconds.ToString(CultureInfo.InvariantCulture), Width = 60, Margin = new Thickness(0, 0, 6, 0) };
                    Action commit = () =>
                    {
                        double v;
                        if (TryNumber(seconds.Text, out v))
                        {
                            int n = (int)Math.Max(1, Math.Min(86400, Math.Round(v)));
                            if (n != r.Seconds) { r.Seconds = n; Changed(false); }
                        }
                        seconds.Text = r.Seconds.ToString(CultureInfo.InvariantCulture);
                    };
                    seconds.LostFocus += (s, e) => commit();
                    seconds.KeyDown += (s, e) => { if (e.Key == Key.Enter) { commit(); e.Handled = true; } };
                    row.Children.Add(seconds);
                    row.Children.Add(new TextBlock { Text = "seconds", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
                }

                row.Children.Add(new TextBlock { Text = "play", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 8, 0) });
                var what = new ComboBox { ItemsSource = names, DisplayMemberPath = "Value", MinWidth = 180, Margin = new Thickness(0, 0, 8, 0) };
                what.SelectedItem = names.Cast<object>().FirstOrDefault(p => ((KeyValuePair<string, string>)p).Key == r.SequenceId);
                what.SelectionChanged += (s, e) =>
                {
                    if (!(what.SelectedItem is KeyValuePair<string, string>)) return;
                    r.SequenceId = ((KeyValuePair<string, string>)what.SelectedItem).Key;
                    Changed(false);
                };
                row.Children.Add(what);
                row.Children.Add(new TextBlock
                {
                    Text = r.Trigger == RuleTrigger.KeyPressed ? "once" : "over and over", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0),
                    Style = (Style)FindResource("Subtle")
                });

                var up = new Button { Content = "↑", Padding = new Thickness(10, 4, 10, 4), ToolTip = "Move up; the upper rule covers the lower one." };
                up.Click += (s, e) =>
                {
                    int i = config.Rules.IndexOf(r);
                    if (i <= 0) return;
                    config.Rules.RemoveAt(i);
                    config.Rules.Insert(i - 1, r);
                    Changed(false);
                    BuildRules();
                };
                row.Children.Add(up);
                var remove = new Button { Content = "Remove", Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0) };
                remove.Click += (s, e) =>
                {
                    if (_capturing == r) StopCapture();
                    config.Rules.Remove(r);
                    Changed(false);
                    ShowSelected();
                };
                row.Children.Add(remove);
                RulesPanel.Children.Add(row);
            }
        }

        private void AddRule_Click(object sender, RoutedEventArgs e)
        {
            var config = Config;
            var sequence = Current;
            if (config == null || sequence == null || config.Rules.Count >= LightingConfig.MaxRules) return;
            bool hasAlways = config.Rules.Any(r => r.Trigger == RuleTrigger.Always);
            config.Rules.Insert(0, new LightRule { Trigger = hasAlways ? RuleTrigger.KeyPressed : RuleTrigger.Always, SequenceId = sequence.Id });
            Changed(false);
            ShowSelected();
        }

        // The next key pressed on this keyboard becomes the key of the rule. Only that one press is looked at.
        private void StartCapture(LightRule rule)
        {
            StopCapture();
            _capturing = rule;
            _app.Engine.LearnMode = true;
            _app.Engine.Input += OnEngineInput;
        }

        private void StopCapture()
        {
            if (_capturing == null) return;
            _capturing = null;
            _app.Engine.Input -= OnEngineInput;
            _app.Engine.LearnMode = false;
        }

        private void OnEngineInput(InputEvent e)
        {
            if (!e.Down || !string.Equals(e.DeviceKey, _selectedKey, StringComparison.OrdinalIgnoreCase)) return;
            string id = e.Signal.Id;
            string name = e.Signal.Kind == SignalKind.Key ? KeyNames.Name(e.Signal.Code) : e.SuggestedName ?? "Extra key";
            Dispatcher.BeginInvoke(new Action(() =>
            {
                var rule = _capturing;
                if (rule == null) return;
                StopCapture();
                rule.Key = id;
                rule.KeyName = name;
                Changed(false);
                BuildRules();
            }));
        }
    }
}
