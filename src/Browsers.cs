using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;
using Microsoft.Win32;

namespace QrLink
{
    public sealed class Browser
    {
        public string Name;
        public string Path;
        public override string ToString() { return Name; }
    }

    /// <summary>Finds the installed browsers, remembers the chosen one, and starts it directly.</summary>
    public static class Browsers
    {
        /// <summary>The browser that links are passed on to, or null when none is saved.</summary>
        public static string Saved
        {
            get
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(Registration.AppKey))
                    return key == null ? null : key.GetValue("Browser") as string;
            }
            set
            {
                using (RegistryKey key = Registry.CurrentUser.CreateSubKey(Registration.AppKey))
                    key.SetValue("Browser", value);
            }
        }

        /// <summary>True for a program that exists and is not a copy of QrLink.</summary>
        public static bool IsUsable(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            try
            {
                if (!System.IO.Path.IsPathRooted(path) || !File.Exists(path)) return false;
                if (!path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return false;
                return !IsQrLink(path);
            }
            catch (Exception) { return false; }
        }

        /// <summary>Recognises QrLink by location and by its built-in product name, so a renamed copy counts too.</summary>
        public static bool IsQrLink(string path)
        {
            string full = System.IO.Path.GetFullPath(path);
            if (Same(full, Assembly.GetExecutingAssembly().Location) || Same(full, Registration.InstalledExe)) return true;
            try { return FileVersionInfo.GetVersionInfo(full).ProductName == Registration.ProductId; }
            catch (Exception) { return false; }
        }

        private static bool Same(string a, string b)
        {
            return string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Starts the browser with the link as its only argument. No command shell and no Windows
        /// link lookup is involved, so the link cannot come back to QrLink this way.
        /// </summary>
        public static void Open(string browserPath, string url)
        {
            if (!IsUsable(browserPath)) throw new InvalidOperationException("No usable browser is chosen.");
            ProcessStartInfo info = new ProcessStartInfo();
            info.FileName = browserPath;
            info.Arguments = Links.QuoteArgument(url);
            info.UseShellExecute = false;
            info.WorkingDirectory = System.IO.Path.GetDirectoryName(browserPath);
            using (Process.Start(info)) { }
        }

        /// <summary>The current Windows default for https, or null when it is QrLink or cannot be used.</summary>
        public static string FindCurrentDefault()
        {
            string path = Native.ExecutableFor("https");
            return IsUsable(path) && !IsSystemHelper(path) ? path : null;
        }

        private static bool IsSystemHelper(string path)
        {
            string name = System.IO.Path.GetFileName(path);
            return Same(name, "OpenWith.exe") || Same(name, "LaunchWinApp.exe");
        }

        public static List<Browser> FindInstalled()
        {
            List<Browser> found = new List<Browser>();
            RegistryView[] views = Environment.Is64BitOperatingSystem
                ? new RegistryView[] { RegistryView.Registry64, RegistryView.Registry32 }
                : new RegistryView[] { RegistryView.Default };
            foreach (RegistryHive hive in new RegistryHive[] { RegistryHive.CurrentUser, RegistryHive.LocalMachine })
                foreach (RegistryView view in views)
                {
                    try { Collect(hive, view, found); }
                    catch (Exception) { } // one unreadable registry entry must not hide the other browsers
                }
            return found;
        }

        private static void Collect(RegistryHive hive, RegistryView view, List<Browser> found)
        {
            using (RegistryKey root = RegistryKey.OpenBaseKey(hive, view))
            using (RegistryKey clients = root.OpenSubKey(@"Software\Clients\StartMenuInternet"))
            {
                if (clients == null) return;
                foreach (string id in clients.GetSubKeyNames())
                    using (RegistryKey client = clients.OpenSubKey(id))
                    using (RegistryKey command = client.OpenSubKey(@"shell\open\command"))
                    {
                        if (command == null) continue;
                        string path = ProgramIn(command.GetValue(null) as string);
                        if (!IsUsable(path)) continue;
                        if (found.Exists(delegate(Browser b) { return Same(b.Path, path); })) continue;
                        Browser browser = new Browser();
                        browser.Path = path;
                        browser.Name = client.GetValue(null) as string;
                        if (string.IsNullOrEmpty(browser.Name)) browser.Name = NameOf(path);
                        found.Add(browser);
                    }
            }
        }

        /// <summary>Takes the program path out of a registered command such as "C:\x\y.exe" --flag.</summary>
        public static string ProgramIn(string command)
        {
            if (string.IsNullOrEmpty(command)) return null;
            string s = Environment.ExpandEnvironmentVariables(command).Trim();
            if (s.StartsWith("\"", StringComparison.Ordinal))
            {
                int end = s.IndexOf('"', 1);
                return end < 0 ? null : s.Substring(1, end - 1);
            }
            int exe = s.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
            return exe < 0 ? null : s.Substring(0, exe + 4);
        }

        public static string NameOf(string path)
        {
            try
            {
                string name = FileVersionInfo.GetVersionInfo(path).FileDescription;
                if (!string.IsNullOrEmpty(name) && name.Trim().Length > 0) return name.Trim();
            }
            catch (Exception) { }
            return System.IO.Path.GetFileNameWithoutExtension(path);
        }
    }
}
