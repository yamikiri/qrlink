using System;
using System.Drawing;
using System.Windows.Forms;

namespace QrLink
{
    /// <summary>Opens when QrLink is started without a link. Installs, chooses the browser, uninstalls.</summary>
    internal sealed class SetupWindow : Form
    {
        private readonly ComboBox browsers = new ComboBox();
        private readonly Label state = new Label();
        private readonly Button install = new Button();
        private readonly Button makeDefault = new Button();
        private readonly Button uninstall = new Button();
        private readonly float dpi;
        private bool loading;

        public SetupWindow()
        {
            using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) dpi = g.DpiX / 96f;
            Font = SystemFonts.MessageBoxFont;
            Text = "QrLink settings";
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;

            TableLayoutPanel layout = new TableLayoutPanel();
            layout.AutoSize = true;
            layout.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            layout.Padding = new Padding(Px(16));
            layout.ColumnCount = 2;

            Label question = Text1("Open links in this browser:");
            layout.Controls.Add(question, 0, 0);
            layout.SetColumnSpan(question, 2);

            browsers.DropDownStyle = ComboBoxStyle.DropDownList;
            browsers.Width = Px(300);
            browsers.AccessibleName = "Browser";
            browsers.SelectedIndexChanged += delegate { SaveBrowser(); };
            layout.Controls.Add(browsers, 0, 1);
            Button other = MakeButton("Other...", delegate { PickOther(); });
            layout.Controls.Add(other, 1, 1);

            state.AutoSize = true;
            state.MaximumSize = new Size(Px(400), 0);
            state.Margin = new Padding(Px(3), Px(14), Px(3), Px(10));
            layout.Controls.Add(state, 0, 2);
            layout.SetColumnSpan(state, 2);

            Setup(install, "Install", delegate { Run(delegate { Registration.Install(); }); });
            Setup(makeDefault, "Open Windows default apps", delegate { Run(delegate { Registration.OpenDefaultAppsPage(true); }); });
            Setup(uninstall, "Uninstall", delegate { Remove(); });
            FlowLayoutPanel buttons = new FlowLayoutPanel();
            buttons.AutoSize = true;
            buttons.WrapContents = false;
            buttons.Margin = new Padding(0);
            buttons.Controls.Add(install);
            buttons.Controls.Add(makeDefault);
            buttons.Controls.Add(uninstall);
            layout.Controls.Add(buttons, 0, 3);
            layout.SetColumnSpan(buttons, 2);

            Label imageLabel = Text1("Send a picture or a copied link to a phone:");
            imageLabel.Margin = new Padding(Px(3), Px(18), Px(3), Px(4));
            layout.Controls.Add(imageLabel, 0, 4);
            layout.SetColumnSpan(imageLabel, 2);
            layout.Controls.Add(MakeButton("Image or link to QR codes...", delegate { Run(Program.StartImageWindow); }), 0, 5);
            Controls.Add(layout);

            FillBrowsers();
            Activated += delegate { ShowState(); }; // the default may have changed in Windows Settings
            ShowState();
        }

        private int Px(int value) { return (int)Math.Round(value * dpi); }

        private static Label Text1(string text)
        {
            Label label = new Label();
            label.Text = text;
            label.AutoSize = true;
            return label;
        }

        private Button MakeButton(string text, EventHandler click)
        {
            Button b = new Button();
            Setup(b, text, click);
            return b;
        }

        private static void Setup(Button b, string text, EventHandler click)
        {
            b.Text = text;
            b.AutoSize = true;
            b.Click += click;
        }

        private void FillBrowsers()
        {
            loading = true;
            foreach (Browser b in Browsers.FindInstalled()) browsers.Items.Add(b);
            string wanted = Browsers.IsUsable(Browsers.Saved) ? Browsers.Saved : Browsers.FindCurrentDefault();
            loading = false;
            if (wanted != null) Choose(wanted);
        }

        private void Choose(string path)
        {
            foreach (object item in browsers.Items)
                if (string.Equals(((Browser)item).Path, path, StringComparison.OrdinalIgnoreCase))
                {
                    browsers.SelectedItem = item;
                    return;
                }
            Browser added = new Browser();
            added.Path = path;
            added.Name = Browsers.NameOf(path);
            browsers.Items.Add(added);
            browsers.SelectedItem = added;
        }

        private void SaveBrowser()
        {
            Browser chosen = browsers.SelectedItem as Browser;
            if (loading || chosen == null) return;
            Browsers.Saved = chosen.Path;
            ShowState();
        }

        private void PickOther()
        {
            using (OpenFileDialog dialog = new OpenFileDialog())
            {
                dialog.Title = "Choose your browser";
                dialog.Filter = "Programs (*.exe)|*.exe";
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                if (!Browsers.IsUsable(dialog.FileName))
                {
                    MessageBox.Show(this, "Choose a browser other than QrLink itself.", "QrLink", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                Choose(dialog.FileName);
            }
        }

        private void Remove()
        {
            if (MessageBox.Show(this, "Remove QrLink from this computer?\n\nAfterwards, choose your browser again as the default for HTTP and HTTPS links.",
                "QrLink", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
            Run(delegate { Registration.Uninstall(); Registration.OpenDefaultAppsPage(false); });
            if (!Registration.IsInstalled) Close();
        }

        private void Run(MethodInvoker action)
        {
            try { action(); }
            catch (Exception e) { MessageBox.Show(this, e.Message, "QrLink", MessageBoxButtons.OK, MessageBoxIcon.Error); }
            ShowState();
        }

        private void ShowState()
        {
            bool installed = Registration.IsInstalled;
            bool hasBrowser = browsers.SelectedItem != null;
            install.Enabled = hasBrowser;
            install.Text = installed ? "Reinstall" : "Install";
            makeDefault.Enabled = installed;
            uninstall.Enabled = installed;
            if (!hasBrowser) state.Text = "Choose the browser you normally use, then install.";
            else if (!installed) state.Text = "Not installed yet. Select Install to continue.";
            else if (Registration.IsDefault) state.Text = "Ready. Links you click will show a QR code and open in " + browsers.SelectedItem + ".";
            else state.Text = "One step left: open Windows default apps, select QrLink, and set it for HTTP and HTTPS.";
        }
    }
}
