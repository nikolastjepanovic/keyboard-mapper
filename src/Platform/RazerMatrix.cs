using System;
using KeyboardMapper.Core.Model;
using KeyboardMapper.Core.Storage;
using Microsoft.Win32.SafeHandles;

namespace KeyboardMapper.Platform
{
    /// <summary>
    /// Shows colours on a Razer keyboard with Razer's own "custom frame" command, for models that describe their lights
    /// through LampArray but do not show what is sent that way. Nothing is stored in the keyboard: the frame lives in its
    /// working memory and is gone when it is unplugged.
    /// </summary>
    internal sealed class RazerMatrix : IDisposable
    {
        private const int ReportLength = 91;
        private const byte Transaction = 0x1F;
        private readonly SafeFileHandle _handle;
        private readonly RazerMatrixLayout _layout;
        private readonly byte[][] _sent;
        private bool _active;

        private RazerMatrix(SafeFileHandle handle, RazerMatrixLayout layout)
        {
            _handle = handle;
            _layout = layout;
            _sent = new byte[layout.Rows][];
        }

        public static RazerMatrix Open(string deviceKey, RazerMatrixLayout layout)
        {
            if (layout == null) return null;
            try
            {
                var handle = VendorKeyMode.OpenControl(deviceKey);
                return handle == null ? null : new RazerMatrix(handle, layout);
            }
            catch (Exception ex) { Log.Error("Opening Razer lighting", ex); return null; }
        }

        private bool Send(byte commandClass, byte command, byte dataSize, byte[] arguments)
        {
            var report = new byte[ReportLength];
            report[2] = Transaction;
            report[6] = dataSize;
            report[7] = commandClass;
            report[8] = command;
            Array.Copy(arguments, 0, report, 9, Math.Min(arguments.Length, 80));
            byte crc = 0;
            for (int i = 3; i <= 88; i++) crc ^= report[i];
            report[89] = crc;
            lock (VendorKeyMode.Gate) return NativeMethods.HidD_SetFeature(_handle, report, report.Length);
        }

        /// <summary>Tells the keyboard to show the frame it was given instead of its own effect.</summary>
        public bool ShowFrame()
        {
            _active = Send(0x0F, 0x02, 0x0C, new byte[] { 0x00, 0x00, 0x08 });
            return _active;
        }

        /// <summary>Sends one colour per lamp; rows that did not change are skipped unless <paramref name="all"/> is set.</summary>
        public bool SetColors(Rgb[] colors, bool all)
        {
            if (_handle.IsInvalid || _handle.IsClosed) return false;
            for (int row = 0; row < _layout.Rows; row++)
            {
                int columns = _layout.Columns[row];
                var arguments = new byte[5 + columns * 3];
                arguments[2] = (byte)row;
                arguments[3] = 0;
                arguments[4] = (byte)(columns - 1);
                for (int c = 0; c < columns; c++)
                {
                    int lamp = _layout.Lamp[row][c];
                    if (lamp < 0 || lamp >= colors.Length) continue;
                    arguments[5 + c * 3] = colors[lamp].R;
                    arguments[6 + c * 3] = colors[lamp].G;
                    arguments[7 + c * 3] = colors[lamp].B;
                }
                if (!all && _sent[row] != null && Same(_sent[row], arguments)) continue;
                if (!Send(0x0F, 0x03, 0x47, arguments)) return false;
                _sent[row] = arguments;
            }
            return _active || ShowFrame();
        }

        private static bool Same(byte[] a, byte[] b)
        {
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
            return true;
        }

        /// <summary>Gives the lights back: the keyboard runs a colour cycle of its own again.</summary>
        public void Release()
        {
            if (!_active) return;
            _active = false;
            try { Send(0x0F, 0x02, 0x06, new byte[] { 0x01, 0x05, 0x03 }); } catch { }
        }

        public void Dispose()
        {
            Release();
            _handle.Dispose();
        }
    }
}
