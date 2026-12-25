using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using MouseDetector.Core.Json;

namespace MouseDetector.Core.Model
{
    public enum SignalKind
    {
        /// <summary>One of the five buttons Windows knows: 1 left, 2 right, 3 middle, 4 back, 5 forward.</summary>
        MouseButton,
        /// <summary>1 up, 2 down, 3 tilt left, 4 tilt right.</summary>
        Wheel,
        /// <summary>The button sends a keyboard key; Code is the virtual-key code.</summary>
        Key,
        /// <summary>The button sends a raw HID report that is neither mouse nor keyboard input; Data is "PAGE:USAGE:HEXBYTES".</summary>
        Hid
    }

    /// <summary>What a physical button sends to Windows. This is the identity of a button: two buttons that send the same signal cannot be told apart.</summary>
    public sealed class Signal : IEquatable<Signal>
    {
        public SignalKind Kind { get; }
        public int Code { get; }
        public string Data { get; }

        private Signal(SignalKind kind, int code, string data) { Kind = kind; Code = code; Data = data; }

        public static Signal Button(int number) => new Signal(SignalKind.MouseButton, number, null);
        public static Signal Wheel(int direction) => new Signal(SignalKind.Wheel, direction, null);
        public static Signal Key(int vk) => new Signal(SignalKind.Key, vk, null);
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

        public string Id
        {
            get
            {
                switch (Kind)
                {
                    case SignalKind.MouseButton: return "mouse:" + Code;
                    case SignalKind.Wheel: return "wheel:" + Code;
                    case SignalKind.Key: return "key:" + Code.ToString("X2");
                    default: return "hid:" + Data;
                }
            }
        }

        public static Signal Parse(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            int colon = id.IndexOf(':');
            if (colon <= 0) return null;
            string kind = id.Substring(0, colon), rest = id.Substring(colon + 1);
            int n;
            switch (kind)
            {
                case "mouse": return int.TryParse(rest, out n) && n >= 1 && n <= 5 ? Button(n) : null;
                case "wheel": return int.TryParse(rest, out n) && n >= 1 && n <= 4 ? Wheel(n) : null;
                case "key": return int.TryParse(rest, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out n) && n > 0 && n < 256 ? Key(n) : null;
                case "hid": return rest.Length > 10 && rest.Length < 400 ? new Signal(SignalKind.Hid, 0, rest.ToUpperInvariant()) : null;
                default: return null;
            }
        }

        /// <summary>True for signals without a release event.</summary>
        public bool IsMomentary => Kind == SignalKind.Wheel;

        /// <summary>Windows can stop this signal from reaching applications. Raw HID reports cannot be blocked without a driver.</summary>
        public bool CanBeBlocked => Kind != SignalKind.Hid;

        public string Describe()
        {
            switch (Kind)
            {
                case SignalKind.MouseButton: return ButtonName(Code);
                case SignalKind.Wheel: return WheelName(Code);
                case SignalKind.Key: return "Keyboard key " + KeyNames.Name(Code);
                default:
                    var parts = Data.Split(':');
                    var bytes = parts.Length == 3 ? SpaceBytes(parts[2]) : Data;
                    string page = parts.Length == 3 && parts[0] == "000C" ? "Media / consumer control signal" : "Vendor-specific signal";
                    return page + " " + bytes;
            }
        }

        public static string ButtonName(int number)
        {
            switch (number)
            {
                case 1: return "Left button";
                case 2: return "Right button";
                case 3: return "Middle button (wheel click)";
                case 4: return "Back (side button 1)";
                case 5: return "Forward (side button 2)";
                default: return "Button " + number;
            }
        }

        public static string WheelName(int direction)
        {
            switch (direction)
            {
                case 1: return "Wheel up";
                case 2: return "Wheel down";
                case 3: return "Wheel tilt left";
                case 4: return "Wheel tilt right";
                default: return "Wheel";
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
        /// <summary>Leave the button alone.</summary>
        Default,
        /// <summary>Swallow the button: nothing happens.</summary>
        Disabled,
        MouseButton,
        /// <summary>A key or a shortcut (modifiers + key).</summary>
        Keys,
        Scroll
    }

    /// <summary>What the user wants a button to do.</summary>
    public sealed class ButtonAction
    {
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

        public static ButtonAction None => new ButtonAction { Kind = ActionKind.Default };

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
                case ActionKind.Keys:
                    var parts = new List<string>();
                    if (Ctrl) parts.Add("Ctrl");
                    if (Shift) parts.Add("Shift");
                    if (Alt) parts.Add("Alt");
                    if (Win) parts.Add("Win");
                    if (Vk > 0) parts.Add(KeyNames.Name(Vk));
                    return "Keys: " + string.Join(" + ", parts);
                default: return "Unchanged";
            }
        }

        public ButtonAction Clone() => (ButtonAction)MemberwiseClone();

        public JsonObject ToJson()
        {
            var o = new JsonObject();
            o["kind"] = Kind.ToString().ToLowerInvariant();
            if (Kind == ActionKind.MouseButton) o["button"] = (double)Button;
            if (Kind == ActionKind.Scroll) o["scroll"] = (double)Scroll;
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

        public static ButtonAction FromJson(JsonObject o)
        {
            if (o == null) return None;
            ActionKind kind;
            if (!Enum.TryParse(o.GetString("kind", "default"), true, out kind)) kind = ActionKind.Default;
            var a = new ButtonAction
            {
                Kind = kind,
                Button = o.GetInt("button", 0),
                Scroll = o.GetInt("scroll", 0),
                Vk = o.GetInt("vk", 0),
                Ctrl = o.GetBool("ctrl", false),
                Shift = o.GetBool("shift", false),
                Alt = o.GetBool("alt", false),
                Win = o.GetBool("win", false)
            };
            return a.IsValid ? a : None;
        }
    }

    /// <summary>One button of one mouse: what it sends, what the user calls it and what it should do.</summary>
    public sealed class MappedButton
    {
        public Signal Signal { get; set; }
        /// <summary>User's own name; null means "use the signal description".</summary>
        public string Name { get; set; }
        public ButtonAction Action { get; set; } = ButtonAction.None;
        /// <summary>True when the button was found with "Map mouse" rather than being one of the standard ones.</summary>
        public bool Learned { get; set; }

        public string DisplayName => string.IsNullOrWhiteSpace(Name) ? Signal.Describe() : Name;
    }

    /// <summary>Everything remembered about one mouse model, keyed by <see cref="DeviceIdentity.Key"/>.</summary>
    public sealed class MouseProfile
    {
        public string DeviceKey { get; set; }
        /// <summary>Last known device name, so the profile is readable while the mouse is unplugged.</summary>
        public string DeviceName { get; set; }
        public List<MappedButton> Buttons { get; } = new List<MappedButton>();

        public MappedButton Find(Signal s) => Buttons.FirstOrDefault(b => b.Signal.Equals(s));

        public int MappedCount => Buttons.Count(b => !b.Action.IsDefault);

        /// <summary>Adds the buttons every mouse of this size has. Existing entries are kept.</summary>
        public void EnsureStandardButtons(int buttonCount, bool horizontalWheel)
        {
            int count = Math.Max(3, Math.Min(5, buttonCount <= 0 ? 5 : buttonCount));
            var wanted = new List<Signal>();
            for (int i = 1; i <= count; i++) wanted.Add(Signal.Button(i));
            wanted.Add(Signal.Wheel(1));
            wanted.Add(Signal.Wheel(2));
            if (horizontalWheel)
            {
                wanted.Add(Signal.Wheel(3));
                wanted.Add(Signal.Wheel(4));
            }
            int insertAt = 0;
            foreach (var s in wanted)
            {
                var existing = Find(s);
                if (existing == null)
                {
                    existing = new MappedButton { Signal = s };
                    Buttons.Insert(Math.Min(insertAt, Buttons.Count), existing);
                }
                insertAt = Buttons.IndexOf(existing) + 1;
            }
        }

        public JsonObject ToJson()
        {
            var o = new JsonObject();
            o["device"] = DeviceKey;
            if (!string.IsNullOrEmpty(DeviceName)) o["name"] = DeviceName;
            var list = new List<object>();
            foreach (var b in Buttons)
            {
                // Untouched standard buttons are recreated on load; no need to store them.
                if (!b.Learned && b.Action.IsDefault && string.IsNullOrWhiteSpace(b.Name)) continue;
                var bo = new JsonObject();
                bo["signal"] = b.Signal.Id;
                if (!string.IsNullOrWhiteSpace(b.Name)) bo["name"] = b.Name;
                if (b.Learned) bo["learned"] = true;
                if (!b.Action.IsDefault) bo["action"] = b.Action.ToJson();
                list.Add(bo);
            }
            o["buttons"] = list;
            return o;
        }

        public static MouseProfile FromJson(JsonObject o)
        {
            var key = o?.GetString("device");
            if (string.IsNullOrWhiteSpace(key)) return null;
            var p = new MouseProfile { DeviceKey = key, DeviceName = o.GetString("name") };
            foreach (var item in o.GetArray("buttons") ?? new List<object>())
            {
                var bo = item as JsonObject;
                var signal = Signal.Parse(bo?.GetString("signal"));
                if (signal == null || p.Find(signal) != null) continue;
                p.Buttons.Add(new MappedButton
                {
                    Signal = signal,
                    Name = bo.GetString("name"),
                    Learned = bo.GetBool("learned", false),
                    Action = ButtonAction.FromJson(bo.GetObject("action"))
                });
            }
            return p;
        }
    }
}
