using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace QrLink
{
    /// <summary>Draws a QR code in black on white with the required quiet border.</summary>
    internal sealed class QrView : Control
    {
        public const int Border = 4;
        private QrCode code;
        private string emptyText = "This link is too long for a QR code.";

        public QrView()
        {
            BackColor = Color.White;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
            AccessibleRole = AccessibleRole.Graphic;
        }

        /// <summary>Shown when there is no code.</summary>
        public string EmptyText { set { emptyText = value; Invalidate(); } }

        public QrCode Code
        {
            get { return code; }
            set { code = value; Invalidate(); }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(Color.White);
            if (code == null)
            {
                TextRenderer.DrawText(e.Graphics, emptyText, Font, Rectangle.Inflate(ClientRectangle, -ClientSize.Width / 10, 0), Color.Black,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak);
                return;
            }
            int modules = code.Size + Border * 2;
            int scale = Math.Max(1, Math.Min(ClientSize.Width, ClientSize.Height) / modules);
            int left = (ClientSize.Width - modules * scale) / 2 + Border * scale;
            int top = (ClientSize.Height - modules * scale) / 2 + Border * scale;
            e.Graphics.SmoothingMode = SmoothingMode.None;
            for (int r = 0; r < code.Size; r++)
                for (int c = 0; c < code.Size; c++)
                {
                    if (!code.IsDark(r, c)) continue;
                    int start = c;
                    while (c + 1 < code.Size && code.IsDark(r, c + 1)) c++;
                    e.Graphics.FillRectangle(Brushes.Black, left + start * scale, top + r * scale, (c - start + 1) * scale, scale);
                }
        }
    }

    /// <summary>The small window in the corner of the screen that shows the QR code for the last link.</summary>
    internal sealed class LinkWindow : Form
    {
        private readonly QrView view = new QrView();
        private readonly TextBox address = new TextBox();
        private readonly Label status = new Label();
        private readonly Button copy = new Button();
        private readonly float dpi;
        private string url;

        public LinkWindow(string firstUrl, string error)
        {
            using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) dpi = g.DpiX / 96f;
            Font = SystemFonts.MessageBoxFont;
            Text = "QrLink";
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            BackColor = Color.White;
            StartPosition = FormStartPosition.Manual;
            MaximizeBox = false;
            KeyPreview = true;

            view.Dock = DockStyle.Fill;

            address.ReadOnly = true;
            address.Multiline = true;
            address.BorderStyle = BorderStyle.None;
            address.BackColor = Color.White;
            address.Dock = DockStyle.Fill;
            address.AccessibleName = "Link";
            address.TabStop = false;

            status.Dock = DockStyle.Fill;
            status.AutoEllipsis = true;
            status.UseMnemonic = false;
            status.TextAlign = ContentAlignment.MiddleLeft;

            copy.Text = "Copy link";
            copy.AutoSize = true;
            copy.Click += delegate { CopyLink(); };
            Button settings = new Button();
            settings.Text = "Settings";
            settings.AutoSize = true;
            settings.Click += delegate { using (SetupWindow w = new SetupWindow()) { w.TopMost = true; w.ShowDialog(this); } };

            FlowLayoutPanel buttons = new FlowLayoutPanel();
            buttons.AutoSize = true;
            buttons.Dock = DockStyle.Fill;
            buttons.Margin = new Padding(0);
            buttons.Controls.Add(copy);
            Button image = new Button();
            image.Text = "Image to QR";
            image.AutoSize = true;
            image.Click += delegate { try { Program.StartImageWindow(); } catch (Exception e) { ShowStatus(e.Message, true); } };
            buttons.Controls.Add(settings);
            buttons.Controls.Add(image);

            TableLayoutPanel bottom = new TableLayoutPanel();
            bottom.Dock = DockStyle.Bottom;
            bottom.Height = Px(132);
            bottom.Padding = new Padding(Px(12), Px(4), Px(12), Px(8));
            bottom.ColumnCount = 1;
            bottom.RowCount = 3;
            bottom.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            bottom.RowStyles.Add(new RowStyle(SizeType.Absolute, Px(26)));
            bottom.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            bottom.Controls.Add(address, 0, 0);
            bottom.Controls.Add(status, 0, 1);
            bottom.Controls.Add(buttons, 0, 2);

            Controls.Add(view);
            Controls.Add(bottom);
            ClientSize = new Size(Px(320), Px(320) + bottom.Height);
            MinimumSize = Size;
            Rectangle area = Screen.FromPoint(Cursor.Position).WorkingArea;
            Location = new Point(area.Right - Width - Px(16), area.Bottom - Height - Px(16));

            Present(firstUrl, error);
        }

        private int Px(int value) { return (int)Math.Round(value * dpi); }

        // Stay above the browser, but leave the keyboard with it.
        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams p = base.CreateParams;
                p.ExStyle |= 0x00000008; // WS_EX_TOPMOST
                return p;
            }
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape) Close();
            base.OnKeyDown(e);
        }

        /// <summary>Replaces the link in a window that is already open.</summary>
        public void ShowLink(string newUrl, string error)
        {
            Present(newUrl, error);
            if (WindowState == FormWindowState.Minimized) Native.ShowWindow(Handle, Native.SW_SHOWNOACTIVATE);
        }

        public void ShowStatus(string text, bool isError)
        {
            status.Text = text;
            status.ForeColor = isError ? Color.Firebrick : Color.DimGray;
        }

        private void Present(string newUrl, string error)
        {
            url = newUrl;
            address.ScrollBars = newUrl.Length > 110 ? ScrollBars.Vertical : ScrollBars.None;
            address.Text = newUrl;
            address.Select(0, 0);
            copy.Text = "Copy link";
            view.Code = QrCode.TryEncode(newUrl);
            view.AccessibleName = "QR code for " + newUrl;
            Grow();
            if (error != null) ShowStatus(error, true);
            else ShowStatus("Opened in " + Browsers.NameOf(Browsers.Saved), false);
        }

        /// <summary>Long links need larger codes. Grow so that each module stays easy to scan.</summary>
        private void Grow()
        {
            if (view.Code == null || WindowState != FormWindowState.Normal) return;
            int modules = view.Code.Size + QrView.Border * 2;
            int missing = modules * Math.Max(3, Px(3)) - Math.Min(ClientSize.Width, ClientSize.Height - Px(132));
            if (missing <= 0) return;
            Rectangle area = Screen.FromControl(this).WorkingArea;
            int width = Math.Min(Width + missing, area.Width);
            int height = Math.Min(Height + missing, area.Height);
            int left = Math.Max(area.Left, Right - width);
            int top = Math.Max(area.Top, Bottom - height);
            SetBounds(left, top, width, height);
        }

        private void CopyLink()
        {
            try
            {
                Clipboard.SetText(url);
                copy.Text = "Copied";
            }
            catch (Exception) { ShowStatus("The clipboard is busy. Try again.", true); }
        }
    }
}
