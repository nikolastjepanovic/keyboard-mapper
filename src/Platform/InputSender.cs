using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using KeyboardMapper.Core.Model;

namespace KeyboardMapper.Platform
{
    /// <summary>Sends synthetic mouse and keyboard input. Everything is tagged so the hooks recognise and ignore it.</summary>
    internal static class InputSender
    {
        /// <summary>"KMAP": marks input created by this app.</summary>
        public static readonly UIntPtr Tag = (UIntPtr)0x4B4D4150u;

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

        private static IEnumerable<int> Modifiers(KeyAction a)
        {
            if (a.Ctrl) yield return KeyNames.VkLControl;
            if (a.Shift) yield return KeyNames.VkLShift;
            if (a.Alt) yield return KeyNames.VkLMenu;
            if (a.Win) yield return KeyNames.VkLWin;
        }

        /// <summary>Types text as Unicode characters, independent of the keyboard layout.</summary>
        public static void Text(string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            var inputs = new List<NativeMethods.INPUT>(text.Length * 2);
            foreach (char raw in text)
            {
                if (raw == '\r') continue;
                if (raw == '\n' || raw == '\t')
                {
                    // Enter and Tab as real keys, so they work in forms and chats.
                    int vk = raw == '\n' ? 0x0D : 0x09;
                    foreach (bool down in new[] { true, false })
                    {
                        var key = new NativeMethods.INPUT { type = NativeMethods.INPUT_KEYBOARD };
                        key.u.ki = new NativeMethods.KEYBDINPUT
                        {
                            wVk = (ushort)vk, wScan = (ushort)NativeMethods.MapVirtualKey((uint)vk, 0),
                            dwFlags = down ? 0 : NativeMethods.KEYEVENTF_KEYUP, dwExtraInfo = Tag
                        };
                        inputs.Add(key);
                    }
                    continue;
                }
                foreach (bool down in new[] { true, false })
                {
                    var input = new NativeMethods.INPUT { type = NativeMethods.INPUT_KEYBOARD };
                    input.u.ki = new NativeMethods.KEYBDINPUT
                    {
                        wScan = raw, dwFlags = NativeMethods.KEYEVENTF_UNICODE | (down ? 0 : NativeMethods.KEYEVENTF_KEYUP), dwExtraInfo = Tag
                    };
                    inputs.Add(input);
                }
            }
            if (inputs.Count > 0) NativeMethods.SendInput((uint)inputs.Count, inputs.ToArray(), InputSize);
        }

        /// <summary>Opens a program, file, folder or web address without blocking input.</summary>
        public static void Launch(KeyAction a)
        {
            string target = a.Text, arguments = a.Arguments;
            System.Threading.ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    var info = new System.Diagnostics.ProcessStartInfo(Environment.ExpandEnvironmentVariables(target ?? string.Empty)) { UseShellExecute = true };
                    if (!string.IsNullOrWhiteSpace(arguments)) info.Arguments = arguments;
                    using (System.Diagnostics.Process.Start(info)) { }
                }
                catch (Exception ex) { KeyboardMapper.Core.Storage.Log.Write("Could not open what a key is mapped to: " + ex.Message); }
            });
        }

        /// <summary>The key went down.</summary>
        public static void Press(KeyAction a)
        {
            switch (a.Kind)
            {
                case ActionKind.MouseButton: MouseButton(a.Button, true); break;
                case ActionKind.Scroll: Scroll(a.Scroll); break;
                case ActionKind.Text: Text(a.Text); break;
                case ActionKind.Launch: Launch(a); break;
                case ActionKind.Keys:
                    foreach (var m in Modifiers(a)) Key(m, true);
                    if (a.Vk > 0) Key(a.Vk, true);
                    break;
            }
        }

        /// <summary>The key is still held and Windows repeats it.</summary>
        public static void Repeat(KeyAction a)
        {
            if (a.Kind == ActionKind.Keys && a.Vk > 0) Key(a.Vk, true);
            else if (a.Kind == ActionKind.Scroll) Scroll(a.Scroll);
        }

        /// <summary>The key was released.</summary>
        public static void Release(KeyAction a)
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

        public static void Tap(KeyAction a)
        {
            Press(a);
            Release(a);
        }
    }
}
