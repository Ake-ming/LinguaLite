using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace LinguaLite.Ui;

/// <summary>
/// 系统托盘图标（原生 Shell_NotifyIcon，不依赖 WinForms）。
/// 用一个隐藏的顶层窗口接收托盘的鼠标回调；资源管理器重启后会收到 TaskbarCreated 并自动重新添加图标。
/// </summary>
internal sealed class TrayIcon : IDisposable
{
    private const int WM_APP = 0x8000;
    private const int WM_TRAYICON = WM_APP + 0x21;

    private const int NIM_ADD = 0x00000000;
    private const int NIM_MODIFY = 0x00000001;
    private const int NIM_DELETE = 0x00000002;

    private const int NIF_MESSAGE = 0x00000001;
    private const int NIF_ICON = 0x00000002;
    private const int NIF_TIP = 0x00000004;
    private const int NIF_INFO = 0x00000010;

    private const int WM_LBUTTONUP = 0x0202;
    private const int WM_RBUTTONUP = 0x0205;
    private const int WM_LBUTTONDBLCLK = 0x0203;
    private const int WM_RBUTTONDBLCLK = 0x0206;

    private const int ID = 1;
    private const int NIIF_INFO = 0x00000001;
    private const int NIIF_NOSOUND = 0x00000010;

    private IntPtr _hostHwnd;                 // 纯 Win32 消息窗口（不进 UIA/窗口枚举树）
    private readonly uint _taskbarCreatedMessage;
    private IntPtr _iconHandle;
    private bool _ownsIcon;      // 图标是不是自己 Extract 的（系统共享图标不能 DestroyIcon）
    private string _tooltip;
    private bool _added;
    private bool _disposed;

    public event EventHandler? LeftClick;
    public event EventHandler? RightClick;

    public TrayIcon(string tooltip)
    {
        _current = this;
        _tooltip = Trim(tooltip);
        _taskbarCreatedMessage = RegisterWindowMessage("TaskbarCreated");

        _hostHwnd = CreateMessageWindow();

        _iconHandle = LoadAppIcon(out _ownsIcon);
        Add();
    }

    private void Add()
    {
        if (_disposed) return;

        var data = CreateData();
        data.uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP;
        data.uCallbackMessage = WM_TRAYICON;
        data.hIcon = _iconHandle;
        data.szTip = _tooltip;

        SetLastError(0);
        _added = Shell_NotifyIcon(NIM_ADD, ref data);
        if (!_added)
        {
            // 注册被系统拒绝（例如：沙箱/受保护令牌下运行时 explorer 会拒绝托盘图标）。
            // 记一行到临时目录方便排查，但不影响程序其它功能。
            try { System.IO.File.AppendAllText(
                System.IO.Path.Combine(System.IO.Path.GetTempPath(), "LinguaLite", "tray.log"),
                DateTime.Now + " tray NIM_ADD failed lastErr=" + Marshal.GetLastWin32Error() + Environment.NewLine); } catch { }
        }
    }

    /// <summary>更新悬停提示（通常显示当前服务与模型）。</summary>
    public void SetTooltip(string text)
    {
        text = Trim(text);
        if (_tooltip == text) return;
        _tooltip = text;
        if (!_added || _disposed) return;

        var data = CreateData();
        data.uFlags = NIF_TIP;
        data.szTip = _tooltip;
        Shell_NotifyIcon(NIM_MODIFY, ref data);
    }

    /// <summary>气泡提示（只提示一次，不响声音）。</summary>
    public void ShowBalloon(string title, string text)
    {
        if (!_added || _disposed) return;

        var data = CreateData();
        data.uFlags = NIF_INFO;
        data.szInfoTitle = Trim(title, 63);
        data.szInfo = Trim(text, 255);
        data.dwInfoFlags = NIIF_INFO | NIIF_NOSOUND;
        Shell_NotifyIcon(NIM_MODIFY, ref data);
    }

    private NOTIFYICONDATA CreateData() => new()
    {
        cbSize = Marshal.SizeOf<NOTIFYICONDATA>(),
        hWnd = _hostHwnd,
        uID = ID,
        szTip = "",
        szInfo = "",
        szInfoTitle = "",
    };

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        try
        {
            if (msg == WM_TRAYICON)
            {
                int mouse = lParam.ToInt32();
                switch (mouse)
                {
                    case WM_LBUTTONUP:
                    case WM_LBUTTONDBLCLK:
                        LeftClick?.Invoke(this, EventArgs.Empty);
                        handled = true;
                        break;

                    case WM_RBUTTONUP:
                    case WM_RBUTTONDBLCLK:
                        RightClick?.Invoke(this, EventArgs.Empty);
                        handled = true;
                        break;
                }
                return IntPtr.Zero;
            }

            if (msg == _taskbarCreatedMessage && _taskbarCreatedMessage != 0)
            {
                // 资源管理器重启后托盘会被清空，重新加回来。
                // 这条广播在进程启动后也会到达一次；重试失败只影响图标显示，绝不能把进程带崩。
                _added = false;
                try { Add(); } catch { _added = false; }
                return IntPtr.Zero;
            }
        }
        catch
        {
            // 托盘回调里任何异常都不能冒泡：这里崩溃会直接带走整个进程
            handled = true;
            return IntPtr.Zero;
        }

        return IntPtr.Zero;
    }

    /// <summary>
    /// 托盘图标：直接从打包进 dll 的 Assets/app.png 生成 HICON（32bpp+alpha）。
    /// 比 ExtractIconEx 稳（不依赖 exe 布局/权限），也和窗口/任务栏的图标同源。
    /// </summary>
    private static IntPtr LoadAppIcon(out bool ownsIcon)
    {
        ownsIcon = false;
        try
        {
            var uri = new Uri("pack://application:,,,/Assets/app.png", UriKind.Absolute);
            var sri = System.Windows.Application.GetResourceStream(uri);
            if (sri is not null)
            {
                using var stream = sri.Stream;
                var decoder = new System.Windows.Media.Imaging.PngBitmapDecoder(stream,
                    System.Windows.Media.Imaging.BitmapCreateOptions.PreservePixelFormat,
                    System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);
                if (decoder.Frames.Count > 0)
                {
                    var frame = decoder.Frames[0];
                    int side = Math.Min(32, Math.Max(16, frame.PixelWidth));
                    var scaled = new System.Windows.Media.Imaging.TransformedBitmap(frame,
                        new System.Windows.Media.ScaleTransform(side / (double)frame.PixelWidth, side / (double)frame.PixelHeight));
                    scaled.Freeze();

                    int w = scaled.PixelWidth, h = scaled.PixelHeight;
                    var converted = new System.Windows.Media.Imaging.FormatConvertedBitmap(scaled,
                        System.Windows.Media.PixelFormats.Bgra32, null, 0);
                    converted.Freeze();

                    var pixels = new byte[w * h * 4];
                    converted.CopyPixels(pixels, w * 4, 0);

                    IntPtr hBitmap = CreateBitmap(w, h, 1, 32, pixels);
                    if (hBitmap != IntPtr.Zero)
                    {
                        var info = new ICONINFO
                        {
                            fIcon = true,
                            xHotspot = 0,
                            yHotspot = 0,
                            hbmMask = CreateBitmap(w, h, 1, 1, new byte[((w + 15) / 16 * 2) * h]),
                            hbmColor = hBitmap,
                        };
                        var hIcon = CreateIconIndirect(ref info);
                        DeleteObject(info.hbmMask);
                        DeleteObject(info.hbmColor);
                        if (hIcon != IntPtr.Zero)
                        {
                            ownsIcon = true;
                            return hIcon;
                        }
                    }
                }
            }
        }
        catch
        {
            // 资源加载失败就退回系统默认图标（不可销毁）
        }

        return LoadIcon(IntPtr.Zero, new IntPtr(32512));   // IDI_APPLICATION（系统共享图标，不可销毁）
    }

    private static string Trim(string text, int max = 127)
    {
        text = (text ?? "").Replace("\r", " ").Replace("\n", " ").Trim();
        return text.Length <= max ? text : text[..max];
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        try
        {
            if (_added)
            {
                var data = CreateData();
                data.uFlags = 0;
                Shell_NotifyIcon(NIM_DELETE, ref data);
                _added = false;
            }
        }
        catch
        {
            // 退出时删不掉也不影响进程结束
        }

        try { if (_hostHwnd != IntPtr.Zero) { DestroyWindow(_hostHwnd); _hostHwnd = IntPtr.Zero; } } catch { }

        // 只销毁自己 Extract 出来的图标；LoadIcon(IDI_APPLICATION) 是系统共享图标，绝不能 Destroy
        if (_iconHandle != IntPtr.Zero && _ownsIcon)
        {
            DestroyIcon(_iconHandle);
        }
        _iconHandle = IntPtr.Zero;
    }

    // ---------------------------------------------------------------- 消息宿主窗口（纯 Win32，与 WPF/UIA 完全隔离）

    private const string HostClassName = "LinguaLiteTraySink";

    /// <summary>注册一个只收消息的隐藏窗口，返回它的 HWND；失败返回 IntPtr.Zero。</summary>
    private IntPtr CreateMessageWindow()
    {
        try
        {
            var wndClass = new WNDCLASSEX
            {
                cbSize = Marshal.SizeOf<WNDCLASSEX>(),
                lpfnWndProc = _trayWndProc,
                lpszClassName = HostClassName,
                hInstance = GetModuleHandle(null),
            };

            ushort atom = RegisterClassEx(ref wndClass);
            if (atom == 0)
            {
                int err = Marshal.GetLastWin32Error();
                if (err != 1410) return IntPtr.Zero;   // 1410 = ERROR_CLASS_ALREADY_EXISTS
            }

            // HWND_MESSAGE 父窗口：message-only 窗口，不进任何窗口枚举/UIA/Alt-Tab
            var hwnd = CreateWindowEx(
                0, HostClassName, "LinguaLiteTraySink",
                0x80000000u,   // WS_POPUP
                0, 0, 0, 0,
                new IntPtr(-3),   // HWND_MESSAGE
                IntPtr.Zero, GetModuleHandle(null), IntPtr.Zero);

            return hwnd;
        }
        catch
        {
            return IntPtr.Zero;
        }
    }

    /// <summary>窗口过程：转发给当前实例（托盘图标在进程里只有一个）。</summary>
    private static readonly WndProcDelegate _trayWndProc = TrayWndProcStatic;

    [System.Runtime.InteropServices.UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate IntPtr WndProcDelegate(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam);

    private static IntPtr TrayWndProcStatic(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam)
    {
        var instance = _current;
        if (instance is null) return DefWindowProc(hwnd, msg, wParam, lParam);
        return instance.TrayWndProc(hwnd, msg, wParam, lParam);
    }

    private static TrayIcon? _current;

    private IntPtr TrayWndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam)
    {
        try
        {
            if (msg == WM_TRAYICON)
            {
                int mouse = lParam.ToInt32();
                switch (mouse)
                {
                    case WM_LBUTTONUP:
                    case WM_LBUTTONDBLCLK:
                        LeftClick?.Invoke(this, EventArgs.Empty);
                        break;

                    case WM_RBUTTONUP:
                    case WM_RBUTTONDBLCLK:
                        RightClick?.Invoke(this, EventArgs.Empty);
                        break;
                }
                return IntPtr.Zero;
            }

            if (msg == _taskbarCreatedMessage && _taskbarCreatedMessage != 0)
            {
                // 资源管理器重启（或首次广播）后托盘被清空，重新加回来；失败只影响显示
                try { _added = false; Add(); } catch { _added = false; }
                return IntPtr.Zero;
            }
        }
        catch
        {
            // 托盘回调里任何异常都不能冒泡
            return DefWindowProc(hwnd, msg, wParam, lParam);
        }

        return DefWindowProc(hwnd, msg, wParam, lParam);
    }

    // ---------------------------------------------------------------- Win32

    // 用显式布局完全按官方 x64 偏移排列（隐式布局在 Guid/IntPtr 混合时算错 pad，导致 NIM_ADD 被拒）
    [StructLayout(LayoutKind.Explicit, CharSet = CharSet.Unicode, Pack = 8)]
    private struct NOTIFYICONDATA
    {
        [FieldOffset(0)] public int cbSize;
        [FieldOffset(8)] public IntPtr hWnd;
        [FieldOffset(16)] public int uID;
        [FieldOffset(20)] public int uFlags;
        [FieldOffset(24)] public int uCallbackMessage;
        [FieldOffset(32)] public IntPtr hIcon;

        [FieldOffset(40), MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string szTip;

        [FieldOffset(296)] public int dwState;
        [FieldOffset(300)] public int dwStateMask;

        [FieldOffset(304), MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string szInfo;

        [FieldOffset(816)] public int uTimeoutOrVersion;

        [FieldOffset(824), MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
        public string szInfoTitle;

        [FieldOffset(952)] public int dwInfoFlags;
        [FieldOffset(960)] public Guid guidItem;
        [FieldOffset(976)] public IntPtr hBalloonIcon;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool Shell_NotifyIcon(int dwMessage, ref NOTIFYICONDATA lpData);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessage(string lpString);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int ExtractIconEx(string lpszFile, int nIconIndex, IntPtr[]? phiconLarge, IntPtr[]? phiconSmall, int nIcons);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr hIcon);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WNDCLASSEX
    {
        public int cbSize;
        public uint style;
        public WndProcDelegate lpfnWndProc;
        public int cbClsExtra;
        public int cbWndExtra;
        public IntPtr hInstance;
        public IntPtr hIcon;
        public IntPtr hCursor;
        public IntPtr hbrBackground;
        public string? lpszMenuName;      // 指针字段，不是内联字符串
        public string lpszClassName;
        public IntPtr hIconSm;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern ushort RegisterClassEx(ref WNDCLASSEX lpWndClass);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowEx(
        uint dwExStyle, string lpClassName, string lpWindowName,
        uint dwStyle, int x, int y, int nWidth, int nHeight,
        IntPtr hWndParent, IntPtr hMenu, IntPtr hInstance, IntPtr lpParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyWindow(IntPtr hWnd);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string? lpModuleName);

    [DllImport("user32.dll")]
    private static extern IntPtr DefWindowProc(IntPtr hWnd, int Msg, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern void SetLastError(uint dwErrCode);

    [StructLayout(LayoutKind.Sequential)]
    private struct ICONINFO
    {
        public bool fIcon;
        public int xHotspot;
        public int yHotspot;
        public IntPtr hbmMask;
        public IntPtr hbmColor;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr CreateIconIndirect(ref ICONINFO piconinfo);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern IntPtr CreateBitmap(int nWidth, int nHeight, uint nPlanes, uint nBitCount, byte[] lpBits);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr hObject);

    [DllImport("user32.dll")]
    private static extern IntPtr LoadIcon(IntPtr hInstance, IntPtr lpIconName);
}
