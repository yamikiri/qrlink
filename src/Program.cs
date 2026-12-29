using System;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

[assembly: AssemblyTitle("QrLink")]
[assembly: AssemblyProduct(QrLink.Registration.ProductId)]
[assembly: AssemblyDescription("Shows QR codes for links you click and for images.")]
[assembly: AssemblyVersion("0.2.3.0")]
[assembly: AssemblyFileVersion("0.2.3.0")]

namespace QrLink
{
    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            try { Native.SetProcessDPIAware(); } catch (Exception) { }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            string raw = Links.FromCommandLine(Native.CommandLine());
            if (raw != null) return OpenLink(raw);

            if (args.Length > 0 && args[0] == "--image")
            {
                Application.Run(new ImageWindow());
                return 0;
            }

            bool quiet = Array.IndexOf(args, "--quiet") >= 0;
            try
            {
                if (args.Length > 0 && args[0] == "--install") return Install(quiet);
                if (args.Length > 0 && args[0] == "--uninstall") return Uninstall(quiet);
            }
            catch (Exception e)
            {
                if (!quiet) MessageBox.Show(e.Message, "QrLink", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 1;
            }
            Application.Run(new SetupWindow());
            return 0;
        }

        /// <summary>The image window runs on its own, so that it stays open when the link window closes.</summary>
        internal static void StartImageWindow()
        {
            using (Process.Start(Application.ExecutablePath, "--image")) { }
        }

        private static int OpenLink(string raw)
        {
            string url;
            if (!Links.TryAccept(raw, out url))
            {
                MessageBox.Show("QrLink only opens complete http and https links. This one was not opened.",
                    "QrLink", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return 2;
            }

            // If a QR window is already open, show the link there. It also answers whether to open the link.
            LinkReceiver.Reply reply = LinkReceiver.SendToRunning(url);
            if (reply == LinkReceiver.Reply.Shown)
            {
                // This process was started by the click, so Windows lets it bring the browser to the front.
                string error = TryOpen(url);
                if (error != null) LinkReceiver.ReportToRunning(error);
                return error == null ? 0 : 3;
            }
            if (reply == LinkReceiver.Reply.Looping) return 4;

            LoopGuard guard = new LoopGuard();
            guard.Allow(url, DateTime.UtcNow);
            using (LinkReceiver receiver = new LinkReceiver(guard))
            {
                string error = TryOpen(url);
                LinkWindow window = new LinkWindow(url, error);
                receiver.Attach(window);
                Application.Run(window);
            }
            return 0;
        }

        /// <summary>Passes the link to the saved browser. Returns null on success, or what went wrong.</summary>
        internal static string TryOpen(string url)
        {
            string browser = Browsers.Saved;
            if (!Browsers.IsUsable(browser)) return "Not opened: choose your browser in Settings.";
            try
            {
                Browsers.Open(browser, url);
                return null;
            }
            catch (Exception e) { return "Not opened: " + e.Message; }
        }

        private static int Install(bool quiet)
        {
            // Look up the current default before Windows is told about QrLink.
            if (!Browsers.IsUsable(Browsers.Saved))
            {
                string current = Browsers.FindCurrentDefault();
                if (current != null) Browsers.Saved = current;
            }
            Registration.Install();
            if (!quiet) Application.Run(new SetupWindow());
            return Browsers.IsUsable(Browsers.Saved) ? 0 : 5;
        }

        private static int Uninstall(bool quiet)
        {
            if (!quiet && MessageBox.Show("Remove QrLink from this computer?\n\nAfterwards, choose your browser again as the default for HTTP and HTTPS links.",
                "QrLink", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return 0;
            Registration.Uninstall();
            if (!quiet) Registration.OpenDefaultAppsPage(false);
            return 0;
        }
    }
}
