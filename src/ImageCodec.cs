using System;
using System.Collections.Generic;

namespace QrLink
{
    /// <summary>
    /// Predicts each yes/no decision from what came before and stores it in as few bits as possible
    /// (context mixing with an arithmetic coder). Integer arithmetic only: reader/codec.js must make
    /// exactly the same predictions, so change both files together.
    /// </summary>
    internal sealed class BitCoder
    {
        public const int Inputs = 8;
        private static readonly int[] Point =
        {
            // 65536 / (1 + e^-x) for x = -12 .. 12 in steps of 0.5
            1,1,1,2,3,5,8,13,22,36,60,98,162,267,439,720,1179,1919,3108,4971,7812,11955,17625,24743,32768,
            40793,47911,53581,57724,60565,62428,63617,64357,64816,65097,65269,65374,65438,65476,65500,65514,65523,65528,65531,65533,65534,65535,65535,65535
        };
        private static readonly int[] Squash = MakeSquash();
        private static readonly short[] Stretch = MakeStretch();
        private static readonly int[] Rate = MakeRate();

        /// <summary>One hash per input. The caller sets these before each symbol.</summary>
        public readonly int[] H = new int[Inputs];

        private readonly int shift;
        private readonly ushort[][] chance = new ushort[Inputs][];
        private readonly byte[][] seen = new byte[Inputs][];
        private readonly int[] weight;
        private readonly int[] slot = new int[Inputs];
        private readonly int[] vote = new int[Inputs];
        private readonly List<byte> output = new List<byte>();
        private uint low, high = 0xFFFFFFFF;

        public BitCoder(int tableBits, int sets)
        {
            shift = 32 - tableBits;
            for (int i = 0; i < Inputs; i++)
            {
                chance[i] = new ushort[1 << tableBits];
                seen[i] = new byte[1 << tableBits];
                for (int k = 0; k < chance[i].Length; k++) chance[i][k] = 32768;
            }
            weight = new int[Inputs * sets];
            for (int i = 0; i < weight.Length; i++) weight[i] = 11468;
        }

        private static int[] MakeSquash()
        {
            int[] squash = new int[6145];
            for (int i = 0; i <= 6144; i++)
            {
                int k = i >> 7, f = i & 127;
                int v = k >= 48 ? Point[48] : (Point[k] * (128 - f) + Point[k + 1] * f) >> 7;
                squash[i] = Math.Min(65519, Math.Max(16, v));
            }
            return squash;
        }

        private static short[] MakeStretch()
        {
            short[] stretch = new short[65536];
            for (int p = 0, s = 0; p < 65536; p++)
            {
                while (s < 6144 && Squash[s] < p) s++;
                stretch[p] = (short)(s - 3072);
            }
            return stretch;
        }

        private static int[] MakeRate()
        {
            int[] rate = new int[256];
            for (int n = 0; n < 256; n++) rate[n] = 163840 / (n * 10 + 16);
            return rate;
        }

        /// <summary>Stores one decision. The node tells the decisions within one symbol apart; the set selects mixer weights.</summary>
        public void Code(int node, int set, bool bit)
        {
            unchecked
            {
                int start = set * Inputs, salt = (node + 1) * 0x2F0B4C47;
                long dot = 0;
                for (int i = 0; i < Inputs; i++)
                {
                    int k = (int)((uint)((H[i] + salt) * (int)0x9E3779B1) >> shift);
                    slot[i] = k;
                    vote[i] = Stretch[chance[i][k]];
                    dot += (long)weight[start + i] * vote[i];
                }
                int p = Squash[(int)Math.Max(-3072, Math.Min(3072, dot >> 16)) + 3072];
                uint middle = low + (uint)((ulong)(high - low) * (uint)p >> 16);
                if (bit) high = middle; else low = middle + 1;
                while ((low ^ high) >> 24 == 0)
                {
                    output.Add((byte)(high >> 24));
                    low <<= 8;
                    high = high << 8 | 255;
                }
                int error = (bit ? 65536 : 0) - p;
                for (int i = 0; i < Inputs; i++)
                {
                    int w = weight[start + i] + (vote[i] * error >> 14);
                    weight[start + i] = Math.Max(-524288, Math.Min(524288, w));
                    int k = slot[i], v = chance[i][k], n = seen[i][k];
                    chance[i][k] = (ushort)(v + (((bit ? 65535 : 0) - v) * Rate[n] >> 14));
                    if (n < 255) seen[i][k] = (byte)(n + 1);
                }
            }
        }

        public byte[] Finish()
        {
            for (int i = 24; i >= 0; i -= 8) output.Add((byte)(low >> i));
            while (output.Count > 0 && output[output.Count - 1] == 0) output.RemoveAt(output.Count - 1); // the reader supplies zeros
            return output.ToArray();
        }

        public static int Mix(int a, int b)
        {
            unchecked { return (a ^ (b + 0x5BD1E995 + (a << 6) + (int)((uint)a >> 2))) * 0x5BD1E995; }
        }

        public static int Mix(int a, int b, int c) { return Mix(Mix(a, b), c); }
        public static int Mix(int a, int b, int c, int d) { return Mix(Mix(Mix(a, b), c), d); }
    }

    /// <summary>A compressed image and how it will look after it is restored.</summary>
    internal sealed class PackedImage
    {
        public byte[] Data;
        public int Width, Height;
        public int[] Restored; // 0xRRGGBB
    }

    /// <summary>
    /// Lossy image compression in two styles. "Text" keeps every pixel in place and only reduces the
    /// number of colours, so letters keep sharp edges. "Photo" drops fine detail as JPEG does.
    /// Layout: version (1), style, width and height (2 bytes each, low byte first), then
    /// text: colours - 1, the colours as RGB, coded pixels; photo: step size, coded blocks.
    /// </summary>
    internal static class ImageCodec
    {
        public const int MaxSide = 4096;
        public const int Levels = 5;
        private const byte FormatVersion = 1;
        private static readonly int[] Colours = { 4, 8, 16, 32, 64 };
        private static readonly int[] Steps = { 54, 36, 24, 16, 10 };

        /// <summary>True for screenshots and drawings: many neighbouring pixels have exactly the same colour.</summary>
        public static bool LooksLikeText(int[] rgb, int width, int height)
        {
            long same = 0, all = 0;
            for (int y = 0; y < height; y++)
                for (int x = 1; x < width; x++, all++)
                    if (rgb[y * width + x] == rgb[y * width + x - 1]) same++;
            return same * 100 >= all * 45;
        }

        public static PackedImage Pack(int[] rgb, int width, int height, bool text, int level)
        {
            if (width < 1 || height < 1 || width > MaxSide || height > MaxSide) throw new ArgumentException("The image is too large.");
            PackedImage result = new PackedImage();
            result.Width = width;
            result.Height = height;
            result.Restored = new int[rgb.Length];
            List<byte> data = new List<byte>();
            data.Add(FormatVersion);
            data.Add((byte)(text ? 1 : 2));
            data.Add((byte)width); data.Add((byte)(width >> 8));
            data.Add((byte)height); data.Add((byte)(height >> 8));
            if (text) PackText(rgb, result, Colours[level], data);
            else PackPhoto(rgb, result, Steps[level], data);
            result.Data = data.ToArray();
            return result;
        }

        // ---- Text style ----

        private static void PackText(int[] rgb, PackedImage image, int maxColours, List<byte> data)
        {
            int w = image.Width, h = image.Height;
            int[] palette = Palette.Choose(rgb, maxColours);
            byte[] pixels = Palette.Apply(rgb, w, h, palette);
            for (int i = 0; i < pixels.Length; i++) image.Restored[i] = palette[pixels[i]];
            data.Add((byte)(palette.Length - 1));
            foreach (int c in palette) { data.Add((byte)(c >> 16)); data.Add((byte)(c >> 8)); data.Add((byte)c); }
            BitCoder coder = new BitCoder(20, 48);
            CodePixels(coder, pixels, w, h, palette.Length);
            data.AddRange(coder.Finish());
        }

        private static void CodePixels(BitCoder coder, byte[] source, int w, int h, int colours)
        {
            // A border of zeros replaces range checks: 6 pixels on each side and 5 rows above.
            const int side = 6, above = 5;
            int stride = w + side * 2;
            byte[] px = new byte[stride * (h + above)];
            int depth = 0;
            while (1 << depth < colours) depth++;
            int[] H = coder.H;
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int o = (y + above) * stride + x + side, n1 = o - stride, n2 = n1 - stride, n3 = n2 - stride, n4 = n3 - stride, n5 = n4 - stride;
                    int W = px[o - 1], N = px[n1], NW = px[n1 - 1], NE = px[n1 + 1], WW = px[o - 2], NN = px[n2];
                    int c = BitCoder.Mix(W, N, 1); H[0] = c;
                    c = BitCoder.Mix(c, NW, NE); H[1] = c;
                    c = BitCoder.Mix(c, WW, NN); H[2] = c;
                    c = BitCoder.Mix(BitCoder.Mix(c, px[n1 + 2], px[n1 - 2]), px[n2 + 1], px[n2 - 1]); H[3] = c;
                    c = BitCoder.Mix(BitCoder.Mix(c, px[o - 3], px[n1 + 3]), px[n1 - 3], px[n2 + 2], px[n2 - 2]);
                    c = BitCoder.Mix(c, px[n3], px[n3 - 1], px[n3 + 1]); H[4] = c;
                    for (int i = 4; i < 7; i++) c = BitCoder.Mix(c, px[o - i], px[n1 + i]);
                    for (int i = -3; i < 4; i++) c = BitCoder.Mix(c, px[n4 + i], px[n5 + i]);
                    H[5] = c;
                    H[6] = BitCoder.Mix(W, WW, 7);
                    H[7] = BitCoder.Mix(N, NN, 8);
                    int set = (W == N ? 1 : 0) + (N == NE ? 2 : 0) + (W == NW ? 4 : 0) + (WW == W ? 8 : 0);
                    byte v = source[y * w + x];
                    px[o] = v;
                    coder.Code(0, set, v == W);
                    if (v == W) continue;
                    if (N != W)
                    {
                        coder.Code(1, 16 + set, v == N);
                        if (v == N) continue;
                    }
                    int node = 1;
                    for (int b = depth - 1; b >= 0; b--)
                    {
                        int bit = v >> b & 1;
                        coder.Code(1 + node, 32 + Math.Min(15, node), bit == 1);
                        node = node * 2 + bit;
                    }
                }
        }

        // ---- Photo style ----

        private static readonly int[] Zigzag = MakeZigzag();
        private static readonly double[,] Wave = MakeWave();

        private static int[] MakeZigzag()
        {
            int[] order = new int[64];
            for (int s = 0, n = 0; s < 15; s++)
                for (int i = 0; i <= s; i++)
                {
                    int row = s % 2 == 1 ? i : s - i, column = s - row;
                    if (row < 8 && column < 8) order[n++] = row * 8 + column;
                }
            return order;
        }

        private static double[,] MakeWave()
        {
            double[,] wave = new double[8, 8];
            for (int k = 0; k < 8; k++)
                for (int n = 0; n < 8; n++)
                    wave[k, n] = Math.Sqrt((k == 0 ? 1 : 2) / 8.0) * Math.Cos((2 * n + 1) * k * Math.PI / 16);
            return wave;
        }

        private static int StepFor(int step, bool colour, int at)
        {
            int factor = 100 + 12 * ((at >> 3) + (at & 7));
            return Math.Max(1, (step * (colour ? 16 : 10) * factor + 500) / 1000);
        }

        private static void PackPhoto(int[] rgb, PackedImage image, int step, List<byte> data)
        {
            int w = image.Width, h = image.Height, cw = (w + 1) / 2, ch = (h + 1) / 2;
            double[] luma = new double[w * h];
            double[][] small = { new double[cw * ch], new double[cw * ch] };
            int[] count = new int[cw * ch];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int p = rgb[y * w + x], s = y / 2 * cw + x / 2;
                    double r = p >> 16 & 255, g = p >> 8 & 255, b = p & 255;
                    luma[y * w + x] = 0.299 * r + 0.587 * g + 0.114 * b - 128;
                    small[0][s] += -0.168736 * r - 0.331264 * g + 0.5 * b;
                    small[1][s] += 0.5 * r - 0.418688 * g - 0.081312 * b;
                    count[s]++;
                }
            for (int i = 0; i < count.Length; i++) { small[0][i] /= count[i]; small[1][i] /= count[i]; }

            data.Add((byte)step);
            BitCoder coder = new BitCoder(18, 13);
            double[] y2 = CodePlane(coder, luma, w, h, step, 0);
            double[] cb = CodePlane(coder, small[0], cw, ch, step, 1);
            double[] cr = CodePlane(coder, small[1], cw, ch, step, 2);
            data.AddRange(coder.Finish());

            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    double l = y2[y * w + x] + 128, b = Between(cb, cw, ch, x, y), r = Between(cr, cw, ch, x, y);
                    image.Restored[y * w + x] = Clamp(l + 1.402 * r) << 16 | Clamp(l - 0.344136 * b - 0.714136 * r) << 8 | Clamp(l + 1.772 * b);
                }
        }

        private static int Clamp(double v) { return v <= 0 ? 0 : v >= 255 ? 255 : (int)(v + 0.5); }

        /// <summary>Reads a half-size colour plane at a full-size position, blending the nearest four values.</summary>
        private static double Between(double[] plane, int w, int h, int x, int y)
        {
            int x0 = x / 2, y0 = y / 2;
            int x1 = Math.Max(0, Math.Min(w - 1, x0 + (x % 2 == 0 ? -1 : 1))), y1 = Math.Max(0, Math.Min(h - 1, y0 + (y % 2 == 0 ? -1 : 1)));
            return (plane[y0 * w + x0] * 9 + plane[y0 * w + x1] * 3 + plane[y1 * w + x0] * 3 + plane[y1 * w + x1]) / 16;
        }

        /// <summary>Transforms, rounds and codes one plane. Returns the plane as the reader will restore it.</summary>
        private static double[] CodePlane(BitCoder coder, double[] plane, int w, int h, int step, int number)
        {
            int bw = (w + 7) / 8, bh = (h + 7) / 8;
            int[] q = new int[bw * bh * 64];
            double[] restored = new double[w * h];
            double[] block = new double[64], half = new double[64];
            int[] steps = new int[64];
            for (int i = 0; i < 64; i++) steps[i] = StepFor(step, number > 0, i);
            for (int by = 0; by < bh; by++)
                for (int bx = 0; bx < bw; bx++)
                {
                    int o = (by * bw + bx) * 64;
                    for (int i = 0; i < 64; i++)
                        block[i] = plane[Math.Min(h - 1, by * 8 + (i >> 3)) * w + Math.Min(w - 1, bx * 8 + (i & 7))];
                    Transform(block, half, true);
                    for (int i = 0; i < 64; i++)
                    {
                        // Rounding small values down saves many bits for little visible loss.
                        int v = (int)(Math.Abs(block[i]) / steps[i] + (i == 0 ? 0.5 : 0.36));
                        q[o + i] = block[i] < 0 ? -v : v;
                        block[i] = q[o + i] * steps[i];
                    }
                    Transform(block, half, false);
                    for (int i = 0; i < 64; i++)
                    {
                        int x = bx * 8 + (i & 7), y = by * 8 + (i >> 3);
                        if (x < w && y < h) restored[y * w + x] = block[i];
                    }
                }
            CodeBlocks(coder, q, bw, bh, number);
            return restored;
        }

        private static void Transform(double[] a, double[] t, bool forward)
        {
            for (int pass = 0; pass < 2; pass++) // rows, then columns; each pass also swaps the two
            {
                for (int r = 0; r < 8; r++)
                    for (int k = 0; k < 8; k++)
                    {
                        double sum = 0;
                        for (int n = 0; n < 8; n++) sum += a[r * 8 + n] * (forward ? Wave[k, n] : Wave[n, k]);
                        t[k * 8 + r] = sum;
                    }
                Array.Copy(t, a, 64);
            }
        }

        private static int Size(int v) { return Math.Min(v < 0 ? -v : v, 15); }
        private static int Limit(int v, int most) { return Math.Max(-most, Math.Min(most, v)); }

        private static void CodeBlocks(BitCoder coder, int[] q, int bw, int bh, int plane)
        {
            int[] H = coder.H;
            int[] ends = new int[bw * bh];
            int colour = plane > 0 ? 1 : 0;
            for (int by = 0; by < bh; by++)
                for (int bx = 0; bx < bw; bx++)
                {
                    int b = by * bw + bx, o = b * 64;
                    bool left = bx > 0, up = by > 0, upRight = up && bx + 1 < bw, upLeft = up && left;
                    int el = left ? ends[b - 1] : 0, eu = up ? ends[b - bw] : 0;
                    int around = el + eu + (upRight ? ends[b - bw + 1] : 0) + (upLeft ? ends[b - bw - 1] : 0);
                    int end = 64;
                    while (end > 0 && q[o + Zigzag[end - 1]] == 0) end--;
                    ends[b] = end;
                    H[0] = BitCoder.Mix(plane, 901);
                    H[1] = BitCoder.Mix(plane, el, 902);
                    H[2] = BitCoder.Mix(plane, eu, 903);
                    H[3] = BitCoder.Mix(plane, (el + eu) >> 2, 904);
                    H[4] = BitCoder.Mix(plane, el >> 2, eu >> 2, 905);
                    H[5] = BitCoder.Mix(plane, around >> 3, 906);
                    H[6] = 906;
                    H[7] = 907;
                    for (int i = 6, node = 1; i >= 0; i--)
                    {
                        int bit = end >> i & 1;
                        coder.Code(node, 0, bit == 1);
                        node = node * 2 + bit;
                    }

                    int sum = 0, count = 0;
                    for (int i = end - 1; i >= 0; i--)
                    {
                        int z = Zigzag[i], r = z >> 3, c = z & 7, a = o + z;
                        int l = left ? q[a - 64] : 0, u = up ? q[a - 64 * bw] : 0;
                        int ur = upRight ? q[a - 64 * bw + 64] : 0, ul = upLeft ? q[a - 64 * bw - 64] : 0;
                        if (i == 0)
                        {
                            CodeAverage(coder, q[a], l, u, ul, left, up, sum, plane);
                            continue;
                        }
                        int inside = 2 * (c < 7 ? Size(q[a + 1]) : 0) + 2 * (r < 7 ? Size(q[a + 8]) : 0) + (c < 7 && r < 7 ? Size(q[a + 9]) : 0)
                            + (c < 6 ? Size(q[a + 2]) : 0) + (r < 6 ? Size(q[a + 16]) : 0);
                        int outside = Size(l) * 2 + Size(u) * 2 + Size(ur) + Size(ul), place = plane * 64 + z;
                        H[0] = BitCoder.Mix(place, 11);
                        H[1] = BitCoder.Mix(place, Math.Min(outside, 20), 12);
                        H[2] = BitCoder.Mix(place, Math.Min(inside, 20), 13);
                        H[3] = BitCoder.Mix(colour, Math.Min(inside, 15), Math.Min(outside, 15), 14);
                        H[4] = BitCoder.Mix(place, Limit(l, 3), Limit(u, 3), 15);
                        H[5] = BitCoder.Mix(place, Math.Min(sum, 24), Math.Min(end - i, 8), 16);
                        H[6] = BitCoder.Mix(colour + (r == 0 ? 2 : 0) + (c == 0 ? 4 : 0), Math.Min(sum, 30), Math.Min(count, 12), 17);
                        H[7] = BitCoder.Mix(BitCoder.Mix(colour, i >> 2, Math.Min(outside, 8)), Math.Min(inside, 8), Math.Min(sum >> 1, 8));
                        int v = q[a];
                        if (i != end - 1) coder.Code(0, 1 + Math.Min(i >> 3, 3), v != 0);
                        if (v == 0) continue;
                        CodeNumber(coder, v, 2, 5);
                        sum += Size(v);
                        count++;
                    }
                }
        }

        /// <summary>The average of a block is stored as the difference from a neighbour.</summary>
        private static void CodeAverage(BitCoder coder, int v, int l, int u, int ul, bool left, bool up, int sum, int plane)
        {
            int guess = !left ? u : !up ? l : Math.Abs(u - ul) < Math.Abs(l - ul) ? l : u;
            int change = Math.Min(9, (Math.Abs(l - ul) + Math.Abs(u - ul)) >> 1);
            int[] H = coder.H;
            H[0] = BitCoder.Mix(plane, 21);
            H[1] = BitCoder.Mix(plane, change, 22);
            H[2] = BitCoder.Mix(plane, Math.Min(sum, 30), 23);
            H[3] = BitCoder.Mix(plane, Math.Min(sum >> 2, 8), change, 24);
            H[4] = BitCoder.Mix(plane, Limit(u - l, 9), 25);
            H[5] = BitCoder.Mix(plane, Size(l - ul), 26);
            H[6] = BitCoder.Mix(plane, Size(u - ul), 27);
            H[7] = BitCoder.Mix(plane, l + u - 2 * guess, 28);
            int d = v - guess;
            coder.Code(200, 9, d != 0);
            if (d != 0) CodeNumber(coder, d, 210, 10);
        }

        /// <summary>Codes a number that is not zero: sign, then size one by one up to 20, then the rest in binary.</summary>
        private static void CodeNumber(BitCoder coder, int v, int node, int set)
        {
            coder.Code(node, set + 2, v < 0);
            int size = Math.Abs(v), k = 1;
            while (k < 20)
            {
                coder.Code(node + 1 + k, set + (k == 1 ? 0 : 1), size > k);
                if (size <= k) return;
                k++;
            }
            int rest = size - 19, bits = 0;
            while (bits < 14)
            {
                bool more = rest >> (bits + 1) != 0;
                coder.Code(node + 24 + bits, set + 1, more);
                if (!more) break;
                bits++;
            }
            for (int b = bits - 1; b >= 0; b--) coder.Code(node + 40 + b, set + 1, (rest >> b & 1) == 1);
        }
    }

    /// <summary>Chooses a few colours that represent an image well.</summary>
    internal static class Palette
    {
        private sealed class Entry { public int R, G, B, Colour, Count, Group; public double Weight; }

        private static int Distance(int r, int g, int b, int colour)
        {
            r -= colour >> 16 & 255; g -= colour >> 8 & 255; b -= colour & 255;
            return 3 * r * r + 4 * g * g + 2 * b * b;
        }

        public static int[] Choose(int[] rgb, int most)
        {
            Dictionary<int, int> counts = new Dictionary<int, int>();
            foreach (int c in rgb) { int n; counts.TryGetValue(c, out n); counts[c] = n + 1; }
            if (counts.Count > 20000) counts = Coarser(rgb);

            List<Entry> entries = new List<Entry>();
            foreach (KeyValuePair<int, int> pair in counts)
            {
                Entry e = new Entry();
                e.Colour = pair.Key; e.Count = pair.Value;
                e.R = pair.Key >> 16 & 255; e.G = pair.Key >> 8 & 255; e.B = pair.Key & 255;
                e.Weight = Math.Pow(pair.Value, 0.7); // so that small areas in their own colour still count
                entries.Add(e);
            }
            entries.Sort(delegate(Entry a, Entry b) { return a.Count != b.Count ? b.Count - a.Count : a.Colour - b.Colour; });

            // Start with the most common colour, then keep adding the one that is served worst so far.
            List<int> palette = new List<int>();
            int[] nearest = new int[entries.Count];
            for (int i = 0; i < nearest.Length; i++) nearest[i] = int.MaxValue;
            int next = 0;
            while (palette.Count < most)
            {
                palette.Add(entries[next].Colour);
                double worst = 0;
                for (int i = 0; i < entries.Count; i++)
                {
                    Entry e = entries[i];
                    nearest[i] = Math.Min(nearest[i], Distance(e.R, e.G, e.B, entries[next].Colour));
                    double loss = nearest[i] * e.Weight;
                    if (loss > worst) { worst = loss; }
                }
                if (worst == 0) break;
                for (int i = 0; i < entries.Count; i++) if (nearest[i] * entries[i].Weight == worst) { next = i; break; }
            }

            for (int round = 0; round < 12; round++)
            {
                foreach (Entry e in entries) e.Group = Nearest(e.R, e.G, e.B, palette);
                bool changed = false;
                double[,] sums = new double[palette.Count, 4];
                Entry[] top = new Entry[palette.Count];
                long[] total = new long[palette.Count];
                foreach (Entry e in entries)
                {
                    int g = e.Group;
                    sums[g, 0] += e.R * e.Weight; sums[g, 1] += e.G * e.Weight; sums[g, 2] += e.B * e.Weight; sums[g, 3] += e.Weight;
                    total[g] += e.Count;
                    if (top[g] == null) top[g] = e; // entries are sorted by count
                }
                for (int g = 0; g < palette.Count; g++)
                {
                    if (top[g] == null) continue;
                    // A colour that dominates its group, such as the background, is kept exactly.
                    int c = top[g].Count * 5L >= total[g] * 2 ? top[g].Colour
                        : (int)(sums[g, 0] / sums[g, 3] + 0.5) << 16 | (int)(sums[g, 1] / sums[g, 3] + 0.5) << 8 | (int)(sums[g, 2] / sums[g, 3] + 0.5);
                    if (c != palette[g]) { palette[g] = c; changed = true; }
                }
                if (!changed) break;
            }
            // Similar brightness next to each other helps the coder.
            List<int> result = new List<int>(new HashSet<int>(palette));
            result.Sort(delegate(int a, int b) { int d = Brightness(a) - Brightness(b); return d != 0 ? d : a - b; });
            return result.ToArray();
        }

        private static int Brightness(int c) { return 3 * (c >> 16 & 255) + 6 * (c >> 8 & 255) + (c & 255); }

        private static Dictionary<int, int> Coarser(int[] rgb)
        {
            Dictionary<int, int[]> cells = new Dictionary<int, int[]>();
            Dictionary<int, int> result = new Dictionary<int, int>();
            foreach (int c in rgb)
            {
                int[] cell;
                int key = c & 0xF8F8F8;
                if (!cells.TryGetValue(key, out cell)) cells[key] = cell = new int[4];
                cell[0] += c >> 16 & 7; cell[1] += c >> 8 & 7; cell[2] += c & 7; cell[3]++;
            }
            foreach (KeyValuePair<int, int[]> pair in cells)
            {
                int[] s = pair.Value;
                result[pair.Key + (s[0] / s[3] << 16) + (s[1] / s[3] << 8) + s[2] / s[3]] = s[3];
            }
            return result;
        }

        private static int Nearest(int r, int g, int b, IList<int> palette)
        {
            int best = 0, bestDistance = int.MaxValue;
            for (int i = 0; i < palette.Count; i++)
            {
                int d = Distance(r, g, b, palette[i]);
                if (d < bestDistance) { best = i; bestDistance = d; }
            }
            return best;
        }

        /// <summary>
        /// Gives each pixel its palette number. When the colour of the pixel to the left or above is
        /// almost as close, it is used instead, because repeats cost next to nothing.
        /// </summary>
        public static byte[] Apply(int[] rgb, int w, int h, int[] palette)
        {
            const int tolerance = 900; // about 10 steps of 255 in each colour
            byte[] result = new byte[rgb.Length];
            Dictionary<int, byte> known = new Dictionary<int, byte>();
            for (int y = 0, i = 0; y < h; y++)
                for (int x = 0; x < w; x++, i++)
                {
                    int c = rgb[i], r = c >> 16 & 255, g = c >> 8 & 255, b = c & 255;
                    byte best;
                    if (!known.TryGetValue(c, out best)) known[c] = best = (byte)Nearest(r, g, b, palette);
                    int allowed = Distance(r, g, b, palette[best]) + tolerance;
                    if (x > 0 && Distance(r, g, b, palette[result[i - 1]]) <= allowed) best = result[i - 1];
                    else if (y > 0 && Distance(r, g, b, palette[result[i - w]]) <= allowed) best = result[i - w];
                    result[i] = best;
                }
            return result;
        }
    }
}
