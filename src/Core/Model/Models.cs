using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using KeyboardMapper.Core.Json;

namespace KeyboardMapper.Core.Model
{
    public enum SignalKind
    {
        /// <summary>A keyboard key; Code is the virtual-key code (or <see cref="KeyNames.NumpadEnter"/>).</summary>
        Key,
        /// <summary>A raw HID report that is not keyboard input (media keys, vendor keys); Data is "PAGE:USAGE:HEXBYTES".</summary>
        Hid
    }

    /// <summary>What a physical key sends to Windows. This is the identity of a key: two keys that send the same signal cannot be told apart.</summary>
    public sealed class Signal : IEquatable<Signal>
    {
        public SignalKind Kind { get; }
        public int Code { get; }
        public string Data { get; }

        private Signal(SignalKind kind, int code, string data) { Kind = kind; Code = code; Data = data; }

        public static bool IsKeyCode(int code) => (code > 0 && code < 0xFF) || code == KeyNames.NumpadEnter;

        public static Signal Key(int code) => new Signal(SignalKind.Key, code, null);
        public static Signal Hid(int usagePage, int usage, byte[] report, int offset, int length)
        {
            var hex = new char[length * 2];
            const string digits = "0123456789ABCDEF";
            for (int i = 0; i < length; i++)
            {
                hex[i * 2] = digits[report[offset + i] >> 4];
                hex[i * 2 + 1] = digits[report[offset + i] & 15];
            }
            return new Signal(SignalKind.Hid, 0, usagePage.ToString("X4") + ":" + usage.ToString("X4") + ":" + new string(hex));
        }

        public static string KeyId(int code) => "key:" + code.ToString("X2");

        public string Id => Kind == SignalKind.Key ? KeyId(Code) : "hid:" + Data;

        public static Signal Parse(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            int colon = id.IndexOf(':');
            if (colon <= 0) return null;
            string kind = id.Substring(0, colon), rest = id.Substring(colon + 1);
            int n;
            switch (kind)
            {
                case "key": return int.TryParse(rest, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out n) && IsKeyCode(n) ? Key(n) : null;
                case "hid": return rest.Length > 10 && rest.Length < 400 ? new Signal(SignalKind.Hid, 0, rest.ToUpperInvariant()) : null;
                default: return null;
            }
        }

        /// <summary>Windows can stop this signal from reaching applications. Raw HID reports cannot be blocked without a driver.</summary>
        public bool CanBeBlocked => Kind != SignalKind.Hid;

        public string Describe()
        {
            if (Kind == SignalKind.Key) return KeyNames.Name(Code);
            var parts = Data.Split(':');
            var bytes = parts.Length == 3 ? SpaceBytes(parts[2]) : Data;
            string page = parts.Length == 3 && parts[0] == "000C" ? "Media / consumer control signal" : "Vendor-specific signal";
            return page + " " + bytes;
        }

        public static string ButtonName(int number)
        {
            switch (number)
            {
                case 1: return "Left click";
                case 2: return "Right click";
                case 3: return "Middle click";
                case 4: return "Mouse Back";
                case 5: return "Mouse Forward";
                default: return "Mouse button " + number;
            }
        }

        public static string WheelName(int direction)
        {
            switch (direction)
            {
                case 1: return "Scroll up";
                case 2: return "Scroll down";
                case 3: return "Scroll left";
                case 4: return "Scroll right";
                default: return "Scroll";
            }
        }

        private static string SpaceBytes(string hex)
        {
            var parts = new List<string>();
            for (int i = 0; i + 1 < hex.Length && parts.Count < 12; i += 2) parts.Add(hex.Substring(i, 2));
            return string.Join(" ", parts) + (hex.Length > 24 ? " …" : string.Empty);
        }

        public bool Equals(Signal other) => other != null && Id == other.Id;
        public override bool Equals(object obj) => Equals(obj as Signal);
        public override int GetHashCode() => Id.GetHashCode();
        public override string ToString() => Id;
    }

    public enum ActionKind
    {
        /// <summary>Leave the key alone.</summary>
        Default,
        /// <summary>Swallow the key: nothing happens.</summary>
        Disabled,
        MouseButton,
        /// <summary>A key or a shortcut (modifiers + key).</summary>
        Keys,
        Scroll,
        /// <summary>Types a piece of text.</summary>
        Text,
        /// <summary>Opens a program, file, folder or web address.</summary>
        Launch
    }

    /// <summary>What the user wants a key to do.</summary>
    public sealed class KeyAction
    {
        public const int MaxTextLength = 2000;

        public ActionKind Kind { get; set; }
        /// <summary>1–5 for <see cref="ActionKind.MouseButton"/>.</summary>
        public int Button { get; set; }
        public bool Ctrl { get; set; }
        public bool Shift { get; set; }
        public bool Alt { get; set; }
        public bool Win { get; set; }
        /// <summary>Virtual-key code; 0 means "modifiers only".</summary>
        public int Vk { get; set; }
        /// <summary>1–4, see <see cref="Signal.WheelName"/>.</summary>
        public int Scroll { get; set; }
        /// <summary>The text to type, or what to open.</summary>
        public string Text { get; set; }
        /// <summary>Optional command-line arguments for <see cref="ActionKind.Launch"/>.</summary>
        public string Arguments { get; set; }

        public static KeyAction None => new KeyAction { Kind = ActionKind.Default };

        public bool IsDefault => Kind == ActionKind.Default;

        public bool IsValid
        {
            get
            {
                switch (Kind)
                {
                    case ActionKind.MouseButton: return Button >= 1 && Button <= 5;
                    case ActionKind.Keys: return (Vk > 0 && Vk < 256) || (Vk == 0 && (Ctrl || Shift || Alt || Win));
                    case ActionKind.Scroll: return Scroll >= 1 && Scroll <= 4;
                    case ActionKind.Text: return !string.IsNullOrEmpty(Text) && Text.Length <= MaxTextLength;
                    case ActionKind.Launch: return !string.IsNullOrWhiteSpace(Text) && Text.Length <= MaxTextLength;
                    default: return true;
                }
            }
        }

        public string Describe()
        {
            switch (Kind)
            {
                case ActionKind.Disabled: return "Disabled (does nothing)";
                case ActionKind.MouseButton: return Signal.ButtonName(Button);
                case ActionKind.Scroll: return Signal.WheelName(Scroll);
                case ActionKind.Text: return "Types: " + Shorten(Text);
                case ActionKind.Launch: return "Opens: " + Shorten(Text);
                case ActionKind.Keys:
                    var parts = new List<string>();
                    if (Ctrl) parts.Add("Ctrl");
                    if (Shift) parts.Add("Shift");
                    if (Alt) parts.Add("Alt");
                    if (Win) parts.Add("Win");
                    if (Vk > 0) parts.Add(KeyNames.Name(Vk));
                    return string.Join(" + ", parts);
                default: return "Unchanged";
            }
        }

        private static string Shorten(string s)
        {
            s = (s ?? string.Empty).Replace("\r", string.Empty).Replace('\n', '↵');
            return s.Length > 40 ? s.Substring(0, 39) + "…" : s;
        }

        public KeyAction Clone() => (KeyAction)MemberwiseClone();

        public JsonObject ToJson()
        {
            var o = new JsonObject();
            o["kind"] = Kind.ToString().ToLowerInvariant();
            if (Kind == ActionKind.MouseButton) o["button"] = (double)Button;
            if (Kind == ActionKind.Scroll) o["scroll"] = (double)Scroll;
            if (Kind == ActionKind.Text || Kind == ActionKind.Launch) o["text"] = Text ?? string.Empty;
            if (Kind == ActionKind.Launch && !string.IsNullOrWhiteSpace(Arguments)) o["arguments"] = Arguments;
            if (Kind == ActionKind.Keys)
            {
                o["vk"] = (double)Vk;
                if (Ctrl) o["ctrl"] = true;
                if (Shift) o["shift"] = true;
                if (Alt) o["alt"] = true;
                if (Win) o["win"] = true;
            }
            return o;
        }

        public static KeyAction FromJson(JsonObject o)
        {
            if (o == null) return None;
            ActionKind kind;
            if (!Enum.TryParse(o.GetString("kind", "default"), true, out kind)) kind = ActionKind.Default;
            var a = new KeyAction
            {
                Kind = kind,
                Button = o.GetInt("button", 0),
                Scroll = o.GetInt("scroll", 0),
                Vk = o.GetInt("vk", 0),
                Ctrl = o.GetBool("ctrl", false),
                Shift = o.GetBool("shift", false),
                Alt = o.GetBool("alt", false),
                Win = o.GetBool("win", false),
                Text = o.GetString("text"),
                Arguments = o.GetString("arguments")
            };
            return a.IsValid ? a : None;
        }
    }

    /// <summary>One key of one keyboard: what it sends, what the user calls it and what it should do.</summary>
    public sealed class MappedKey
    {
        public Signal Signal { get; set; }
        /// <summary>User's own name; null means "use the signal description".</summary>
        public string Name { get; set; }
        public KeyAction Action { get; set; } = KeyAction.None;
        /// <summary>True when the key was found with "Find extra keys" (a media or vendor key that is not on the standard layout).</summary>
        public bool Learned { get; set; }

        public string DisplayName => string.IsNullOrWhiteSpace(Name) ? Signal.Describe() : Name;

        /// <summary>Nothing about this key differs from a key the app has never seen.</summary>
        public bool IsUntouched => !Learned && Action.IsDefault && string.IsNullOrWhiteSpace(Name);
    }

    /// <summary>Everything remembered about one keyboard model, keyed by <see cref="DeviceIdentity.Key"/>.</summary>
    public sealed class KeyboardProfile
    {
        public string DeviceKey { get; set; }
        /// <summary>Last known device name, so the profile is readable while the keyboard is unplugged.</summary>
        public string DeviceName { get; set; }
        /// <summary>Only keys the user changed, named or found; every other key is simply left alone.</summary>
        public List<MappedKey> Keys { get; } = new List<MappedKey>();
        public LightingConfig Lighting { get; set; } = new LightingConfig();

        public MappedKey Find(Signal s) => Keys.FirstOrDefault(b => b.Signal.Equals(s));

        public MappedKey GetOrAdd(Signal s)
        {
            var key = Find(s);
            if (key == null) Keys.Add(key = new MappedKey { Signal = s });
            return key;
        }

        /// <summary>Drops entries that no longer hold anything.</summary>
        public void Prune() => Keys.RemoveAll(k => k.IsUntouched);

        public int MappedCount => Keys.Count(b => !b.Action.IsDefault);

        public JsonObject ToJson()
        {
            var o = new JsonObject();
            o["device"] = DeviceKey;
            if (!string.IsNullOrEmpty(DeviceName)) o["name"] = DeviceName;
            var list = new List<object>();
            foreach (var b in Keys)
            {
                if (b.IsUntouched) continue;
                var bo = new JsonObject();
                bo["signal"] = b.Signal.Id;
                if (!string.IsNullOrWhiteSpace(b.Name)) bo["name"] = b.Name;
                if (b.Learned) bo["learned"] = true;
                if (!b.Action.IsDefault) bo["action"] = b.Action.ToJson();
                list.Add(bo);
            }
            o["keys"] = list;
            if (!Lighting.IsPristine) o["lighting"] = Lighting.ToJson();
            return o;
        }

        public static KeyboardProfile FromJson(JsonObject o)
        {
            var key = o?.GetString("device");
            if (string.IsNullOrWhiteSpace(key)) return null;
            var p = new KeyboardProfile { DeviceKey = key, DeviceName = o.GetString("name") };
            foreach (var item in o.GetArray("keys") ?? new List<object>())
            {
                var bo = item as JsonObject;
                var signal = Signal.Parse(bo?.GetString("signal"));
                if (signal == null || p.Find(signal) != null) continue;
                p.Keys.Add(new MappedKey
                {
                    Signal = signal,
                    Name = bo.GetString("name"),
                    Learned = bo.GetBool("learned", false),
                    Action = KeyAction.FromJson(bo.GetObject("action"))
                });
            }
            p.Lighting = LightingConfig.FromJson(o.GetObject("lighting"));
            return p;
        }
    }
}
