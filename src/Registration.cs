using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using Microsoft.Win32;

namespace QrLink
{
    /// <summary>
    /// Installs and registers QrLink for the current user only. No administrator rights are needed.
    /// Windows does not let a program make itself the default; the user does that in Settings.
    /// </summary>
    public static class Registration
    {
        public const string ProductId = "QrLink";
        public const string AppKey = @"Software\QrLink";
        private const string ClientKey = @"Software\Clients\StartMenuInternet\QrLink";
        private const string CapabilitiesKey = ClientKey + @"\Capabilities";
        private const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\QrLink";
        private const string RegisteredApps = @"Software\RegisteredApplications";
        private const string HttpClass = "QrLink.Url.Http";
        private const string HttpsClass = "QrLink.Url.Https";
        private const string Description = "Shows QR codes for links you click and for images.";

        public static string InstallFolder
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Programs\QrLink"); }
        }

        public static string InstalledExe { get { return Path.Combine(InstallFolder, "QrLink.exe"); } }

        public static bool IsInstalled
        {
            get
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(CapabilitiesKey))
                    return key != null && File.Exists(InstalledExe);
            }
        }

        public static bool IsDefault
        {
            get { return IsOurs(Native.ExecutableFor("http")) && IsOurs(Native.ExecutableFor("https")); }
        }

        private static bool IsOurs(string path)
        {
            return string.Equals(path, InstalledExe, StringComparison.OrdinalIgnoreCase);
        }

        public static void Install()
        {
            CopyProgram();
            string exe = "\"" + InstalledExe + "\"";
            string icon = InstalledExe + ",0";

            RegisterClass(HttpClass, "QrLink HTTP link", exe, icon);
            RegisterClass(HttpsClass, "QrLink HTTPS link", exe, icon);

            Set(ClientKey, null, "QrLink");
            Set(ClientKey + @"\DefaultIcon", null, icon);
            Set(ClientKey + @"\shell\open\command", null, exe);
            Set(CapabilitiesKey, "ApplicationName", "QrLink");
            Set(CapabilitiesKey, "ApplicationDescription", Description);
            Set(CapabilitiesKey, "ApplicationIcon", icon);
            Set(CapabilitiesKey + @"\StartMenu", "StartMenuInternet", "QrLink");
            Set(CapabilitiesKey + @"\URLAssociations", "http", HttpClass);
            Set(CapabilitiesKey + @"\URLAssociations", "https", HttpsClass);
            Set(RegisteredApps, "QrLink", CapabilitiesKey);

            Set(UninstallKey, "DisplayName", "QrLink");
            Set(UninstallKey, "DisplayIcon", icon);
            Set(UninstallKey, "DisplayVersion", Assembly.GetExecutingAssembly().GetName().Version.ToString(3));
            Set(UninstallKey, "Publisher", "QrLink");
            Set(UninstallKey, "InstallLocation", InstallFolder);
            Set(UninstallKey, "UninstallString", exe + " --uninstall");
            Set(UninstallKey, "QuietUninstallString", exe + " --uninstall --quiet");
            using (RegistryKey key = Registry.CurrentUser.CreateSubKey(UninstallKey))
            {
                key.SetValue("NoModify", 1, RegistryValueKind.DWord);
                key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
            }
            try { CreateShortcut(); }
            catch (Exception) { } // only a convenience; the button in QrLink still works
            Native.AssociationsChanged();
        }

        private static string Shortcut
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "QrLink image to QR codes.lnk"); }
        }

        /// <summary>Adds the image window to the Start menu, through the scripting object that is part of Windows.</summary>
        private static void CreateShortcut()
        {
            Type type = Type.GetTypeFromProgID("WScript.Shell");
            if (type == null) return;
            object shell = Activator.CreateInstance(type);
            object link = type.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { Shortcut });
            Type linkType = link.GetType();
            linkType.InvokeMember("TargetPath", BindingFlags.SetProperty, null, link, new object[] { InstalledExe });
            linkType.InvokeMember("Arguments", BindingFlags.SetProperty, null, link, new object[] { "--image" });
            linkType.InvokeMember("Save", BindingFlags.InvokeMethod, null, link, null);
        }

        private static void RegisterClass(string id, string name, string exe, string icon)
        {
            string key = @"Software\Classes\" + id;
            Set(key, null, name);
            Set(key, "URL Protocol", "");
            Set(key + @"\DefaultIcon", null, icon);
            // %1 is deliberately last and unquoted: QrLink reads everything after --url as the link.
            Set(key + @"\shell\open\command", null, exe + " --url %1");
        }

        private static void Set(string key, string name, string value)
        {
            using (RegistryKey k = Registry.CurrentUser.CreateSubKey(key)) k.SetValue(name, value);
        }

        private static void CopyProgram()
        {
            string source = Assembly.GetExecutingAssembly().Location;
            if (IsOurs(source)) return;
            Directory.CreateDirectory(InstallFolder);
            MoveAside();
            File.Copy(source, InstalledExe, true);
        }

        /// <summary>
        /// Moves the installed program into the temporary folder. A running program cannot be deleted
        /// or overwritten, but Windows does allow it to be moved.
        /// </summary>
        private static void MoveAside()
        {
            if (!File.Exists(InstalledExe)) return;
            string old = Path.Combine(Path.GetTempPath(), "QrLink-removed-" + Guid.NewGuid().ToString("N") + ".exe");
            File.Move(InstalledExe, old);
            try { File.Delete(old); }
            catch (Exception) { } // still running; it stays in the temporary folder
        }

        public static void Uninstall()
        {
            using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RegisteredApps, true))
                if (key != null) key.DeleteValue("QrLink", false);
            foreach (string key in new string[] { ClientKey, UninstallKey, AppKey, @"Software\Classes\" + HttpClass, @"Software\Classes\" + HttpsClass })
                Registry.CurrentUser.DeleteSubKeyTree(key, false);
            Native.AssociationsChanged();
            if (File.Exists(Shortcut)) File.Delete(Shortcut);

            MoveAside();
            if (Directory.Exists(InstallFolder) && Directory.GetFileSystemEntries(InstallFolder).Length == 0)
                Directory.Delete(InstallFolder);
        }

        /// <summary>Opens the Windows page where the user picks default apps.</summary>
        public static void OpenDefaultAppsPage(bool forQrLink)
        {
            // Fixed text, never a link. Windows versions that do not know the extra part ignore it.
            ProcessStartInfo info = new ProcessStartInfo("ms-settings:defaultapps" + (forQrLink ? "?registeredAppUser=QrLink" : ""));
            info.UseShellExecute = true;
            using (Process.Start(info)) { }
        }
    }
}
