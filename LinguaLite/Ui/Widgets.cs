using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using LinguaLite.Core;

namespace LinguaLite.Ui;

public enum IconKind
{
    Search, Gear, History, Copy, Paste, Trash, Star, StarFilled, ChevronDown, ChevronRight, ChevronLeft,
    Close, Check, Plus, Stop, Translate, Refresh, Warning, ArrowRight, Model, Info, Clear, Minimize, Maximize, Power,
    Markdown, Camera
}

/// <summary>矢量图标（纯几何，不依赖图标字体）。</summary>
public static class Icons
{
    public static FrameworkElement Create(IconKind kind, double size, Brush stroke, double thickness = 1.8)
    {
        var brush = stroke as SolidColorBrush ?? Theme.TextSecondary;
        var canvas = new Canvas { Width = 24, Height = 24 };
        var pen = new Pen(brush, thickness)
        {
            LineJoin = PenLineJoin.Round,
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round,
        };
        // 画笔故意不 Freeze：主题色画刷是活的，冻结它会让「换主题色」在图标上失效
        var fill = brush;

        switch (kind)
        {
            case IconKind.Search:
                AddRing(canvas, pen, 9.5, 9.5, 6.5);
                AddLine(canvas, pen, 14.4, 14.4, 20.5, 20.5);
                break;

            case IconKind.Gear:
                AddRing(canvas, pen, 12, 12, 3.4);
                for (int i = 0; i < 8; i++)
                {
                    double a = Math.PI / 4 * i + Math.PI / 8;
                    AddLine(canvas, pen,
                        12 + Math.Cos(a) * 5.4, 12 + Math.Sin(a) * 5.4,
                        12 + Math.Cos(a) * 8.8, 12 + Math.Sin(a) * 8.8);
                }
                break;

            case IconKind.History:
                AddRing(canvas, pen, 12, 12, 8.6);
                AddPoly(canvas, pen, new[] { new Point(12, 6.8), new Point(12, 12.4), new Point(16.4, 14.6) });
                break;

            case IconKind.Copy:
                AddRoundRect(canvas, pen, null, 3.5, 3.5, 10.5, 12, 2);
                AddRoundRect(canvas, pen, null, 10, 8.5, 10.5, 12, 2);
                break;

            case IconKind.Paste:
                AddRoundRect(canvas, pen, null, 5, 6.5, 14, 14, 2.5);
                AddRoundRect(canvas, pen, fill, 9, 3.2, 6, 4, 1.6);
                break;

            case IconKind.Trash:
                AddLine(canvas, pen, 4, 7.2, 20, 7.2);
                AddPoly(canvas, pen, new[] { new Point(9.2, 7.2), new Point(9.2, 4.4), new Point(14.8, 4.4), new Point(14.8, 7.2) });
                AddPoly(canvas, pen, new[] { new Point(6.2, 7.2), new Point(7.6, 20.2), new Point(16.4, 20.2), new Point(17.8, 7.2) }, close: true);
                AddLine(canvas, pen, 10.6, 10.5, 10.9, 17.2);
                AddLine(canvas, pen, 13.4, 10.5, 13.1, 17.2);
                break;

            case IconKind.Star:
                AddPath(canvas, pen, StarGeometry(12, 12.2, 8.6, 3.7), null);
                break;

            case IconKind.StarFilled:
                AddPath(canvas, pen, StarGeometry(12, 12.2, 8.6, 3.7), fill);
                break;

            case IconKind.ChevronDown:
                AddPoly(canvas, pen, new[] { new Point(6.5, 9.5), new Point(12, 15), new Point(17.5, 9.5) });
                break;

            case IconKind.ChevronRight:
                AddPoly(canvas, pen, new[] { new Point(9.5, 6.5), new Point(15, 12), new Point(9.5, 17.5) });
                break;

            case IconKind.ChevronLeft:
                AddPoly(canvas, pen, new[] { new Point(14.5, 6.5), new Point(9, 12), new Point(14.5, 17.5) });
                break;

            case IconKind.Close:
            case IconKind.Clear:
                AddLine(canvas, pen, 6.5, 6.5, 17.5, 17.5);
                AddLine(canvas, pen, 17.5, 6.5, 6.5, 17.5);
                break;

            case IconKind.Check:
                AddPoly(canvas, pen, new[] { new Point(5, 12.6), new Point(9.8, 17.4), new Point(19, 6.6) });
                break;

            case IconKind.Plus:
                AddLine(canvas, pen, 12, 5, 12, 19);
                AddLine(canvas, pen, 5, 12, 19, 12);
                break;

            case IconKind.Stop:
                AddRoundRect(canvas, pen, fill, 7, 7, 10, 10, 2.4);
                break;

            case IconKind.Translate:
                var han = new TextBlock
                {
                    Text = "文",
                    FontSize = 12.5,
                    FontFamily = Theme.TextFont,
                    Foreground = brush,
                };
                Canvas.SetLeft(han, 1);
                Canvas.SetTop(han, 3);
                canvas.Children.Add(han);

                var latin = new TextBlock
                {
                    Text = "A",
                    FontSize = 9.5,
                    FontWeight = FontWeights.SemiBold,
                    FontFamily = Theme.UiFont,
                    Foreground = brush,
                };
                Canvas.SetLeft(latin, 13.5);
                Canvas.SetTop(latin, 11);
                canvas.Children.Add(latin);
                break;

            case IconKind.Refresh:
                AddPath(canvas, pen, ArcGeometry(12, 12, 8.2, -1.1, 4.5), null);
                AddPoly(canvas, pen, new[] { new Point(18.6, 2.2), new Point(19.4, 6.8), new Point(14.8, 7.6) });
                break;

            case IconKind.Warning:
                AddPoly(canvas, pen, new[] { new Point(12, 3.2), new Point(21, 20), new Point(3, 20) }, close: true);
                AddLine(canvas, pen, 12, 9.6, 12, 14.2);
                AddDot(canvas, fill, 12, 17.2, 1.1);
                break;

            case IconKind.ArrowRight:
                AddLine(canvas, pen, 4, 12, 19, 12);
                AddPoly(canvas, pen, new[] { new Point(13.6, 6.6), new Point(19, 12), new Point(13.6, 17.4) });
                break;

            case IconKind.Model:
                AddRoundRect(canvas, pen, null, 3.2, 5.2, 17.6, 13.6, 3);
                AddLine(canvas, pen, 3.2, 9.4, 20.8, 9.4);
                AddDot(canvas, fill, 6.4, 7.3, 1);
                break;

            case IconKind.Minimize:
                AddLine(canvas, pen, 5.5, 12.5, 18.5, 12.5);
                break;

            case IconKind.Maximize:
                AddRoundRect(canvas, pen, null, 5, 5, 14, 14, 2);
                break;

            case IconKind.Power:
                // 电源符号：顶部留口的圆环 + 一根竖线
                AddPath(canvas, pen, ArcGeometry(12, 12.8, 7.6, -Math.PI / 2 + 0.62, Math.PI * 2 - 1.24), null);
                AddLine(canvas, pen, 12, 3.4, 12, 11.6);
                break;

            case IconKind.Camera:
                // 相机：机身 + 顶部凸起 + 镜头
                AddRoundRect(canvas, pen, null, 3.2, 7.4, 17.6, 12.4, 2.4);
                AddPoly(canvas, pen, new[] { new Point(8.2, 7.4), new Point(9.6, 4.8), new Point(14.4, 4.8), new Point(15.8, 7.4) });
                AddRing(canvas, pen, 12, 13.6, 3.4);
                break;

            case IconKind.Markdown:
                // 「M + 向下箭头」：Markdown 的通用标记
                var mark = new TextBlock
                {
                    Text = "M",
                    FontSize = 10.5,
                    FontWeight = FontWeights.Bold,
                    FontFamily = Theme.UiFont,
                    Foreground = brush,
                };
                Canvas.SetLeft(mark, 2.2);
                Canvas.SetTop(mark, 1.5);
                canvas.Children.Add(mark);

                AddLine(canvas, pen, 13.2, 10.6, 13.2, 20.4);
                AddPoly(canvas, pen, new[] { new Point(9.8, 17.4), new Point(13.2, 20.8), new Point(16.6, 17.4) });
                break;

            case IconKind.Info:
                AddRing(canvas, pen, 12, 12, 8.6);
                AddLine(canvas, pen, 12, 11, 12, 16.4);
                AddDot(canvas, fill, 12, 7.8, 1.1);
                break;
        }

        return new Viewbox
        {
            Child = canvas,
            Stretch = Stretch.Uniform,
            StretchDirection = StretchDirection.Both,
            Width = size,
            Height = size,
            SnapsToDevicePixels = true,
        };
    }

    private static void AddLine(Canvas c, Pen pen, double x1, double y1, double x2, double y2)
    {
        var line = new System.Windows.Shapes.Line { X1 = x1, Y1 = y1, X2 = x2, Y2 = y2, Stroke = pen.Brush, StrokeThickness = pen.Thickness };
        c.Children.Add(line);
    }

    private static void AddPoly(Canvas c, Pen pen, Point[] points, bool close = false)
    {
        var poly = new System.Windows.Shapes.Polyline
        {
            Stroke = pen.Brush,
            StrokeThickness = pen.Thickness,
            Points = new PointCollection(points),
            StrokeLineJoin = PenLineJoin.Round,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
        };
        c.Children.Add(poly);
        if (close)
        {
            var last = points[^1];
            AddLine(c, pen, last.X, last.Y, points[0].X, points[0].Y);
        }
    }

    private static void AddRing(Canvas c, Pen pen, double cx, double cy, double r, Brush? fill = null)
    {
        var ellipse = new System.Windows.Shapes.Ellipse
        {
            Width = r * 2,
            Height = r * 2,
            Stroke = pen.Brush,
            StrokeThickness = pen.Thickness,
            Fill = fill,
        };
        c.Children.Add(ellipse);
        Canvas.SetLeft(ellipse, cx - r);
        Canvas.SetTop(ellipse, cy - r);
    }

    private static void AddDot(Canvas c, Brush fill, double cx, double cy, double r)
    {
        var ellipse = new System.Windows.Shapes.Ellipse { Width = r * 2, Height = r * 2, Fill = fill };
        c.Children.Add(ellipse);
        Canvas.SetLeft(ellipse, cx - r);
        Canvas.SetTop(ellipse, cy - r);
    }

    private static void AddRoundRect(Canvas c, Pen? pen, Brush? fill, double x, double y, double w, double h, double radius)
    {
        var rect = new System.Windows.Shapes.Rectangle
        {
            Width = w,
            Height = h,
            RadiusX = radius,
            RadiusY = radius,
            Stroke = pen?.Brush,
            StrokeThickness = pen?.Thickness ?? 0,
            Fill = fill,
        };
        c.Children.Add(rect);
        Canvas.SetLeft(rect, x);
        Canvas.SetTop(rect, y);
    }

    private static void AddPath(Canvas c, Pen pen, Geometry data, Brush? fill) =>
        c.Children.Add(new System.Windows.Shapes.Path
        {
            Data = data,
            Stroke = pen.Brush,
            StrokeThickness = pen.Thickness,
            Fill = fill,
        });

    public static Geometry StarGeometry(double cx, double cy, double outer, double inner, int points = 5)
    {
        var geo = new StreamGeometry();
        using (var ctx = geo.Open())
        {
            for (int i = 0; i < points * 2; i++)
            {
                double r = i % 2 == 0 ? outer : inner;
                double a = -Math.PI / 2 + Math.PI * i / points;
                var p = new Point(cx + Math.Cos(a) * r, cy + Math.Sin(a) * r);
                if (i == 0) ctx.BeginFigure(p, true, true);
                else ctx.LineTo(p, true, true);
            }
        }
        geo.Freeze();
        return geo;
    }

    public static Geometry ArcGeometry(double cx, double cy, double r, double fromAngle, double sweepAngle)
    {
        var geo = new StreamGeometry();
        using var ctx = geo.Open();
        int steps = Math.Max(8, (int)(Math.Abs(sweepAngle) / 0.25));
        bool first = true;
        for (int i = 0; i <= steps; i++)
        {
            double a = fromAngle + sweepAngle * i / steps;
            var p = new Point(cx + Math.Cos(a) * r, cy + Math.Sin(a) * r);
            if (first) { ctx.BeginFigure(p, false, false); first = false; }
            else ctx.LineTo(p, true, false);
        }
        geo.Freeze();
        return geo;
    }
}

/// <summary>语言旗标（几何绘制，跨系统一致，不依赖 emoji 字体）。</summary>
public sealed class FlagIcon : FrameworkElement
{
    private readonly FlagSpec _spec;

    public FlagIcon(FlagSpec spec, double height = 13)
    {
        _spec = spec;
        Height = Math.Round(height);
        Width = Math.Round(height * 1.42);
        SnapsToDevicePixels = true;
        IsHitTestVisible = false;
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w <= 0.5 || h <= 0.5 || _spec.Colors.Length == 0) return;

        double radius = Math.Min(2.6, h * 0.2);
        var clip = new RectangleGeometry(new Rect(0, 0, w, h), radius, radius);
        dc.PushClip(clip);

        var colors = _spec.Colors;
        switch (_spec.Kind)
        {
            case "stripesH":
            {
                int n = colors.Length;
                for (int i = 0; i < n; i++)
                    dc.DrawRectangle(Theme.Brush(colors[i]), null, new Rect(0, h * i / n, w, h / n + 0.6));
                break;
            }
            case "stripesV":
            {
                int n = colors.Length;
                for (int i = 0; i < n; i++)
                    dc.DrawRectangle(Theme.Brush(colors[i]), null, new Rect(w * i / n, 0, w / n + 0.6, h));
                break;
            }
            case "us":
            {
                for (int i = 0; i < 6; i++)
                    dc.DrawRectangle(Theme.Brush(i % 2 == 0 ? colors[0] : colors[1]), null, new Rect(0, h * i / 6, w, h / 6 + 0.6));
                dc.DrawRectangle(Theme.Brush(colors[2]), null, new Rect(0, 0, w * 0.46, h * 0.56));
                break;
            }
            case "ptv":
            {
                dc.DrawRectangle(Theme.Brush(colors[0]), null, new Rect(0, 0, w * 0.42, h));
                dc.DrawRectangle(Theme.Brush(colors[1]), null, new Rect(w * 0.42, 0, w * 0.58, h));
                DrawCircle(dc, Theme.Brush(colors[2]), w * 0.42, h * 0.5, Math.Min(w, h) * 0.24);
                break;
            }
            case "circle":
            {
                dc.DrawRectangle(Theme.Brush(colors[0]), null, new Rect(0, 0, w, h));
                DrawCircle(dc, Theme.Brush(colors[1]), w / 2, h / 2, Math.Min(w, h) * 0.34);
                break;
            }
            case "crescent":
            {
                double r = Math.Min(w, h) * 0.33;
                dc.DrawRectangle(Theme.Brush(colors[0]), null, new Rect(0, 0, w, h));
                DrawCircle(dc, Theme.Brush(colors[1]), w * 0.44, h / 2, r);
                DrawCircle(dc, Theme.Brush(colors[0]), w * 0.50, h / 2, r * 0.85);
                break;
            }
            case "roc":
            {
                dc.DrawRectangle(Theme.Brush(colors[0]), null, new Rect(0, 0, w, h));
                dc.DrawRectangle(Theme.Brush(colors[1]), null, new Rect(0, 0, w * 0.52, h * 0.55));
                DrawCircle(dc, Theme.Brush(colors[2]), w * 0.26, h * 0.275, h * 0.17);
                break;
            }
            case "kr":
            {
                double r = Math.Min(w, h) * 0.36;
                dc.DrawRectangle(Theme.Brush(colors[0]), null, new Rect(0, 0, w, h));
                dc.DrawGeometry(Theme.Brush(colors[1]), null, ArcSlice(w / 2, h / 2, r, Math.PI, -Math.PI));
                dc.DrawGeometry(Theme.Brush(colors[2]), null, ArcSlice(w / 2, h / 2, r, 0, -Math.PI));
                break;
            }
            case "star":
            {
                dc.DrawRectangle(Theme.Brush(colors[0]), null, new Rect(0, 0, w, h));
                if (_spec.Accent is not null)
                    dc.DrawGeometry(Theme.Brush(_spec.Accent), null,
                        Icons.StarGeometry(w * 0.28, h * 0.30, Math.Min(w, h) * 0.26, Math.Min(w, h) * 0.11));
                break;
            }
            default:
                dc.DrawRectangle(Theme.Brush(colors[0]), null, new Rect(0, 0, w, h));
                break;
        }

        dc.Pop();

        if (_spec.Kind != "plain")
            dc.DrawGeometry(null, new Pen(Theme.Brush("#D5DAE1", 210), 0.9), clip);
    }

    private static void DrawCircle(DrawingContext dc, Brush brush, double cx, double cy, double r) =>
        dc.DrawEllipse(brush, null, new Point(cx, cy), r, r);

    private static Geometry ArcSlice(double cx, double cy, double r, double fromAngle, double sweepAngle)
    {
        var geo = new StreamGeometry();
        using var ctx = geo.Open();
        ctx.BeginFigure(new Point(cx, cy), true, true);
        int steps = Math.Max(12, (int)(Math.Abs(sweepAngle) / 0.2));
        for (int i = 0; i <= steps; i++)
        {
            double a = fromAngle + sweepAngle * i / steps;
            ctx.LineTo(new Point(cx + Math.Cos(a) * r, cy + Math.Sin(a) * r), true, true);
        }
        geo.Freeze();
        return geo;
    }
}

/// <summary带悬停/按下状态的圆角可点区域（本项目的“按钮”基础件）。</summary>
public class HoverButton : Border
{
    private Brush _normal = Brushes.Transparent;
    private Brush _hover = Theme.Hover;
    private Brush _pressed = Theme.Pressed;
    private Brush _active = Theme.AccentSoft;
    private bool _hovering;
    private bool _down;
    private bool _activeState;
    private bool _enabled = true;

    public event EventHandler<RoutedEventArgs>? Clicked;

    public HoverButton(FrameworkElement? content = null, double cornerRadius = 8)
    {
        CornerRadius = new CornerRadius(cornerRadius);
        BorderThickness = new Thickness(0);
        Background = Brushes.Transparent;
        Child = content;
        Cursor = Cursors.Hand;
        SnapsToDevicePixels = true;
        Focusable = false;
    }

    public bool IsEnabled2 => _enabled;
    public bool IsDown => _down;

    public void SetColors(Brush? normal, Brush? hover, Brush? pressed)
    {
        _normal = normal ?? Brushes.Transparent;
        _hover = hover ?? Theme.Hover;
        _pressed = pressed ?? Theme.Pressed;
        ApplyBackground();
    }

    public void SetActiveBrush(Brush brush) => _active = brush;

    public void SetActive(bool active)
    {
        _activeState = active;
        ApplyBackground();
    }

    public void SetOutline(Brush? brush, double thickness = 1)
    {
        BorderBrush = brush ?? Brushes.Transparent;
        BorderThickness = brush is null ? new Thickness(0) : new Thickness(thickness);
    }

    public void SetPadding(Thickness value) => Padding = value;

    public void SetEnabled(bool enabled)
    {
        if (_enabled == enabled) return;
        _enabled = enabled;
        Cursor = enabled ? Cursors.Hand : Cursors.Arrow;
        // 禁用时只淡化，保留原有配色，避免白字落在浅灰底上
        Opacity = enabled ? 1d : 0.5d;
        if (!enabled) _down = _hovering = false;
        ApplyBackground();
    }

    public void Invoke() => Clicked?.Invoke(this, new RoutedEventArgs());

    private void ApplyBackground()
    {
        Background = _down ? _pressed
            : _activeState ? _active
            : _hovering ? _hover
            : _normal;
    }

    protected override void OnMouseEnter(MouseEventArgs e)
    {
        _hovering = true;
        ApplyBackground();
        base.OnMouseEnter(e);
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        _hovering = false;
        _down = false;
        ApplyBackground();
        base.OnMouseLeave(e);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        if (_enabled)
        {
            _down = true;
            CaptureMouse();
            ApplyBackground();
            e.Handled = true;
        }
        base.OnMouseLeftButtonDown(e);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        bool wasDown = _down;
        _down = false;
        if (IsMouseCaptured) ReleaseMouseCapture();
        ApplyBackground();

        if (_enabled && wasDown)
        {
            var p = e.GetPosition(this);
            if (p.X >= 0 && p.Y >= 0 && p.X <= RenderSize.Width && p.Y <= RenderSize.Height)
            {
                Clicked?.Invoke(this, e);
                e.Handled = true;
            }
        }
        base.OnMouseLeftButtonUp(e);
    }
}

/// <summary>开关（CherryStudio 风格：灰/绿胶囊）。</summary>
public sealed class ToggleSwitch : FrameworkElement
{
    private const double OffW = 42, OffH = 23;

    public bool IsOn { get; private set; }
    public event EventHandler<bool>? Changed;

    public ToggleSwitch(bool initial = false, double width = OffW, double height = OffH)
    {
        IsOn = initial;
        Width = width;
        Height = height;
        Cursor = Cursors.Hand;
        SnapsToDevicePixels = true;
    }

    public void Set(bool on)
    {
        if (IsOn == on) return;
        IsOn = on;
        InvalidateVisual();
    }

    public void Flip()
    {
        IsOn = !IsOn;
        InvalidateVisual();
        Changed?.Invoke(this, IsOn);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        Flip();
        e.Handled = true;
        base.OnMouseLeftButtonDown(e);
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w < 8 || h < 8) return;

        var track = IsOn ? Theme.Accent : Theme.Brush("#DFE3E8");
        var geometry = new RectangleGeometry(new Rect(0, 0, w, h), h / 2, h / 2);
        dc.DrawGeometry(track, null, geometry);

        double r = h / 2 - 3;
        double cx = IsOn ? w - r - 3 : r + 3;
        dc.DrawEllipse(Brushes.White, new Pen(Theme.Brush("#000000", 26), 0.8), new Point(cx, h / 2), r, r);
    }
}

/// <summary>分段选择（如 流式 / 一次性、中/英 目标切换）。</summary>
public sealed class Segmented : Border
{
    private readonly List<Border> _segments = new();
    private int _index;

    /// <summary>活着的实例（弱引用）：换主题色后要重新给「选中那一格」上色。</summary>
    private static readonly List<WeakReference<Segmented>> Live = new();

    public event EventHandler<int>? Selected;
    public int Index => _index;

    public Segmented(string[] items, int initial = 0)
    {
        CornerRadius = new CornerRadius(9);
        Background = Theme.FieldBg;
        BorderBrush = Theme.Line;
        BorderThickness = new Thickness(1);
        Padding = new Thickness(3);
        SnapsToDevicePixels = true;

        var row = new StackPanel { Orientation = Orientation.Horizontal };
        for (int i = 0; i < items.Length; i++)
        {
            int idx = i;
            var label = Typo.Label(items[i], 12.5, Theme.TextSecondary);
            var segment = new Border
            {
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(12, 5, 12, 5),
                Background = Brushes.Transparent,
                Cursor = Cursors.Hand,
                Child = label,
            };
            segment.MouseLeftButtonUp += (_, e) =>
            {
                SetIndex(idx);
                Selected?.Invoke(this, idx);
                e.Handled = true;
            };
            _segments.Add(segment);
            row.Children.Add(segment);
        }

        Child = row;
        SetIndex(Math.Clamp(initial, 0, items.Length - 1), raise: false);
        Live.Add(new WeakReference<Segmented>(this));
    }

    /// <summary>换主题色后重新上色：选中那一格的底色 / 文字色是直接赋值的，不会自己跟着 Brush 变。</summary>
    internal static void RefreshTheme()
    {
        for (int i = Live.Count - 1; i >= 0; i--)
        {
            if (Live[i].TryGetTarget(out var segmented)) segmented.SetIndex(segmented._index, raise: false);
            else Live.RemoveAt(i);
        }
    }

    public void SetIndex(int index, bool raise = true)
    {
        if (index < 0 || index >= _segments.Count) return;
        _index = index;

        for (int i = 0; i < _segments.Count; i++)
        {
            bool on = i == index;
            var segment = _segments[i];
            segment.Background = on ? Theme.AccentSoft : Brushes.Transparent;
            if (segment.Child is TextBlock tb)
            {
                tb.Foreground = on ? Theme.AccentText : Theme.TextSecondary;
                tb.FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal;
            }
        }

        if (raise) Selected?.Invoke(this, index);
    }
}

public static class Typo
{
    public static TextBlock Label(
        string text,
        double size = 13,
        Brush? brush = null,
        FontWeight? weight = null,
        bool wrap = true,
        double lineHeight = 0)
    {
        var tb = new TextBlock
        {
            Text = text,
            FontSize = size,
            FontFamily = Theme.UiFont,
            Foreground = brush ?? Theme.TextPrimary,
            FontWeight = weight ?? FontWeights.Normal,
            TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap,
        };
        TextOptions.SetTextFormattingMode(tb, TextFormattingMode.Ideal);
        if (lineHeight > 0)
        {
            tb.LineHeight = lineHeight;
            tb.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
        }
        return tb;
    }

    public static TextBlock Muted(string text, double size = 12) => Label(text, size, Theme.TextMuted);
    public static TextBlock Secondary(string text, double size = 12.5) => Label(text, size, Theme.TextSecondary);

    public static TextBlock Selectable(string text, double size = 14, Brush? brush = null, double lineHeight = 0)
    {
        var tb = Label(text, size, brush ?? Theme.TextPrimary, wrap: true, lineHeight: lineHeight);
        tb.Focusable = true;
        return tb;
    }

    /// <summary>语言小标签（旗标 + 名称），历史面板与顶栏使用。</summary>
    public static Border LangChip(LanguageInfo? info, double fontSize = 12, bool emphasize = false)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        if (info is not null) row.Children.Add(new FlagIcon(info.Flag, Math.Max(11, fontSize - 1)) { Margin = new Thickness(0, 0, 5, 0) });
        row.Children.Add(Label(info?.Name ?? "未知", fontSize, emphasize ? Theme.AccentText : Theme.TextSecondary,
            weight: emphasize ? FontWeights.SemiBold : FontWeights.Normal));

        return new Border
        {
            CornerRadius = new CornerRadius(5),
            Background = emphasize ? Theme.AccentSoft : Theme.FieldBg,
            Padding = new Thickness(7, 3, 7, 3),
            Child = row,
        };
    }
}

public static class Layout
{
    public static StackPanel V(params UIElement[] children) => Stack(Orientation.Vertical, 8, children);
    public static StackPanel H(params UIElement[] children) => Stack(Orientation.Horizontal, 6, children);

    public static StackPanel Stack(Orientation orientation, double spacing, IEnumerable<UIElement> children)
    {
        var panel = new StackPanel { Orientation = orientation };
        if (orientation == Orientation.Horizontal) panel.VerticalAlignment = VerticalAlignment.Center;

        bool first = true;
        foreach (var child in children)
        {
            if (child is FrameworkElement fe)
            {
                fe.Margin = orientation == Orientation.Vertical
                    ? (first ? fe.Margin : new Thickness(fe.Margin.Left, spacing, fe.Margin.Right, fe.Margin.Bottom))
                    : (first ? fe.Margin : new Thickness(spacing, fe.Margin.Top, fe.Margin.Right, fe.Margin.Bottom));
            }
            panel.Children.Add(child);
            first = false;
        }

        return panel;
    }

    public static FrameworkElement Spacer(double size = 8) => new Border { Width = size, Height = size, Background = Brushes.Transparent };

    public static Border Divider(bool horizontal = true, Brush? brush = null) => new()
    {
        Height = horizontal ? 1 : double.NaN,
        Width = horizontal ? double.NaN : 1,
        Background = brush ?? Theme.LineSoft,
        SnapsToDevicePixels = true,
    };

    public static Border Card(FrameworkElement content, double radius = 14, bool shadow = false, Brush? background = null)
    {
        var card = new Border
        {
            CornerRadius = new CornerRadius(radius),
            Background = background ?? Theme.CardBg,
            BorderBrush = Theme.Line,
            BorderThickness = new Thickness(1),
            Child = content,
            SnapsToDevicePixels = true,
        };
        if (shadow) card.Effect = Theme.CardShadow;
        return card;
    }

    /// <summary>品牌标记：优先用打进来的应用图标（Assets/app.png），资源缺失时退回「绿底白字 译」。</summary>
    public static FrameworkElement BrandMark(double size = 26)
    {
        var source = AppIcon.Image;
        if (source is not null)
        {
            var image = new System.Windows.Controls.Image
            {
                Source = source,
                Width = size,
                Height = size,
                Stretch = Stretch.Uniform,
            };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
            SnapsToDevicePixelsOn(image);
            return image;
        }

        var mark = Typo.Label("译", size * 0.62, Brushes.White, FontWeights.Bold, wrap: false);
        mark.HorizontalAlignment = HorizontalAlignment.Center;
        mark.VerticalAlignment = VerticalAlignment.Center;
        return new Border
        {
            Width = size,
            Height = size,
            CornerRadius = new CornerRadius(size * 0.28),
            Background = Theme.Accent,
            Child = mark,
        };
    }

    private static void SnapsToDevicePixelsOn(UIElement element) => element.SnapsToDevicePixels = true;
}

/// <summary>应用图标资源（pack://application:,,,/Assets/app.png），取一次缓存起来。</summary>
public static class AppIcon
{
    private static bool _loaded;
    private static ImageSource? _image;

    public static ImageSource? Image
    {
        get
        {
            if (_loaded) return _image;
            _loaded = true;
            try
            {
                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.UriSource = new Uri("pack://application:,,,/Assets/app.png", UriKind.Absolute);
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.EndInit();
                bitmap.Freeze();
                _image = bitmap;
            }
            catch
            {
                _image = null;   // 没把 Assets 打进构建时（例如精简版），退回纯代码画的标记
            }
            return _image;
        }
    }
}

public static class InputBoxes
{
    /// <summary>只接受数字的输入框（用于温度 / Top-P）。</summary>
    public static TextBox Numeric(string value, double width = 96, double max = 2.0)
    {
        var box = new TextBox
        {
            Text = value,
            Width = width,
            FontSize = 13,
            FontFamily = Theme.UiFont,
            Foreground = Theme.TextPrimary,
            Background = Theme.FieldBg,
            BorderBrush = Theme.Line,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(8, 5, 8, 5),
            VerticalContentAlignment = VerticalAlignment.Center,
            CaretBrush = Theme.TextPrimary,
        };
        box.PreviewTextInput += (_, e) =>
        {
            foreach (var ch in e.Text)
                if (!char.IsDigit(ch) && ch != '.') { e.Handled = true; break; }
        };
        box.LostFocus += (_, _) =>
        {
            if (!double.TryParse(box.Text, out var v)) { box.Text = value; return; }
            box.Text = Math.Clamp(v, 0, max).ToString("0.##");
        };
        return box;
    }

    public static TextBox Multiline(string value, double minHeight = 120, string? placeholder = null)
    {
        var box = new TextBox
        {
            Text = value,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            MinHeight = minHeight,
            FontSize = 13.5,
            FontFamily = Theme.TextFont,
            Foreground = Theme.TextPrimary,
            Background = Theme.FieldBg,
            BorderBrush = Theme.Line,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(10, 8, 10, 8),
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            CaretBrush = Theme.TextPrimary,
        };
        return box;
    }

    public static TextBox SingleLine(string value, string? placeholder = null, double width = double.NaN)
    {
        var box = new TextBox
        {
            Text = value,
            Width = width,
            FontSize = 13.5,
            FontFamily = Theme.UiFont,
            Foreground = Theme.TextPrimary,
            Background = Theme.FieldBg,
            BorderBrush = Theme.Line,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(9, 6, 9, 6),
            VerticalContentAlignment = VerticalAlignment.Center,
            CaretBrush = Theme.TextPrimary,
        };
        return box;
    }
}

/// <summary>
/// 顶部「模型状态指示灯」：外层光晕 + 内层实心圆点，两层 Border 叠在 Grid 里居中。
/// 正常绿、偏慢/卡顿黄、服务失效红、检测中蓝色呼吸、未知灰。
/// 只做展示 —— 点击 / 悬停 / ToolTip 由外面的按钮负责，所以这里 IsHitTestVisible = false。
/// </summary>
public sealed class HealthDot : Grid
{
    private readonly double _size;          // 实心圆点直径
    private readonly Border _halo;          // 外层光晕（直径 size*2）
    private readonly Border _core;          // 内层实心圆点（直径 size）
    private HealthLevel _level = HealthLevel.Unknown;

    /// <summary>各状态的同色光晕画刷（只建一次，冻结后可复用）。</summary>
    private static readonly Dictionary<HealthLevel, SolidColorBrush> HaloCache = new();

    public HealthLevel Level => _level;

    public HealthDot(double size = 10)
    {
        _size = size > 0 ? size : 10;

        Width = _size * 2;
        Height = _size * 2;
        IsHitTestVisible = false;
        SnapsToDevicePixels = true;

        // 光晕：同色、透明度交给 Opacity / 动画控制，所以画刷本身用实色
        _halo = new Border
        {
            Width = _size * 2,
            Height = _size * 2,
            CornerRadius = new CornerRadius(_size),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Background = Brushes.Transparent,
            Opacity = 0.12,
            SnapsToDevicePixels = true,
        };

        // 实心芯
        _core = new Border
        {
            Width = _size,
            Height = _size,
            CornerRadius = new CornerRadius(_size / 2),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Background = Theme.HealthIdle,
            SnapsToDevicePixels = true,
        };

        Children.Add(_halo);
        Children.Add(_core);

        Set(HealthLevel.Unknown);
    }

    /// <summary>换颜色 + 换动画。只在 UI 线程调用。</summary>
    public void Set(HealthLevel level)
    {
        _level = level;

        var color = Theme.HealthBrush(level);
        _core.Background = color;
        _halo.Background = HaloBrush(level, color);

        // 先清掉旧动画，否则新设的静态透明度会被残留的动画时钟盖住
        _halo.BeginAnimation(OpacityProperty, null);

        switch (level)
        {
            case HealthLevel.Checking:      // 检测中：1.0s 快呼吸
                _halo.Opacity = 0.45;
                Breathe(0.10, 0.45, TimeSpan.FromSeconds(1.0));
                break;

            case HealthLevel.Slow:          // 偏慢 / 卡顿：2.2s 慢呼吸，更含蓄
                _halo.Opacity = 0.30;
                Breathe(0.10, 0.30, TimeSpan.FromSeconds(2.2));
                break;

            case HealthLevel.Healthy:       // 正常：静态（不闪）
                _halo.Opacity = 0.20;
                break;

            case HealthLevel.Error:         // 失效：静态
                _halo.Opacity = 0.18;
                break;

            default:                        // 未知：最淡
                _halo.Opacity = 0.12;
                break;
        }
    }

    /// <summary>光晕的不透明度来回呼吸（纯 WPF 属性动画，不用计时器）。</summary>
    private void Breathe(double from, double to, TimeSpan duration)
    {
        var anim = new DoubleAnimation
        {
            From = from,
            To = to,
            Duration = new Duration(duration),
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
        };
        anim.Freeze();
        _halo.BeginAnimation(OpacityProperty, anim, HandoffBehavior.SnapshotAndReplace);
    }

    /// <summary>光晕画刷：与实心芯同色，透明度由 Opacity 负责。</summary>
    private static Brush HaloBrush(HealthLevel level, Brush color)
    {
        if (HaloCache.TryGetValue(level, out var cached)) return cached;

        var solid = color as SolidColorBrush ?? Theme.HealthIdle as SolidColorBrush;
        var brush = new SolidColorBrush(solid?.Color ?? Colors.Gray);
        brush.Freeze();
        HaloCache[level] = brush;
        return brush;
    }
}
