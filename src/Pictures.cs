using System;
using System.Collections.Specialized;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace QrLink
{
    /// <summary>Loads pictures from files and the clipboard, and converts them to and from plain pixels.</summary>
    internal static class Pictures
    {
        public static Bitmap FromFile(string path)
        {
            using (MemoryStream stream = new MemoryStream(File.ReadAllBytes(path))) return FromStream(stream);
        }

        private static Bitmap FromStream(Stream stream)
        {
            using (Image image = Image.FromStream(stream))
            {
                Bitmap copy = Copy(image);
                Turn(copy, image);
                return copy;
            }
        }

        /// <summary>A copy that no longer depends on the file or the clipboard.</summary>
        private static Bitmap Copy(Image image)
        {
            Bitmap copy = new Bitmap(image.Width, image.Height, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(copy))
            {
                g.CompositingMode = CompositingMode.SourceCopy;
                g.InterpolationMode = InterpolationMode.NearestNeighbor;
                g.PixelOffsetMode = PixelOffsetMode.Half;
                g.DrawImage(image, new Rectangle(0, 0, image.Width, image.Height), 0, 0, image.Width, image.Height, GraphicsUnit.Pixel);
            }
            return copy;
        }

        /// <summary>Phone photos often say "turn me" instead of storing the pixels upright.</summary>
        private static void Turn(Bitmap copy, Image original)
        {
            const int orientation = 0x112;
            if (Array.IndexOf(original.PropertyIdList, orientation) < 0) return;
            RotateFlipType[] turns =
            {
                RotateFlipType.RotateNoneFlipNone, RotateFlipType.RotateNoneFlipX, RotateFlipType.Rotate180FlipNone, RotateFlipType.Rotate180FlipX,
                RotateFlipType.Rotate90FlipX, RotateFlipType.Rotate90FlipNone, RotateFlipType.Rotate270FlipX, RotateFlipType.Rotate270FlipNone
            };
            byte[] value = original.GetPropertyItem(orientation).Value;
            if (value.Length > 0 && value[0] >= 1 && value[0] <= 8) copy.RotateFlip(turns[value[0] - 1]);
        }

        /// <summary>The picture on the clipboard, also when it is a copied picture file. Null when there is none.</summary>
        public static Bitmap FromClipboard()
        {
            IDataObject data = Clipboard.GetDataObject();
            if (data == null) return null;
            // Browsers and image editors add a PNG, which keeps transparent areas correct.
            MemoryStream png = data.GetDataPresent("PNG", false) ? data.GetData("PNG", false) as MemoryStream : null;
            if (png != null)
            {
                try { return FromStream(png); }
                catch (ArgumentException) { } // not readable: use the plain bitmap
            }
            if (Clipboard.ContainsImage())
            {
                using (Image image = Clipboard.GetImage())
                    if (image != null) return Copy(image);
            }
            if (Clipboard.ContainsFileDropList())
            {
                StringCollection files = Clipboard.GetFileDropList();
                if (files.Count > 0)
                {
                    try { return FromFile(files[0]); }
                    catch (ArgumentException) { } // some other kind of file
                }
            }
            return null;
        }

        /// <summary>Scales to the given size and returns 0xRRGGBB pixels. Transparent areas become white.</summary>
        public static int[] Pixels(Bitmap source, Size size, out int width, out int height)
        {
            width = size.Width;
            height = size.Height;
            using (Bitmap flat = new Bitmap(width, height, PixelFormat.Format32bppRgb))
            {
                using (Graphics g = Graphics.FromImage(flat))
                using (ImageAttributes edges = new ImageAttributes())
                {
                    g.Clear(Color.White);
                    bool same = size == source.Size;
                    g.InterpolationMode = same ? InterpolationMode.NearestNeighbor : InterpolationMode.HighQualityBicubic;
                    g.PixelOffsetMode = PixelOffsetMode.Half;
                    edges.SetWrapMode(WrapMode.TileFlipXY); // no dark line at the border
                    g.DrawImage(source, new Rectangle(0, 0, width, height), 0, 0, source.Width, source.Height, GraphicsUnit.Pixel, edges);
                }
                int[] rgb = new int[width * height];
                BitmapData bits = flat.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
                try { for (int y = 0; y < height; y++) Marshal.Copy(new IntPtr(bits.Scan0.ToInt64() + (long)y * bits.Stride), rgb, y * width, width); }
                finally { flat.UnlockBits(bits); }
                for (int i = 0; i < rgb.Length; i++) rgb[i] &= 0xFFFFFF;
                return rgb;
            }
        }

        public static Bitmap FromPixels(int[] rgb, int width, int height)
        {
            Bitmap result = new Bitmap(width, height, PixelFormat.Format32bppRgb);
            BitmapData bits = result.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.WriteOnly, PixelFormat.Format32bppRgb);
            try { for (int y = 0; y < height; y++) Marshal.Copy(rgb, y * width, new IntPtr(bits.Scan0.ToInt64() + (long)y * bits.Stride), width); }
            finally { result.UnlockBits(bits); }
            return result;
        }
    }
}
