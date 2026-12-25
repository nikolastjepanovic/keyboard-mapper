using System;
using System.Collections.Generic;

namespace KeyboardMapper.Core.Model
{
    /// <summary>
    /// Where each light of a Razer keyboard sits in the grid its own lighting command addresses. Some Razer keyboards
    /// describe their lights through the open LampArray standard but only show colours sent with Razer's command, so
    /// the description (position and key of every lamp) is used to fill the grid. Only models whose grid is known
    /// are listed; the grid of the BlackWidow V4 is the one OpenRGB documents.
    /// </summary>
    public sealed class RazerMatrixLayout
    {
        public int Rows { get; private set; }
        /// <summary>Columns of each row.</summary>
        public int[] Columns { get; private set; }
        /// <summary>Lamp shown by each cell, [row][column]; -1 for a cell without a light.</summary>
        public int[][] Lamp { get; private set; }

        public static bool Supports(int vendorId, int productId) => vendorId == 0x1532 && productId == 0x0287;

        // Column of each key (HID keyboard usage) when Esc sits in column 0; the same for every full-size Razer keyboard.
        private static readonly Dictionary<int, int> Column = BuildColumns();

        private static Dictionary<int, int> BuildColumns()
        {
            var c = new Dictionary<int, int>();
            Action<int, int[]> run = (first, usages) => { for (int i = 0; i < usages.Length; i++) c[usages[i]] = first + i; };
            run(0, new[] { 0x29 });
            run(2, new[] { 0x3A, 0x3B, 0x3C, 0x3D, 0x3E, 0x3F, 0x40, 0x41, 0x42, 0x43, 0x44, 0x45, 0x46, 0x47, 0x48 });
            run(0, new[] { 0x35, 0x1E, 0x1F, 0x20, 0x21, 0x22, 0x23, 0x24, 0x25, 0x26, 0x27, 0x2D, 0x2E, 0x2A, 0x49, 0x4A, 0x4B, 0x53, 0x54, 0x55, 0x56 });
            run(0, new[] { 0x2B, 0x14, 0x1A, 0x08, 0x15, 0x17, 0x1C, 0x18, 0x0C, 0x12, 0x13, 0x2F, 0x30, 0x31, 0x4C, 0x4D, 0x4E, 0x5F, 0x60, 0x61, 0x57 });
            run(0, new[] { 0x39, 0x04, 0x16, 0x07, 0x09, 0x0A, 0x0B, 0x0D, 0x0E, 0x0F, 0x33, 0x34, 0x32, 0x28 });
            run(17, new[] { 0x5C, 0x5D, 0x5E });
            run(0, new[] { 0xE1, 0x64, 0x1D, 0x1B, 0x06, 0x19, 0x05, 0x11, 0x10, 0x36, 0x37, 0x38 });
            c[0xE5] = 13; c[0x52] = 15;
            run(17, new[] { 0x59, 0x5A, 0x5B, 0x58 });
            run(0, new[] { 0xE0, 0xE3, 0xE2 });
            c[0x2C] = 6; c[0xE6] = 10; c[0xE7] = 11; c[0x65] = 12; c[0xE4] = 13;
            run(14, new[] { 0x50, 0x51, 0x4F });
            c[0x62] = 18; c[0x63] = 19;
            return c;
        }

        /// <summary>
        /// Builds the grid of a supported keyboard from its lamp description (positions in any unit, y growing downwards).
        /// Returns null when the description does not look like the expected keyboard.
        /// </summary>
        public static RazerMatrixLayout Build(int vendorId, int productId, IList<int> x, IList<int> y, IList<int> keyUsage)
        {
            if (!Supports(vendorId, productId) || x == null || x.Count != y.Count || x.Count != keyUsage.Count) return null;
            const int keyRows = 6, columns = 23, firstKeyColumn = 2, macroColumn = 1, edgeLights = 9;

            // Key rows are found from the keys themselves: every key lamp belongs to the row whose keys it is level with.
            var rowY = new List<double>();
            var keyed = new List<int>();
            for (int i = 0; i < x.Count; i++) if (keyUsage[i] != 0 && Column.ContainsKey(keyUsage[i])) keyed.Add(i);
            if (keyed.Count < 60) return null;
            int minX = int.MaxValue, maxX = int.MinValue, minY = int.MaxValue, maxY = int.MinValue;
            foreach (var i in keyed)
            {
                minX = Math.Min(minX, x[i]); maxX = Math.Max(maxX, x[i]);
                minY = Math.Min(minY, y[i]); maxY = Math.Max(maxY, y[i]);
            }
            double pitch = (maxY - minY) / (double)(keyRows - 1);
            if (pitch <= 0) return null;
            Func<int, int> rowOf = i => Math.Max(0, Math.Min(keyRows - 1, (int)Math.Floor((y[i] - minY) / pitch + 0.3)));

            var layout = new RazerMatrixLayout { Rows = keyRows + 2, Columns = new int[keyRows + 2], Lamp = new int[keyRows + 2][] };
            for (int r = 0; r < layout.Rows; r++)
            {
                layout.Columns[r] = r < keyRows ? columns : edgeLights;
                layout.Lamp[r] = new int[layout.Columns[r]];
                for (int c = 0; c < layout.Columns[r]; c++) layout.Lamp[r][c] = -1;
            }
            foreach (var i in keyed) layout.Lamp[rowOf(i)][firstKeyColumn + Column[keyUsage[i]]] = i;

            // Lights that are not under a standard key: macro column on the left, media keys top right, the keyboard's
            // own Fn key, and the two light strips along the edges.
            double keyPitch = (maxX - minX) / 20.0;
            var left = new List<int>();
            var right = new List<int>();
            for (int i = 0; i < x.Count; i++)
            {
                if (keyUsage[i] != 0 && Column.ContainsKey(keyUsage[i])) continue;
                if (x[i] < minX - keyPitch * 1.5) { left.Add(i); continue; }
                if (x[i] > maxX + keyPitch * 0.5) { right.Add(i); continue; }
                int row = rowOf(i);
                if (x[i] < minX - keyPitch * 0.4) { layout.Lamp[row][macroColumn] = i; continue; }
                // Anything else takes the free cell closest to where it sits between its neighbours.
                int best = -1;
                double bestDistance = double.MaxValue;
                for (int c = firstKeyColumn; c < columns; c++)
                {
                    if (layout.Lamp[row][c] != -1) continue;
                    double expected = minX + (c - firstKeyColumn) * keyPitch;
                    double distance = Math.Abs(expected - x[i]);
                    if (distance < bestDistance) { bestDistance = distance; best = c; }
                }
                if (best >= 0) layout.Lamp[row][best] = i;
            }
            left.Sort((a, b) => y[a].CompareTo(y[b]));
            right.Sort((a, b) => y[a].CompareTo(y[b]));
            for (int k = 0; k < edgeLights; k++)
            {
                if (left.Count > 0) layout.Lamp[keyRows][k] = left[Math.Min(left.Count - 1, k * left.Count / edgeLights)];
                if (right.Count > 0) layout.Lamp[keyRows + 1][k] = right[Math.Min(right.Count - 1, k * right.Count / edgeLights)];
            }
            return layout;
        }
    }
}
