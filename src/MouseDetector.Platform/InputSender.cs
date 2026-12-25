using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using MouseDetector.Core.Model;

namespace MouseDetector.Platform
{
    /// <summary>Sends synthetic mouse and keyboard input. Everything is tagged so the hooks recognise and ignore it.</summary>
    internal static class InputSender
    {
        /// <summary>"MDET": marks input created by this app.</summary>
        public static readonly UIntPtr Tag = (UIntPtr)0x4D444554u;

        private static readonly int InputSize = Marshal.SizeOf(typeof(NativeMethods.INPUT));

        public static void Mouse(uint flags, uint data)
        {
            var input = new NativeMethods.INPUT { type = NativeMethods.INPUT_MOUSE };
            input.u.mi = new NativeMethods.MOUSEINPUT { dwFlags = flags, mouseData = data, dwExtraInfo = Tag };
            NativeMethods.SendInput(1, new[] { input }, InputSize);
        }

        public static void MouseButton(int number, bool down)
        {
            switch (number)
            {
                case 1: Mouse(down ? NativeMethods.MOUSEEVENTF_LEFTDOWN : NativeMethods.MOUSEEVENTF_LEFTUP, 0); break;
                case 2: Mouse(down ? NativeMethods.MOUSEEVENTF_RIGHTDOWN : NativeMethods.MOUSEEVENTF_RIGHTUP, 0); break;
                case 3: Mouse(down ? NativeMethods.MOUSEEVENTF_MIDDLEDOWN : NativeMethods.MOUSEEVENTF_MIDDLEUP, 0); break;
                case 4: Mouse(down ? NativeMethods.MOUSEEVENTF_XDOWN : NativeMethods.MOUSEEVENTF_XUP, 1); break;
                case 5: Mouse(down ? NativeMethods.MOUSEEVENTF_XDOWN : NativeMethods.MOUSEEVENTF_XUP, 2); break;
            }
        }

        public static void Scroll(int direction)
        {
            switch (direction)
            {
                case 1: Mouse(NativeMethods.MOUSEEVENTF_WHEEL, 120); break;
                case 2: Mouse(NativeMethods.MOUSEEVENTF_WHEEL, unchecked((uint)-120)); break;
                case 3: Mouse(NativeMethods.MOUSEEVENTF_HWHEEL, unchecked((uint)-120)); break;
                case 4: Mouse(NativeMethods.MOUSEEVENTF_HWHEEL, 120); break;
            }
        }

        public static void Key(int vk, bool down) => Key(vk, (ushort)NativeMethods.MapVirtualKey((uint)vk, 0), KeyNames.IsExtended(vk), down);

        public static void Key(int vk, ushort scan, bool extended, bool down)
        {
            var input = new NativeMethods.INPUT { type = NativeMethods.INPUT_KEYBOARD };
            input.u.ki = new NativeMethods.KEYBDINPUT
            {
                wVk = (ushort)vk,
                wScan = scan,
                dwFlags = (down ? 0 : NativeMethods.KEYEVENTF_KEYUP) | (extended ? NativeMethods.KEYEVENTF_EXTENDEDKEY : 0),
                dwExtraInfo = Tag
            };
            NativeMethods.SendInput(1, new[] { input }, InputSize);
        }

        private static IEnumerable<int> Modifiers(ButtonAction a)
        {
            if (a.Ctrl) yield return KeyNames.VkLControl;
            if (a.Shift) yield return KeyNames.VkLShift;
            if (a.Alt) yield return KeyNames.VkLMenu;
            if (a.Win) yield return KeyNames.VkLWin;
        }

        /// <summary>The button went down.</summary>
        public static void Press(ButtonAction a)
        {
            switch (a.Kind)
            {
                case ActionKind.MouseButton: MouseButton(a.Button, true); break;
                case ActionKind.Scroll: Scroll(a.Scroll); break;
                case ActionKind.Keys:
                    foreach (var m in Modifiers(a)) Key(m, true);
                    if (a.Vk > 0) Key(a.Vk, true);
                    break;
            }
        }

        /// <summary>The button is still held and Windows repeats it (keyboard-style buttons only).</summary>
        public static void Repeat(ButtonAction a)
        {
            if (a.Kind == ActionKind.Keys && a.Vk > 0) Key(a.Vk, true);
            else if (a.Kind == ActionKind.Scroll) Scroll(a.Scroll);
        }

        /// <summary>The button was released.</summary>
        public static void Release(ButtonAction a)
        {
            switch (a.Kind)
            {
                case ActionKind.MouseButton: MouseButton(a.Button, false); break;
                case ActionKind.Keys:
                    if (a.Vk > 0) Key(a.Vk, false);
                    var mods = new List<int>(Modifiers(a));
                    for (int i = mods.Count - 1; i >= 0; i--) Key(mods[i], false);
                    break;
            }
        }

        public static void Tap(ButtonAction a)
        {
            Press(a);
            Release(a);
        }
    }
}
