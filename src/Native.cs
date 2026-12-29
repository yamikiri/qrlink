using System;
using System.Runtime.InteropServices;
using System.Text;

namespace QrLink
{
    internal static class Native
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr GetCommandLineW();

        [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
        private static extern int AssocQueryStringW(int flags, int what, string association, string extra, StringBuilder output, ref int length);

        [DllImport("shell32.dll")]
        private static extern void SHChangeNotify(int eventId, uint flags, IntPtr item1, IntPtr item2);

        [DllImport("user32.dll")]
        public static extern bool SetProcessDPIAware();

        [DllImport("user32.dll")]
        public static extern bool ShowWindow(IntPtr window, int command);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern IntPtr FindWindowW(string className, string title);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern IntPtr SendMessageTimeoutW(IntPtr window, int message, IntPtr wParam, ref CopyData data, int flags, int timeout, out IntPtr result);

        [StructLayout(LayoutKind.Sequential)]
        public struct CopyData
        {
            public IntPtr Tag;
            public int ByteCount;
            public IntPtr Data;
        }

        public const int WM_COPYDATA = 0x004A;
        public const int SMTO_ABORTIFHUNG = 0x0002;
        public const int SW_SHOWNOACTIVATE = 4;

        public static string CommandLine() { return Marshal.PtrToStringUni(GetCommandLineW()); }

        /// <summary>The program Windows would start for a link type such as "https", or null.</summary>
        public static string ExecutableFor(string scheme)
        {
            const int isProtocol = 0x1000, executable = 2;
            int length = 2048;
            StringBuilder sb = new StringBuilder(length);
            try { return AssocQueryStringW(isProtocol, executable, scheme, "open", sb, ref length) == 0 ? sb.ToString() : null; }
            catch (Exception) { return null; }
        }

        /// <summary>Tells Windows that link handlers changed.</summary>
        public static void AssociationsChanged()
        {
            const int associationChanged = 0x08000000;
            SHChangeNotify(associationChanged, 0x1000, IntPtr.Zero, IntPtr.Zero);
        }
    }
}
