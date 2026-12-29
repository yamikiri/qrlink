using System;
using System.Collections.Generic;
using System.Text;

namespace QrLink
{
    /// <summary>
    /// A self-contained QR Code (Model 2) encoder, byte and alphanumeric modes, versions 1 to 40.
    /// It makes no network calls. Text is stored as UTF-8. When it has non-ASCII characters the
    /// code also says so (ECI 26), because some readers otherwise guess a different encoding.
    /// </summary>
    public sealed class QrCode
    {
        /// <summary>Number of modules on each side.</summary>
        public int Size { get; private set; }
        public int Version { get; private set; }
        /// <summary>Error correction level: 0 = L, 1 = M, 2 = Q, 3 = H.</summary>
        public int Level { get; private set; }

        private bool[,] dark;      // [row, column]
        private bool[,] reserved;  // finder, timing, alignment, format and version areas

        public bool IsDark(int row, int column) { return dark[row, column]; }

        // Tables from ISO/IEC 18004, indexed [level][version - 1].
        private static readonly byte[][] EccPerBlock =
        {
            new byte[] {7,10,15,20,26,18,20,24,30,18,20,24,26,30,22,24,28,30,28,28,28,28,30,30,26,28,30,30,30,30,30,30,30,30,30,30,30,30,30,30},
            new byte[] {10,16,26,18,24,16,18,22,22,26,30,22,22,24,24,28,28,26,26,26,26,28,28,28,28,28,28,28,28,28,28,28,28,28,28,28,28,28,28,28},
            new byte[] {13,22,18,26,18,24,18,22,20,24,28,26,24,20,30,24,28,28,26,30,28,30,30,30,30,28,30,30,30,30,30,30,30,30,30,30,30,30,30,30},
            new byte[] {17,28,22,16,22,28,26,26,24,28,24,28,22,24,24,30,28,28,26,28,30,24,30,30,30,30,30,30,30,30,30,30,30,30,30,30,30,30,30,30}
        };
        private static readonly byte[][] BlockCount =
        {
            new byte[] {1,1,1,1,1,2,2,2,2,4,4,4,4,4,6,6,6,6,7,8,8,9,9,10,12,12,12,13,14,15,16,17,18,19,19,20,21,22,24,25},
            new byte[] {1,1,1,2,2,4,4,4,5,5,5,8,9,9,10,10,11,13,14,16,17,17,18,20,21,23,25,26,28,29,31,33,35,37,38,40,43,45,47,49},
            new byte[] {1,1,2,2,4,4,6,6,8,8,8,10,12,16,12,17,16,18,21,20,23,23,25,27,29,34,34,35,38,40,43,45,48,51,53,56,59,62,65,68},
            new byte[] {1,1,2,4,4,4,5,6,8,8,11,11,16,16,18,16,19,21,25,25,25,34,30,32,35,37,40,42,45,48,51,54,57,60,63,66,70,74,77,81}
        };
        // The two-bit level code used in the format information.
        private static readonly int[] FormatLevelBits = { 1, 0, 3, 2 };

        private QrCode() { }

        /// <summary>
        /// Encodes text at level M or better, or at level L when it only fits there.
        /// Returns null when the text is too long for any QR code.
        /// </summary>
        public static QrCode TryEncode(string text)
        {
            byte[] data = new UTF8Encoding(false).GetBytes(text);
            int header = data.Length == text.Length ? 4 : 16; // mode bits, plus the UTF-8 marker if needed
            int level = 1;
            int version = SmallestVersion(data.Length, header, level);
            if (version == 0)
            {
                level = 0;
                version = SmallestVersion(data.Length, header, level);
            }
            if (version == 0) return null;
            // Use spare room in this version for stronger error correction.
            while (level < 3 && Fits(data.Length, header, version, level + 1)) level++;

            return Build(MakeDataCodewords(data, header, version, level), version, level);
        }

        private const string AlphanumericSet = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ $%*+-./:";

        private static int AlphanumericLengthBits(int version) { return version < 10 ? 9 : version < 27 ? 11 : 13; }

        /// <summary>How many characters fit in a code of this version in the denser alphanumeric mode, at level L.</summary>
        public static int AlphanumericCapacity(int version)
        {
            int bits = DataCodewords(version, 0) * 8 - 4 - AlphanumericLengthBits(version);
            return bits / 11 * 2 + (bits % 11 >= 6 ? 1 : 0);
        }

        /// <summary>
        /// Encodes digits, capital letters and " $%*+-./:" in alphanumeric mode, in a code of the given
        /// version or larger, with the strongest error correction that fits.
        /// </summary>
        public static QrCode EncodeAlphanumeric(string text, int version)
        {
            while (version <= 40 && text.Length > AlphanumericCapacity(version)) version++;
            if (version > 40) throw new ArgumentException("The text is too long for a QR code.");
            List<bool> bits = new List<bool>();
            AppendBits(bits, 2, 4);
            AppendBits(bits, text.Length, AlphanumericLengthBits(version));
            for (int i = 0; i < text.Length; i += 2)
            {
                int value = AlphanumericSet.IndexOf(text[i]);
                int second = i + 1 < text.Length ? AlphanumericSet.IndexOf(text[i + 1]) : 0;
                if (value < 0 || second < 0) throw new ArgumentException("A character does not fit alphanumeric mode.");
                if (i + 1 < text.Length) AppendBits(bits, value * 45 + second, 11);
                else AppendBits(bits, value, 6);
            }
            int level = 0;
            while (level < 3 && bits.Count <= DataCodewords(version, level + 1) * 8) level++;
            return Build(Pad(bits, DataCodewords(version, level) * 8), version, level);
        }

        private static QrCode Build(byte[] codewords, int version, int level)
        {
            QrCode qr = new QrCode();
            qr.Version = version;
            qr.Level = level;
            qr.Size = version * 4 + 17;
            qr.dark = new bool[qr.Size, qr.Size];
            qr.reserved = new bool[qr.Size, qr.Size];
            qr.DrawFunctionPatterns();
            qr.DrawData(AddErrorCorrection(codewords, version, level));
            qr.ApplyBestMask();
            return qr;
        }

        private static int SmallestVersion(int byteCount, int header, int level)
        {
            for (int v = 1; v <= 40; v++)
                if (Fits(byteCount, header, v, level)) return v;
            return 0;
        }

        private static bool Fits(int byteCount, int header, int version, int level)
        {
            return header + LengthBits(version) + byteCount * 8L <= DataCodewords(version, level) * 8L;
        }

        private static int LengthBits(int version) { return version < 10 ? 8 : 16; }

        private static int RawModules(int version)
        {
            int n = (16 * version + 128) * version + 64;
            if (version >= 2)
            {
                int align = version / 7 + 2;
                n -= (25 * align - 10) * align - 55;
                if (version >= 7) n -= 36;
            }
            return n;
        }

        private static int DataCodewords(int version, int level)
        {
            return RawModules(version) / 8 - EccPerBlock[level][version - 1] * BlockCount[level][version - 1];
        }

        private static byte[] MakeDataCodewords(byte[] data, int header, int version, int level)
        {
            int capacity = DataCodewords(version, level) * 8;
            List<bool> bits = new List<bool>(capacity);
            if (header == 16)
            {
                AppendBits(bits, 7, 4);  // ECI mode
                AppendBits(bits, 26, 8); // UTF-8
            }
            AppendBits(bits, 4, 4); // byte mode
            AppendBits(bits, data.Length, LengthBits(version));
            foreach (byte b in data) AppendBits(bits, b, 8);
            return Pad(bits, capacity);
        }

        private static byte[] Pad(List<bool> bits, int capacity)
        {
            AppendBits(bits, 0, Math.Min(4, capacity - bits.Count));
            AppendBits(bits, 0, (8 - bits.Count % 8) % 8);
            for (int pad = 0xEC; bits.Count < capacity; pad ^= 0xEC ^ 0x11) AppendBits(bits, pad, 8);

            byte[] result = new byte[bits.Count / 8];
            for (int i = 0; i < bits.Count; i++)
                if (bits[i]) result[i >> 3] |= (byte)(0x80 >> (i & 7));
            return result;
        }

        private static void AppendBits(List<bool> bits, int value, int count)
        {
            for (int i = count - 1; i >= 0; i--) bits.Add(((value >> i) & 1) != 0);
        }

        // ---- Reed-Solomon error correction ----

        private static byte[] AddErrorCorrection(byte[] data, int version, int level)
        {
            int blocks = BlockCount[level][version - 1];
            int eccLength = EccPerBlock[level][version - 1];
            int total = RawModules(version) / 8;
            int shortBlocks = blocks - total % blocks;
            int shortData = total / blocks - eccLength;
            byte[] generator = Generator(eccLength);

            byte[][] dataBlocks = new byte[blocks][];
            byte[][] eccBlocks = new byte[blocks][];
            int offset = 0;
            for (int b = 0; b < blocks; b++)
            {
                dataBlocks[b] = new byte[shortData + (b < shortBlocks ? 0 : 1)];
                Array.Copy(data, offset, dataBlocks[b], 0, dataBlocks[b].Length);
                offset += dataBlocks[b].Length;
                eccBlocks[b] = Remainder(dataBlocks[b], generator);
            }

            byte[] result = new byte[total];
            int n = 0;
            for (int i = 0; i <= shortData; i++)
                for (int b = 0; b < blocks; b++)
                    if (i < dataBlocks[b].Length) result[n++] = dataBlocks[b][i];
            for (int i = 0; i < eccLength; i++)
                for (int b = 0; b < blocks; b++)
                    result[n++] = eccBlocks[b][i];
            return result;
        }

        private static byte[] Generator(int degree)
        {
            byte[] g = new byte[degree];
            g[degree - 1] = 1;
            byte root = 1;
            for (int i = 0; i < degree; i++)
            {
                for (int j = 0; j < degree; j++)
                {
                    g[j] = Multiply(g[j], root);
                    if (j + 1 < degree) g[j] ^= g[j + 1];
                }
                root = Multiply(root, 2);
            }
            return g;
        }

        private static byte[] Remainder(byte[] data, byte[] generator)
        {
            byte[] r = new byte[generator.Length];
            foreach (byte b in data)
            {
                byte factor = (byte)(b ^ r[0]);
                Array.Copy(r, 1, r, 0, r.Length - 1);
                r[r.Length - 1] = 0;
                for (int i = 0; i < r.Length; i++) r[i] ^= Multiply(generator[i], factor);
            }
            return r;
        }

        private static byte Multiply(byte x, byte y)
        {
            int z = 0;
            for (int i = 7; i >= 0; i--)
            {
                z = (z << 1) ^ ((z >> 7) * 0x11D);
                z ^= ((y >> i) & 1) * x;
            }
            return (byte)z;
        }

        // ---- Drawing ----

        private void SetFunction(int row, int column, bool isDark)
        {
            dark[row, column] = isDark;
            reserved[row, column] = true;
        }

        private void DrawFunctionPatterns()
        {
            for (int i = 0; i < Size; i++)
            {
                SetFunction(6, i, i % 2 == 0);
                SetFunction(i, 6, i % 2 == 0);
            }
            DrawFinder(3, 3);
            DrawFinder(3, Size - 4);
            DrawFinder(Size - 4, 3);

            int[] at = AlignmentPositions();
            for (int i = 0; i < at.Length; i++)
                for (int j = 0; j < at.Length; j++)
                {
                    bool onFinder = (i == 0 && j == 0) || (i == 0 && j == at.Length - 1) || (i == at.Length - 1 && j == 0);
                    if (onFinder) continue;
                    for (int dr = -2; dr <= 2; dr++)
                        for (int dc = -2; dc <= 2; dc++)
                            SetFunction(at[i] + dr, at[j] + dc, Math.Max(Math.Abs(dr), Math.Abs(dc)) != 1);
                }

            DrawFormat(0); // reserves the area; the real mask is written later
            DrawVersion();
        }

        private void DrawFinder(int row, int column)
        {
            for (int dr = -4; dr <= 4; dr++)
                for (int dc = -4; dc <= 4; dc++)
                {
                    int r = row + dr, c = column + dc;
                    if (r < 0 || c < 0 || r >= Size || c >= Size) continue;
                    int ring = Math.Max(Math.Abs(dr), Math.Abs(dc));
                    SetFunction(r, c, ring != 2 && ring != 4);
                }
        }

        private int[] AlignmentPositions()
        {
            if (Version == 1) return new int[0];
            int count = Version / 7 + 2;
            int step = (Version * 8 + count * 3 + 5) / (count * 4 - 4) * 2;
            int[] result = new int[count];
            result[0] = 6;
            for (int i = count - 1, p = Size - 7; i >= 1; i--, p -= step) result[i] = p;
            return result;
        }

        private void DrawFormat(int mask)
        {
            int data = FormatLevelBits[Level] << 3 | mask;
            int rem = data;
            for (int i = 0; i < 10; i++) rem = (rem << 1) ^ ((rem >> 9) * 0x537);
            int bits = (data << 10 | rem) ^ 0x5412;

            for (int i = 0; i <= 5; i++) SetFunction(i, 8, Bit(bits, i));
            SetFunction(7, 8, Bit(bits, 6));
            SetFunction(8, 8, Bit(bits, 7));
            SetFunction(8, 7, Bit(bits, 8));
            for (int i = 9; i < 15; i++) SetFunction(8, 14 - i, Bit(bits, i));

            for (int i = 0; i < 8; i++) SetFunction(8, Size - 1 - i, Bit(bits, i));
            for (int i = 8; i < 15; i++) SetFunction(Size - 15 + i, 8, Bit(bits, i));
            SetFunction(Size - 8, 8, true);
        }

        private void DrawVersion()
        {
            if (Version < 7) return;
            int rem = Version;
            for (int i = 0; i < 12; i++) rem = (rem << 1) ^ ((rem >> 11) * 0x1F25);
            int bits = Version << 12 | rem;
            for (int i = 0; i < 18; i++)
            {
                int a = Size - 11 + i % 3, b = i / 3;
                SetFunction(b, a, Bit(bits, i));
                SetFunction(a, b, Bit(bits, i));
            }
        }

        private static bool Bit(int value, int index) { return ((value >> index) & 1) != 0; }

        private void DrawData(byte[] codewords)
        {
            int i = 0;
            for (int right = Size - 1; right >= 1; right -= 2)
            {
                if (right == 6) right = 5;
                for (int step = 0; step < Size; step++)
                {
                    bool upward = ((right + 1) & 2) == 0;
                    int row = upward ? Size - 1 - step : step;
                    for (int j = 0; j < 2; j++)
                    {
                        int column = right - j;
                        if (reserved[row, column] || i >= codewords.Length * 8) continue;
                        dark[row, column] = Bit(codewords[i >> 3], 7 - (i & 7));
                        i++;
                    }
                }
            }
        }

        // ---- Masking ----

        private void ApplyMask(int mask)
        {
            for (int r = 0; r < Size; r++)
                for (int c = 0; c < Size; c++)
                    if (!reserved[r, c] && MaskBit(mask, r, c)) dark[r, c] = !dark[r, c];
        }

        private static bool MaskBit(int mask, int r, int c)
        {
            switch (mask)
            {
                case 0: return (r + c) % 2 == 0;
                case 1: return r % 2 == 0;
                case 2: return c % 3 == 0;
                case 3: return (r + c) % 3 == 0;
                case 4: return (r / 2 + c / 3) % 2 == 0;
                case 5: return r * c % 2 + r * c % 3 == 0;
                case 6: return (r * c % 2 + r * c % 3) % 2 == 0;
                default: return ((r + c) % 2 + r * c % 3) % 2 == 0;
            }
        }

        private void ApplyBestMask()
        {
            int best = 0, bestPenalty = int.MaxValue;
            for (int m = 0; m < 8; m++)
            {
                ApplyMask(m);
                DrawFormat(m);
                int p = Penalty();
                if (p < bestPenalty) { best = m; bestPenalty = p; }
                ApplyMask(m); // applying a mask twice removes it
            }
            ApplyMask(best);
            DrawFormat(best);
        }

        private int Penalty()
        {
            int penalty = 0, darkCount = 0;
            for (int i = 0; i < Size; i++)
            {
                penalty += LinePenalty(i, true) + LinePenalty(i, false);
                for (int j = 0; j < Size; j++)
                {
                    if (dark[i, j]) darkCount++;
                    if (i + 1 < Size && j + 1 < Size && dark[i, j] == dark[i, j + 1]
                        && dark[i, j] == dark[i + 1, j] && dark[i, j] == dark[i + 1, j + 1]) penalty += 3;
                }
            }
            int total = Size * Size;
            penalty += Math.Abs(darkCount * 20 - total * 10) / total * 10;
            return penalty;
        }

        private int LinePenalty(int index, bool isRow)
        {
            int penalty = 0, run = 0, window = 0;
            bool last = false;
            for (int k = 0; k < Size; k++)
            {
                bool d = isRow ? dark[index, k] : dark[k, index];
                if (k > 0 && d == last) run++; else run = 1;
                last = d;
                if (run == 5) penalty += 3; else if (run > 5) penalty++;
                window = ((window << 1) | (d ? 1 : 0)) & 0x7FF;
                if (k >= 10 && (window == 0x5D0 || window == 0x05D)) penalty += 40;
            }
            return penalty;
        }
    }
}
