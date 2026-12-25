using System;
using System.IO;
using KeyboardMapper.Core.Storage;
using Microsoft.Win32.SafeHandles;

namespace KeyboardMapper.Platform
{
    /// <summary>
    /// Reads input reports straight from one HID collection. Needed for collections Raw Input cannot be asked for
    /// (top-level usage 0), which is where some keyboards report their macro keys. Reading does not take the
    /// reports away from anyone else, and nothing is ever written.
    /// </summary>
    internal sealed class HidReader : IDisposable
    {
        private readonly FileStream _stream;
        private readonly byte[] _buffer;
        private readonly Action<HidReader, byte[]> _onReport;
        private volatile bool _closed;

        public string Path { get; }
        public string DeviceKey { get; }
        public IntPtr Source { get; }
        public int UsagePage { get; }
        public int Usage { get; }

        private HidReader(FileStream stream, int length, DeviceInterface itf, string deviceKey, Action<HidReader, byte[]> onReport)
        {
            _stream = stream;
            _buffer = new byte[length];
            _onReport = onReport;
            Path = itf.Path;
            DeviceKey = deviceKey;
            Source = itf.Handle;
            UsagePage = itf.UsagePage;
            Usage = itf.Usage;
        }

        /// <summary>Null when the collection has no input reports or cannot be opened (another program holds it).</summary>
        public static HidReader Open(DeviceInterface itf, string deviceKey, Action<HidReader, byte[]> onReport)
        {
            SafeFileHandle handle = null;
            try
            {
                handle = NativeMethods.CreateFile(itf.Path, 0x80000000 /* GENERIC_READ */, 3 /* share read + write */, IntPtr.Zero,
                    3 /* OPEN_EXISTING */, 0x40000000 /* FILE_FLAG_OVERLAPPED */, IntPtr.Zero);
                if (handle == null || handle.IsInvalid) return null;
                int length = 0;
                IntPtr preparsed;
                if (NativeMethods.HidD_GetPreparsedData(handle, out preparsed))
                {
                    try
                    {
                        var caps = new byte[64];
                        if (NativeMethods.HidP_GetCaps(preparsed, caps) == 0x00110000 /* HIDP_STATUS_SUCCESS */) length = BitConverter.ToUInt16(caps, 4);
                    }
                    finally { NativeMethods.HidD_FreePreparsedData(preparsed); }
                }
                if (length < 2 || length > 64) { handle.Dispose(); return null; }
                var reader = new HidReader(new FileStream(handle, FileAccess.Read, 1, true), length, itf, deviceKey, onReport);
                reader.Next();
                return reader;
            }
            catch (Exception ex)
            {
                Log.Error("Opening a HID collection for reading", ex);
                try { handle?.Dispose(); } catch { }
                return null;
            }
        }

        private void Next()
        {
            if (_closed) return;
            try { _stream.BeginRead(_buffer, 0, _buffer.Length, Done, null); }
            catch { _closed = true; } // unplugged
        }

        private void Done(IAsyncResult result)
        {
            int read;
            try { read = _stream.EndRead(result); }
            catch { _closed = true; return; }
            if (_closed || read <= 0) return;
            var copy = new byte[read];
            Buffer.BlockCopy(_buffer, 0, copy, 0, read);
            try { _onReport(this, copy); } catch { }
            Next();
        }

        public void Dispose()
        {
            _closed = true;
            try { _stream.Dispose(); } catch { }
        }
    }
}
