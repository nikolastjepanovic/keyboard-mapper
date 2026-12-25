using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;
using MouseDetector.Core.Model;
using MouseDetector.Core.Storage;

namespace MouseDetector.Platform
{
    public enum InterfaceKind { Mouse, Keyboard, Hid }

    /// <summary>One Windows input device. A physical mouse usually exposes several of these.</summary>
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
                case InterfaceKind.Mouse: return "Mouse";
                case InterfaceKind.Keyboard: return "Keyboard (extra buttons that send keys)";
                default:
                    if (UsagePage == 0x0C) return "Media / consumer control";
                    if (UsagePage >= 0xFF00) return "Vendor channel (page 0x" + UsagePage.ToString("X4") + ")";
                    return "HID page 0x" + UsagePage.ToString("X4") + " usage 0x" + Usage.ToString("X2");
            }
        }
    }

    /// <summary>A physical mouse: every interface that shares its vendor and product id.</summary>
    public sealed class MouseDevice
    {
        public string Key { get; internal set; }
        public string Name { get; internal set; }
        public string Manufacturer { get; internal set; }
        public int VendorId { get; internal set; }
        public int ProductId { get; internal set; }
        public bool HasIds { get; internal set; }
        public string Connection { get; internal set; }
        public int ButtonCount { get; internal set; }
        public int SampleRate { get; internal set; }
        public bool HasHorizontalWheel { get; internal set; }
        public List<DeviceInterface> Interfaces { get; } = new List<DeviceInterface>();

        /// <summary>
        /// True when this is most likely a keyboard that also reports a mouse to Windows (for macros or media keys).
        /// A guess: the keyboard is the device's first USB interface, or the device calls itself a keyboard.
        /// </summary>
        public bool LooksLikeKeyboard { get; internal set; }

        public bool HasKeyboardInterface => Interfaces.Any(i => i.Kind == InterfaceKind.Keyboard);
        public bool HasVendorInterface => Interfaces.Any(i => i.Kind == InterfaceKind.Hid);

        public string IdText => HasIds ? "VID " + VendorId.ToString("X4") + " · PID " + ProductId.ToString("X4") : Key;
    }

    /// <summary>Read-only device discovery through the Raw Input device list. Never writes to a device.</summary>
    public static class DeviceEnumerator
    {
        public static List<MouseDevice> Enumerate()
        {
            var groups = new Dictionary<string, MouseDevice>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in ListDevices())
            {
                var path = GetDeviceName(entry.hDevice);
                if (string.IsNullOrEmpty(path)) continue;
                var identity = DeviceIdentity.FromPath(path);

                MouseDevice device;
                if (!groups.TryGetValue(identity.Key, out device))
                {
                    device = new MouseDevice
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

            var mice = groups.Values.Where(d => d.Interfaces.Any(i => i.Kind == InterfaceKind.Mouse)).ToList();
            foreach (var mouse in mice)
            {
                ReadNames(mouse);
                mouse.LooksLikeKeyboard = GuessKeyboard(mouse);
            }
            return mice.OrderBy(m => m.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(m => m.Key, StringComparer.OrdinalIgnoreCase).ToList();
        }

        private static readonly System.Text.RegularExpressions.Regex UsbInterface =
            new System.Text.RegularExpressions.Regex(@"&MI_([0-9A-F]{2})", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        private static int? FirstUsbInterface(MouseDevice device, InterfaceKind kind)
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

        private static bool GuessKeyboard(MouseDevice device)
        {
            if (!device.HasKeyboardInterface) return false;
            var name = device.Name ?? string.Empty;
            foreach (var word in new[] { "keyboard", "keypad", "kbd", "tastatur", "clavier", "teclado" })
                if (name.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (name.IndexOf("mouse", StringComparison.OrdinalIgnoreCase) >= 0) return false;
            // A device puts its main function on its first USB interface: a mouse lists the mouse first and
            // its extra keys later, a keyboard the other way round.
            int? keyboard = FirstUsbInterface(device, InterfaceKind.Keyboard), mouse = FirstUsbInterface(device, InterfaceKind.Mouse);
            return keyboard != null && mouse != null && keyboard < mouse;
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

        private static void ReadInfo(NativeMethods.RAWINPUTDEVICELIST entry, DeviceInterface itf, MouseDevice device)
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
                if (itf.Kind == InterfaceKind.Mouse)
                {
                    int buttons = Marshal.ReadInt32(buffer, 12);
                    int rate = Marshal.ReadInt32(buffer, 16);
                    bool hwheel = Marshal.ReadInt32(buffer, 20) != 0;
                    device.ButtonCount = Math.Max(device.ButtonCount, buttons);
                    device.SampleRate = Math.Max(device.SampleRate, rate);
                    device.HasHorizontalWheel |= hwheel;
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

        private static void ReadNames(MouseDevice device)
        {
            // Ask the device itself first; the mouse interface is the most likely to answer.
            foreach (var itf in device.Interfaces.OrderBy(i => i.Kind == InterfaceKind.Mouse ? 0 : 1))
            {
                if (device.Name == null) device.Name = Clean(ReadHidString(itf.Path, true));
                if (device.Manufacturer == null) device.Manufacturer = Clean(ReadHidString(itf.Path, false));
                if (device.Name != null && device.Manufacturer != null) break;
            }
            if (device.Manufacturer == null && device.HasIds) device.Manufacturer = DeviceIdentity.VendorName(device.VendorId);
            if (device.Name == null)
            {
                var mouseItf = device.Interfaces.First(i => i.Kind == InterfaceKind.Mouse);
                device.Name = Clean(ReadRegistryDescription(mouseItf.Path)) ?? "Mouse";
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
