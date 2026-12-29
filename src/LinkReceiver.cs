using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace QrLink
{
    /// <summary>
    /// Lets a second QrLink process hand its link to the window that is already open,
    /// so that many clicks do not leave many windows. Both are the same user's own processes.
    /// </summary>
    internal sealed class LinkReceiver : NativeWindow, IDisposable
    {
        public enum Reply { NotRunning = 0, Shown = 1, Looping = 2 }

        private const string Title = "QrLink.Receiver.5f0c1f0e-6a0b-4a0e-9b57-2f6f0f1d7c11";
        private static readonly IntPtr LinkTag = new IntPtr(0x51524C31);
        private static readonly IntPtr ErrorTag = new IntPtr(0x51524C32);

        private readonly LoopGuard guard;
        private LinkWindow window;

        public LinkReceiver(LoopGuard guard)
        {
            this.guard = guard;
            CreateParams p = new CreateParams();
            p.Caption = Title;
            CreateHandle(p); // never shown
        }

        public void Attach(LinkWindow target) { window = target; }

        public void Dispose() { DestroyHandle(); }

        public static Reply SendToRunning(string url) { return Send(LinkTag, url); }

        public static void ReportToRunning(string error) { Send(ErrorTag, error); }

        private static Reply Send(IntPtr tag, string text)
        {
            IntPtr target = Native.FindWindowW(null, Title);
            if (target == IntPtr.Zero) return Reply.NotRunning;
            Native.CopyData data = new Native.CopyData();
            data.Tag = tag;
            data.ByteCount = text.Length * 2;
            data.Data = Marshal.StringToHGlobalUni(text);
            try
            {
                IntPtr result;
                IntPtr ok = Native.SendMessageTimeoutW(target, Native.WM_COPYDATA, IntPtr.Zero, ref data, Native.SMTO_ABORTIFHUNG, 3000, out result);
                return ok == IntPtr.Zero ? Reply.NotRunning : (Reply)result.ToInt32();
            }
            finally { Marshal.FreeHGlobal(data.Data); }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg != Native.WM_COPYDATA)
            {
                base.WndProc(ref m);
                return;
            }
            m.Result = (IntPtr)(int)Receive((Native.CopyData)Marshal.PtrToStructure(m.LParam, typeof(Native.CopyData)));
        }

        private Reply Receive(Native.CopyData data)
        {
            if (window == null || window.IsDisposed || data.ByteCount <= 0 || data.ByteCount > 70000) return Reply.NotRunning;
            string text = Marshal.PtrToStringUni(data.Data, data.ByteCount / 2);
            if (data.Tag == ErrorTag)
            {
                window.ShowStatus(text, true);
                return Reply.Shown;
            }
            string url;
            if (data.Tag != LinkTag || !Links.TryAccept(text, out url)) return Reply.NotRunning;
            bool allowed = guard.Allow(url, DateTime.UtcNow);
            window.ShowLink(url, allowed ? null : "Not opened again: this link came back " + LoopGuard.MaxRepeats + " times in a few seconds.");
            return allowed ? Reply.Shown : Reply.Looping;
        }
    }
}
