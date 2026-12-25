using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using KeyboardMapper.Core.Model;
using KeyboardMapper.Core.Storage;
using Microsoft.Win32.SafeHandles;

namespace KeyboardMapper.Platform
{
    /// <summary>One light of a keyboard, as the keyboard describes it.</summary>
    public sealed class Lamp
    {
        public int Index { get; internal set; }
        /// <summary>Position in micrometres from the top-left corner of the device.</summary>
        public int X { get; internal set; }
        public int Y { get; internal set; }
        /// <summary>HID keyboard usage of the key this lamp sits under; 0 when it is not under a key (logo, edge light…).</summary>
        public int KeyUsage { get; internal set; }
        public int Purposes { get; internal set; }
        public bool Programmable { get; internal set; } = true;
        internal int RedLevels = 255, GreenLevels = 255, BlueLevels = 255, IntensityLevels = 255;
    }

    /// <summary>
    /// Per-key lighting through the open HID "LampArray" standard (usage page 0x59, what Windows calls Dynamic Lighting).
    /// Any brand that implements the standard works; no vendor protocol is involved. Report layouts differ between
    /// devices, so every field is located by asking the Windows HID parser instead of assuming byte positions.
    /// </summary>
    public sealed class LampArrayDevice : IDisposable
    {
        public const int UsagePage = 0x59;
        private const int UAttributes = 0x02, ULampCount = 0x03, UWidth = 0x04, UHeight = 0x05, UKind = 0x07, UMinInterval = 0x08;
        private const int ULampId = 0x21, UPosX = 0x23, UPosY = 0x24, UPurposes = 0x26;
        private const int URedLevels = 0x28, UGreenLevels = 0x29, UBlueLevels = 0x2A, UIntensityLevels = 0x2B, UProgrammable = 0x2C, UBinding = 0x2D;
        private const int URed = 0x51, UGreen = 0x52, UBlue = 0x53, UIntensity = 0x54, UFlags = 0x55;
        private const int URangeStart = 0x61, URangeEnd = 0x62, UAutonomous = 0x71;

        private sealed class Field
        {
            public int Type, ReportId, Usage, BitOffset, BitSize, Count, DataIndex, Link;
        }

        private sealed class Report
        {
            public int Type, Id;
            public readonly List<Field> Fields = new List<Field>();
            public Field First(int usage) => Fields.FirstOrDefault(f => f.Usage == usage);
            public bool Has(int usage) => Fields.Any(f => f.Usage == usage);
            /// <summary>Bit positions of every slot of a repeated usage, in order.</summary>
            public List<KeyValuePair<int, int>> Slots(int usage)
            {
                var list = new List<KeyValuePair<int, int>>();
                foreach (var f in Fields.Where(f => f.Usage == usage).OrderBy(f => f.BitOffset))
                    for (int i = 0; i < f.Count; i++) list.Add(new KeyValuePair<int, int>(f.BitOffset + i * f.BitSize, f.BitSize));
                return list;
            }
        }

        private readonly SafeFileHandle _handle;
        private readonly int _featureLength, _outputLength;
        private Report _attributes, _request, _response, _multi, _range, _control;
        private List<KeyValuePair<int, int>> _slotId, _slotR, _slotG, _slotB, _slotI;
        private byte[] _frame;
        private bool _controlling;
        private RazerMatrix _matrix;
        private long _frames;

        public string Path { get; }
        public IReadOnlyList<Lamp> Lamps { get; private set; } = new List<Lamp>();
        /// <summary>Size of the device in micrometres.</summary>
        public int Width { get; private set; }
        public int Height { get; private set; }
        /// <summary>1 = keyboard, 2 = mouse, … as defined by the HID standard.</summary>
        public int Kind { get; private set; }
        public int MinUpdateIntervalMicroseconds { get; private set; }
        /// <summary>Lamps one update report can carry.</summary>
        public int SlotsPerReport => _slotId?.Count ?? 0;
        public bool IsControlling => _controlling;

        private LampArrayDevice(string path, SafeFileHandle handle, int featureLength, int outputLength)
        {
            Path = path;
            _handle = handle;
            _featureLength = featureLength;
            _outputLength = outputLength;
        }

        /// <summary>Path of every connected HID collection, including those Raw Input does not list.</summary>
        public static string[] AllHidPaths()
        {
            try
            {
                var guid = NativeMethods.HidInterfaceClass;
                uint length;
                if (NativeMethods.CM_Get_Device_Interface_List_SizeW(out length, ref guid, null, 0) != 0 || length <= 1 || length > 1 << 20) return new string[0];
                var buffer = new char[length];
                if (NativeMethods.CM_Get_Device_Interface_ListW(ref guid, null, buffer, length, 0) != 0) return new string[0];
                return new string(buffer).Split(new[] { '\0' }, StringSplitOptions.RemoveEmptyEntries);
            }
            catch (Exception ex) { Log.Error("Listing HID channels", ex); return new string[0]; }
        }

        /// <summary>Paths of every connected HID collection that offers LampArray lighting. Read-only.</summary>
        public static List<string> FindPaths()
        {
            var found = new List<string>();
            try
            {
                foreach (var path in AllHidPaths())
                {
                    // Access 0: only the report description is read.
                    using (var handle = NativeMethods.CreateFile(path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
                    {
                        if (handle.IsInvalid) continue;
                        IntPtr preparsed;
                        if (!NativeMethods.HidD_GetPreparsedData(handle, out preparsed)) continue;
                        try
                        {
                            var caps = new byte[64];
                            if (NativeMethods.HidP_GetCaps(preparsed, caps) == NativeMethods.HIDP_STATUS_SUCCESS &&
                                BitConverter.ToUInt16(caps, 2) == UsagePage && BitConverter.ToUInt16(caps, 0) == 1) found.Add(path);
                        }
                        finally { NativeMethods.HidD_FreePreparsedData(preparsed); }
                    }
                }
            }
            catch (Exception ex) { Log.Error("Looking for lighting channels", ex); }
            return found;
        }

        /// <summary>Opens a lighting collection and reads its description. Returns null when the device cannot be used. Does not change any light.</summary>
        public static LampArrayDevice Open(string path, out string error)
        {
            error = null;
            SafeFileHandle handle = null;
            IntPtr preparsed = IntPtr.Zero;
            try
            {
                handle = NativeMethods.CreateFile(path, 0xC0000000 /* read + write */, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
                if (handle.IsInvalid)
                {
                    error = "Windows did not allow opening the lighting channel (error " + Marshal.GetLastWin32Error() + ").";
                    return null;
                }
                if (!NativeMethods.HidD_GetPreparsedData(handle, out preparsed)) { error = "The lighting channel has no report description."; return null; }
                var caps = new byte[64];
                if (NativeMethods.HidP_GetCaps(preparsed, caps) != NativeMethods.HIDP_STATUS_SUCCESS) { error = "The lighting channel could not be parsed."; return null; }
                int outputLength = BitConverter.ToUInt16(caps, 6), featureLength = BitConverter.ToUInt16(caps, 8);

                var device = new LampArrayDevice(path, handle, featureLength, outputLength);
                var reports = new List<Report>();
                device.ReadFields(preparsed, NativeMethods.HidP_Feature, BitConverter.ToUInt16(caps, 60), BitConverter.ToUInt16(caps, 58), featureLength, reports);
                device.ReadFields(preparsed, NativeMethods.HidP_Output, BitConverter.ToUInt16(caps, 54), BitConverter.ToUInt16(caps, 52), outputLength, reports);

                device._attributes = reports.FirstOrDefault(r => r.Type == NativeMethods.HidP_Feature && r.Has(UKind) && r.Has(ULampCount));
                device._response = reports.FirstOrDefault(r => r.Type == NativeMethods.HidP_Feature && r.Has(UPosX) && r.Has(ULampId));
                device._request = reports.FirstOrDefault(r => r.Type == NativeMethods.HidP_Feature && r.Has(ULampId) && !r.Has(UPosX) && !r.Has(URed));
                device._multi = reports.FirstOrDefault(r => r.Has(ULampId) && r.Has(URed) && r.Has(UGreen) && r.Has(UBlue));
                device._range = reports.FirstOrDefault(r => r.Has(URangeStart) && r.Has(URangeEnd) && r.Has(URed));
                device._control = reports.FirstOrDefault(r => r.Has(UAutonomous));
                if (device._attributes == null || device._request == null || device._response == null || device._multi == null || device._control == null)
                {
                    error = "The device announces lighting but not all reports of the LampArray standard. Found: " +
                            string.Join("; ", reports.Select(r => (r.Type == NativeMethods.HidP_Feature ? "feature " : "output ") + r.Id + " [" +
                                string.Join(",", r.Fields.Select(f => f.Usage.ToString("X2") + "@" + f.BitOffset + "/" + f.BitSize + "x" + f.Count)) + "]")) +
                            " (feature length " + featureLength + ", output length " + outputLength + ", caps " + BitConverter.ToUInt16(caps, 60) + "v/" +
                            BitConverter.ToUInt16(caps, 58) + "b feature, " + BitConverter.ToUInt16(caps, 54) + "v/" + BitConverter.ToUInt16(caps, 52) + "b output)";
                    return null;
                }
                device._slotId = device._multi.Slots(ULampId);
                device._slotR = device._multi.Slots(URed);
                device._slotG = device._multi.Slots(UGreen);
                device._slotB = device._multi.Slots(UBlue);
                device._slotI = device._multi.Slots(UIntensity);
                int slots = new[] { device._slotId.Count, device._slotR.Count, device._slotG.Count, device._slotB.Count }.Min();
                if (slots == 0) { error = "The lighting update report has no lamp slots."; return null; }
                device._slotId = device._slotId.Take(slots).ToList();
                device._frame = new byte[device.Length(device._multi)];

                if (!device.ReadDescription(out error)) return null;
                handle = null; // owned by the device now
                return device;
            }
            catch (Exception ex)
            {
                Log.Error("Opening lighting channel", ex);
                error = ex.Message;
                return null;
            }
            finally
            {
                if (preparsed != IntPtr.Zero) NativeMethods.HidD_FreePreparsedData(preparsed);
                handle?.Dispose();
            }
        }

        private int Length(Report r) => r.Type == NativeMethods.HidP_Feature ? _featureLength : _outputLength;

        // ───────────────────────── report layout ─────────────────────────

        /// <summary>
        /// Lists every field of one report type and finds its bit position by letting the HID parser write a marker
        /// into an empty report. That works for any descriptor without relying on undocumented structures.
        /// </summary>
        private void ReadFields(IntPtr preparsed, int type, int valueCapCount, int buttonCapCount, int reportLength, List<Report> reports)
        {
            if (reportLength <= 1) return;
            const int capSize = 72;
            Func<int, Report> reportFor = id =>
            {
                var r = reports.FirstOrDefault(x => x.Type == type && x.Id == id);
                if (r == null) reports.Add(r = new Report { Type = type, Id = id });
                return r;
            };

            if (valueCapCount > 0)
            {
                var buffer = Marshal.AllocHGlobal(capSize * valueCapCount);
                try
                {
                    ushort count = (ushort)valueCapCount;
                    if (NativeMethods.HidP_GetValueCaps(type, buffer, ref count, preparsed) == NativeMethods.HIDP_STATUS_SUCCESS)
                        for (int i = 0; i < count; i++)
                        {
                            var p = buffer + i * capSize;
                            if ((ushort)Marshal.ReadInt16(p, 0) != UsagePage) continue;
                            int reportId = Marshal.ReadByte(p, 2);
                            bool isRange = Marshal.ReadByte(p, 12) != 0;
                            int bitSize = (ushort)Marshal.ReadInt16(p, 18), reportCount = (ushort)Marshal.ReadInt16(p, 20);
                            int usageMin = (ushort)Marshal.ReadInt16(p, 56), usageMax = isRange ? (ushort)Marshal.ReadInt16(p, 58) : usageMin;
                            int dataIndex = (ushort)Marshal.ReadInt16(p, 68), link = (ushort)Marshal.ReadInt16(p, 6);
                            if (bitSize == 0 || bitSize > 32) continue;
                            for (int usage = usageMin; usage <= usageMax && usage - usageMin < 64; usage++)
                            {
                                var field = new Field
                                {
                                    Type = type, ReportId = reportId, Usage = usage, BitSize = bitSize,
                                    Count = isRange ? 1 : Math.Max(1, reportCount), DataIndex = dataIndex + (usage - usageMin), Link = link
                                };
                                field.BitOffset = field.Count > 1
                                    ? ProbeArray(preparsed, field, reportLength)
                                    : ProbeData(preparsed, type, reportId, field.DataIndex, reportLength);
                                if (field.BitOffset >= 0) reportFor(reportId).Fields.Add(field);
                            }
                        }
                }
                finally { Marshal.FreeHGlobal(buffer); }
            }

            if (buttonCapCount > 0)
            {
                var buffer = Marshal.AllocHGlobal(capSize * buttonCapCount);
                try
                {
                    ushort count = (ushort)buttonCapCount;
                    if (NativeMethods.HidP_GetButtonCaps(type, buffer, ref count, preparsed) == NativeMethods.HIDP_STATUS_SUCCESS)
                        for (int i = 0; i < count; i++)
                        {
                            var p = buffer + i * capSize;
                            if ((ushort)Marshal.ReadInt16(p, 0) != UsagePage) continue;
                            int reportId = Marshal.ReadByte(p, 2);
                            bool isRange = Marshal.ReadByte(p, 12) != 0;
                            int usageMin = (ushort)Marshal.ReadInt16(p, 56), usageMax = isRange ? (ushort)Marshal.ReadInt16(p, 58) : usageMin;
                            int dataIndex = (ushort)Marshal.ReadInt16(p, 68);
                            for (int usage = usageMin; usage <= usageMax && usage - usageMin < 64; usage++)
                            {
                                var field = new Field { Type = type, ReportId = reportId, Usage = usage, BitSize = 1, Count = 1, DataIndex = dataIndex + (usage - usageMin) };
                                field.BitOffset = ProbeData(preparsed, type, reportId, field.DataIndex, reportLength);
                                if (field.BitOffset >= 0) reportFor(reportId).Fields.Add(field);
                            }
                        }
                }
                finally { Marshal.FreeHGlobal(buffer); }
            }
        }

        private static int FirstSetBit(byte[] report)
        {
            for (int i = 1; i < report.Length; i++)
                if (report[i] != 0)
                    for (int bit = 0; bit < 8; bit++)
                        if ((report[i] & (1 << bit)) != 0) return i * 8 + bit;
            return -1;
        }

        private static int ProbeData(IntPtr preparsed, int type, int reportId, int dataIndex, int reportLength)
        {
            var report = new byte[reportLength];
            report[0] = (byte)reportId;
            var data = new byte[8];
            data[0] = (byte)dataIndex; data[1] = (byte)(dataIndex >> 8);
            data[4] = 1; // RawValue = 1, or On = true for a button
            uint length = 1;
            int status = NativeMethods.HidP_SetData(type, data, ref length, preparsed, report, (uint)reportLength);
            return status == NativeMethods.HIDP_STATUS_SUCCESS ? FirstSetBit(report) : -1;
        }

        private static int ProbeArray(IntPtr preparsed, Field f, int reportLength)
        {
            var report = new byte[reportLength];
            report[0] = (byte)f.ReportId;
            var values = new byte[(f.BitSize * f.Count + 7) / 8];
            for (int i = 0; i < values.Length; i++) values[i] = 0xFF;
            int status = NativeMethods.HidP_SetUsageValueArray(f.Type, UsagePage, (ushort)f.Link, (ushort)f.Usage, values, (ushort)values.Length, preparsed, report, (uint)reportLength);
            if (status != NativeMethods.HIDP_STATUS_SUCCESS) Log.Write("Lighting: array probe for usage 0x" + f.Usage.ToString("X2") + " failed with 0x" + status.ToString("X8"));
            return status == NativeMethods.HIDP_STATUS_SUCCESS ? FirstSetBit(report) : -1;
        }

        private static uint GetBits(byte[] report, int bitOffset, int bitSize)
        {
            ulong value = 0;
            for (int i = 0; i < bitSize; i++)
            {
                int bit = bitOffset + i;
                if (bit / 8 >= report.Length) break;
                if ((report[bit / 8] & (1 << (bit % 8))) != 0) value |= 1UL << i;
            }
            return (uint)value;
        }

        private static void SetBits(byte[] report, int bitOffset, int bitSize, uint value)
        {
            if ((bitOffset & 7) == 0 && (bitSize & 7) == 0)
            {
                for (int i = 0, at = bitOffset / 8; i < bitSize / 8 && at < report.Length; i++, at++) report[at] = (byte)(value >> (8 * i));
                return;
            }
            for (int i = 0; i < bitSize; i++)
            {
                int bit = bitOffset + i;
                if (bit / 8 >= report.Length) break;
                if ((value & (1u << i)) != 0) report[bit / 8] |= (byte)(1 << (bit % 8));
                else report[bit / 8] &= (byte)~(1 << (bit % 8));
            }
        }

        private static uint Read(Report r, byte[] data, int usage, uint fallback = 0)
        {
            var f = r.First(usage);
            return f == null ? fallback : GetBits(data, f.BitOffset, f.BitSize);
        }

        private static void Write(Report r, byte[] data, int usage, uint value)
        {
            var f = r.First(usage);
            if (f != null) SetBits(data, f.BitOffset, f.BitSize, value);
        }

        private bool Send(Report r, byte[] data) =>
            r.Type == NativeMethods.HidP_Feature ? NativeMethods.HidD_SetFeature(_handle, data, data.Length) : NativeMethods.HidD_SetOutputReport(_handle, data, data.Length);

        // ───────────────────────── description ─────────────────────────

        private bool ReadDescription(out string error)
        {
            error = null;
            var data = new byte[_featureLength];
            data[0] = (byte)_attributes.Id;
            if (!NativeMethods.HidD_GetFeature(_handle, data, data.Length))
            {
                error = "The keyboard did not answer the lighting query (error " + Marshal.GetLastWin32Error() + ").";
                return false;
            }
            int lampCount = (int)Read(_attributes, data, ULampCount);
            Width = (int)Read(_attributes, data, UWidth);
            Height = (int)Read(_attributes, data, UHeight);
            Kind = (int)Read(_attributes, data, UKind);
            MinUpdateIntervalMicroseconds = (int)Read(_attributes, data, UMinInterval);
            if (lampCount <= 0 || lampCount > 2048) { error = "The keyboard reports " + lampCount + " lamps."; return false; }

            var request = new byte[_featureLength];
            request[0] = (byte)_request.Id;
            Write(_request, request, ULampId, 0);
            if (!NativeMethods.HidD_SetFeature(_handle, request, request.Length))
            {
                error = "The keyboard refused the lamp query (error " + Marshal.GetLastWin32Error() + ").";
                return false;
            }

            var lamps = new Lamp[lampCount];
            for (int i = 0; i < lampCount; i++)
            {
                var response = new byte[_featureLength];
                response[0] = (byte)_response.Id;
                if (!NativeMethods.HidD_GetFeature(_handle, response, response.Length)) break;
                int id = (int)Read(_response, response, ULampId);
                if (id < 0 || id >= lampCount || lamps[id] != null) continue;
                lamps[id] = new Lamp
                {
                    Index = id,
                    X = (int)Read(_response, response, UPosX),
                    Y = (int)Read(_response, response, UPosY),
                    Purposes = (int)Read(_response, response, UPurposes),
                    KeyUsage = (int)Read(_response, response, UBinding),
                    Programmable = Read(_response, response, UProgrammable, 1) != 0,
                    RedLevels = (int)Read(_response, response, URedLevels, 255),
                    GreenLevels = (int)Read(_response, response, UGreenLevels, 255),
                    BlueLevels = (int)Read(_response, response, UBlueLevels, 255),
                    IntensityLevels = (int)Read(_response, response, UIntensityLevels, 255)
                };
            }
            for (int i = 0; i < lampCount; i++) if (lamps[i] == null) lamps[i] = new Lamp { Index = i };
            Lamps = lamps;
            if (Width <= 0) Width = Math.Max(1, lamps.Max(l => l.X));
            if (Height <= 0) Height = Math.Max(1, lamps.Max(l => l.Y));
            return true;
        }

        // ───────────────────────── control ─────────────────────────

        private bool SetAutonomous(bool autonomous)
        {
            var data = new byte[Length(_control)];
            data[0] = (byte)_control.Id;
            Write(_control, data, UAutonomous, autonomous ? 1u : 0u);
            return Send(_control, data);
        }

        /// <summary>
        /// For keyboards that describe their lights here but only show colours sent with their maker's command:
        /// colours go out that way from now on. Returns false when this keyboard is not one of them.
        /// </summary>
        public bool UseVendorPath(string deviceKey)
        {
            if (_matrix != null) return true;
            var id = DeviceIdentity.FromPath(Path);
            var layout = RazerMatrixLayout.Build(id.VendorId, id.ProductId, Lamps.Select(l => l.X).ToList(), Lamps.Select(l => l.Y).ToList(), Lamps.Select(l => l.KeyUsage).ToList());
            _matrix = RazerMatrix.Open(deviceKey, layout);
            return _matrix != null;
        }

        public bool UsesVendorPath => _matrix != null;

        /// <summary>Takes the lights over from the keyboard's own effect. Nothing is stored in the keyboard.</summary>
        public bool BeginControl()
        {
            if (_controlling) return true;
            if (_matrix != null) { _controlling = true; return true; }
            _controlling = SetAutonomous(false);
            return _controlling;
        }

        /// <summary>Repeats the take-over, in case the keyboard went back to its own effect meanwhile.</summary>
        public bool RenewControl() => _controlling && (_matrix != null ? _matrix.ShowFrame() : SetAutonomous(false));

        /// <summary>Hands the lights back to the keyboard (its built-in effect or whatever its software chooses).</summary>
        public void EndControl()
        {
            if (!_controlling) return;
            _controlling = false;
            if (_matrix != null) { _matrix.Release(); return; }
            try { SetAutonomous(true); } catch { }
        }

        private static uint Level(byte value, int levels) => levels <= 0 || levels == 255 ? value : (uint)Math.Round(value * levels / 255.0);

        /// <summary>Shows one colour per lamp. Returns false when the keyboard stopped answering.</summary>
        public bool SetColors(Rgb[] colors)
        {
            if (!_controlling || _handle.IsInvalid || _handle.IsClosed) return false;
            if (_matrix != null) return _matrix.SetColors(colors, _frames++ % 30 == 0);
            int total = Math.Min(colors.Length, Lamps.Count), slots = _slotId.Count;
            var countField = _multi.First(ULampCount);
            var flagsField = _multi.First(UFlags);
            for (int start = 0; start < total; start += slots)
            {
                int n = Math.Min(slots, total - start);
                Array.Clear(_frame, 0, _frame.Length);
                _frame[0] = (byte)_multi.Id;
                if (countField != null) SetBits(_frame, countField.BitOffset, countField.BitSize, (uint)n);
                if (flagsField != null) SetBits(_frame, flagsField.BitOffset, flagsField.BitSize, start + n >= total ? 1u : 0u);
                for (int k = 0; k < n; k++)
                {
                    var lamp = Lamps[start + k];
                    var c = colors[start + k];
                    SetBits(_frame, _slotId[k].Key, _slotId[k].Value, (uint)lamp.Index);
                    SetBits(_frame, _slotR[k].Key, _slotR[k].Value, Level(c.R, lamp.RedLevels));
                    SetBits(_frame, _slotG[k].Key, _slotG[k].Value, Level(c.G, lamp.GreenLevels));
                    SetBits(_frame, _slotB[k].Key, _slotB[k].Value, Level(c.B, lamp.BlueLevels));
                    if (k < _slotI.Count) SetBits(_frame, _slotI[k].Key, _slotI[k].Value, (uint)Math.Max(1, lamp.IntensityLevels));
                }
                if (!Send(_multi, _frame)) return false;
            }
            return true;
        }

        public string Describe() =>
            Lamps.Count + " lamps, " + Lamps.Count(l => l.KeyUsage != 0) + " under keys, " + (Width / 1000) + " × " + (Height / 1000) + " mm, " +
            SlotsPerReport + " lamps per update, fastest update every " + (MinUpdateIntervalMicroseconds / 1000.0).ToString("0.#") + " ms";

        public void Dispose()
        {
            EndControl();
            _matrix?.Dispose();
            _handle.Dispose();
        }
    }
}
