using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace QrLink
{
    /// <summary>
    /// Turns a picture into a series of QR codes and steps through them. Also shows one QR code for a copied link.
    /// </summary>
    internal sealed class ImageWindow : Form
    {
        /// <summary>The phone page that reads the codes. The same page is in the download as qr-image-reader.html.</summary>
        private const string ReaderPage = "https://yamikiri.github.io/qrlink-reader/";
        private const string Hint = "Copy an image or a link, or take a screenshot, then select one of the clipboard buttons.\n\nYou can also open a picture file or drop one here.";
        private const int PhotoSide = 1200;           // automatic size for photos
        private const double MostPixels = 8000000;    // keeps the phone page within its memory
        private static readonly int[] QrVersions = { 15, 22, 30 };
        private static readonly int[] Percent = { 0, 100, 75, 50, 35, 25 };

        private readonly QrView view = new QrView();
        private readonly Label position = new Label();
        private readonly Button previous = new Button();
        private readonly Button next = new Button();
        private readonly Button play = new Button();
        private readonly Button reader = new Button();
        private readonly PictureBox preview = new PictureBox();
        private readonly Label facts = new Label();
        private readonly ComboBox style = new ComboBox();
        private readonly ComboBox detail = new ComboBox();
        private readonly ComboBox size = new ComboBox();
        private readonly ComboBox density = new ComboBox();
        private readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
        private readonly float dpi;

        private Bitmap source;
        private PackedImage packed;
        private bool packedAsText;
        private string imageFacts = "";
        private string link; // the copied link, while its code is on show
        private List<string> codes = new List<string>();
        private int index;
        private bool showingReader, busy, again;

        public ImageWindow()
        {
            using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) dpi = g.DpiX / 96f;
            Font = SystemFonts.MessageBoxFont;
            Text = "QrLink - Image or link to QR codes";
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            BackColor = Color.White;
            StartPosition = FormStartPosition.CenterScreen;
            KeyPreview = true;
            AllowDrop = true;

            view.Dock = DockStyle.Fill;

            TableLayoutPanel steps = new TableLayoutPanel();
            steps.Dock = DockStyle.Bottom;
            steps.AutoSize = true;
            steps.Padding = new Padding(Px(8));
            steps.ColumnCount = 4;
            steps.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            steps.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            steps.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            steps.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            Setup(previous, "< Previous", delegate { Stop(); Step(-1); });
            Setup(next, "Next >", delegate { Stop(); Step(1); });
            Setup(play, "Play", delegate { if (timer.Enabled) Stop(); else Play(); });
            foreach (Button b in new Button[] { previous, next, play }) b.MinimumSize = new Size(Px(96), Px(36));
            position.Dock = DockStyle.Fill;
            position.TextAlign = ContentAlignment.MiddleCenter;
            position.Font = new Font(Font.FontFamily, Font.Size * 1.3f, FontStyle.Bold);
            steps.Controls.Add(previous, 0, 0);
            steps.Controls.Add(position, 1, 0);
            steps.Controls.Add(next, 2, 0);
            steps.Controls.Add(play, 3, 0);

            TableLayoutPanel side = new TableLayoutPanel();
            side.Dock = DockStyle.Right;
            side.Width = Px(290);
            side.Padding = new Padding(Px(12));
            side.BackColor = SystemColors.Control;
            side.ColumnCount = 2;
            side.RowCount = 1;
            side.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            side.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            Button paste = new Button(), pasteLink = new Button(), open = new Button();
            Setup(paste, "Image from clipboard", delegate { PasteImage(); });
            Setup(pasteLink, "Link from clipboard", delegate { PasteLink(); });
            Setup(open, "Open image...", delegate { PickFile(); });
            Setup(reader, "Show phone reader link", delegate { Stop(); showingReader = link != null ? codes.Count == 0 : !showingReader; link = null; ShowCode(); });
            AddWide(side, paste);
            AddWide(side, pasteLink);
            AddWide(side, open);
            AddChoice(side, "Kind", style, 0, "Automatic", "Text or screenshot", "Photo");
            AddChoice(side, "Detail", detail, 2, "Lowest, fewest codes", "Low", "Medium", "High", "Highest, most codes");
            AddChoice(side, "Size", size, 0, "Automatic", "100%", "75%", "50%", "35%", "25%");
            AddChoice(side, "Codes", density, 1, "Easier to scan, more codes", "Normal", "Harder to scan, fewer codes");
            preview.Dock = DockStyle.Fill;
            preview.SizeMode = PictureBoxSizeMode.Zoom;
            preview.BackColor = SystemColors.ControlDark;
            preview.Margin = new Padding(Px(3), Px(12), Px(3), Px(3));
            preview.AccessibleName = "Restored image";
            preview.Click += delegate { ShowFullSize(); };
            AddWide(side, preview);
            for (int i = 0; i < 7; i++) side.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            side.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            side.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            side.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            facts.AutoSize = true;
            facts.UseMnemonic = false; // links contain &
            facts.MaximumSize = new Size(Px(260), 0);
            facts.MinimumSize = new Size(0, Px(70));
            facts.Margin = new Padding(Px(3), Px(6), Px(3), Px(6));
            AddWide(side, facts);
            AddWide(side, reader);

            Controls.Add(view);
            Controls.Add(steps);
            Controls.Add(side);

            Rectangle area = Screen.FromPoint(Cursor.Position).WorkingArea;
            ClientSize = new Size(Math.Min(area.Width - Px(40), Px(290 + 680)), Math.Min(area.Height - Px(60), Px(680 + 56)));
            MinimumSize = new Size(Px(600), Px(520));

            timer.Interval = 900;
            timer.Tick += delegate { Step(1); };
            DragEnter += delegate(object s, DragEventArgs e) { if (e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effect = DragDropEffects.Copy; };
            DragDrop += delegate(object s, DragEventArgs e)
            {
                string[] files = e.Data.GetData(DataFormats.FileDrop) as string[];
                if (files != null && files.Length > 0) OpenFile(files[0]);
            };
            ShowCode();
            ActiveControl = paste;
        }

        private int Px(int value) { return (int)Math.Round(value * dpi); }

        private static void Setup(Button b, string text, EventHandler click)
        {
            b.Text = text;
            b.AutoSize = true;
            b.UseVisualStyleBackColor = true;
            b.Click += click;
        }

        private void AddWide(TableLayoutPanel panel, Control control)
        {
            if (control is Button) { control.AutoSize = false; control.Height = Px(34); control.Dock = DockStyle.Fill; }
            panel.Controls.Add(control, 0, panel.RowCount - 1);
            panel.SetColumnSpan(control, 2);
            panel.RowCount++;
        }

        private void AddChoice(TableLayoutPanel panel, string name, ComboBox box, int chosen, params string[] choices)
        {
            Label label = new Label();
            label.Text = name;
            label.AutoSize = true;
            label.Anchor = AnchorStyles.Left;
            box.DropDownStyle = ComboBoxStyle.DropDownList;
            box.Items.AddRange(choices);
            box.SelectedIndex = chosen;
            box.Dock = DockStyle.Fill;
            box.AccessibleName = name;
            box.SelectedIndexChanged += delegate { link = null; if (box == density) SplitCodes(); else Pack(); };
            panel.Controls.Add(label, 0, panel.RowCount - 1);
            panel.Controls.Add(box, 1, panel.RowCount - 1);
            panel.RowCount++;
        }

        // ---- Keys ----

        protected override bool ProcessCmdKey(ref Message m, Keys keys)
        {
            bool choosing = ActiveControl is ComboBox;
            switch (keys)
            {
                case Keys.Control | Keys.V: PasteAny(); return true;
                case Keys.Control | Keys.O: PickFile(); return true;
                case Keys.Right: case Keys.PageDown: if (choosing) break; Stop(); Step(1); return true;
                case Keys.Left: case Keys.PageUp: if (choosing) break; Stop(); Step(-1); return true;
                case Keys.Escape: if (choosing && ((ComboBox)ActiveControl).DroppedDown) break; Close(); return true;
            }
            return base.ProcessCmdKey(ref m, keys);
        }

        // ---- Getting a picture ----

        private void PasteImage()
        {
            Bitmap image;
            try { image = Pictures.FromClipboard(); }
            catch (Exception) { Say("The clipboard could not be read. Try again."); return; }
            if (image == null) Say("There is no image on the clipboard. Copy an image or take a screenshot (Windows+Shift+S), then try again.");
            else Use(image);
        }

        private static string LinkOnClipboard()
        {
            return Clipboard.ContainsText() ? Links.FindIn(Clipboard.GetText()) : null;
        }

        /// <summary>Shows a copied link as a QR code. It does not open the link.</summary>
        private void PasteLink()
        {
            string copied;
            try { copied = LinkOnClipboard(); }
            catch (Exception) { Say("The clipboard could not be read. Try again."); return; }
            if (copied == null)
            {
                Say("There is no link on the clipboard. Copy a link that starts with http:// or https://, then try again.");
                return;
            }
            Stop();
            link = copied;
            ShowCode();
        }

        /// <summary>Ctrl+V takes an image if there is one, otherwise a link.</summary>
        private void PasteAny()
        {
            bool isLink;
            try { isLink = !Clipboard.ContainsImage() && LinkOnClipboard() != null; }
            catch (Exception) { isLink = false; }
            if (isLink) PasteLink(); else PasteImage();
        }

        private void PickFile()
        {
            using (OpenFileDialog dialog = new OpenFileDialog())
            {
                dialog.Title = "Choose an image";
                dialog.Filter = "Images|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff|All files|*.*";
                if (dialog.ShowDialog(this) == DialogResult.OK) OpenFile(dialog.FileName);
            }
        }

        private void OpenFile(string path)
        {
            try { Use(Pictures.FromFile(path)); }
            catch (IOException e) { Say(e.Message); }
            catch (UnauthorizedAccessException e) { Say(e.Message); }
            catch (Exception) { Say("Windows cannot read " + Path.GetFileName(path) + " as an image. Open it in another program, copy it, and use \"Image from clipboard\"."); }
        }

        private void Say(string text)
        {
            MessageBox.Show(this, text, "QrLink", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        private void Use(Bitmap image)
        {
            if (source != null) source.Dispose();
            source = image;
            index = 0;
            link = null;
            showingReader = true; // the series starts with the code that opens the reader page
            Stop();
            Pack();
        }

        // ---- Making the codes ----

        private Size TargetSize(bool text)
        {
            int percent = Percent[size.SelectedIndex];
            double factor = percent / 100.0;
            if (percent == 0) factor = text ? 1 : Math.Min(1, (double)PhotoSide / Math.Max(source.Width, source.Height));
            factor = Math.Min(factor, (double)ImageCodec.MaxSide / Math.Max(source.Width, source.Height));
            factor = Math.Min(factor, Math.Sqrt(MostPixels / ((double)source.Width * source.Height)));
            return new Size(Math.Max(1, (int)(source.Width * factor + 0.5)), Math.Max(1, (int)(source.Height * factor + 0.5)));
        }

        /// <summary>Compresses in the background. Changes made meanwhile lead to one more run at the end.</summary>
        private void Pack()
        {
            if (source == null) return;
            if (busy) { again = true; return; }
            int width, height, level = detail.SelectedIndex;
            bool text = style.SelectedIndex == 1;
            int[] rgb;
            try
            {
                if (style.SelectedIndex == 0)
                {
                    // Decide on a piece at full size, because scaling blurs the flat areas that give text away.
                    Size all = new Size(Math.Min(source.Width, 4000), Math.Min(source.Height, 4000));
                    if (all == source.Size) rgb = Pictures.Pixels(source, all, out width, out height);
                    else using (Bitmap piece = source.Clone(new Rectangle(Point.Empty, all), source.PixelFormat)) rgb = Pictures.Pixels(piece, all, out width, out height);
                    text = ImageCodec.LooksLikeText(rgb, width, height);
                }
                rgb = Pictures.Pixels(source, TargetSize(text), out width, out height);
            }
            catch (Exception) { Say("The image is too large to process."); return; }

            busy = true;
            again = false;
            facts.Text = "Compressing...";
            ThreadPool.QueueUserWorkItem(delegate
            {
                PackedImage result = null;
                string error = null;
                try { result = ImageCodec.Pack(rgb, width, height, text, level); }
                catch (Exception e) { error = e.Message; }
                try { BeginInvoke((MethodInvoker)delegate { Packed(result, text, error); }); }
                catch (InvalidOperationException) { } // the window was closed
            });
        }

        private void Packed(PackedImage result, bool text, string error)
        {
            busy = false;
            if (again) { Pack(); return; }
            if (error != null) { facts.Text = error; return; }
            packed = result;
            packedAsText = text;
            Image old = preview.Image;
            preview.Image = Pictures.FromPixels(result.Restored, result.Width, result.Height);
            if (old != null) old.Dispose();
            SplitCodes();
        }

        private void SplitCodes()
        {
            if (packed == null) return;
            codes = ImageCodes.Split(packed.Data, QrVersions[density.SelectedIndex]);
            index = Math.Min(index, codes.Count - 1);
            imageFacts = codes.Count + (codes.Count == 1 ? " code, " : " codes, ") + (packed.Data.Length / 1024.0).ToString("0.0") + " KB as "
                + (packedAsText ? "text" : "photo") + ", " + packed.Width + " x " + packed.Height
                + ".\nThe picture above is what the phone will get. Click it to check it at full size.";
            ShowCode();
        }

        // ---- Showing them ----

        private void Step(int by)
        {
            if (codes.Count == 0) return;
            if (link != null) by = 0; // from a link, go back to where the image codes were
            link = null;
            // The reader link comes before the first image code. Play leaves it out after the start.
            int places = codes.Count + 1;
            int place = ((showingReader ? 0 : index + 1) + by + places) % places;
            if (place == 0 && timer.Enabled) place = 1;
            showingReader = place == 0;
            index = Math.Max(0, place - 1);
            ShowCode();
        }

        private void Play()
        {
            link = null;
            showingReader = false;
            timer.Start();
            play.Text = "Pause";
            ShowCode();
        }

        private void Stop()
        {
            timer.Stop();
            play.Text = "Play";
        }

        private void ShowCode()
        {
            view.EmptyText = link != null ? "This link is too long for a QR code." : Hint;
            if (link != null) view.Code = QrCode.TryEncode(link);
            else if (showingReader) view.Code = QrCode.TryEncode(ReaderPage);
            else view.Code = codes.Count == 0 ? null : QrCode.EncodeAlphanumeric(codes[index], QrVersions[density.SelectedIndex]);
            position.Text = link != null ? "Link" : showingReader ? (codes.Count == 0 ? "Phone reader page" : "Start: open reader page") : codes.Count == 0 ? "" : "Code " + (index + 1) + " of " + codes.Count;
            view.AccessibleName = link != null ? "QR code for " + link : position.Text;
            preview.Visible = link == null;
            facts.Text = link == null ? imageFacts : link.Length > 300 ? link.Substring(0, 300) + "..." : link;
            reader.Text = codes.Count > 0 && (showingReader || link != null) ? "Back to the image codes" : "Show phone reader link";
            previous.Enabled = next.Enabled = codes.Count > 0;
            play.Enabled = codes.Count > 1;
        }

        private void ShowFullSize()
        {
            if (preview.Image == null) return;
            using (Form window = new Form())
            using (PictureBox picture = new PictureBox())
            using (Image copy = new Bitmap(preview.Image))
            {
                window.Text = "Image after it is restored";
                window.Icon = Icon;
                window.Font = Font;
                window.AutoScroll = true;
                window.StartPosition = FormStartPosition.CenterParent;
                window.ShowInTaskbar = false;
                window.KeyPreview = true;
                window.KeyDown += delegate(object s, KeyEventArgs e) { if (e.KeyCode == Keys.Escape) window.Close(); };
                picture.SizeMode = PictureBoxSizeMode.AutoSize;
                picture.Image = copy;
                window.Controls.Add(picture);
                Rectangle area = Screen.FromControl(this).WorkingArea;
                window.ClientSize = new Size(Math.Min(copy.Width + 4, area.Width - Px(60)), Math.Min(copy.Height + 4, area.Height - Px(80)));
                window.ShowDialog(this);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                timer.Dispose();
                if (source != null) source.Dispose();
                if (preview.Image != null) preview.Image.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
