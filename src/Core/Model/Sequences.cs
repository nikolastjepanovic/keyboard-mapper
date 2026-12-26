using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using KeyboardMapper.Core.Json;

namespace KeyboardMapper.Core.Model
{
    /// <summary>What a clip does with its lights while it runs.</summary>
    public enum ClipStyle
    {
        /// <summary>One colour.</summary>
        Solid,
        /// <summary>Turns from the first colour into the second over the length of the clip.</summary>
        Fade,
        /// <summary>On and off.</summary>
        Blink,
        /// <summary>Swells and fades smoothly.</summary>
        Pulse,
        /// <summary>Each light twinkles on its own, in one of the two colours.</summary>
        Twinkle,
        /// <summary>A band of light travels across the chosen lights.</summary>
        Sweep,
        /// <summary>A rainbow travels across the chosen lights.</summary>
        Rainbow
    }

    /// <summary>How a change runs over time.</summary>
    public enum ClipEase
    {
        /// <summary>At a steady pace.</summary>
        Linear,
        /// <summary>Starts and ends gently.</summary>
        Smooth,
        /// <summary>Starts gently, ends quickly.</summary>
        EaseIn,
        /// <summary>Starts quickly, ends gently.</summary>
        EaseOut
    }

    /// <summary>How a clip is combined with what lies below it.</summary>
    public enum ClipBlend
    {
        /// <summary>Covers what is below.</summary>
        Normal,
        /// <summary>Adds its light to what is below.</summary>
        Add,
        /// <summary>Darkens or tints what is below: white changes nothing, black switches the lights off.</summary>
        Multiply
    }

    /// <summary>One block on the timeline: which lights, from when to when, and what they do.</summary>
    public sealed class LightClip
    {
        public const double MinLength = 0.05;

        /// <summary>Seconds from the start of the sequence.</summary>
        public double Start { get; set; }
        public double Length { get; set; } = 1;
        public ClipStyle Style { get; set; } = ClipStyle.Solid;
        public Rgb Color { get; set; } = new Rgb(255, 255, 255);
        public Rgb Color2 { get; set; } = new Rgb(0, 120, 255);
        /// <summary>Seconds the clip takes to appear and to disappear.</summary>
        public double FadeIn { get; set; }
        public double FadeOut { get; set; }
        /// <summary>Repeats per second for Blink, Pulse, Twinkle, Sweep and Rainbow.</summary>
        public double Rate { get; set; } = 1;
        /// <summary>Direction of travel for Sweep and Rainbow, in degrees (0 = left to right, 90 = top to bottom).</summary>
        public int Angle { get; set; }
        /// <summary>Brightness in percent at the start and at the end of the clip; it changes evenly in between.</summary>
        public int Brightness { get; set; } = 100;
        public int BrightnessEnd { get; set; } = 100;
        /// <summary>How much of what lies below is covered, in percent.</summary>
        public int Opacity { get; set; } = 100;
        /// <summary>The shape of fading in and out, of the colour change of Fade and of the brightness change.</summary>
        public ClipEase Ease { get; set; } = ClipEase.Linear;
        public ClipBlend Blend { get; set; } = ClipBlend.Normal;
        /// <summary>Width of the travelling band of Sweep, in percent of the distance it travels.</summary>
        public int BandWidth { get; set; } = 16;
        /// <summary>Share of each repeat that Blink is on, in percent.</summary>
        public int OnShare { get; set; } = 50;
        /// <summary>Share of the lights that light up in each round of Twinkle, in percent.</summary>
        public int Density { get; set; } = 45;
        /// <summary>Lamp indexes; empty means every light of the keyboard.</summary>
        public List<int> Lamps { get; private set; } = new List<int>();

        private bool[] _mask;
        private int _maskCount = -1, _maskSource = -1;

        public double End => Start + Length;

        /// <summary>True when the clip lights this lamp.</summary>
        internal bool Covers(int lamp, int lampCount)
        {
            if (Lamps.Count == 0) return true;
            if (_mask == null || _maskCount != lampCount || _maskSource != Lamps.Count)
            {
                var mask = new bool[lampCount];
                foreach (int i in Lamps) if (i >= 0 && i < lampCount) mask[i] = true;
                _mask = mask;
                _maskCount = lampCount;
                _maskSource = Lamps.Count;
            }
            return _mask[lamp];
        }

        /// <summary>Call after changing <see cref="Lamps"/> in place.</summary>
        public void LampsChanged() { _mask = null; }

        public LightClip Clone()
        {
            var c = (LightClip)MemberwiseClone();
            c.Lamps = new List<int>(Lamps);
            c._mask = null;
            return c;
        }

        public JsonObject ToJson()
        {
            var o = new JsonObject();
            o["start"] = Math.Round(Start, 3);
            o["length"] = Math.Round(Length, 3);
            o["style"] = Style.ToString().ToLowerInvariant();
            o["color"] = Color.ToHex();
            o["color2"] = Color2.ToHex();
            if (FadeIn > 0) o["fadeIn"] = Math.Round(FadeIn, 3);
            if (FadeOut > 0) o["fadeOut"] = Math.Round(FadeOut, 3);
            o["rate"] = Math.Round(Rate, 3);
            if (Angle != 0) o["angle"] = (double)Angle;
            if (Brightness != 100) o["brightness"] = (double)Brightness;
            if (BrightnessEnd != 100) o["brightnessEnd"] = (double)BrightnessEnd;
            if (Opacity != 100) o["opacity"] = (double)Opacity;
            if (Ease != ClipEase.Linear) o["ease"] = Ease.ToString().ToLowerInvariant();
            if (Blend != ClipBlend.Normal) o["blend"] = Blend.ToString().ToLowerInvariant();
            if (BandWidth != 16) o["bandWidth"] = (double)BandWidth;
            if (OnShare != 50) o["onShare"] = (double)OnShare;
            if (Density != 45) o["density"] = (double)Density;
            if (Lamps.Count > 0) o["lamps"] = Lamps.OrderBy(i => i).Select(i => (object)(double)i).ToList();
            return o;
        }

        public static LightClip FromJson(JsonObject o)
        {
            var c = new LightClip();
            if (o == null) return c;
            c.Start = Clamp(o.GetNumber("start") ?? 0, 0, LightSequence.MaxDuration);
            c.Length = Clamp(o.GetNumber("length") ?? 1, MinLength, LightSequence.MaxDuration);
            ClipStyle style;
            if (Enum.TryParse(o.GetString("style", "solid"), true, out style) && Enum.IsDefined(typeof(ClipStyle), style)) c.Style = style;
            Rgb rgb;
            if (Rgb.TryParse(o.GetString("color"), out rgb)) c.Color = rgb;
            if (Rgb.TryParse(o.GetString("color2"), out rgb)) c.Color2 = rgb;
            c.FadeIn = Clamp(o.GetNumber("fadeIn") ?? 0, 0, LightSequence.MaxDuration);
            c.FadeOut = Clamp(o.GetNumber("fadeOut") ?? 0, 0, LightSequence.MaxDuration);
            c.Rate = Clamp(o.GetNumber("rate") ?? 1, 0.05, 30);
            c.Angle = ((o.GetInt("angle", 0) % 360) + 360) % 360;
            c.Brightness = (int)Clamp(o.GetInt("brightness", 100), 0, 100);
            c.BrightnessEnd = (int)Clamp(o.GetInt("brightnessEnd", 100), 0, 100);
            c.Opacity = (int)Clamp(o.GetInt("opacity", 100), 0, 100);
            ClipEase ease;
            if (Enum.TryParse(o.GetString("ease", "linear"), true, out ease) && Enum.IsDefined(typeof(ClipEase), ease)) c.Ease = ease;
            ClipBlend blend;
            if (Enum.TryParse(o.GetString("blend", "normal"), true, out blend) && Enum.IsDefined(typeof(ClipBlend), blend)) c.Blend = blend;
            c.BandWidth = (int)Clamp(o.GetInt("bandWidth", 16), 2, 100);
            c.OnShare = (int)Clamp(o.GetInt("onShare", 50), 1, 99);
            c.Density = (int)Clamp(o.GetInt("density", 45), 1, 100);
            foreach (var item in o.GetArray("lamps") ?? new List<object>())
                if (item is double && (double)item >= 0 && (double)item < 4096 && c.Lamps.Count < 4096) c.Lamps.Add((int)(double)item);
            return c;
        }

        internal static double Clamp(double v, double min, double max) => double.IsNaN(v) ? min : v < min ? min : v > max ? max : v;
    }

    /// <summary>One row of the timeline. Rows higher up cover the rows below them.</summary>
    public sealed class LightTrack
    {
        public string Name { get; set; } = "Track";
        public bool Muted { get; set; }
        public List<LightClip> Clips { get; private set; } = new List<LightClip>();

        public LightTrack Clone() => new LightTrack { Name = Name, Muted = Muted, Clips = Clips.Select(c => c.Clone()).ToList() };

        public JsonObject ToJson()
        {
            var o = new JsonObject();
            o["name"] = Name ?? string.Empty;
            if (Muted) o["muted"] = true;
            o["clips"] = Clips.OrderBy(c => c.Start).Select(c => (object)c.ToJson()).ToList();
            return o;
        }

        public static LightTrack FromJson(JsonObject o)
        {
            var t = new LightTrack();
            if (o == null) return t;
            t.Name = o.GetString("name", "Track");
            t.Muted = o.GetBool("muted", false);
            foreach (var item in o.GetArray("clips") ?? new List<object>())
                if (item is JsonObject && t.Clips.Count < 256) t.Clips.Add(LightClip.FromJson((JsonObject)item));
            return t;
        }
    }

    /// <summary>A light show the user put together: tracks of clips on a timeline of a fixed length.</summary>
    public sealed class LightSequence
    {
        public const double MaxDuration = 600, MinDuration = 0.2;
        public const int MaxTracks = 16;

        public string Id { get; set; } = NewId();
        public string Name { get; set; } = "Sequence";
        /// <summary>Seconds one run takes.</summary>
        public double Duration { get; set; } = 4;
        /// <summary>Top track first.</summary>
        public List<LightTrack> Tracks { get; private set; } = new List<LightTrack>();

        public static string NewId() => Guid.NewGuid().ToString("N").Substring(0, 12);

        public LightSequence Clone() =>
            new LightSequence { Id = Id, Name = Name, Duration = Duration, Tracks = Tracks.Select(t => t.Clone()).ToList() };

        public JsonObject ToJson()
        {
            var o = new JsonObject();
            o["id"] = Id;
            o["name"] = Name ?? string.Empty;
            o["duration"] = Math.Round(Duration, 3);
            o["tracks"] = Tracks.Select(t => (object)t.ToJson()).ToList();
            return o;
        }

        public static LightSequence FromJson(JsonObject o)
        {
            var s = new LightSequence();
            if (o == null) return s;
            var id = o.GetString("id");
            if (!string.IsNullOrWhiteSpace(id) && id.Length <= 64) s.Id = id;
            s.Name = o.GetString("name", "Sequence");
            s.Duration = LightClip.Clamp(o.GetNumber("duration") ?? 4, MinDuration, MaxDuration);
            foreach (var item in o.GetArray("tracks") ?? new List<object>())
                if (item is JsonObject && s.Tracks.Count < MaxTracks) s.Tracks.Add(LightTrack.FromJson((JsonObject)item));
            return s;
        }
    }

    /// <summary>When a sequence plays.</summary>
    public enum RuleTrigger
    {
        /// <summary>All the time, over and over.</summary>
        Always,
        /// <summary>Once, each time a chosen key is pressed.</summary>
        KeyPressed,
        /// <summary>Over and over while Caps Lock is on.</summary>
        CapsLock,
        NumLock,
        ScrollLock,
        /// <summary>Over and over once nothing was typed for a number of seconds.</summary>
        Idle
    }

    /// <summary>"When this happens, play that sequence."</summary>
    public sealed class LightRule
    {
        public RuleTrigger Trigger { get; set; } = RuleTrigger.Always;
        /// <summary>For <see cref="RuleTrigger.KeyPressed"/>: the signal id of the key (see <see cref="Signal.Id"/>).</summary>
        public string Key { get; set; }
        /// <summary>A readable name of <see cref="Key"/>, for display only.</summary>
        public string KeyName { get; set; }
        /// <summary>For <see cref="RuleTrigger.Idle"/>.</summary>
        public int Seconds { get; set; } = 30;
        public string SequenceId { get; set; }

        public LightRule Clone() => (LightRule)MemberwiseClone();

        public JsonObject ToJson()
        {
            var o = new JsonObject();
            o["when"] = Trigger.ToString().ToLowerInvariant();
            if (Trigger == RuleTrigger.KeyPressed && Key != null)
            {
                o["key"] = Key;
                if (!string.IsNullOrEmpty(KeyName)) o["keyName"] = KeyName;
            }
            if (Trigger == RuleTrigger.Idle) o["seconds"] = (double)Seconds;
            o["sequence"] = SequenceId ?? string.Empty;
            return o;
        }

        public static LightRule FromJson(JsonObject o)
        {
            var r = new LightRule();
            if (o == null) return r;
            RuleTrigger trigger;
            if (Enum.TryParse(o.GetString("when", "always"), true, out trigger) && Enum.IsDefined(typeof(RuleTrigger), trigger)) r.Trigger = trigger;
            var key = o.GetString("key");
            if (Signal.Parse(key) != null) { r.Key = Signal.Parse(key).Id; r.KeyName = o.GetString("keyName"); }
            r.Seconds = Math.Max(1, Math.Min(86400, o.GetInt("seconds", 30)));
            r.SequenceId = o.GetString("sequence");
            return r;
        }
    }

    /// <summary>A sequence that is running: which one and since when.</summary>
    public struct SequencePlay
    {
        public LightSequence Sequence;
        /// <summary>Seconds, on the same clock as the frame time.</summary>
        public double Started;
        /// <summary>Stops after one run instead of starting over.</summary>
        public bool Once;
        /// <summary>Shows this moment of the sequence and stands still (for editing); negative when running.</summary>
        public double FrozenAt;

        public SequencePlay(LightSequence sequence, double started, bool once)
        {
            Sequence = sequence; Started = started; Once = once; FrozenAt = -1;
        }

        public static SequencePlay Frozen(LightSequence sequence, double at) =>
            new SequencePlay { Sequence = sequence, FrozenAt = Math.Max(0, at) };

        /// <summary>Where in the sequence this play is at <paramref name="time"/>; negative when it is over or has not begun.</summary>
        public double Position(double time)
        {
            if (Sequence == null) return -1;
            double d = Math.Max(LightSequence.MinDuration, Sequence.Duration);
            if (FrozenAt >= 0) return Math.Min(FrozenAt, d - 1e-6);
            double t = time - Started;
            if (t < 0) return -1;
            if (Once) return t < d ? t : -1;
            return t - Math.Floor(t / d) * d;
        }
    }

    /// <summary>Draws running sequences on top of a frame. Pure maths, no hardware.</summary>
    public static class SequenceRenderer
    {
        private static uint Hash(uint a, uint b)
        {
            uint h = a * 0x9E3779B1u ^ (b + 0x7F4A7C15u) * 0x85EBCA6Bu;
            h ^= h >> 15; h *= 0x2C1B3C6Du; h ^= h >> 12; h *= 0x297A2D39u; h ^= h >> 15;
            return h;
        }

        /// <summary>Blends every running sequence over <paramref name="output"/>; the first play in the list ends up on top.</summary>
        public static void Render(IList<SequencePlay> plays, IList<LampPoint> lamps, double time, Rgb[] output)
        {
            if (plays == null) return;
            for (int p = plays.Count - 1; p >= 0; p--)
            {
                double t = plays[p].Position(time);
                if (t >= 0) Render(plays[p].Sequence, lamps, t, output);
            }
        }

        /// <summary>Blends one sequence, at <paramref name="t"/> seconds from its start, over <paramref name="output"/>.</summary>
        public static void Render(LightSequence sequence, IList<LampPoint> lamps, double t, Rgb[] output)
        {
            if (sequence == null) return;
            int count = Math.Min(lamps.Count, output.Length);
            for (int k = sequence.Tracks.Count - 1; k >= 0; k--)
            {
                var track = sequence.Tracks[k];
                if (track.Muted) continue;
                for (int c = 0; c < track.Clips.Count; c++)
                {
                    var clip = track.Clips[c];
                    if (t < clip.Start || t >= clip.End) continue;
                    Draw(clip, lamps, count, t - clip.Start, output);
                }
            }
        }

        /// <summary>Bends a 0–1 progress value into the chosen shape.</summary>
        public static double Shape(ClipEase ease, double t)
        {
            t = t < 0 ? 0 : t > 1 ? 1 : t;
            switch (ease)
            {
                case ClipEase.Smooth: return t * t * (3 - 2 * t);
                case ClipEase.EaseIn: return t * t;
                case ClipEase.EaseOut: return 1 - (1 - t) * (1 - t);
                default: return t;
            }
        }

        private static byte Byte(double v) => (byte)(v <= 0 ? 0 : v >= 255 ? 255 : Math.Round(v));

        private static void Draw(LightClip clip, IList<LampPoint> lamps, int count, double u, Rgb[] output)
        {
            double envelope = 1;
            if (clip.FadeIn > 0) envelope = Math.Min(envelope, Shape(clip.Ease, u / clip.FadeIn));
            if (clip.FadeOut > 0) envelope = Math.Min(envelope, Shape(clip.Ease, (clip.Length - u) / clip.FadeOut));
            envelope *= clip.Opacity / 100.0;
            if (envelope <= 0) return;
            double progress = Shape(clip.Ease, u / clip.Length);
            double brightness = (clip.Brightness + (clip.BrightnessEnd - clip.Brightness) * progress) / 100.0;
            double cycles = u * clip.Rate, frac = cycles - Math.Floor(cycles);

            double dx = 0, dy = 0, min = 0, span = 1;
            bool directional = clip.Style == ClipStyle.Sweep || clip.Style == ClipStyle.Rainbow;
            if (directional)
            {
                double rad = clip.Angle * Math.PI / 180.0;
                dx = Math.Cos(rad); dy = Math.Sin(rad);
                double lo = double.MaxValue, hi = double.MinValue;
                for (int i = 0; i < count; i++)
                {
                    if (!clip.Covers(i, count)) continue;
                    double p = lamps[i].X * dx + lamps[i].Y * dy;
                    if (p < lo) lo = p;
                    if (p > hi) hi = p;
                }
                if (hi - lo > 1e-9) { min = lo; span = hi - lo; }
                else if (lo != double.MaxValue) min = lo;
            }

            for (int i = 0; i < count; i++)
            {
                if (!clip.Covers(i, count)) continue;
                Rgb color = clip.Color;
                double alpha = envelope;
                switch (clip.Style)
                {
                    case ClipStyle.Fade: color = Rgb.Lerp(clip.Color, clip.Color2, progress); break;
                    case ClipStyle.Blink: if (frac >= clip.OnShare / 100.0) alpha = 0; break;
                    case ClipStyle.Pulse: alpha *= 0.5 - 0.5 * Math.Cos(frac * 2 * Math.PI); break;
                    case ClipStyle.Twinkle:
                        {
                            double local = cycles + (Hash((uint)i, 31) % 1000) / 1000.0;
                            uint h = Hash((uint)i, (uint)(long)Math.Floor(local));
                            if (h % 100 >= clip.Density) { alpha = 0; break; }
                            if ((h >> 9) % 2 == 1) color = clip.Color2;
                            alpha *= Math.Sin((local - Math.Floor(local)) * Math.PI);
                            break;
                        }
                    case ClipStyle.Sweep:
                        {
                            double width = Math.Max(0.02, clip.BandWidth / 100.0);
                            double along = (lamps[i].X * dx + lamps[i].Y * dy - min) / span;
                            double centre = frac * (1 + 2 * width) - width; // enters and leaves fully
                            double d = (along - centre) / width;
                            alpha *= Math.Exp(-d * d * 2);
                            color = Rgb.Lerp(clip.Color, clip.Color2, along);
                            break;
                        }
                    case ClipStyle.Rainbow:
                        {
                            double along = (lamps[i].X * dx + lamps[i].Y * dy - min) / span;
                            color = Rgb.FromHsv(along - cycles, 1, 1);
                            break;
                        }
                }
                if (alpha <= 0.004) continue;
                if (brightness < 1) color = color.Scale(brightness);
                var below = output[i];
                if (clip.Blend == ClipBlend.Add)
                    output[i] = new Rgb(Byte(below.R + color.R * alpha), Byte(below.G + color.G * alpha), Byte(below.B + color.B * alpha));
                else if (clip.Blend == ClipBlend.Multiply)
                    output[i] = new Rgb(Byte(below.R * (1 - alpha + alpha * color.R / 255.0)), Byte(below.G * (1 - alpha + alpha * color.G / 255.0)),
                                        Byte(below.B * (1 - alpha + alpha * color.B / 255.0)));
                else output[i] = alpha >= 0.996 ? color : Rgb.Lerp(below, color, alpha);
            }
        }
    }
}
