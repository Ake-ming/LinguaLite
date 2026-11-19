using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace LinguaLite.Ui;

/// <summary>
/// 右键托盘图标弹出的菜单。用一个小无边框窗口画，颜色/圆角和主界面一致，
/// 不用 WinForms 的 ContextMenuStrip（那套灰阶样式和现在的界面差太远）。
/// 点空白处、按 Esc、点任意一项都会关闭。
/// </summary>
internal sealed class TrayMenu : Window
{
    private readonly StackPanel _items = new();
    private bool _closing;

    public TrayMenu()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        Topmost = true;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.Manual;
        ShowActivated = true;
        SnapsToDevicePixels = true;
        UseLayoutRounding = true;

        var card = new Border
        {
            Background = Theme.CardBg,
            BorderBrush = Theme.Line,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(6),
            Effect = Theme.CardShadow,
            Child = _items,
            MinWidth = 196,
        };

        Content = card;

        // 点窗口外面就关掉（Close 期间窗口自己也会 Deactivate，所以必须走 CloseOnce 防重入）
        Deactivated += (_, _) => CloseOnce();
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) CloseOnce();
        };
    }

    /// <summary>
    /// 关闭菜单。窗一关就会触发 Deactivated / 退出激活，回调里再 Close() 会抛
    /// 「在窗口关闭期间无法设置可见性」，所以这里做一次性保护。
    /// </summary>
    private void CloseOnce()
    {
        if (_closing) return;
        _closing = true;

        try
        {
            Close();
        }
        catch (InvalidOperationException)
        {
            // 已经在关闭流程里：忽略即可
        }
    }

    public void AddItem(IconKind icon, string text, Action action, bool danger = false, bool checkedState = false)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

        var iconHost = new Border
        {
            Child = Icons.Create(icon, 15, danger ? Theme.Danger : Theme.TextSecondary, 1.7),
            Margin = new Thickness(0, 0, 9, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };
        row.Children.Add(iconHost);

        var label = Typo.Label(text, 12.5, danger ? Theme.Danger : Theme.TextPrimary, wrap: false);
        label.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(label);

        if (checkedState)
        {
            var check = new Border
            {
                Child = Icons.Create(IconKind.Check, 14, Theme.Accent, 2),
                Margin = new Thickness(18, 0, 2, 0),
                VerticalAlignment = VerticalAlignment.Center,
            };
            row.Children.Add(check);
        }

        var item = new HoverButton(row, 7)
        {
            Padding = new Thickness(10, 7, 10, 7),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Margin = new Thickness(0, 1, 0, 1),
        };
        item.SetColors(Brushes.Transparent, danger ? Theme.DangerSoft : Theme.Hover, danger ? Theme.DangerSoft : Theme.Pressed);
        item.Clicked += (_, _) =>
        {
            CloseOnce();
            action();
        };
        _items.Children.Add(item);
    }

    public void AddSeparator()
    {
        _items.Children.Add(new Border
        {
            Height = 1,
            Background = Theme.Line,
            Margin = new Thickness(6, 5, 6, 5),
        });
    }

    /// <summary>贴着鼠标弹出，并保证不超出屏幕。</summary>
    public void ShowNearCursor()
    {
        Show();
        UpdateLayout();

        if (!GetCursorPos(out var cursor)) return;

        var dpi = VisualTreeHelper.GetDpi(this);
        double x = cursor.X / dpi.DpiScaleX;
        double y = cursor.Y / dpi.DpiScaleY;
        double width = ActualWidth;
        double height = ActualHeight;

        var area = SystemParameters.WorkArea;
        if (x + width > area.Right) x = area.Right - width - 4;
        if (x < area.Left) x = area.Left + 4;
        if (y + height > area.Bottom) y = y - height - 8;   // 托盘在底部：菜单向上弹
        if (y < area.Top) y = area.Top + 4;

        Left = x;
        Top = y;

        Activate();
        Focus();
    }

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT point);

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }
}
