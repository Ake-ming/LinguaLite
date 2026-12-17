using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace LinguaLite.Ui;

/// <summary>
/// 全屏「区域截图」选图层：把整个屏幕压暗，拖一个矩形框，松开鼠标就把那一块截成 BitmapSource。
/// <para>不经过剪贴板，截完直接交给 <see cref="Core.ImagePayload"/>；之后走的就是普通的图片翻译链路
/// （多模态 / 系统 OCR / 按原图排版都照常工作）。</para>
/// <para>Esc 或鼠标右键取消。选区层铺满整个虚拟屏幕，多显示器也能框选。</para>
/// </summary>
public sealed class ScreenshotOverlay : Window
{
    private const int SM_XVIRTUALSCREEN = 76;
    private const int SM_YVIRTUALSCREEN = 77;
    private const int SM_CXVIRTUALSCREEN = 78;
    private const int SM_CYVIRTUALSCREEN = 79;

    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int nIndex);
    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr hdc);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleBitmap(IntPtr hdc, int width, int height);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr hdc, IntPtr hObject);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr hObject);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr hdc);
    [DllImport("gdi32.dll")] private static extern bool BitBlt(IntPtr hdcDest, int xDest, int yDest, int width, int height, IntPtr hdcSrc, int xSrc, int ySrc, int rop);
    [DllImport("gdi32.dll")] private static extern int GetDIBits(IntPtr hdc, IntPtr hBitmap, uint startScan, uint scanLines, byte[] buffer, ref BITMAPINFOHEADER header, uint usage);

    private const int SRCCOPY = 0x00CC0020;
    private const int CAPTUREBLT = 0x40000000;
    private const uint DIB_RGB_COLORS = 0;

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFOHEADER
    {
        public int biSize;
        public int biWidth;
        public int biHeight;
        public short biPlanes;
        public short biBitCount;
        public int biCompression;
        public int biSizeImage;
        public int biXPelsPerMeter;
        public int biYPelsPerMeter;
        public int biClrUsed;
        public int biClrImportant;
    }

    private readonly Canvas _canvas = new();
    private readonly Path _dim;
    private readonly Rectangle _frame;
    private readonly Border _chip;
    private readonly TextBlock _chipText;
    private readonly Border _hintHost;
    private readonly TaskCompletionSource<BitmapSource?> _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private readonly int _originX;
    private readonly int _originY;

    private Point _start;
    private bool _dragging;
    private bool _finished;

    /// <summary>
    /// 弹出选区层并等待用户框选。返回截到的位图；按 Esc / 右键 / 划得太小则返回 null。
    /// 调用方负责先把主窗口藏起来（免得挡住要截的内容）。
    /// </summary>
    public static async Task<BitmapSource?> CaptureAsync()
    {
        var overlay = new ScreenshotOverlay();
        overlay.Show();
        return await overlay._completion.Task.ConfigureAwait(true);
    }

    private ScreenshotOverlay()
    {
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Title = "LinguaLite 截图翻译";
        Cursor = Cursors.Cross;

        _originX = GetSystemMetrics(SM_XVIRTUALSCREEN);
        _originY = GetSystemMetrics(SM_YVIRTUALSCREEN);

        // 覆盖整个虚拟屏幕：Left/Top/Width/Height 用的是 DIP，SystemParameters 给的也是 DIP
        Left = SystemParameters.VirtualScreenLeft;
        Top = SystemParameters.VirtualScreenTop;
        Width = Math.Max(1, SystemParameters.VirtualScreenWidth);
        Height = Math.Max(1, SystemParameters.VirtualScreenHeight);

        _dim = new Path
        {
            Fill = new SolidColorBrush(Color.FromArgb(0x66, 0, 0, 0)),
            IsHitTestVisible = false,
            Data = Geometry.Empty,
        };
        _canvas.Children.Add(_dim);

        _frame = new Rectangle
        {
            Stroke = Theme.Accent,
            StrokeThickness = 2,
            Fill = null,
            Visibility = Visibility.Collapsed,
            IsHitTestVisible = false,
            SnapsToDevicePixels = true,
        };
        _canvas.Children.Add(_frame);

        _chipText = new TextBlock
        {
            Foreground = Brushes.White,
            FontFamily = Theme.UiFont,
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            Text = "0 × 0",
        };
        _chip = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0xD9, 0x1F, 0x23, 0x29)),
            CornerRadius = new CornerRadius(5),
            Padding = new Thickness(8, 3, 8, 3),
            Child = _chipText,
            Visibility = Visibility.Collapsed,
            IsHitTestVisible = false,
        };
        _canvas.Children.Add(_chip);

        var hintText = new TextBlock
        {
            Text = "拖动鼠标选择要翻译的区域　·　Esc 或右键取消",
            Foreground = Brushes.White,
            FontFamily = Theme.UiFont,
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
        };
        _hintHost = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0xCC, 0x1F, 0x23, 0x29)),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(14, 8, 14, 8),
            Child = hintText,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 36, 0, 0),
            IsHitTestVisible = false,
        };

        var root = new Grid { Background = Brushes.Transparent };
        root.Children.Add(_canvas);
        root.Children.Add(_hintHost);
        Content = root;

        MouseLeftButtonDown += OnDown;
        MouseMove += OnMove;
        MouseLeftButtonUp += OnUp;
        MouseRightButtonDown += (_, e) => { e.Handled = true; Cancel(); };
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { e.Handled = true; Cancel(); }
        };
        Loaded += (_, _) => UpdateDim(Rect.Empty);
        SizeChanged += (_, _) => UpdateDim(Rect.Empty);

        // 兜底：要是窗口被别的途径关掉（比如 Alt+F4），也要把等待方唤醒，免得调用方一直挂着
        Closed += (_, _) => _completion.TrySetResult(null);
    }

    // ---------------------------------------------------------------- 鼠标

    private void OnDown(object sender, MouseButtonEventArgs e)
    {
        if (_finished) return;

        _start = e.GetPosition(this);
        _dragging = true;
        var initial = new Rect(_start, new Size(0, 0));
        _frame.Visibility = Visibility.Visible;
        _chip.Visibility = Visibility.Visible;
        _hintHost.Visibility = Visibility.Collapsed;
        CaptureMouse();
        UpdateVisual(initial);
        e.Handled = true;
    }

    private void OnMove(object sender, MouseEventArgs e)
    {
        if (!_dragging || _finished) return;

        UpdateVisual(Normalize(_start, e.GetPosition(this)));
    }

    private async void OnUp(object sender, MouseButtonEventArgs e)
    {
        if (!_dragging || _finished) return;

        _dragging = false;
        ReleaseMouseCapture();

        var selection = Normalize(_start, e.GetPosition(this));
        if (selection.Width < 8 || selection.Height < 8)
        {
            // 只是点了一下（没拖动）：当作取消，别截一个 0×0 的图
            Cancel();
            return;
        }

        await FinishAsync(selection);
    }

    private static Rect Normalize(Point a, Point b)
    {
        double x = Math.Min(a.X, b.X);
        double y = Math.Min(a.Y, b.Y);
        return new Rect(x, y, Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));
    }

    /// <summary>选框 = 整屏矩形减掉选区（EvenOdd），选区里保持原样明亮。</summary>
    private void UpdateVisual(Rect selection)
    {
        UpdateDim(selection);

        Canvas.SetLeft(_frame, selection.X);
        Canvas.SetTop(_frame, selection.Y);
        _frame.Width = Math.Max(0, selection.Width);
        _frame.Height = Math.Max(0, selection.Height);

        var dpi = VisualTreeHelper.GetDpi(this);
        _chipText.Text = $"{Math.Round(selection.Width * dpi.DpiScaleX)} × {Math.Round(selection.Height * dpi.DpiScaleY)}";

        // 尺寸标签放在选区右下角外侧，贴边时翻到里侧
        double chipW = 92, chipH = 26;
        double left = selection.Right + 6;
        double top = selection.Bottom + 6;
        if (left + chipW > ActualWidth) left = Math.Max(4, selection.Right - chipW - 6);
        if (top + chipH > ActualHeight) top = Math.Max(4, selection.Bottom - chipH - 6);

        Canvas.SetLeft(_chip, left);
        Canvas.SetTop(_chip, top);
        _canvas.Width = ActualWidth;
        _canvas.Height = ActualHeight;
    }

    private void UpdateDim(Rect selection)
    {
        var group = new GeometryGroup { FillRule = FillRule.EvenOdd };
        group.Children.Add(new RectangleGeometry(new Rect(0, 0, Math.Max(1, ActualWidth), Math.Max(1, ActualHeight))));
        if (selection.Width > 0 && selection.Height > 0) group.Children.Add(new RectangleGeometry(selection));
        _dim.Data = group;
    }

    // ---------------------------------------------------------------- 收尾

    private async Task FinishAsync(Rect selection)
    {
        _finished = true;
        ReleaseMouseCapture();

        // DIP → 物理像素：本进程是系统级 DPI 感知，窗口坐标乘窗口 DPI 就是屏幕物理坐标
        var dpi = VisualTreeHelper.GetDpi(this);
        int x = _originX + (int)Math.Round(selection.X * dpi.DpiScaleX);
        int y = _originY + (int)Math.Round(selection.Y * dpi.DpiScaleY);
        int w = Math.Max(1, (int)Math.Round(selection.Width * dpi.DpiScaleX));
        int h = Math.Max(1, (int)Math.Round(selection.Height * dpi.DpiScaleY));

        // 先把自己藏起来再截，否则会把遮罩一起截进去；等一帧让合成器把窗口撤掉
        Hide();
        await Task.Delay(130);

        var image = CaptureScreen(x, y, w, h);
        _completion.TrySetResult(image);

        Close();
    }

    private void Cancel()
    {
        if (_finished) return;
        _finished = true;
        ReleaseMouseCapture();
        _completion.TrySetResult(null);
        Close();
    }

    /// <summary>
    /// 用 GDI 的 BitBlt 从屏幕 DC 上拷一块（带 CAPTUREBLT，能截到分层窗口，比如浏览器硬件加速画面）。
    /// 不引 System.Drawing：直接 BitBlt 到内存位图，再用 GetDIBits 读成 BGRA 交给 WPF。
    /// </summary>
    private static BitmapSource? CaptureScreen(int x, int y, int width, int height)
    {
        // 防御：选区必须落在虚拟屏幕范围内
        int vx = GetSystemMetrics(SM_XVIRTUALSCREEN);
        int vy = GetSystemMetrics(SM_YVIRTUALSCREEN);
        int vw = GetSystemMetrics(SM_CXVIRTUALSCREEN);
        int vh = GetSystemMetrics(SM_CYVIRTUALSCREEN);
        if (width <= 0 || height <= 0 || vw <= 0 || vh <= 0) return null;

        x = Math.Clamp(x, vx, vx + vw - 1);
        y = Math.Clamp(y, vy, vy + vh - 1);
        width = Math.Min(width, vx + vw - x);
        height = Math.Min(height, vy + vh - y);
        if (width <= 0 || height <= 0) return null;

        IntPtr screenDc = IntPtr.Zero, memDc = IntPtr.Zero, hBitmap = IntPtr.Zero, old = IntPtr.Zero;
        try
        {
            screenDc = GetDC(IntPtr.Zero);
            if (screenDc == IntPtr.Zero) return null;

            memDc = CreateCompatibleDC(screenDc);
            if (memDc == IntPtr.Zero) return null;

            hBitmap = CreateCompatibleBitmap(screenDc, width, height);
            if (hBitmap == IntPtr.Zero) return null;

            old = SelectObject(memDc, hBitmap);
            if (!BitBlt(memDc, 0, 0, width, height, screenDc, x, y, SRCCOPY | CAPTUREBLT)) return null;

            // GetDIBits 要求位图当前没有被选进 DC
            SelectObject(memDc, old);
            old = IntPtr.Zero;

            var header = new BITMAPINFOHEADER
            {
                biSize = Marshal.SizeOf<BITMAPINFOHEADER>(),
                biWidth = width,
                biHeight = -height,          // 负数 = 自顶向下，行序和 WPF 一致
                biPlanes = 1,
                biBitCount = 32,
                biCompression = 0,           // BI_RGB
            };

            var buffer = new byte[width * height * 4];
            if (GetDIBits(memDc, hBitmap, 0, (uint)height, buffer, ref header, DIB_RGB_COLORS) == 0) return null;

            var source = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgr32, null, buffer, width * 4);
            source.Freeze();
            return source;
        }
        catch
        {
            return null;
        }
        finally
        {
            if (old != IntPtr.Zero && memDc != IntPtr.Zero) SelectObject(memDc, old);
            if (hBitmap != IntPtr.Zero) DeleteObject(hBitmap);
            if (memDc != IntPtr.Zero) DeleteDC(memDc);
            if (screenDc != IntPtr.Zero) ReleaseDC(IntPtr.Zero, screenDc);
        }
    }
}