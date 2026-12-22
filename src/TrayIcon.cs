using D = System.Drawing;
using System.Windows.Interop;
sealed class TrayIcon : IDisposable
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct IconData
    {
        public int Size; public IntPtr Window; public uint Id, Flags, Message; public IntPtr Handle;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Text;
        public uint State, StateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Info;
        public uint Version;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string Title;
        public uint InfoFlags; public Guid Key; public IntPtr Balloon;
    }
    [StructLayout(LayoutKind.Sequential)] struct IconId { public int Size; public IntPtr Window; public uint Id; public Guid Guid; }
    [StructLayout(LayoutKind.Sequential)] struct Rect { public int Left, Top, Right, Bottom; }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern bool Shell_NotifyIconW(uint action, ref IconData data);
    [DllImport("shell32.dll")] static extern int Shell_NotifyIconGetRect(ref IconId id, out Rect bounds);
    [DllImport("user32.dll")] static extern uint RegisterWindowMessageW([MarshalAs(UnmanagedType.LPWStr)] string s);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hwnd);
    static readonly uint Created = RegisterWindowMessageW("TaskbarCreated");
    readonly HwndSource source;
    readonly Action<D.Point> open;
    readonly Action redraw;
    IconData data;
    bool visible, disposed;
    D.Icon icon;
    public Forms.ContextMenuStrip ContextMenuStrip { get; set; }
    public object Tag { get; set; }
    public TrayIcon(IntPtr hwnd, int slot, Action<D.Point> open, Action redraw)
    {
        source = HwndSource.FromHwnd(hwnd); this.open = open; this.redraw = redraw;
        data = new() { Size = Marshal.SizeOf<IconData>(), Window = hwnd, Id = (uint)(10 + slot), Message = (uint)(0x8050 + slot), Key = new Guid("ac101d31-ef01-4b79-9c20-5d025a11000" + slot) };
        source.AddHook(Receive);
    }
    bool Notify(uint action, uint fields) { data.Flags = 0x20 | fields; return Shell_NotifyIconW(action, ref data); }
    void Register()
    {
        if (disposed || icon == null) return;
        visible = Notify(0, 1 | 2 | 4 | 128);
        if (visible) { data.Version = 4; Notify(4, 0); } else Tag = null;
    }
    public bool Visible { get => visible; set { if (value == visible) return; if (value) Register(); else { Notify(2, 0); visible = false; } } }
    public string Text { get => data.Text; set { data.Text = value; if (visible) Notify(1, 4 | 128); } }
    public D.Icon Icon { get => icon; set { icon = value; data.Handle = value.Handle; if (visible) Notify(1, 2 | 128); } }
    internal D.Point Point()
    {
        IconId id = new() { Size = Marshal.SizeOf<IconId>(), Window = data.Window, Id = data.Id, Guid = data.Key };
        if (Shell_NotifyIconGetRect(ref id, out var rect) == 0) return new((rect.Left + rect.Right) / 2, rect.Top);
        return Forms.Cursor.Position;
    }
    public void ShowBalloonTip(int ms, string title, string text, Forms.ToolTipIcon type)
    {
        if (!visible) return;
        data.Title = title; data.Info = text[..Math.Min(text.Length, 250)]; data.InfoFlags = 1 | 128; Notify(1, 16 | 128);
    }
    IntPtr Receive(IntPtr w, int msg, IntPtr wp, IntPtr lp, ref bool handled)
    {
        if (disposed) return IntPtr.Zero;
        if (msg == Created) { visible = false; Register(); }
        if (msg is 0x31a or 0x2e0) { Tag = null; source.Dispatcher.InvokeAsync(redraw); }
        if (msg == data.Message)
        {
            var code = (int)(lp.ToInt64() & 65535);
            if (code is 0x400 or 0x401) { handled = true; var pt = Point(); source.Dispatcher.InvokeAsync(() => open(pt)); }
            if (code == 0x7b) { handled = true; SetForegroundWindow(w); ContextMenuStrip?.Show(Point()); }
        }
        return IntPtr.Zero;
    }
    public void Dispose()
    {
        if (disposed) return;
        Visible = false; disposed = true;
        if (!source.IsDisposed) source.RemoveHook(Receive);
        ContextMenuStrip?.Dispose(); icon?.Dispose();
    }
}
