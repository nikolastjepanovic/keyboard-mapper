using System.Collections.Generic;

namespace KeyboardMapper.Core.Model
{
    /// <summary>One physical key position of a standard keyboard, identified by its HID keyboard usage (page 0x07).</summary>
    public sealed class PhysicalKey
    {
        /// <summary>HID Keyboard/Keypad usage, the id keyboards themselves use (also for their lamps).</summary>
        public int Usage { get; internal set; }
        /// <summary>PC scan code (set 1).</summary>
        public int Scan { get; internal set; }
        /// <summary>The key code when it is the same on every layout; 0 for letter and symbol keys, whose code depends on the Windows layout.</summary>
        public int FixedCode { get; internal set; }
        /// <summary>Label on a US keyboard, used when Windows cannot name the key.</summary>
        public string Label { get; internal set; }
    }

    /// <summary>One key in the picture of the keyboard.</summary>
    public struct LayoutKey
    {
        /// <summary>HID usage; 0 for an empty gap.</summary>
        public int Usage;
        /// <summary>Width in key units.</summary>
        public double Width;
        public LayoutKey(int usage, double width) { Usage = usage; Width = width; }
    }

    /// <summary>The standard keys and how they are laid out on a full-size keyboard.</summary>
    public static class KeyCatalog
    {
        private static readonly Dictionary<int, PhysicalKey> ByUsageMap = new Dictionary<int, PhysicalKey>();

        private static void Add(int usage, int scan, int code, string label) =>
            ByUsageMap[usage] = new PhysicalKey { Usage = usage, Scan = scan, FixedCode = code, Label = label };

        static KeyCatalog()
        {
            // Letters: usage 0x04 (A) … 0x1D (Z)
            int[] letterScans = { 0x1E, 0x30, 0x2E, 0x20, 0x12, 0x21, 0x22, 0x23, 0x17, 0x24, 0x25, 0x26, 0x32, 0x31, 0x18, 0x19, 0x10, 0x13, 0x1F, 0x14, 0x16, 0x2F, 0x11, 0x2D, 0x15, 0x2C };
            for (int i = 0; i < 26; i++) Add(0x04 + i, letterScans[i], 0, ((char)('A' + i)).ToString());
            // Digits 1…9, 0
            for (int i = 0; i < 10; i++) Add(0x1E + i, 0x02 + i, 0, ((i + 1) % 10).ToString());
            Add(0x28, 0x1C, 0x0D, "Enter"); Add(0x29, 0x01, 0x1B, "Esc"); Add(0x2A, 0x0E, 0x08, "Backspace"); Add(0x2B, 0x0F, 0x09, "Tab");
            Add(0x2C, 0x39, 0x20, "Space"); Add(0x2D, 0x0C, 0, "-"); Add(0x2E, 0x0D, 0, "="); Add(0x2F, 0x1A, 0, "["); Add(0x30, 0x1B, 0, "]");
            Add(0x31, 0x2B, 0, "\\"); Add(0x33, 0x27, 0, ";"); Add(0x34, 0x28, 0, "'"); Add(0x35, 0x29, 0, "`"); Add(0x36, 0x33, 0, ",");
            Add(0x37, 0x34, 0, "."); Add(0x38, 0x35, 0, "/"); Add(0x39, 0x3A, 0x14, "Caps");
            for (int i = 0; i < 10; i++) Add(0x3A + i, 0x3B + i, 0x70 + i, "F" + (i + 1));
            Add(0x44, 0x57, 0x7A, "F11"); Add(0x45, 0x58, 0x7B, "F12");
            Add(0x46, 0xE037, 0x2C, "PrtSc"); Add(0x47, 0x46, 0x91, "ScrLk"); Add(0x48, 0x45, 0x13, "Pause");
            Add(0x49, 0xE052, 0x2D, "Ins"); Add(0x4A, 0xE047, 0x24, "Home"); Add(0x4B, 0xE049, 0x21, "PgUp");
            Add(0x4C, 0xE053, 0x2E, "Del"); Add(0x4D, 0xE04F, 0x23, "End"); Add(0x4E, 0xE051, 0x22, "PgDn");
            Add(0x4F, 0xE04D, 0x27, "→"); Add(0x50, 0xE04B, 0x25, "←"); Add(0x51, 0xE050, 0x28, "↓"); Add(0x52, 0xE048, 0x26, "↑");
            Add(0x53, 0x45, 0x90, "Num"); Add(0x54, 0xE035, 0x6F, "/"); Add(0x55, 0x37, 0x6A, "*"); Add(0x56, 0x4A, 0x6D, "-"); Add(0x57, 0x4E, 0x6B, "+");
            Add(0x58, 0xE01C, KeyNames.NumpadEnter, "Enter");
            int[] padScans = { 0x4F, 0x50, 0x51, 0x4B, 0x4C, 0x4D, 0x47, 0x48, 0x49 };
            for (int i = 0; i < 9; i++) Add(0x59 + i, padScans[i], 0x61 + i, (i + 1).ToString());
            Add(0x62, 0x52, 0x60, "0"); Add(0x63, 0x53, 0x6E, "."); Add(0x64, 0x56, 0, "<"); Add(0x65, 0xE05D, 0x5D, "Menu");
            Add(0xE0, 0x1D, 0xA2, "Ctrl"); Add(0xE1, 0x2A, 0xA0, "Shift"); Add(0xE2, 0x38, 0xA4, "Alt"); Add(0xE3, 0xE05B, 0x5B, "Win");
            Add(0xE4, 0xE01D, 0xA3, "Ctrl"); Add(0xE5, 0x36, 0xA1, "Shift"); Add(0xE6, 0xE038, 0xA5, "Alt"); Add(0xE7, 0xE05C, 0x5C, "Win");
        }

        public static PhysicalKey ByUsage(int usage)
        {
            PhysicalKey key;
            return ByUsageMap.TryGetValue(usage, out key) ? key : null;
        }

        public static IEnumerable<PhysicalKey> All => ByUsageMap.Values;

        private static LayoutKey K(int usage, double width = 1) => new LayoutKey(usage, width);
        private static LayoutKey Gap(double width) => new LayoutKey(0, width);

        /// <summary>Rows of a full-size keyboard, top to bottom. Every row is 22.5 units wide.</summary>
        public static readonly LayoutKey[][] FullSize =
        {
            new[] { K(0x29), Gap(1), K(0x3A), K(0x3B), K(0x3C), K(0x3D), Gap(0.5), K(0x3E), K(0x3F), K(0x40), K(0x41), Gap(0.5), K(0x42), K(0x43), K(0x44), K(0x45),
                    Gap(0.25), K(0x46), K(0x47), K(0x48), Gap(4.25) },
            new[] { K(0x35), K(0x1E), K(0x1F), K(0x20), K(0x21), K(0x22), K(0x23), K(0x24), K(0x25), K(0x26), K(0x27), K(0x2D), K(0x2E), K(0x2A, 2),
                    Gap(0.25), K(0x49), K(0x4A), K(0x4B), Gap(0.25), K(0x53), K(0x54), K(0x55), K(0x56) },
            new[] { K(0x2B, 1.5), K(0x14), K(0x1A), K(0x08), K(0x15), K(0x17), K(0x1C), K(0x18), K(0x0C), K(0x12), K(0x13), K(0x2F), K(0x30), K(0x31, 1.5),
                    Gap(0.25), K(0x4C), K(0x4D), K(0x4E), Gap(0.25), K(0x5F), K(0x60), K(0x61), K(0x57) },
            new[] { K(0x39, 1.75), K(0x04), K(0x16), K(0x07), K(0x09), K(0x0A), K(0x0B), K(0x0D), K(0x0E), K(0x0F), K(0x33), K(0x34), K(0x28, 2.25),
                    Gap(3.5), K(0x5C), K(0x5D), K(0x5E), Gap(1) },
            new[] { K(0xE1, 1.25), K(0x64), K(0x1D), K(0x1B), K(0x06), K(0x19), K(0x05), K(0x11), K(0x10), K(0x36), K(0x37), K(0x38), K(0xE5, 2.75),
                    Gap(1.25), K(0x52), Gap(1.25), K(0x59), K(0x5A), K(0x5B), K(0x58) },
            new[] { K(0xE0, 1.25), K(0xE3, 1.25), K(0xE2, 1.25), K(0x2C, 6.25), K(0xE6, 1.25), K(0xE7, 1.25), K(0x65, 1.25), K(0xE4, 1.25),
                    Gap(0.25), K(0x50), K(0x51), K(0x4F), Gap(0.25), K(0x62, 2), K(0x63), Gap(1) }
        };
    }
}
