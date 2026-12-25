using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;
using KeyboardMapper.Core.Model;
using KeyboardMapper.Core.Storage;

namespace KeyboardMapper.Platform
{
    public enum InterfaceKind { Mouse, Keyboard, Hid }

    /// <summary>One Windows input device. A physical keyboard usually exposes several of these.</summary>
    public sealed class DeviceInterface
    {
        public IntPtr Handle { get; internal set; }
        public string Path { get; internal set; }
        public InterfaceKind Kind { get; internal set; }
        public int UsagePage { get; internal set; }
        public int Usage { get; internal set; }

        public string Describe()
        {
            switch (Kind)
            {
                case InterfaceKind.Mouse: return "Mouse (pointer or macro functions)";
                case InterfaceKind.Keyboard: return "Keyboard";
                default:
                    if (UsagePage == 0x0C) return "Media / consumer control";
                    if (UsagePage >= 0xFF00) return "Vendor channel (page 0x" + UsagePage.ToString("X4") + ")";
                    return "HID page 0x" + UsagePage.ToString("X4") + " usage 0x" + Usage.ToString("X2");
            }
        }
    }

    /// <summary>A physical keyboard: every interface that shares its vendor and product id.</summary>
    public sealed class KeyboardDevice
    {
        public string Key { get; internal set; }
        public string Name { get; internal set; }
        public string Manufacturer { get; internal set; }
        public int VendorId { get; internal set; }
        public int ProductId { get; internal set; }
        public bool HasIds { get; internal set; }
        public string Connection { get; internal set; }
        /// <summary>Number of keys the keyboard reports to Windows; 0 when it does not say.</summary>
        public int KeyCount { get; internal set; }
        public int FunctionKeyCount { get; internal set; }
        public int IndicatorCount { get; internal set; }
        /// <summary>Path of the per-key lighting channel (HID LampArray), or null when the keyboard has none.</summary>
        public string LightingPath { get; internal set; }
        public List<DeviceInterface> Interfaces { get; } = new List<DeviceInterface>();

        /// <summary>
        /// True when this is most likely a mouse that also reports a keyboard to Windows (for its extra buttons).
        /// A guess: the mouse is the device's first USB interface, or the device calls itself a mouse.
        /// </summary>
        public bool LooksLikeMouse { get; internal set; }

        public bool HasMouseInterface => Interfaces.Any(i => i.Kind == InterfaceKind.Mouse);
        public bool HasExtraChannels => Interfaces.Any(i => i.Kind == InterfaceKind.Hid);
        public bool HasLighting => LightingPath != null;

        public string IdText => HasIds ? "VID " + VendorId.ToString("X4") + " · PID " + ProductId.ToString("X4") : Key;
    }

    /// <summary>Read-only device discovery through the Raw Input device list. Never writes to a device.</summary>
    public static class DeviceEnumerator
    {
        public static List<KeyboardDevice> Enumerate()
        {
            var groups = new Dictionary<string, KeyboardDevice>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in ListDevices())
            {
                var path = GetDeviceName(entry.hDevice);
                if (string.IsNullOrEmpty(path)) continue;
                var identity = DeviceIdentity.FromPath(path);

                KeyboardDevice device;
                if (!groups.TryGetValue(identity.Key, out device))
                {
                    device = new KeyboardDevice
                    {
                        Key = identity.Key,
                        VendorId = identity.VendorId,
                        ProductId = identity.ProductId,
                        HasIds = identity.HasIds,
                        Connection = identity.Connection
                    };
                    groups[identity.Key] = device;
                }

                var itf = new DeviceInterface { Handle = entry.hDevice, Path = path };
                ReadInfo(entry, itf, device);
                device.Interfaces.Add(itf);
            }

            var keyboards = groups.Values.Where(d => d.Interfaces.Any(i => i.Kind == InterfaceKind.Keyboard)).ToList();
            var lighting = LampArrayDevice.FindPaths();
            foreach (var keyboard in keyboards)
            {
                ReadNames(keyboard);
                keyboard.LooksLikeMouse = GuessMouse(keyboard);
                keyboard.LightingPath = lighting.FirstOrDefault(p => string.Equals(DeviceIdentity.FromPath(p).Key, keyboard.Key, StringComparison.OrdinalIgnoreCase));
            }
            return keyboards.OrderBy(m => m.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(m => m.Key, StringComparer.OrdinalIgnoreCase).ToList();
        }

        private static readonly System.Text.RegularExpressions.Regex UsbInterface =
            new System.Text.RegularExpressions.Regex(@"&MI_([0-9A-F]{2})", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        private static int? FirstUsbInterface(KeyboardDevice device, InterfaceKind kind)
        {
            int? first = null;
            foreach (var itf in device.Interfaces.Where(i => i.Kind == kind))
            {
                var m = UsbInterface.Match(itf.Path ?? string.Empty);
                if (!m.Success) continue;
                int number = Convert.ToInt32(m.Groups[1].Value, 16);
                if (first == null || number < first) first = number;
            }
            return first;
        }

        private static bool GuessMouse(KeyboardDevice device)
        {
            if (!device.HasMouseInterface) return false;
            var name = device.Name ?? string.Empty;
            foreach (var word in new[] { "keyboard", "keypad", "kbd", "tastatur", "clavier", "teclado" })
                if (name.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0) return false;
            foreach (var word in new[] { "mouse", "trackball", "maus", "souris", "touchpad" })
                if (name.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            // A device puts its main function on its first USB interface: a keyboard lists the keyboard first,
            // a mouse lists the mouse first and the keyboard for its extra buttons later.
            int? keyboard = FirstUsbInterface(device, InterfaceKind.Keyboard), mouse = FirstUsbInterface(device, InterfaceKind.Mouse);
            return keyboard != null && mouse != null && mouse < keyboard;
        }

        private static NativeMethods.RAWINPUTDEVICELIST[] ListDevices()
        {
            uint size = (uint)Marshal.SizeOf(typeof(NativeMethods.RAWINPUTDEVICELIST));
            for (int attempt = 0; attempt < 3; attempt++)
            {
                uint count = 0;
                NativeMethods.GetRawInputDeviceList(null, ref count, size);
                if (count == 0) return new NativeMethods.RAWINPUTDEVICELIST[0];
                count += 4; // devices can appear between the two calls
                var list = new NativeMethods.RAWINPUTDEVICELIST[count];
                uint got = NativeMethods.GetRawInputDeviceList(list, ref count, size);
                if (got != uint.MaxValue) return list.Take((int)got).ToArray();
            }
            return new NativeMethods.RAWINPUTDEVICELIST[0];
        }

        internal static string GetDeviceName(IntPtr handle)
        {
            uint chars = 0;
            NativeMethods.GetRawInputDeviceInfo(handle, NativeMethods.RIDI_DEVICENAME, IntPtr.Zero, ref chars);
            if (chars == 0 || chars > 4096) return null;
            var buffer = Marshal.AllocHGlobal((int)(chars + 1) * 2);
            try
            {
                uint result = NativeMethods.GetRawInputDeviceInfo(handle, NativeMethods.RIDI_DEVICENAME, buffer, ref chars);
                if (result == uint.MaxValue || result == 0) return null;
                return Marshal.PtrToStringUni(buffer)?.TrimEnd('\0');
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }

        private static void ReadInfo(NativeMethods.RAWINPUTDEVICELIST entry, DeviceInterface itf, KeyboardDevice device)
        {
            itf.Kind = entry.dwType == NativeMethods.RIM_TYPEMOUSE ? InterfaceKind.Mouse
                : entry.dwType == NativeMethods.RIM_TYPEKEYBOARD ? InterfaceKind.Keyboard : InterfaceKind.Hid;
            if (itf.Kind == InterfaceKind.Mouse) { itf.UsagePage = 1; itf.Usage = 2; }
            if (itf.Kind == InterfaceKind.Keyboard) { itf.UsagePage = 1; itf.Usage = 6; }

            // RID_DEVICE_INFO: cbSize, dwType, then a 24-byte union.
            const int infoSize = 32;
            var buffer = Marshal.AllocHGlobal(infoSize);
            try
            {
                Marshal.WriteInt32(buffer, 0, infoSize);
                uint size = infoSize;
                uint result = NativeMethods.GetRawInputDeviceInfo(entry.hDevice, NativeMethods.RIDI_DEVICEINFO, buffer, ref size);
                if (result == uint.MaxValue || result == 0) return;
                if (itf.Kind == InterfaceKind.Keyboard)
                {
                    // RID_DEVICE_INFO_KEYBOARD: type, subtype, mode, function keys, indicators, keys in total.
                    int functionKeys = Marshal.ReadInt32(buffer, 20), indicators = Marshal.ReadInt32(buffer, 24), total = Marshal.ReadInt32(buffer, 28);
                    if (total > 0 && total < 1024) device.KeyCount = Math.Max(device.KeyCount, total);
                    if (functionKeys > 0 && functionKeys < 64) device.FunctionKeyCount = Math.Max(device.FunctionKeyCount, functionKeys);
                    if (indicators > 0 && indicators < 64) device.IndicatorCount = Math.Max(device.IndicatorCount, indicators);
                }
                else if (itf.Kind == InterfaceKind.Hid)
                {
                    itf.UsagePage = (ushort)Marshal.ReadInt16(buffer, 20);
                    itf.Usage = (ushort)Marshal.ReadInt16(buffer, 22);
                    if (!device.HasIds)
                    {
                        device.VendorId = Marshal.ReadInt32(buffer, 8);
                        device.ProductId = Marshal.ReadInt32(buffer, 12);
                    }
                }
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }

        private static void ReadNames(KeyboardDevice device)
        {
            // Ask the device itself first; the keyboard interface is the most likely to answer.
            foreach (var itf in device.Interfaces.OrderBy(i => i.Kind == InterfaceKind.Keyboard ? 0 : 1))
            {
                if (device.Name == null) device.Name = Clean(ReadHidString(itf.Path, true));
                if (device.Manufacturer == null) device.Manufacturer = Clean(ReadHidString(itf.Path, false));
                if (device.Name != null && device.Manufacturer != null) break;
            }
            if (device.Manufacturer == null && device.HasIds) device.Manufacturer = DeviceIdentity.VendorName(device.VendorId);
            if (device.Name == null)
            {
                var keyboardItf = device.Interfaces.First(i => i.Kind == InterfaceKind.Keyboard);
                device.Name = Clean(ReadRegistryDescription(keyboardItf.Path)) ?? "Keyboard";
                if (device.Manufacturer != null && device.Name.IndexOf(device.Manufacturer, StringComparison.OrdinalIgnoreCase) < 0)
                    device.Name = device.Manufacturer + " " + device.Name;
            }
        }

        private static string Clean(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return null;
            s = new string(s.Where(c => !char.IsControl(c)).ToArray()).Trim();
            return s.Length == 0 ? null : s.Length > 80 ? s.Substring(0, 80) : s;
        }

        private static string ReadHidString(string path, bool product)
        {
            try
            {
                // Access 0: only device attributes and strings are queried, the input stream is never opened.
                using (var handle = NativeMethods.CreateFile(path, 0, 3 /* share read + write */, IntPtr.Zero, 3 /* OPEN_EXISTING */, 0, IntPtr.Zero))
                {
                    if (handle.IsInvalid) return null;
                    var buffer = new byte[512];
                    bool ok = product
                        ? NativeMethods.HidD_GetProductString(handle, buffer, buffer.Length)
                        : NativeMethods.HidD_GetManufacturerString(handle, buffer, buffer.Length);
                    if (!ok) return null;
                    var text = Encoding.Unicode.GetString(buffer);
                    int end = text.IndexOf('\0');
                    return end >= 0 ? text.Substring(0, end) : text;
                }
            }
            catch (Exception ex)
            {
                Log.Error("Reading HID string", ex);
                return null;
            }
        }

        private static string ReadRegistryDescription(string path)
        {
            try
            {
                var instance = DeviceIdentity.InstanceIdFromPath(path);
                if (instance == null) return null;
                using (var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\" + instance))
                {
                    var value = key?.GetValue("DeviceDesc") as string;
                    if (value == null) return null;
                    int semicolon = value.LastIndexOf(';');
                    return semicolon >= 0 ? value.Substring(semicolon + 1) : value;
                }
            }
            catch { return null; }
        }
    }
}
