using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows.Forms;

internal static class QuickIntake
{
    private static readonly ConditionalWeakTable<Form, IntakeButton> Buttons = new ConditionalWeakTable<Form, IntakeButton>();

    internal static Button Create(Form owner, Action<string> onIncoming, Action<string> onStatus)
    {
        if (owner == null || owner.IsDisposed) throw new ArgumentException("侧栏不可用", "owner");
        if (onIncoming == null) throw new ArgumentNullException("onIncoming");
        if (onStatus == null) throw new ArgumentNullException("onStatus");
        return Buttons.GetValue(owner, form => new IntakeButton(form, onIncoming, onStatus));
    }

    private sealed class IntakeButton : Button
    {
        private const int HotKeyMessage = 0x0312, ControlAlt = 3, NoRepeat = 0x4000;
        private const string Fallback = "无法核实所贴窗口的新文本，请手动粘贴来信。";
        private readonly Form owner;
        private readonly Action<string> incoming, status;
        private IntPtr registered, target;
        private int hotKeyId;
        private uint lastSequence;
        private bool reading;

        internal IntakeButton(Form owner, Action<string> incoming, Action<string> status)
        {
            this.owner = owner;
            this.incoming = incoming;
            this.status = status;
            Text = "快捷取信";
            AutoSize = true;
            owner.Disposed += OwnerDisposed;
        }

        protected override void OnClick(EventArgs args)
        {
            if (registered == IntPtr.Zero) EnableIntake();
            else
            {
                Stop();
                status("已关闭快捷取信。");
            }
            base.OnClick(args);
        }

        private void EnableIntake()
        {
            IntPtr window = QuickAttach.Selected(owner);
            if (window == IntPtr.Zero) { status("请先贴到微信聊天窗口。"); return; }
            uint sequence = GetClipboardSequenceNumber();
            if (sequence == 0) { status(Fallback); return; }
            hotKeyId = hotKeyId % 0xBFFF + 1;
            if (!RegisterHotKey(Handle, hotKeyId, ControlAlt | NoRepeat, (uint)Keys.R))
            {
                status("Ctrl+Alt+R 注册失败，请改用粘贴来信。");
                return;
            }
            registered = Handle;
            target = window;
            lastSequence = sequence;
            QuickAttach.Detached += OnDetached;
            Text = "关闭取信";
            status("仅本次：在所贴微信复制文字，保持前台，按 Ctrl+Alt+R 取信一次并生成本机建议。");
        }

        private void OnDetached(Form form)
        {
            if (ReferenceEquals(form, owner)) Stop();
        }

        private void Stop()
        {
            if (registered == IntPtr.Zero) return;
            IntPtr handle = registered;
            registered = target = IntPtr.Zero;
            lastSequence = 0;
            QuickAttach.Detached -= OnDetached;
            UnregisterHotKey(handle, hotKeyId);
            if (!Disposing && !IsDisposed) Text = "快捷取信";
        }

        private void OwnerDisposed(object sender, EventArgs args) { Dispose(); }

        protected override void OnHandleDestroyed(EventArgs args)
        {
            Stop();
            base.OnHandleDestroyed(args);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && !IsDisposed)
            {
                Stop();
                owner.Disposed -= OwnerDisposed;
                Buttons.Remove(owner);
            }
            base.Dispose(disposing);
        }

        protected override void WndProc(ref Message message)
        {
            if (message.Msg != HotKeyMessage) { base.WndProc(ref message); return; }
            if (reading || registered == IntPtr.Zero || message.HWnd != registered ||
                message.WParam.ToInt64() != hotKeyId ||
                (message.LParam.ToInt64() & ~NoRepeat) != (((int)Keys.R << 16) | ControlAlt)) return;
            reading = true;
            try { TakeOnce(hotKeyId); }
            finally { reading = false; }
        }

        private bool InFront(int session)
        {
            return session == hotKeyId && registered != IntPtr.Zero && target != IntPtr.Zero &&
                QuickAttach.Selected(owner) == target && GetForegroundWindow() == target;
        }

        private void TakeOnce(int session)
        {
            if (!InFront(session))
            {
                if (QuickAttach.Selected(owner) == IntPtr.Zero) Stop();
                status("请在所贴微信窗口前台复制文字，再按 Ctrl+Alt+R。");
                return;
            }
            uint sequence = GetClipboardSequenceNumber();
            if (sequence == 0 || sequence == lastSequence) { status(Fallback); return; }
            lastSequence = sequence;
            string text = null;
            if (OpenClipboard(registered))
            {
                try
                {
                    if (Matches(session, sequence)) text = ReadUnicodeText();
                    if (!Matches(session, sequence)) text = null;
                }
                finally { CloseClipboard(); }
            }
            if (session != hotKeyId || registered == IntPtr.Zero) return;
            if (String.IsNullOrWhiteSpace(text) || sequence != GetClipboardSequenceNumber() || !InFront(session))
            {
                status(Fallback);
                return;
            }
            incoming(text);
        }

        private bool Matches(int session, uint sequence)
        {
            if (!InFront(session) || sequence != GetClipboardSequenceNumber()) return false;
            IntPtr source = GetClipboardOwner();
            uint sourcePid, selectedPid;
            return source != IntPtr.Zero && GetWindowThreadProcessId(source, out sourcePid) != 0 &&
                GetWindowThreadProcessId(target, out selectedPid) != 0 && sourcePid != 0 &&
                sourcePid == selectedPid && GetAncestor(source, 2) == target;
        }
    }

    private static string ReadUnicodeText()
    {
        const uint UnicodeText = 13;
        const int MaxChars = 12000;
        if (!IsClipboardFormatAvailable(UnicodeText)) return null;
        IntPtr data = GetClipboardData(UnicodeText);
        if (data == IntPtr.Zero) return null;
        ulong size = GlobalSize(data).ToUInt64();
        if (size < 2) return null;
        IntPtr memory = GlobalLock(data);
        if (memory == IntPtr.Zero) return null;
        try
        {
            int limit = (int)Math.Min(size / 2, (ulong)MaxChars + 1);
            for (int index = 0; index < limit; index++)
                if (Marshal.ReadInt16(memory, index * 2) == 0) return Marshal.PtrToStringUni(memory, index);
            return null;
        }
        finally { GlobalUnlock(data); }
    }

    [DllImport("user32.dll")] private static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr window, int id);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetClipboardSequenceNumber();
    [DllImport("user32.dll")] private static extern IntPtr GetClipboardOwner();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);
    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr window, uint flags);
    [DllImport("user32.dll")] private static extern bool OpenClipboard(IntPtr window);
    [DllImport("user32.dll")] private static extern bool CloseClipboard();
    [DllImport("user32.dll")] private static extern bool IsClipboardFormatAvailable(uint format);
    [DllImport("user32.dll")] private static extern IntPtr GetClipboardData(uint format);
    [DllImport("kernel32.dll")] private static extern UIntPtr GlobalSize(IntPtr data);
    [DllImport("kernel32.dll")] private static extern IntPtr GlobalLock(IntPtr data);
    [DllImport("kernel32.dll")] private static extern bool GlobalUnlock(IntPtr data);
}
