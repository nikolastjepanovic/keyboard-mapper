using System;
using System.Collections.Generic;

namespace KeyboardMapper.Core.Model
{
    /// <summary>
    /// Reports that list "the keys held right now" as codes (first byte: report id). Two keys held together must not
    /// look like a third key, so only the codes that were added since the previous report count as presses.
    /// </summary>
    public static class KeyListReport
    {
        /// <summary>Codes present in <paramref name="current"/> but not in <paramref name="previous"/>, in report order, each once.</summary>
        public static List<byte> NewlyPressed(byte[] previous, byte[] current, int length)
        {
            var added = new List<byte>();
            if (current == null) return added;
            length = Math.Min(length, current.Length);
            for (int i = 1; i < length; i++)
            {
                byte code = current[i];
                if (code == 0 || added.Contains(code)) continue;
                if (previous != null && previous.Length > 1 && Array.IndexOf(previous, code, 1) >= 0) continue; // still held
                added.Add(code);
            }
            return added;
        }

        public static bool AllReleased(byte[] report, int length)
        {
            if (report == null) return true;
            for (int i = 1; i < Math.Min(length, report.Length); i++) if (report[i] != 0) return false;
            return true;
        }

        /// <summary>The report this key sends when it is pressed alone.</summary>
        public static byte[] Single(byte reportId, byte code, int length)
        {
            var single = new byte[Math.Max(2, length)];
            single[0] = reportId;
            single[1] = code;
            return single;
        }
    }
}
