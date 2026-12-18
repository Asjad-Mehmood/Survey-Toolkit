using System.Runtime.InteropServices;

namespace SurveyX.Toolkit.NativePreview;

/// <summary>Opt-in notification area icon; separate IDs isolate diagnostics and update notices.</summary>
internal sealed class PreviewTray : IDisposable
{
    private const uint Add = 0, Modify = 1, Delete = 2;
    private const uint Icon = 0x2, Tip = 0x4, Info = 0x10;
    private const uint InformationIcon = 1;
    private readonly uint _id;
    public PreviewTray(uint id = 1) => _id = id;
    private nint _window;
    private bool _added;

    public bool Show(nint window, string message = "The Windows notification area compatibility test is active.")
        => Show(window, "SurveyX Native Preview", message);

    /// <summary>Shows the icon with a Windows notification (title and text).</summary>
    public bool Show(nint window, string title, string message)
    {
        if (_added && !Remove()) return false;
        _window = window;
        var data = NewData();
        data.uFlags = Icon | Tip;
        data.hIcon = LoadIconW(0, (nint)32512); // shared system application icon
        if (window == 0 || data.hIcon == 0 || !Shell_NotifyIconW(Add, ref data)) return false;
        _added = true;
        data.uFlags = Info;
        data.szInfoTitle = title.Length > 63 ? title[..63] : title;
        data.szInfo = message.Length > 255 ? message[..255] : message;
        data.dwInfoFlags = InformationIcon;
        return Shell_NotifyIconW(Modify, ref data); // Windows may still suppress display by policy.
    }

    public bool Remove()
    {
        if (!_added) return true;
        var data = NewData();
        if (!Shell_NotifyIconW(Delete, ref data)) return false;
        _added = false;
        return true;
    }

    private NotifyIconData NewData() => new()
    {
        cbSize = (uint)Marshal.SizeOf<NotifyIconData>(),
        hWnd = _window, uID = _id, szTip = "Survey Toolkit",
        szInfo = "", szInfoTitle = ""
    };

    public void Dispose() => _ = Remove();

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NotifyIconData
    {
        public uint cbSize;
        public nint hWnd;
        public uint uID, uFlags, uCallbackMessage;
        public nint hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szTip;
        public uint dwState, dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szInfo;
        public uint uTimeoutOrVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string szInfoTitle;
        public uint dwInfoFlags;
        public Guid guidItem;
        public nint hBalloonIcon;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Shell_NotifyIconW(uint message, ref NotifyIconData data);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern nint LoadIconW(nint instance, nint name);
}
