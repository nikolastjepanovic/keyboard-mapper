using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace KeyboardMapper.Core.Model
{
    /// <summary>
    /// Works out which physical device a Windows device path belongs to. A mouse usually shows up as several
    /// interfaces (mouse, keyboard for extra buttons, vendor channel); they share one vendor/product id.
    /// </summary>
    public sealed class DeviceIdentity
    {
        private static readonly Regex Usb = new Regex(@"VID_([0-9A-F]{4})&PID_([0-9A-F]{4})", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex Bluetooth = new Regex(@"VID&[0-9A-F]{2}([0-9A-F]{4})_PID&([0-9A-F]{4})", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        /// <summary>Stable key for profiles, e.g. "VID_046D&amp;PID_C08B".</summary>
        public string Key { get; private set; }
        public int VendorId { get; private set; }
        public int ProductId { get; private set; }
        public bool HasIds { get; private set; }
        public string Connection { get; private set; }

        public static DeviceIdentity FromPath(string path)
        {
            var id = new DeviceIdentity { Connection = "Built-in or other" };
            if (string.IsNullOrEmpty(path)) { id.Key = "UNKNOWN"; return id; }

            var m = Bluetooth.Match(path);
            bool bluetooth = m.Success;
            if (!m.Success) m = Usb.Match(path);
            if (m.Success)
            {
                id.VendorId = int.Parse(m.Groups[1].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                id.ProductId = int.Parse(m.Groups[2].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                id.HasIds = true;
                id.Key = "VID_" + id.VendorId.ToString("X4") + "&PID_" + id.ProductId.ToString("X4");
            }
            else
            {
                // \\?\HID#SYNA7DB5&Col01#5&...#{guid}  ->  SYNA7DB5 ; \\?\ACPI#PNP0F13#4&...#{guid} -> PNP0F13
                var parts = path.Split('#');
                var hardware = parts.Length > 1 ? parts[1] : path;
                int amp = hardware.IndexOf('&');
                if (amp > 0) hardware = hardware.Substring(0, amp);
                id.Key = hardware.ToUpperInvariant();
            }

            if (bluetooth || path.IndexOf("{00001124-", StringComparison.OrdinalIgnoreCase) >= 0) id.Connection = "Bluetooth";
            if (path.IndexOf("{00001812-", StringComparison.OrdinalIgnoreCase) >= 0) id.Connection = "Bluetooth LE";
            else if (!bluetooth && m.Success) id.Connection = "USB (cable or wireless receiver)";
            else if (path.IndexOf("RDP_", StringComparison.OrdinalIgnoreCase) >= 0) id.Connection = "Remote desktop";
            return id;
        }

        /// <summary>Converts "\\?\HID#VID_046D&amp;PID_C08B&amp;MI_00#7&amp;1a2b&amp;0&amp;0000#{guid}" to the registry instance id "HID\VID_046D&amp;PID_C08B&amp;MI_00\7&amp;1a2b&amp;0&amp;0000".</summary>
        public static string InstanceIdFromPath(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            var p = path;
            if (p.StartsWith(@"\\?\", StringComparison.Ordinal) || p.StartsWith(@"\??\", StringComparison.Ordinal)) p = p.Substring(4);
            var parts = p.Split('#');
            return parts.Length >= 3 ? parts[0] + "\\" + parts[1] + "\\" + parts[2] : null;
        }

        private static readonly Dictionary<int, string> Vendors = new Dictionary<int, string>
        {
            { 0x046D, "Logitech" }, { 0x1532, "Razer" }, { 0x1038, "SteelSeries" }, { 0x1B1C, "Corsair" }, { 0x045E, "Microsoft" },
            { 0x0951, "HyperX" }, { 0x03F0, "HP" }, { 0x413C, "Dell" }, { 0x17EF, "Lenovo" }, { 0x1E7D, "Roccat" }, { 0x0B05, "ASUS" },
            { 0x1462, "MSI" }, { 0x05AC, "Apple" }, { 0x056E, "Elecom" }, { 0x047D, "Kensington" }, { 0x04F2, "Chicony" },
            { 0x04D9, "Holtek" }, { 0x093A, "PixArt" }, { 0x258A, "Sinowealth" }, { 0x04B4, "Cypress" }, { 0x1EA7, "Sharkoon" },
            { 0x2717, "Xiaomi" }, { 0x3434, "Keychron" }, { 0x1915, "Nordic Semiconductor" }, { 0x04F3, "Elan" }, { 0x06CB, "Synaptics" },
            { 0x0458, "Genius" }, { 0x046A, "Cherry" }, { 0x04CA, "Lite-On" }, { 0x1A2C, "China Resource Semico" }, { 0x25A7, "Areson" },
            { 0x0E8F, "GreenAsia" }, { 0x04A5, "Acer" }, { 0x1BCF, "Sunplus" }, { 0x248A, "Maxxter" }, { 0x3938, "MosArt" },
            { 0x062A, "MosArt" }, { 0x18F8, "Maxxter" }, { 0x28BD, "XP-Pen" }, { 0x056A, "Wacom" }
        };

        public static string VendorName(int vendorId)
        {
            string name;
            return Vendors.TryGetValue(vendorId, out name) ? name : null;
        }
    }
}
