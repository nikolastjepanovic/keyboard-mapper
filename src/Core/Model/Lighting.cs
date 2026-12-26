using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using KeyboardMapper.Core.Json;

namespace KeyboardMapper.Core.Model
{
    public struct Rgb : IEquatable<Rgb>
    {
        public byte R, G, B;

        public Rgb(byte r, byte g, byte b) { R = r; G = g; B = b; }

        public static readonly Rgb Black = new Rgb(0, 0, 0);
        public static readonly Rgb White = new Rgb(255, 255, 255);

        public string ToHex() => "#" + R.ToString("X2") + G.ToString("X2") + B.ToString("X2");

        public static bool TryParse(string text, out Rgb color)
        {
            color = Black;
            if (string.IsNullOrWhiteSpace(text)) return false;
            text = text.Trim().TrimStart('#');
            if (text.Length == 3) text = string.Concat(text.Select(c => new string(c, 2)));
            int n;
            if (text.Length != 6 || !int.TryParse(text, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out n)) return false;
            color = new Rgb((byte)(n >> 16), (byte)(n >> 8), (byte)n);
            return true;
        }

        private static byte Clamp(double v) => (byte)(v <= 0 ? 0 : v >= 255 ? 255 : Math.Round(v));

        public Rgb Scale(double f) => new Rgb(Clamp(R * f), Clamp(G * f), Clamp(B * f));

        public static Rgb Lerp(Rgb a, Rgb b, double t)
        {
            t = t < 0 ? 0 : t > 1 ? 1 : t;
            return new Rgb(Clamp(a.R + (b.R - a.R) * t), Clamp(a.G + (b.G - a.G) * t), Clamp(a.B + (b.B - a.B) * t));
        }

        /// <summary>Hue in turns (0–1, wraps), saturation and value 0–1.</summary>
        public static Rgb FromHsv(double h, double s, double v)
        {
            h -= Math.Floor(h);
            double x = h * 6;
            int i = (int)Math.Floor(x) % 6;
            double f = x - Math.Floor(x), p = v * (1 - s), q = v * (1 - f * s), t = v * (1 - (1 - f) * s);
            double r, g, b;
            switch (i)
            {
                case 0: r = v; g = t; b = p; break;
                case 1: r = q; g = v; b = p; break;
                case 2: r = p; g = v; b = t; break;
                case 3: r = p; g = q; b = v; break;
                case 4: r = t; g = p; b = v; break;
                default: r = v; g = p; b = q; break;
            }
            return new Rgb(Clamp(r * 255), Clamp(g * 255), Clamp(b * 255));
        }

        public bool Equals(Rgb o) => R == o.R && G == o.G && B == o.B;
        public override bool Equals(object obj) => obj is Rgb && Equals((Rgb)obj);
        public override int GetHashCode() => R << 16 | G << 8 | B;
        public override string ToString() => ToHex();
    }

    /// <summary>The layer under everything else.</summary>
    public enum LightEffect
    {
        /// <summary>One colour.</summary>
        Static,
        /// <summary>Fades in and out, stepping through the palette.</summary>
        Breathing,
        /// <summary>The whole keyboard cycles through the rainbow.</summary>
        Spectrum,
        /// <summary>A rainbow travels across the keyboard.</summary>
        Wave,
        /// <summary>The palette spread across the keyboard, standing still.</summary>
        Gradient,
        /// <summary>The palette travels across the keyboard.</summary>
        Flow,
        /// <summary>Keys twinkle at random in the palette colours.</summary>
        Starlight,
        /// <summary>Dark; only your own key colours and the reaction to typing light up.</summary>
        Off
    }

    /// <summary>What happens on top when a key is pressed.</summary>
    public enum ReactiveMode
    {
        None,
        /// <summary>The pressed key flashes and fades.</summary>
        Key,
        /// <summary>A ring spreads out from the pressed key.</summary>
        Ripple
    }

    /// <summary>
    /// How one keyboard should be lit. Three layers that can be combined freely: a base effect, colours the user
    /// painted on single keys, and a reaction to typing.
    /// </summary>
    public sealed class LightingConfig
    {
        public const int MaxColors = 8;

        /// <summary>Off by default: the app does not touch the lights until the user asks.</summary>
        public bool Enabled { get; set; }
        public LightEffect Effect { get; set; } = LightEffect.Static;
        /// <summary>Palette for the base effect, 1 to <see cref="MaxColors"/> colours.</summary>
        public List<Rgb> Colors { get; set; } = new List<Rgb> { new Rgb(0x2F, 0x7B, 0xF5) };
        /// <summary>0–100.</summary>
        public int Brightness { get; set; } = 100;
        /// <summary>1–100.</summary>
        public int Speed { get; set; } = 50;
        /// <summary>Direction of travel for Wave, Gradient and Flow, in degrees (0 = left to right, 90 = top to bottom).</summary>
        public int Angle { get; set; }
        public ReactiveMode Reactive { get; set; } = ReactiveMode.None;
        public Rgb ReactiveColor { get; set; } = Rgb.White;
        /// <summary>Colours painted on single lamps (lamp index → colour). They win over the base effect.</summary>
        public Dictionary<int, Rgb> KeyColors { get; private set; } = new Dictionary<int, Rgb>();
        /// <summary>Brightness of single lamps in percent (lamp index → 0–99); lamps that are not listed shine fully. Applies to everything the lamp shows.</summary>
        public Dictionary<int, int> KeyBrightness { get; private set; } = new Dictionary<int, int>();
        /// <summary>Light shows the user built on a timeline.</summary>
        public List<LightSequence> Sequences { get; private set; } = new List<LightSequence>();
        /// <summary>When each sequence plays. Sequences run on top of the effect and of painted keys.</summary>
        public List<LightRule> Rules { get; private set; } = new List<LightRule>();

        public const int MaxSequences = 64, MaxRules = 64;

        public LightSequence FindSequence(string id) => id == null ? null : Sequences.FirstOrDefault(q => q.Id == id);

        public bool IsPristine => !Enabled && Effect == LightEffect.Static && Colors.Count == 1 && Colors[0].Equals(new Rgb(0x2F, 0x7B, 0xF5)) &&
                                  Brightness == 100 && Speed == 50 && Angle == 0 && Reactive == ReactiveMode.None && KeyColors.Count == 0 && KeyBrightness.Count == 0 && Sequences.Count == 0 && Rules.Count == 0;

        public LightingConfig Clone()
        {
            var c = (LightingConfig)MemberwiseClone();
            c.Colors = new List<Rgb>(Colors);
            c.KeyColors = new Dictionary<int, Rgb>(KeyColors);
            c.KeyBrightness = new Dictionary<int, int>(KeyBrightness);
            c.Sequences = Sequences.Select(q => q.Clone()).ToList();
            c.Rules = Rules.Select(r => r.Clone()).ToList();
            return c;
        }

        public JsonObject ToJson()
        {
            var o = new JsonObject();
            o["enabled"] = Enabled;
            o["effect"] = Effect.ToString().ToLowerInvariant();
            o["colors"] = Colors.Select(c => (object)c.ToHex()).ToList();
            o["brightness"] = (double)Brightness;
            o["speed"] = (double)Speed;
            o["angle"] = (double)Angle;
            o["reactive"] = Reactive.ToString().ToLowerInvariant();
            o["reactiveColor"] = ReactiveColor.ToHex();
            if (KeyColors.Count > 0)
            {
                var keys = new JsonObject();
                foreach (var p in KeyColors.OrderBy(p => p.Key)) keys[p.Key.ToString(CultureInfo.InvariantCulture)] = p.Value.ToHex();
                o["keyColors"] = keys;
            }
            if (KeyBrightness.Count > 0)
            {
                var dim = new JsonObject();
                foreach (var p in KeyBrightness.OrderBy(p => p.Key)) dim[p.Key.ToString(CultureInfo.InvariantCulture)] = (double)p.Value;
                o["keyBrightness"] = dim;
            }
            if (Sequences.Count > 0) o["sequences"] = Sequences.Select(q => (object)q.ToJson()).ToList();
            if (Rules.Count > 0) o["rules"] = Rules.Select(r => (object)r.ToJson()).ToList();
            return o;
        }

        public static LightingConfig FromJson(JsonObject o)
        {
            var c = new LightingConfig();
            if (o == null) return c;
            c.Enabled = o.GetBool("enabled", false);
            LightEffect effect;
            if (Enum.TryParse(o.GetString("effect", "static"), true, out effect) && Enum.IsDefined(typeof(LightEffect), effect)) c.Effect = effect;
            ReactiveMode reactive;
            if (Enum.TryParse(o.GetString("reactive", "none"), true, out reactive) && Enum.IsDefined(typeof(ReactiveMode), reactive)) c.Reactive = reactive;
            var colors = new List<Rgb>();
            foreach (var item in o.GetArray("colors") ?? new List<object>())
            {
                Rgb rgb;
                if (colors.Count < MaxColors && Rgb.TryParse(item as string, out rgb)) colors.Add(rgb);
            }
            if (colors.Count > 0) c.Colors = colors;
            c.Brightness = Math.Max(0, Math.Min(100, o.GetInt("brightness", 100)));
            c.Speed = Math.Max(1, Math.Min(100, o.GetInt("speed", 50)));
            c.Angle = ((o.GetInt("angle", 0) % 360) + 360) % 360;
            Rgb rc;
            if (Rgb.TryParse(o.GetString("reactiveColor"), out rc)) c.ReactiveColor = rc;
            var keys = o.GetObject("keyColors");
            if (keys != null)
                foreach (var p in keys)
                {
                    int index;
                    Rgb rgb;
                    if (int.TryParse(p.Key, NumberStyles.Integer, CultureInfo.InvariantCulture, out index) && index >= 0 && index < 4096 &&
                        Rgb.TryParse(p.Value as string, out rgb)) c.KeyColors[index] = rgb;
                }
            var dims = o.GetObject("keyBrightness");
            if (dims != null)
                foreach (var p in dims)
                {
                    int index;
                    if (int.TryParse(p.Key, NumberStyles.Integer, CultureInfo.InvariantCulture, out index) && index >= 0 && index < 4096 && p.Value is double)
                    {
                        int percent = (int)Math.Round(Math.Max(0, Math.Min(100, (double)p.Value)));
                        if (percent < 100) c.KeyBrightness[index] = percent;
                    }
                }
            foreach (var item in o.GetArray("sequences") ?? new List<object>())
                if (item is JsonObject && c.Sequences.Count < MaxSequences)
                {
                    var q = LightSequence.FromJson((JsonObject)item);
                    if (c.FindSequence(q.Id) != null) q.Id = LightSequence.NewId();
                    c.Sequences.Add(q);
                }
            foreach (var item in o.GetArray("rules") ?? new List<object>())
                if (item is JsonObject && c.Rules.Count < MaxRules) c.Rules.Add(LightRule.FromJson((JsonObject)item));
            return c;
        }
    }

    /// <summary>Where a lamp sits. X runs 0–1 across the keyboard; Y uses the same scale, so distances are true.</summary>
    public struct LampPoint
    {
        public double X, Y;
        public LampPoint(double x, double y) { X = x; Y = y; }
    }

    /// <summary>A key press the reactive layer still has to draw.</summary>
    public struct LampHit
    {
        public int Lamp;
        /// <summary>Seconds, on the same clock as the frame time.</summary>
        public double Time;
    }

    /// <summary>Turns a <see cref="LightingConfig"/> into one colour per lamp for a moment in time. Pure maths, no hardware.</summary>
    public static class LightingRenderer
    {
        public const double ReactiveSeconds = 0.6, RippleSeconds = 1.1;

        /// <summary>Seconds one full cycle takes at this speed setting (1 = slow, 100 = fast).</summary>
        public static double Period(int speed)
        {
            double s = Math.Max(1, Math.Min(100, speed)) / 100.0;
            return 12.0 * Math.Pow(0.5 / 12.0, s); // 12 s … 0.5 s, evenly on a log scale
        }

        public static bool IsAnimated(LightingConfig c) =>
            c.Effect == LightEffect.Breathing || c.Effect == LightEffect.Spectrum || c.Effect == LightEffect.Wave ||
            c.Effect == LightEffect.Flow || c.Effect == LightEffect.Starlight;

        private static Rgb Palette(List<Rgb> colors, double position, bool wrap)
        {
            int n = colors.Count;
            if (n == 0) return Rgb.Black;
            if (n == 1) return colors[0];
            if (wrap)
            {
                position -= Math.Floor(position);
                double x = position * n;
                int i = (int)Math.Floor(x) % n;
                return Rgb.Lerp(colors[i], colors[(i + 1) % n], x - Math.Floor(x));
            }
            position = position < 0 ? 0 : position > 1 ? 1 : position;
            double y = position * (n - 1);
            int j = Math.Min(n - 2, (int)Math.Floor(y));
            return Rgb.Lerp(colors[j], colors[j + 1], y - j);
        }

        private static uint Hash(uint a, uint b)
        {
            uint h = a * 0x9E3779B1u ^ (b + 0x7F4A7C15u) * 0x85EBCA6Bu;
            h ^= h >> 15; h *= 0x2C1B3C6Du; h ^= h >> 12; h *= 0x297A2D39u; h ^= h >> 15;
            return h;
        }

        public static void Render(LightingConfig c, IList<LampPoint> lamps, double time, IList<LampHit> hits, Rgb[] output) =>
            Render(c, lamps, time, hits, null, output);

        /// <summary>Layers, bottom to top: base effect, painted keys, running sequences, the reaction to typing; then brightness.</summary>
        public static void Render(LightingConfig c, IList<LampPoint> lamps, double time, IList<LampHit> hits, IList<SequencePlay> plays, Rgb[] output)
        {
            int count = Math.Min(lamps.Count, output.Length);
            double period = Period(c.Speed);
            double phase = time / period;
            double rad = c.Angle * Math.PI / 180.0, dx = Math.Cos(rad), dy = Math.Sin(rad);

            // Projection range, so Gradient spans exactly the keyboard whatever the angle.
            double min = double.MaxValue, max = double.MinValue;
            for (int i = 0; i < count; i++)
            {
                double p = lamps[i].X * dx + lamps[i].Y * dy;
                if (p < min) min = p;
                if (p > max) max = p;
            }
            double span = max - min;
            if (count == 0 || span < 1e-9) { span = 1; if (count == 0) min = 0; }

            var first = c.Colors.Count > 0 ? c.Colors[0] : Rgb.Black;
            for (int i = 0; i < count; i++)
            {
                double along = (lamps[i].X * dx + lamps[i].Y * dy - min) / span;
                Rgb color;
                switch (c.Effect)
                {
                    case LightEffect.Static: color = first; break;
                    case LightEffect.Breathing:
                        {
                            double breath = phase - Math.Floor(phase);
                            int n = Math.Max(1, c.Colors.Count);
                            var col = c.Colors.Count > 0 ? c.Colors[(int)(Math.Floor(phase) % n + n) % n] : Rgb.Black;
                            color = col.Scale(0.5 - 0.5 * Math.Cos(breath * 2 * Math.PI));
                            break;
                        }
                    case LightEffect.Spectrum: color = Rgb.FromHsv(phase, 1, 1); break;
                    case LightEffect.Wave: color = Rgb.FromHsv(along - phase, 1, 1); break;
                    case LightEffect.Gradient: color = Palette(c.Colors, along, false); break;
                    case LightEffect.Flow: color = Palette(c.Colors, along - phase, true); break;
                    case LightEffect.Starlight:
                        {
                            // Each lamp runs its own clock; in some of its cycles it lights up once.
                            double local = time / (period * 0.35) + (Hash((uint)i, 17) % 1000) / 1000.0;
                            uint cycle = (uint)(long)Math.Floor(local);
                            uint h = Hash((uint)i, cycle);
                            if (h % 100 < 22 && c.Colors.Count > 0)
                                color = c.Colors[(int)((h >> 8) % (uint)c.Colors.Count)].Scale(Math.Sin((local - Math.Floor(local)) * Math.PI));
                            else color = Rgb.Black;
                            break;
                        }
                    default: color = Rgb.Black; break;
                }

                Rgb own;
                if (c.KeyColors.TryGetValue(i, out own)) color = own;
                output[i] = color;
            }

            SequenceRenderer.Render(plays, lamps, time, output);

            if (c.Reactive != ReactiveMode.None && hits != null)
            {
                for (int h = 0; h < hits.Count; h++)
                {
                    double age = time - hits[h].Time;
                    int lamp = hits[h].Lamp;
                    if (age < 0 || lamp < 0 || lamp >= count) continue;
                    if (c.Reactive == ReactiveMode.Key)
                    {
                        if (age < ReactiveSeconds) output[lamp] = Rgb.Lerp(output[lamp], c.ReactiveColor, 1 - age / ReactiveSeconds);
                    }
                    else if (age < RippleSeconds)
                    {
                        double radius = age * 0.9, fade = 1 - age / RippleSeconds;
                        const double width = 0.05;
                        for (int i = 0; i < count; i++)
                        {
                            double ex = lamps[i].X - lamps[lamp].X, ey = lamps[i].Y - lamps[lamp].Y;
                            double d = (Math.Sqrt(ex * ex + ey * ey) - radius) / width;
                            double strength = Math.Exp(-d * d) * fade;
                            if (strength > 0.02) output[i] = Rgb.Lerp(output[i], c.ReactiveColor, strength);
                        }
                    }
                }
            }

            if (c.Brightness < 100 || c.KeyBrightness.Count > 0)
            {
                double f = Math.Max(0, Math.Min(100, c.Brightness)) / 100.0;
                for (int i = 0; i < count; i++)
                {
                    int own;
                    double g = c.KeyBrightness.TryGetValue(i, out own) ? f * Math.Max(0, Math.Min(100, own)) / 100.0 : f;
                    if (g < 1) output[i] = output[i].Scale(g);
                }
            }
        }
    }
}
