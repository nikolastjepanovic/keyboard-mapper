using System.Collections.Generic;
using System.Linq;

namespace KeyboardMapper.Core.Model
{
    /// <summary>Readable names for Windows virtual-key codes.</summary>
    public static class KeyNames
    {
        public const int VkShift = 0x10, VkControl = 0x11, VkMenu = 0x12;
        public const int VkLShift = 0xA0, VkRShift = 0xA1, VkLControl = 0xA2, VkRControl = 0xA3, VkLMenu = 0xA4, VkRMenu = 0xA5;
        public const int VkLWin = 0x5B, VkRWin = 0x5C;
        /// <summary>The Enter key of the number pad. Windows gives it the same code as the main Enter; this app tells them apart.</summary>
        public const int NumpadEnter = 0x10D;

        private static readonly Dictionary<int, string> Named = new Dictionary<int, string>
        {
            { 0x08, "Backspace" }, { 0x09, "Tab" }, { 0x0C, "Clear" }, { 0x0D, "Enter" }, { 0x13, "Pause" }, { 0x14, "Caps Lock" },
            { 0x1B, "Esc" }, { 0x20, "Space" }, { 0x21, "Page Up" }, { 0x22, "Page Down" }, { 0x23, "End" }, { 0x24, "Home" },
            { 0x25, "Left arrow" }, { 0x26, "Up arrow" }, { 0x27, "Right arrow" }, { 0x28, "Down arrow" },
            { 0x2C, "Print Screen" }, { 0x2D, "Insert" }, { 0x2E, "Delete" },
            { 0x5B, "Left Win" }, { 0x5C, "Right Win" }, { 0x5D, "Menu" }, { 0x5F, "Sleep" },
            { 0x6A, "Numpad *" }, { 0x6B, "Numpad +" }, { 0x6D, "Numpad -" }, { 0x6E, "Numpad ." }, { 0x6F, "Numpad /" },
            { 0x90, "Num Lock" }, { 0x91, "Scroll Lock" },
            { 0x10, "Shift" }, { 0x11, "Ctrl" }, { 0x12, "Alt" },
            { 0xA0, "Left Shift" }, { 0xA1, "Right Shift" }, { 0xA2, "Left Ctrl" }, { 0xA3, "Right Ctrl" }, { 0xA4, "Left Alt" }, { 0xA5, "Right Alt" },
            { 0xA6, "Browser Back" }, { 0xA7, "Browser Forward" }, { 0xA8, "Browser Refresh" }, { 0xA9, "Browser Stop" },
            { 0xAA, "Browser Search" }, { 0xAB, "Browser Favourites" }, { 0xAC, "Browser Home" },
            { 0xAD, "Volume Mute" }, { 0xAE, "Volume Down" }, { 0xAF, "Volume Up" },
            { 0xB0, "Next Track" }, { 0xB1, "Previous Track" }, { 0xB2, "Stop Media" }, { 0xB3, "Play / Pause" },
            { 0xB4, "Mail" }, { 0xB5, "Media Select" }, { 0xB6, "App 1" }, { 0xB7, "App 2" },
            { 0xBA, ";" }, { 0xBB, "=" }, { 0xBC, "," }, { 0xBD, "-" }, { 0xBE, "." }, { 0xBF, "/" }, { 0xC0, "`" },
            { 0xDB, "[" }, { 0xDC, "\\" }, { 0xDD, "]" }, { 0xDE, "'" }, { 0xE2, "< >" }
        };

        public static string Name(int vk)
        {
            if (vk == NumpadEnter) return "Numpad Enter";
            if (vk >= 0x30 && vk <= 0x39) return ((char)vk).ToString();
            if (vk >= 0x41 && vk <= 0x5A) return ((char)vk).ToString();
            if (vk >= 0x60 && vk <= 0x69) return "Numpad " + (vk - 0x60);
            if (vk >= 0x70 && vk <= 0x87) return "F" + (vk - 0x6F);
            string name;
            return Named.TryGetValue(vk, out name) ? name : "Key 0x" + vk.ToString("X2");
        }

        public static bool IsModifier(int vk) =>
            vk == VkShift || vk == VkControl || vk == VkMenu || (vk >= VkLShift && vk <= VkRMenu) || vk == VkLWin || vk == VkRWin;

        /// <summary>Keys that need the "extended" flag when they are sent.</summary>
        public static bool IsExtended(int vk) =>
            (vk >= 0x21 && vk <= 0x28) || vk == 0x2C || vk == 0x2D || vk == 0x2E || vk == VkLWin || vk == VkRWin || vk == 0x5D ||
            vk == 0x6F || vk == 0x90 || vk == VkRControl || vk == VkRMenu || (vk >= 0xA6 && vk <= 0xB7);

        /// <summary>Keys offered in the "special key" list: things most keyboards cannot type, useful as targets for keys you do not need.</summary>
        public static IEnumerable<KeyValuePair<int, string>> SpecialKeys()
        {
            int[] order =
            {
                0xAF, 0xAE, 0xAD, 0xB3, 0xB0, 0xB1, 0xB2, 0xA6, 0xA7, 0xA8, 0xAC,
                0x0D, 0x1B, 0x20, 0x09, 0x08, 0x2E, 0x2D, 0x24, 0x23, 0x21, 0x22, 0x26, 0x28, 0x25, 0x27, 0x2C, 0x5B, 0x5D
            };
            foreach (var vk in order) yield return new KeyValuePair<int, string>(vk, Name(vk));
            foreach (var vk in Enumerable.Range(0x70, 24)) yield return new KeyValuePair<int, string>(vk, Name(vk));
        }
    }
}
