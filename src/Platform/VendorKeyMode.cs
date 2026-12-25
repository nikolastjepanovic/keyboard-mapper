using System;
using System.Collections.Generic;
using System.Threading;
using KeyboardMapper.Core.Model;
using KeyboardMapper.Core.Storage;
using Microsoft.Win32.SafeHandles;

namespace KeyboardMapper.Platform
{
    /// <summary>
    /// Some keyboards keep their macro keys silent until the maker's program asks for them. For Razer keyboards that
    /// request is one documented command ("device mode"); it is what the maker's own program sends. Nothing is stored:
    /// the keyboard returns to its normal mode when it is unplugged, and keyboard-mapper switches it back on exit.
    /// Only used when the user switched it on.
    /// </summary>
    public static class VendorKeyMode
    {
        public const int RazerVendorId = 0x1532;
        private const int ReportLength = 91; // report id + 90 bytes
        private const byte Normal = 0, Driver = 3;

        internal static readonly object Gate = new object();
        private static readonly HashSet<string> Switched = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        public static bool Applies(KeyboardDevice device) => device != null && device.VendorId == RazerVendorId;

        /// <summary>Keyboards keyboard-mapper currently holds in the mode that reports macro keys.</summary>
        public static List<string> SwitchedKeys()
        {
            lock (Gate) return new List<string>(Switched);
        }

        /// <summary>True while keyboard-mapper holds this keyboard in the mode that reports its macro keys.</summary>
        public static bool IsSwitched(string deviceKey)
        {
            lock (Gate) return Switched.Contains(deviceKey);
        }

        /// <summary>Brings every given keyboard to the wanted state. Keyboards already switched by another program are left alone.</summary>
        public static void Apply(IEnumerable<KeyboardDevice> devices, bool wanted)
        {
            lock (Gate)
            {
                foreach (var device in devices)
                {
                    if (!Applies(device)) continue;
                    try
                    {
                        using (var handle = OpenControl(device.Key))
                        {
                            if (handle == null) continue;
                            int mode = GetMode(handle);
                            if (mode < 0) continue;
                            if (wanted && mode == Normal)
                            {
                                if (SetMode(handle, Driver))
                                {
                                    Switched.Add(device.Key);
                                    Log.Write("Macro keys of " + device.Key + " switched on.");
                                }
                            }
                            else if (wanted && mode == Driver)
                            {
                                // Ours from before, or the maker's program is running and owns the mode: nothing to do.
                            }
                            else if (!wanted && Switched.Remove(device.Key) && mode == Driver)
                            {
                                SetMode(handle, Normal);
                                Log.Write("Macro keys of " + device.Key + " handed back to the keyboard.");
                            }
                            if (mode == Normal && !wanted) Switched.Remove(device.Key);
                        }
                    }
                    catch (Exception ex) { Log.Error("Switching macro keys", ex); }
                }
            }
        }

        internal static SafeFileHandle OpenControl(string deviceKey)
        {
            foreach (var path in LampArrayDevice.AllHidPaths())
            {
                if (!string.Equals(DeviceIdentity.FromPath(path).Key, deviceKey, StringComparison.OrdinalIgnoreCase)) continue;
                var handle = NativeMethods.CreateFile(path, 0xC0000000 /* read + write */, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
                if (handle.IsInvalid) { handle.Dispose(); continue; }
                bool control = false;
                IntPtr preparsed;
                if (NativeMethods.HidD_GetPreparsedData(handle, out preparsed))
                {
                    try
                    {
                        var caps = new byte[64];
                        control = NativeMethods.HidP_GetCaps(preparsed, caps) == NativeMethods.HIDP_STATUS_SUCCESS &&
                                  BitConverter.ToUInt16(caps, 8) == ReportLength && BitConverter.ToUInt16(caps, 4) == 0;
                    }
                    finally { NativeMethods.HidD_FreePreparsedData(preparsed); }
                }
                if (control) return handle;
                handle.Dispose();
            }
            return null;
        }

        private static byte[] Exchange(SafeFileHandle handle, byte transaction, byte command, byte mode)
        {
            var request = new byte[ReportLength];
            request[2] = transaction;
            request[6] = 2;       // data size
            request[7] = 0x00;    // command class: device
            request[8] = command; // 0x04 set mode, 0x84 get mode
            request[9] = mode;
            byte crc = 0;
            for (int i = 3; i <= 88; i++) crc ^= request[i];
            request[89] = crc;
            if (!NativeMethods.HidD_SetFeature(handle, request, request.Length)) return null;
            Thread.Sleep(40);
            var reply = new byte[ReportLength];
            if (!NativeMethods.HidD_GetFeature(handle, reply, reply.Length)) return null;
            return reply[1] == 0x02 /* successful */ && reply[8] == command ? reply : null;
        }

        private static readonly byte[] Transactions = { 0x1F, 0xFF, 0x3F };

        private static int GetMode(SafeFileHandle handle)
        {
            foreach (var t in Transactions)
            {
                var reply = Exchange(handle, t, 0x84, 0);
                if (reply != null) return reply[9];
            }
            return -1;
        }

        private static bool SetMode(SafeFileHandle handle, byte mode)
        {
            foreach (var t in Transactions)
                if (Exchange(handle, t, 0x04, mode) != null) return GetMode(handle) == mode;
            return false;
        }
    }
}
