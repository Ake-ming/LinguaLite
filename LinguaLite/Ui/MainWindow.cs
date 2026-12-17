using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using LinguaLite.Core;

namespace LinguaLite.Ui;

public enum OverlayAnchor { Center, TopLeft, TopRight }

public sealed class MainWindow : Window
{
    private const double CaptionHeight = 34;
    private const double ControlRowHeight = 58;
    private const double StatusHeight = 28;

    public AppConfig Config { get; private set; }
    public HistoryStore History { get; } = new();

    private readonly Grid _root = new();
    private Border _windowFrame = null!;
    private Grid _overlayHost = null!;
    private Border _overlayScrim = null!;
    private Border _overlayCardHost = null!;

    private TextBox _input = null!;
    private TextBox _output = null!;
    private TextBlock _inputPlaceholder = null!;
    private TextBlock _outputHint = null!;
    private TextBlock _charCount = null!;

    // ---- Markdown 预览：右栏在「原文 TextBox」和「渲染后的 FlowDocument」之间切换
    private FlowDocumentScrollViewer _markdownView = null!;
    private Border _markdownHost = null!;
    private HoverButton _markdownButton = null!;
    private DispatcherTimer _markdownTimer = null!;
    private bool _markdownDirty;
    private TextBlock _statusText = null!;
    private TextBlock _metaText = null!;

    /// <summary>顶部那颗「模型状态」小圆点（灰=未知 / 蓝=请求中 / 绿=正常 / 黄=偏慢 / 红=失效）。</summary>
    private HealthDot _healthDot = null!;
    private HoverButton _healthButton = null!;

    private Pill _targetPill = null!;
    private Pill _translatePill = null!;
    private Pill _screenshotPill = null!;
    private Pill _modelPill = null!;
    private Pill _reasoningPill = null!;
    private Border _targetFlagHost = null!;
    private Border _translateIconHost = null!;
    private HoverButton _historyButton = null!;
    private HoverButton _settingsButton = null!;

    // 主页面上的「开机自启」胶囊（整颗可点，开关只负责显示状态）
    private HoverButton _autostartButton = null!;
    private ToggleSwitch _autostartSwitch = null!;
    private TextBlock _autostartLabel = null!;
    private Border _autostartIconHost = null!;

    // ---- 系统托盘
    private TrayIcon? _tray;
    private bool _exiting;
    private bool _trayBalloonShown;
    private long _lastTrayToggleTicks;
    private HoverButton _copyButton = null!;
    private HoverButton _stopOutputButton = null!;
    private HoverButton _pasteButton = null!;
    private HoverButton _clearButton = null!;
    private HoverButton _minButton = null!;
    private HoverButton _maxButton = null!;
    private HoverButton _closeButton = null!;

    // ---- 图片输入（剪贴板 / 拖入 / 系统 OCR 兜底）：胶囊上的这几个控件由 BuildInputPane 创建
    private Border _imageChipHost = null!;
    private Border _chipThumb = null!;
    private TextBlock _chipName = null!;
    private TextBlock _chipMeta = null!;
    private HoverButton _ocrChipButton = null!;
    private HoverButton _layoutChipButton = null!;
    private TextBlock _layoutChipText = null!;
    private HoverButton _layoutResultButton = null!;

    /// <summary>「按原图排版」的产物：可反复预览 / 保存 / 复制；换图或清空时丢弃。</summary>
    private BitmapSource? _layoutImage;
    private byte[]? _layoutPng;

    /// <summary>当前待翻译的图片（同一份字节重复使用，重复翻译不会重新编码）。</summary>
    private ImagePayload? _image;

    /// <summary>系统 OCR 的结果缓存：只对同一张图（Fingerprint）有效，避免每次翻译都重新识别。</summary>
    private string? _ocrText;
    private string? _ocrFingerprint;
    private long _ocrElapsedMs;
    private string? _ocrLanguage;

    private bool _ocrRunning;

    private CancellationTokenSource? _cts;
    private bool _running;
    private readonly StringBuilder _pending = new();
    private readonly object _pendingLock = new();
    private readonly DispatcherTimer _flushTimer;
    private readonly DispatcherTimer _trayTrimTimer;

    // ---- 健康状态采样（首字延迟 / 流式停顿），只用真实请求的数据，不额外发请求
    public ModelHealth Health { get; } = new();
    private readonly DispatcherTimer _healthTimer;
    private long _requestStartTicks;
    private long _firstChunkTicks;
    private long _lastChunkTicks;
    private bool _requestStreams;

    /// <summary>
    /// 记住「这个模型认哪一组推理参数」，值 null 表示「它什么都不认，别再加了」。
    /// 有记忆之后，降级重试只会在第一次翻译时发生一次，不会每次都先撞一个 400。
    /// </summary>
    private readonly Dictionary<string, string?> _reasoningAccepted = new(StringComparer.Ordinal);

    public MainWindow()
    {
        Config = ConfigStore.Load();
        Theme.Apply(Config.ThemeAccent);   // 主题色必须在建界面之前套上（之后建的控件直接引用活画刷）

        Title = "LinguaLite";
        ApplyAppIcon();
        Width = 1180;
        Height = 760;
        MinWidth = 980;
        MinHeight = 560;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = Theme.WindowBg;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);
        TextOptions.SetTextHintingMode(this, TextHintingMode.Auto);
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;

        var chrome = new System.Windows.Shell.WindowChrome
        {
            CaptionHeight = 0,
            ResizeBorderThickness = new Thickness(6),
            CornerRadius = new CornerRadius(0),
            // 留 1px 玻璃边框：DWM 只有认为窗口有非客户区时才画系统投影（白底窗口叠白底软件时全靠它分边界）
            GlassFrameThickness = new Thickness(1),
            UseAeroCaptionButtons = false,
        };
        System.Windows.Shell.WindowChrome.SetWindowChrome(this, chrome);

        _flushTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(60) };
        _flushTimer.Tick += (_, _) => FlushPending();

        // Markdown 预览的重绘节流：流式输出时每 280 ms 最多重排一次，避免每个增量都重建文档
        _markdownTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(280) };
        _markdownTimer.Tick += (_, _) =>
        {
            _markdownTimer.Stop();
            if (_markdownDirty) RenderMarkdownNow();
        };

        // 400 ms 采样一次：首字等待多久、流式输出停顿多久（只读本地计时，不产生网络请求）
        _healthTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        _healthTimer.Tick += OnHealthTick;

        _trayTrimTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _trayTrimTimer.Tick += (_, _) =>
        {
            _trayTrimTimer.Stop();
            if (IsVisible || _running || _ocrRunning) return;
            try
            {
                using var process = Process.GetCurrentProcess();
                EmptyWorkingSet(process.Handle);
            }
            catch (Exception)
            {
                // 工作集裁剪是尽力而为，不能影响托盘回调。
            }
        };

        Closed += (_, _) =>
        {
            _trayTrimTimer.Stop();
            _flushTimer.Stop();
            _healthTimer.Stop();
            _markdownTimer?.Stop();
            _tray?.Dispose();
            _tray = null;
        };

        // 登录自启时带 --tray：直接待在托盘里，不弹窗
        Application.Current.SessionEnding += (_, _) => _exiting = true;

        BuildLayout();
        Health.Changed += (_, _) => UpdateHealthDot();
        UpdateHealthDot();
        RefreshFromConfig();
        UpdateCharCount();
        ApplyMarkdownMode();   // 恢复上次的 Markdown 预览开关（配置里 markdownPreview）

        // 开机自启：程序被挪过目录时把注册表里的旧路径改成新的，再把真实状态刷到胶囊上
        Autostart.EnsureUpToDate();
        RefreshAutostart();

        // 系统托盘：点标题栏的 × / — 都是收进这里，托盘图标单击切换显示
        _tray = new TrayIcon(TrayTooltip());
        _tray.LeftClick += (_, _) => ToggleFromTray();
        _tray.RightClick += (_, _) => ShowTrayMenu();

        if (!Config.HasUsableModel())
            Dispatcher.BeginInvoke(new Action(() => Panels.ShowSettings(this, focus: "模型")));
        else
            AutoFetchModels(Config.ActiveProvider()?.Id ?? "");   // 有地址有 Key 但没有模型：自动拉一次列表

        // 开机自启过来的实例：不弹窗，直接待在托盘
        if (Environment.GetCommandLineArgs().Any(arg => string.Equals(arg, "--tray", StringComparison.OrdinalIgnoreCase)))
            Dispatcher.BeginInvoke(new Action(() =>
            {
                HideToTray();
                _tray?.ShowBalloon("LinguaLite 已在后台运行", "点托盘图标可以随时打开窗口。");
            }));
    }

    // ---------------------------------------------------------------- 布局

    /// <summary>任务栏 / Alt-Tab 用的窗口图标（exe 图标由 csproj 的 ApplicationIcon 提供）。</summary>
    private void ApplyAppIcon()
    {
        foreach (var path in new[] { "/Assets/app.png", "/Assets/app.ico" })
        {
            try
            {
                var image = new BitmapImage();
                image.BeginInit();
                image.UriSource = new Uri("pack://application:,,,," + path, UriKind.Absolute);
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.EndInit();
                Icon = image;
                return;
            }
            catch
            {
                // 资源缺失就继续试下一个，最后退回 exe 自带图标（不影响运行）
            }
        }
    }

    private void BuildLayout()
    {
        _root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(CaptionHeight) });
        _root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(ControlRowHeight) });
        _root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        _root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(StatusHeight) });

        var caption = BuildCaptionRow();
        Grid.SetRow(caption, 0);
        _root.Children.Add(caption);

        var controls = BuildControlRow();
        Grid.SetRow(controls, 1);
        _root.Children.Add(controls);

        var panes = BuildPanes();
        Grid.SetRow(panes, 2);
        _root.Children.Add(panes);

        var status = BuildStatusBar();
        Grid.SetRow(status, 3);
        _root.Children.Add(status);

        BuildOverlayHost();
        _root.Children.Add(_overlayHost);

        // 最外圈 1px 描边：白底窗口压在白底软件上时，光靠内容分不出边界
        _windowFrame = new Border
        {
            BorderBrush = Theme.WindowEdge,
            BorderThickness = new Thickness(1),
            Background = Theme.WindowBg,
            Child = _root,
        };
        Content = _windowFrame;
        StateChanged += (_, _) => UpdateWindowFrame();
        UpdateWindowFrame();

        PreviewKeyDown += OnWindowKeyDown;
        MouseLeftButtonDown += (_, e) =>
        {
            if (e.Handled) return;
            if (e.ClickCount == 2) { ToggleMaximize(); return; }
            if (e.LeftButton == MouseButtonState.Pressed && WindowState != WindowState.Maximized)
            {
                try { DragMove(); } catch { /* 忽略 */ }
            }
        };
    }

    private FrameworkElement BuildCaptionRow()
    {
        var grid = new Grid { Background = Theme.WindowBg };

        var brand = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 0, 0) };
        brand.Children.Add(Layout.BrandMark(20));
        var name = Typo.Label("LinguaLite", 12.5, Theme.TextSecondary, FontWeights.SemiBold, wrap: false);
        name.Margin = new Thickness(8, 0, 0, 0);
        brand.Children.Add(name);
        var hint = Typo.Label("大模型翻译", 11.5, Theme.TextMuted, wrap: false);
        hint.Margin = new Thickness(8, 0, 0, 0);
        brand.Children.Add(hint);
        Grid.SetColumnSpan(brand, 1);
        grid.Children.Add(brand);

        var right = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
        };

        // 模型状态灯：点一下打开「模型状态」面板（详情 + 立即检测）
        _healthDot = new HealthDot(10);
        _healthButton = new HoverButton(_healthDot, 6)
        {
            Width = 26,
            Height = 26,
            Margin = new Thickness(0, 0, 6, 0),
        };
        _healthButton.SetColors(Brushes.Transparent, Theme.Hover, Theme.Pressed);
        _healthButton.Clicked += (_, _) => Panels.ShowHealth(this);
        right.Children.Add(_healthButton);

        var search = CaptionButton(IconKind.Search, "搜索翻译历史（Ctrl+H）", () => Panels.ShowHistory(this));
        right.Children.Add(search);

        _minButton = CaptionButton(IconKind.Minimize, "最小化到系统托盘", HideToTray);
        _maxButton = CaptionButton(IconKind.Maximize, "最大化 / 还原", ToggleMaximize);
        _closeButton = CaptionButton(IconKind.Close, "关闭到系统托盘（右键托盘图标可退出）", Close);

        right.Children.Add(_minButton);
        right.Children.Add(_maxButton);
        right.Children.Add(_closeButton);

        grid.Children.Add(right);
        return grid;
    }

    private HoverButton CaptionButton(IconKind icon, string tip, Action onClick)
    {
        var button = new HoverButton(Icons.Create(icon, 15, Theme.TextSecondary, 1.6), 0)
        {
            Width = 44,
            Height = 30,
            ToolTip = tip,
        };
        button.SetColors(Theme.WindowBg, Theme.Hover, Theme.Pressed);
        button.Clicked += (_, _) => onClick();
        return button;
    }

    private FrameworkElement BuildControlRow()
    {
        var row = new Border
        {
            Background = Theme.WindowBg,
            BorderBrush = Theme.LineSoft,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(16, 0, 16, 0),
        };
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

        var prefix = Typo.Label("译为", 13.5, Theme.TextSecondary, wrap: false);
        prefix.VerticalAlignment = VerticalAlignment.Center;   // 水平 StackPanel 里默认 Stretch，文字会贴顶，和右边的胶囊对不齐
        prefix.Margin = new Thickness(0, 0, 9, 0);
        left.Children.Add(prefix);

        _targetFlagHost = new Border { Margin = new Thickness(0, 0, 7, 0) };
        _targetPill = MakePill("简体中文", 13.5, FontWeights.Normal, Theme.WindowBg, leading: _targetFlagHost, chevron: true, outline: Theme.Line);
        _targetPill.Button.MinHeight = 34;
        _targetPill.Button.Clicked += (_, _) => ShowLanguageMenu();
        left.Children.Add(_targetPill.Button);

        _translateIconHost = new Border { Margin = new Thickness(0, 0, 7, 0), Child = Icons.Create(IconKind.Translate, 16, Theme.WindowBg, 1.8) };
        _translatePill = MakePill("翻译", 13.5, FontWeights.SemiBold, Theme.Accent, textBrush: Brushes.White, hover: Theme.AccentDark, pressed: Theme.AccentDark, leading: _translateIconHost, padding: new Thickness(16, 8, 16, 8));
        _translatePill.Button.MinHeight = 34;
        _translatePill.Button.Clicked += (_, _) => TranslateNow();
        _translatePill.Button.Margin = new Thickness(12, 0, 0, 0);
        left.Children.Add(_translatePill.Button);

        // 区域截图 → 自动翻译：拖一个框，截下来的内容直接进左栏当图片，然后走现有的图片翻译链路
        _screenshotPill = MakePill("截图翻译", 12.5, FontWeights.Normal, Theme.WindowBg,
            leading: Icons.Create(IconKind.Camera, 15, Theme.TextSecondary, 1.6), outline: Theme.Line, padding: new Thickness(11, 6, 12, 6));
        _screenshotPill.Button.MinHeight = 34;
        _screenshotPill.Button.Margin = new Thickness(8, 0, 0, 0);
        _screenshotPill.Button.ToolTip = "区域截图并翻译 (Ctrl+Shift+S)\n在屏幕上拖一个矩形框，松开鼠标就自动翻译选中的内容";
        _screenshotPill.Button.Clicked += (_, _) => _ = StartScreenshotTranslateAsync();
        left.Children.Add(_screenshotPill.Button);

        Grid.SetColumn(left, 0);
        grid.Children.Add(left);

        var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

        _modelPill = MakePill("配置模型", 13, FontWeights.Normal, Theme.WindowBg, leading: Icons.Create(IconKind.Model, 15, Theme.TextSecondary, 1.7), chevron: true, outline: Theme.Line, trim: true);
        _modelPill.Button.MinHeight = 34;
        _modelPill.Button.Clicked += (_, _) => Panels.ShowModelPicker(this);
        _modelPill.Button.Margin = new Thickness(0, 0, 6, 0);
        _modelPill.Text.MaxWidth = 230;
        right.Children.Add(_modelPill.Button);

        // 推理档位：翻译不需要思考，关掉能明显提前首字；点开可以随时改
        _reasoningPill = MakePill("推理 默认", 12.5, FontWeights.Normal, Theme.WindowBg, chevron: true, outline: Theme.Line);
        _reasoningPill.Button.MinHeight = 34;
        _reasoningPill.Button.Padding = new Thickness(11, 6, 9, 6);
        _reasoningPill.Button.Clicked += (_, _) => Panels.ShowReasoningPicker(this);
        _reasoningPill.Button.Margin = new Thickness(0, 0, 6, 0);
        right.Children.Add(_reasoningPill.Button);

        // 开机自启：放在主页面随手能点到（不藏进设置）
        _autostartButton = BuildAutostartPill();
        right.Children.Add(_autostartButton);

        _historyButton = IconButton(IconKind.History, "翻译历史 (Ctrl+H)", () => Panels.ShowHistory(this));
        right.Children.Add(_historyButton);

        _settingsButton = IconButton(IconKind.Gear, "翻译设置 (Ctrl+,)", () => Panels.ShowSettings(this));
        right.Children.Add(_settingsButton);

        Grid.SetColumn(right, 1);
        grid.Children.Add(right);

        row.Child = grid;
        return row;
    }

    private HoverButton IconButton(IconKind icon, string tip, Action onClick)
    {
        var button = new HoverButton(Icons.Create(icon, 17, Theme.TextSecondary, 1.7), 8)
        {
            Width = 34,
            Height = 34,
            Margin = new Thickness(6, 0, 0, 0),
            ToolTip = tip,
        };
        button.SetColors(Theme.WindowBg, Theme.Hover, Theme.Pressed);
        button.Clicked += (_, _) => onClick();
        return button;
    }

    /// <summary>
    /// 主页面上的「开机自启」胶囊：图标 + 文字 + 开关。
    /// 开关本身不接收鼠标（IsHitTestVisible=false），整颗胶囊点击即切换，
    /// 免得「点开关」和「点整行」各翻一次又抵消。
    /// </summary>
    private HoverButton BuildAutostartPill()
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

        _autostartIconHost = new Border { Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
        row.Children.Add(_autostartIconHost);

        _autostartLabel = Typo.Label("开机自启", 12.5, Theme.TextSecondary, wrap: false);
        _autostartLabel.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(_autostartLabel);

        _autostartSwitch = new ToggleSwitch(false, 34, 19)
        {
            Margin = new Thickness(9, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false,
            Cursor = Cursors.Arrow,
        };
        row.Children.Add(_autostartSwitch);

        var button = new HoverButton(row, 9)
        {
            Padding = new Thickness(11, 5, 8, 5),
            MinHeight = 34,
            Margin = new Thickness(0, 0, 6, 0),
        };
        button.Clicked += (_, _) => ToggleAutostart();
        return button;
    }

    /// <summary>把注册表里的真实状态刷到胶囊上（打开时高亮成绿色）。</summary>
    private void RefreshAutostart()
    {
        if (_autostartButton is null) return;

        bool supported = Autostart.IsSupported;
        bool enabled = supported && Autostart.IsEnabled;

        _autostartSwitch.Set(enabled);
        _autostartIconHost.Child = Icons.Create(IconKind.Power, 15, enabled ? Theme.AccentText : Theme.TextSecondary, 1.7);
        _autostartLabel.Foreground = enabled ? Theme.AccentText : Theme.TextSecondary;

        _autostartButton.SetOutline(enabled ? Theme.Accent : Theme.Line);
        _autostartButton.SetColors(
            enabled ? Theme.AccentSoft : Theme.WindowBg,
            enabled ? Theme.AccentSoft : Theme.Hover,
            enabled ? Theme.AccentSoft : Theme.Pressed);
        _autostartButton.Opacity = supported ? 1d : 0.55d;
        _autostartButton.ToolTip = Autostart.Describe() + (supported ? "\n点一下切换" : "");
    }

    private void ToggleAutostart()
    {
        if (!Autostart.IsSupported)
        {
            SetStatus("当前不是以 LinguaLite.exe 运行的，无法设置开机自启", "warn");
            return;
        }

        bool target = !Autostart.IsEnabled;
        if (!Autostart.TrySet(target, out var error))
        {
            SetStatus("设置开机自启失败：" + error, "error");
            return;
        }

        RefreshAutostart();
        SetStatus(target
            ? "已开启开机自启：下次登录 Windows 会自动打开 LinguaLite"
            : "已关闭开机自启", "ok");
    }

    // ---------------------------------------------------------------- 系统托盘

    private string TrayTooltip()
    {
        var provider = Config.ActiveProvider();
        var model = Config.ActiveModel;
        if (provider is null || string.IsNullOrWhiteSpace(model)) return "LinguaLite · 未配置模型";
        return $"LinguaLite · {provider.Name} · {model}";
    }

    /// <summary>收起窗口到托盘（不退程序）。第一次收起会弹一个气泡告诉用户去哪找。</summary>
    private void HideToTray()
    {
        if (!IsVisible) return;

        CloseOverlay();
        Hide();
        ScheduleTrayTrim();

        if (!_trayBalloonShown)
        {
            _trayBalloonShown = true;
            _tray?.ShowBalloon("LinguaLite 还在后台运行", "点托盘图标重新打开；右键托盘图标可以退出。");
        }
    }

    private void ScheduleTrayTrim()
    {
        _trayTrimTimer.Stop();
        if (!IsVisible && !_running && !_ocrRunning) _trayTrimTimer.Start();
    }

    /// <summary>从托盘恢复窗口并抢到前台（隐藏状态下 Show+Activate 有时会到别的窗口后面）。</summary>
    private void RestoreFromTray()
    {
        _trayTrimTimer.Stop();
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();

        Topmost = true;
        Topmost = false;
        Focus();
    }

    /// <summary>
    /// 单击托盘图标：窗口开着就收起、收着就打开。
    /// 450ms 内的连点（双击/三击）只算一次，否则窗口会被点了两下又关回去。
    /// </summary>
    private void ToggleFromTray()
    {
        long now = Stopwatch.GetTimestamp();
        long threshold = (long)(0.45 * Stopwatch.Frequency);
        if (now - _lastTrayToggleTicks < threshold) return;
        _lastTrayToggleTicks = now;

        if (IsVisible && WindowState != WindowState.Minimized) HideToTray();
        else RestoreFromTray();
    }

    /// <summary>右键托盘图标：弹出菜单（打开/收起、开机自启、退出）。</summary>
    private void ShowTrayMenu()
    {
        bool visible = IsVisible && WindowState != WindowState.Minimized;

        var menu = new TrayMenu();
        menu.AddItem(IconKind.Model, visible ? "隐藏到托盘" : "打开 LinguaLite",
            () => { if (visible) HideToTray(); else RestoreFromTray(); });

        menu.AddItem(IconKind.Camera, "截图翻译", () => _ = StartScreenshotTranslateAsync());

        bool autostartOn = Autostart.IsSupported && Autostart.IsEnabled;
        menu.AddItem(IconKind.Power, "开机自启", ToggleAutostart, checkedState: autostartOn);

        menu.AddSeparator();
        menu.AddItem(IconKind.Close, "退出 LinguaLite", ExitApp, danger: true);
        menu.ShowNearCursor();
    }

    private void ExitApp()
    {
        _exiting = true;
        _tray?.Dispose();
        _tray = null;
        Application.Current.Shutdown();
    }

    /// <summary>点 × / Alt+F4 默认只是收进托盘；只有走托盘菜单「退出」或系统关机才真的关。</summary>
    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_exiting)
        {
            e.Cancel = true;
            HideToTray();
            return;
        }

        base.OnClosing(e);
    }

    private FrameworkElement BuildPanes()
    {
        var grid = new Grid { Background = Theme.WindowBg };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var left = BuildInputPane();
        Grid.SetColumn(left, 0);
        grid.Children.Add(left);

        var divider = new Border { Background = Theme.LineSoft, Width = 1, HorizontalAlignment = HorizontalAlignment.Center };
        Grid.SetColumn(divider, 1);
        grid.Children.Add(divider);

        var right = BuildOutputPane();
        Grid.SetColumn(right, 2);
        grid.Children.Add(right);

        return grid;
    }

    private FrameworkElement BuildInputPane()
    {
        var pane = new Grid { Background = Theme.WindowBg, AllowDrop = true };
        pane.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        pane.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        pane.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        _pasteButton = IconButton(IconKind.Paste, "粘贴剪贴板（有图片时优先贴图片；Ctrl+V / Ctrl+Shift+V）", PasteFromClipboard);
        _pasteButton.Margin = new Thickness(0, 0, 6, 0);
        _clearButton = IconButton(IconKind.Clear, "清空 (Ctrl+L)", ClearAll);
        _clearButton.Margin = new Thickness(0);

        var bar = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 8, 14, 0),
        };
        bar.Children.Add(_pasteButton);
        bar.Children.Add(_clearButton);

        // 第一行：左边图片胶囊（没有图片时隐藏），右边保持原来的「粘贴 / 清空」
        var topRow = new Grid { Margin = new Thickness(0, 6, 0, 0) };
        topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        BuildImageChip();
        Grid.SetColumn(_imageChipHost, 0);
        topRow.Children.Add(_imageChipHost);

        Grid.SetColumn(bar, 1);
        topRow.Children.Add(bar);

        Grid.SetRow(topRow, 0);
        pane.Children.Add(topRow);

        _input = new TextBox
        {
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            BorderThickness = new Thickness(0),
            Background = Brushes.Transparent,
            Foreground = Theme.TextPrimary,
            FontFamily = Theme.TextFont,
            FontSize = 15,
            Padding = new Thickness(18, 6, 18, 6),
            VerticalContentAlignment = VerticalAlignment.Top,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            CaretBrush = Theme.TextPrimary,
            AllowDrop = true,
        };
        TextOptions.SetTextFormattingMode(_input, TextFormattingMode.Display);
        Grid.SetRow(_input, 1);
        _input.Margin = new Thickness(0);
        pane.Children.Add(_input);
        _input.Drop += (_, e) => HandleInputDrop(e);
        pane.Drop += (_, e) => HandleInputDrop(e);
        _input.TextChanged += (_, _) =>
        {
            UpdateCharCount();
            UpdatePlaceholders();
            UpdateTranslateEnabled();
        };

        _inputPlaceholder = PaneHint("请输入文本…", _input);
        Grid.SetRow(_inputPlaceholder, 1);
        pane.Children.Add(_inputPlaceholder);

        var footer = new Grid { Margin = new Thickness(18, 0, 18, 8) };
        _charCount = Typo.Muted("0 字 · Ctrl+Enter 翻译");
        footer.Children.Add(_charCount);
        Grid.SetRow(footer, 2);
        pane.Children.Add(footer);

        return pane;
    }

    /// <summary>
    /// 输入 / 输出框的空状态提示（「请输入文本…」「译文将显示在这里」）。
    /// <para>要点是它必须和 TextBox 里的文字落在**同一行**：WPF 的 TextBox 把第一行文字的起点放在
    /// <c>Padding.Left + 2</c>、<c>Padding.Top</c>（垂直方向正好等于上内边距，水平方向还有 2px 的
    /// 内部内缩），光标线也画在这条行盒里。所以这里统一从 TextBox 的字体和 Padding 反推位置，
    /// 不再手写固定边距——否则提示会比光标低半行（老版本写的是 Margin(20, 12)，正好低了 6px）。</para>
    /// <para>字体、字号、TextFormattingMode 都跟 TextBox 保持一致，自然行高
    /// （FontFamily.LineSpacing × FontSize）也就一致，提示文字和输入文字的基线才是同一条。</para>
    /// </summary>
    private static TextBlock PaneHint(string text, TextBox box)
    {
        var hint = new TextBlock
        {
            Text = text,
            FontFamily = box.FontFamily,
            FontSize = box.FontSize,
            Foreground = Theme.TextMuted,
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Top,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Margin = new Thickness(box.Padding.Left + 2, box.Padding.Top, box.Padding.Right, 0),
            IsHitTestVisible = false,
        };
        TextOptions.SetTextFormattingMode(hint, TextFormattingMode.Display);
        return hint;
    }

    /// <summary>
    /// 图片胶囊（放在输入框上方那行的左边）：40×40 圆角缩略图 + 文件名 + 尺寸/大小 + 「用 OCR 识别」+ ×移除。
    /// 没有图片时整块隐藏；ToolTip 说明当前模型能不能直接看图。
    /// </summary>
    private void BuildImageChip()
    {
        _chipThumb = new Border
        {
            Width = 40,
            Height = 40,
            CornerRadius = new CornerRadius(8),
            Background = Theme.FieldBg,
            Margin = new Thickness(0, 0, 9, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };

        _chipName = Typo.Label("图片", 12.5, Theme.TextPrimary, FontWeights.SemiBold, wrap: false);
        _chipName.TextTrimming = TextTrimming.CharacterEllipsis;
        _chipName.MaxWidth = 180;

        _chipMeta = Typo.Label("", 11, Theme.TextMuted, wrap: false);
        _chipMeta.Margin = new Thickness(0, 1, 0, 0);
        _chipMeta.TextTrimming = TextTrimming.CharacterEllipsis;
        _chipMeta.MaxWidth = 180;

        var text = new StackPanel { Orientation = Orientation.Vertical, VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(_chipName);
        text.Children.Add(_chipMeta);

        _ocrChipButton = new HoverButton(Typo.Label("用 OCR 识别", 11.5, Theme.TextSecondary, wrap: false), 6)
        {
            Padding = new Thickness(8, 4, 8, 4),
            Margin = new Thickness(10, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            ToolTip = "强制用系统 OCR 把图片里的文字识别到左栏（识别完还能改，再点翻译）",
        };
        _ocrChipButton.SetColors(Brushes.Transparent, Theme.Hover, Theme.Pressed);
        _ocrChipButton.SetOutline(Theme.Line);
        _ocrChipButton.Clicked += async (_, _) => await OcrImageNowAsync();

        // 「按原图排版」：开了之后图片不走多模态，改成 OCR 出框 → 批量翻译 → 擦掉原文写回原位
        _layoutChipText = Typo.Label("按原图排版", 11.5, Theme.TextSecondary, wrap: false);
        _layoutChipButton = new HoverButton(_layoutChipText, 6)
        {
            Padding = new Thickness(8, 4, 8, 4),
            Margin = new Thickness(10, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            ToolTip = "按原图排版：先用系统 OCR 取出文字框，一次批量翻译完，再擦掉原文、把译文写回原来的位置。\n"
                    + "适合截图 / 文档 / 菜单 / 路牌这类平面图；实景照片的背景会被抹平一些。\n"
                    + "开启后图片不再发给模型（不支持看图的模型也能用，还更省 token）。",
        };
        _layoutChipButton.Clicked += (_, _) => ToggleLayoutMode();

        _layoutResultButton = new HoverButton(Typo.Label("查看排版结果", 11.5, Theme.AccentText, wrap: false), 6)
        {
            Padding = new Thickness(8, 4, 8, 4),
            Margin = new Thickness(10, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            ToolTip = "重新打开这张图的中文排版结果（可保存 PNG / 复制图片）",
            Visibility = Visibility.Collapsed,
        };
        _layoutResultButton.SetColors(Theme.AccentSoft, Theme.Hover, Theme.Pressed);
        _layoutResultButton.Clicked += (_, _) => ShowLayoutPreview();

        var remove = new HoverButton(Icons.Create(IconKind.Close, 12, Theme.TextMuted, 1.8), 6)
        {
            Width = 22,
            Height = 22,
            Margin = new Thickness(8, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            ToolTip = "移除这张图片（Ctrl+L 也可以清空）",
        };
        remove.SetColors(Brushes.Transparent, Theme.Hover, Theme.Pressed);
        remove.Clicked += (_, _) => ClearImage();

        var grid = new Grid();
        for (int i = 0; i < 6; i++) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        Grid.SetColumn(_chipThumb, 0);
        grid.Children.Add(_chipThumb);
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);
        Grid.SetColumn(_layoutChipButton, 2);
        grid.Children.Add(_layoutChipButton);
        Grid.SetColumn(_ocrChipButton, 3);
        grid.Children.Add(_ocrChipButton);
        Grid.SetColumn(_layoutResultButton, 4);
        grid.Children.Add(_layoutResultButton);
        Grid.SetColumn(remove, 5);
        grid.Children.Add(remove);

        _imageChipHost = new Border
        {
            CornerRadius = new CornerRadius(10),
            Background = Theme.FieldBg,
            BorderBrush = Theme.Line,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(6, 5, 6, 5),
            Margin = new Thickness(12, 0, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
            Child = grid,
            Visibility = Visibility.Collapsed,
        };
    }

    /// <summary>放上一张新图片：清掉旧的 OCR 缓存与排版结果，刷新胶囊与按钮状态。</summary>
    private void ApplyImage(ImagePayload image, string status)
    {
        _image = image;
        _ocrText = null;
        _ocrFingerprint = null;
        _ocrElapsedMs = 0;
        _ocrLanguage = null;
        _layoutImage = null;
        _layoutPng = null;

        UpdateImageChip();
        UpdateCharCount();
        UpdatePlaceholders();
        UpdateTranslateEnabled();
        SetStatus(status, "ok");
    }

    /// <summary>移除图片（连 OCR 缓存和排版结果一起清掉）。</summary>
    private void ClearImage(bool silent = false)
    {
        bool had = _image is not null;
        _image = null;
        _ocrText = null;
        _ocrFingerprint = null;
        _ocrElapsedMs = 0;
        _ocrLanguage = null;
        _layoutImage = null;
        _layoutPng = null;

        UpdateImageChip();
        UpdateCharCount();
        UpdatePlaceholders();
        UpdateTranslateEnabled();
        if (had && !silent) SetStatus("已移除图片", "muted");
    }

    /// <summary>刷新胶囊内容与 ToolTip（模型切换后也要刷新，提示随之变化）。</summary>
    private void UpdateImageChip()
    {
        if (_imageChipHost is null) return;

        if (_image is null)
        {
            _imageChipHost.Visibility = Visibility.Collapsed;
            _imageChipHost.ToolTip = null;
            _chipThumb.Background = Theme.FieldBg;
            if (_layoutResultButton is not null) _layoutResultButton.Visibility = Visibility.Collapsed;
            return;
        }

        _imageChipHost.Visibility = Visibility.Visible;
        _chipName.Text = string.IsNullOrWhiteSpace(_image.FileName) ? "图片" : _image.FileName;
        _chipMeta.Text = _image.Summary;
        StyleLayoutChip();
        _layoutResultButton.Visibility = _layoutPng is null ? Visibility.Collapsed : Visibility.Visible;

        // 缩略图当圆角背景铺满（比额外做裁剪省事，也不会被拉伸变形）
        try
        {
            var brush = new ImageBrush(_image.ToThumbnail(96)) { Stretch = Stretch.UniformToFill };
            brush.Freeze();
            _chipThumb.Background = brush;
        }
        catch
        {
            _chipThumb.Background = Theme.FieldBg;   // 解码失败也不影响其它功能
        }

        var provider = Config.ActiveProvider();
        var model = Config.ActiveModel;
        string tip;
        if (provider is null || string.IsNullOrWhiteSpace(model))
        {
            tip = "还没有选择模型。配置模型后粘贴的图片会直接发给模型，或先用系统 OCR 提取文字。";
        }
        else if (Config.Options.LayoutImage)
        {
            tip = "「按原图排版」已开启：这张图不会发给模型。\n"
                + "先用系统 OCR 取出文字框，批量翻译后擦掉原文、把译文写回原来的位置。";
            tip += "\n" + _image.Summary + " · " + _image.MimeType;
        }
        else
        {
            var vision = ModelCapabilities.Vision(Config, provider, model);
            tip = ModelCapabilities.DescribeVision(Config, provider, model);
            tip += vision == VisionSupport.Yes
                ? "\n当前模型能看图：图片会直接发给模型。"
                : "\n当前模型不支持图片，会先用系统 OCR 提取文字再翻译。";
            tip += "\n" + _image.Summary + " · " + _image.MimeType;
        }

        _imageChipHost.ToolTip = tip;
    }

    /// <summary>「按原图排版」开关的配色：开启时整颗按钮变成强调色，一眼能看出当前走的是哪条链路。</summary>
    private void StyleLayoutChip()
    {
        if (_layoutChipButton is null) return;

        bool on = Config.Options.LayoutImage;
        _layoutChipButton.SetColors(on ? Theme.AccentSoft : Brushes.Transparent, Theme.Hover, Theme.Pressed);
        _layoutChipButton.SetOutline(on ? Theme.Accent : Theme.Line);
        _layoutChipText.Foreground = on ? Theme.AccentText : Theme.TextSecondary;
        _layoutChipText.FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal;
    }

    private void ToggleLayoutMode()
    {
        Config.Options.LayoutImage = !Config.Options.LayoutImage;
        SaveConfig();
        UpdateImageChip();
        SetStatus(Config.Options.LayoutImage
            ? "已开启「按原图排版」：点翻译会把译文写回原图位置"
            : "已关闭「按原图排版」：图片仍按原来的方式发给模型", "ok");
    }

    /// <summary>正在翻译 / 正在识别时，不接受换图与粘贴，避免一次请求里换掉图片。</summary>
    private bool RejectIfBusy()
    {
        if (!_running && !_ocrRunning) return false;
        SetStatus("正在翻译，先停止再换图或改文字", "warn");
        return true;
    }

    /// <summary>粘贴剪贴板里的图片：先试位图（截图），再试剪贴板里的图片文件。成功返回 true。</summary>
    private bool TryPasteImage()
    {
        try
        {
            if (Clipboard.ContainsImage())
            {
                var source = Clipboard.GetImage();
                var payload = source is null ? null : ImagePayload.FromBitmapSource(source, "剪贴板图片.png");
                if (payload is not null)
                {
                    ApplyImage(payload, "已粘贴剪贴板里的图片");
                    return true;
                }
            }
        }
        catch
        {
            // 剪贴板被别的程序占着：当作没有图片，退回文本粘贴
        }

        try
        {
            if (Clipboard.ContainsFileDropList())
            {
                foreach (string? file in Clipboard.GetFileDropList())
                {
                    if (string.IsNullOrWhiteSpace(file) || !ImagePayload.IsImageFile(file) || !File.Exists(file)) continue;
                    try
                    {
                        var payload = ImagePayload.FromFile(file);
                        ApplyImage(payload, $"已粘贴图片 {Path.GetFileName(file)}");
                        return true;
                    }
                    catch (Exception ex)
                    {
                        SetStatus("读取剪贴板里的图片失败：" + ex.Message, "error");
                        return true;
                    }
                }
            }
        }
        catch (Exception ex)
        {
            SetStatus("读取剪贴板里的图片失败：" + ex.Message, "error");
            return true;
        }

        return false;
    }

    /// <summary>拖放：图片文件 → 设为待翻译图片；其它文本文件 → 维持原来的「读进输入框」。</summary>
    private void HandleInputDrop(DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop) || e.Data.GetData(DataFormats.FileDrop) is not string[] files || files.Length == 0)
        {
            e.Handled = true;
            return;
        }

        if (RejectIfBusy())
        {
            e.Handled = true;
            return;
        }

        var imageFile = files.FirstOrDefault(ImagePayload.IsImageFile);
        if (imageFile is not null)
        {
            try
            {
                var payload = ImagePayload.FromFile(imageFile);
                ApplyImage(payload, $"已拖入图片 {Path.GetFileName(imageFile)}");
            }
            catch (Exception ex)
            {
                SetStatus("读取图片失败：" + ex.Message, "error");
            }
            e.Handled = true;
            return;
        }

        try
        {
            var text = File.ReadAllText(files[0]);
            if (!string.IsNullOrWhiteSpace(text))
            {
                _input.Text = text.Length > 120_000 ? text[..120_000] : text;
                SetStatus($"已读入文件 {Path.GetFileName(files[0])}", "ok");
            }
        }
        catch (Exception ex) { SetStatus("读取文件失败：" + ex.Message, "error"); }

        e.Handled = true;
    }

    private FrameworkElement BuildOutputPane()
    {
        var pane = new Grid { Background = Theme.WindowBg };
        pane.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        pane.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        pane.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        _stopOutputButton = IconButton(IconKind.Stop, "停止生成", CancelRunning);
        _stopOutputButton.Margin = new Thickness(0, 0, 6, 0);
        _stopOutputButton.SetEnabled(false);
        _markdownButton = IconButton(IconKind.Markdown, "Markdown 预览：把译文渲染成标题 / 列表 / 表格 / 代码块（再点一次看原文）", ToggleMarkdownPreview);
        _markdownButton.Margin = new Thickness(0, 0, 6, 0);
        _copyButton = IconButton(IconKind.Copy, "复制译文 (Ctrl+Shift+C)", CopyOutput);
        _copyButton.Margin = new Thickness(0);

        var bar = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 8, 14, 0),
        };
        bar.Children.Add(_stopOutputButton);
        bar.Children.Add(_markdownButton);
        bar.Children.Add(_copyButton);
        Grid.SetRow(bar, 0);
        pane.Children.Add(bar);

        _output = new TextBox
        {
            IsReadOnly = true,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            BorderThickness = new Thickness(0),
            Background = Brushes.Transparent,
            Foreground = Theme.TextPrimary,
            FontFamily = Theme.TextFont,
            FontSize = 15,
            Padding = new Thickness(18, 6, 18, 6),
            VerticalContentAlignment = VerticalAlignment.Top,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };
        TextOptions.SetTextFormattingMode(_output, TextFormattingMode.Display);
        _output.TextChanged += (_, _) =>
        {
            UpdatePlaceholders();
            if (Config.Options.MarkdownPreview) ScheduleMarkdownRefresh();
        };
        Grid.SetRow(_output, 1);
        pane.Children.Add(_output);

        // Markdown 预览层：和 TextBox 同一格，二选一显示
        // （TextBox 一直保留着原始 Markdown 文本：流式写入、复制、历史都不受影响）
        _markdownView = new FlowDocumentScrollViewer
        {
            IsToolBarVisible = false,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(0),
            Focusable = true,   // 可选文字、Ctrl+C 复制选中片段
            Visibility = Visibility.Collapsed,
        };
        _markdownHost = new Border
        {
            Padding = new Thickness(18, 6, 18, 6),
            Background = Brushes.Transparent,
            Visibility = Visibility.Collapsed,
            Child = _markdownView,
        };
        Grid.SetRow(_markdownHost, 1);
        pane.Children.Add(_markdownHost);

        _outputHint = PaneHint("译文将显示在这里", _output);
        Grid.SetRow(_outputHint, 1);
        pane.Children.Add(_outputHint);

        var footer = new Grid { Margin = new Thickness(18, 0, 18, 8) };
        var tip = Typo.Muted("Ctrl+Enter 翻译 · Ctrl+Shift+S 截图 · Ctrl+Shift+C 复制");
        footer.Children.Add(tip);
        Grid.SetRow(footer, 2);
        pane.Children.Add(footer);

        return pane;
    }

    private FrameworkElement BuildStatusBar()
    {
        var bar = new Border
        {
            Background = Theme.WindowBg,
            BorderBrush = Theme.LineSoft,
            BorderThickness = new Thickness(0, 1, 0, 0),
        };
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        _statusText = Typo.Label("就绪", 12, Theme.TextMuted, wrap: false);
        _statusText.Margin = new Thickness(16, 0, 16, 0);
        _statusText.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(_statusText, 0);
        grid.Children.Add(_statusText);

        _metaText = Typo.Label("", 12, Theme.TextMuted, wrap: false);
        _metaText.Margin = new Thickness(16, 0, 16, 0);
        _metaText.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(_metaText, 1);
        grid.Children.Add(_metaText);

        bar.Child = grid;
        return bar;
    }

    private void BuildOverlayHost()
    {
        _overlayHost = new Grid { Visibility = Visibility.Collapsed };
        Panel.SetZIndex(_overlayHost, 99);

        _overlayScrim = new Border { Background = Theme.Scrim };
        _overlayScrim.MouseLeftButtonDown += (_, e) => { CloseOverlay(); e.Handled = true; };
        _overlayHost.Children.Add(_overlayScrim);

        _overlayCardHost = new Border
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(24),
        };
        _overlayHost.Children.Add(_overlayCardHost);

        Grid.SetRow(_overlayHost, 0);
        Grid.SetRowSpan(_overlayHost, 4);
    }

    public void ShowOverlay(
        FrameworkElement body,
        double width,
        OverlayAnchor anchor = OverlayAnchor.Center,
        double topOffset = 92,
        FrameworkElement? header = null,
        FrameworkElement? footer = null)
    {
        var scroller = new ScrollViewer
        {
            Content = body,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        };

        FrameworkElement child = scroller;

        if (header is not null || footer is not null)
        {
            // 固定标题栏与底部操作区，中间内容可滚动
            var shell = new Grid();
            shell.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            shell.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            shell.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            if (header is not null)
            {
                Grid.SetRow(header, 0);
                shell.Children.Add(header);
            }

            Grid.SetRow(scroller, header is null ? 0 : 1);
            shell.Children.Add(scroller);

            if (footer is not null)
            {
                Grid.SetRow(footer, 2);
                shell.Children.Add(footer);
            }

            child = shell;
        }
        else
        {
            scroller.MaxHeight = Math.Max(320, ActualHeight - 90);
        }

        var card = new Border
        {
            CornerRadius = new CornerRadius(16),
            Background = Theme.CardBg,
            BorderBrush = Theme.Line,
            BorderThickness = new Thickness(1),
            Effect = Theme.CardShadow,
            Child = child,
            Width = width,
        };

        double cap = anchor == OverlayAnchor.Center
            ? ActualHeight - 60
            : ActualHeight - topOffset - 40;

        _overlayCardHost.Child = card;
        _overlayCardHost.MaxHeight = Math.Max(320, cap);
        _overlayCardHost.MaxWidth = ActualWidth - 32;
        _overlayCardHost.Width = width + 2;

        switch (anchor)
        {
            case OverlayAnchor.TopLeft:
                _overlayCardHost.HorizontalAlignment = HorizontalAlignment.Left;
                _overlayCardHost.VerticalAlignment = VerticalAlignment.Top;
                _overlayCardHost.Margin = new Thickness(16, topOffset, 16, 16);
                break;
            case OverlayAnchor.TopRight:
                _overlayCardHost.HorizontalAlignment = HorizontalAlignment.Right;
                _overlayCardHost.VerticalAlignment = VerticalAlignment.Top;
                _overlayCardHost.Margin = new Thickness(16, topOffset, 16, 16);
                break;
            default:
                _overlayCardHost.HorizontalAlignment = HorizontalAlignment.Center;
                _overlayCardHost.VerticalAlignment = VerticalAlignment.Center;
                _overlayCardHost.Margin = new Thickness(24);
                break;
        }

        _overlayHost.Visibility = Visibility.Visible;
    }

    public void CloseOverlay()
    {
        if (_overlayHost.Visibility != Visibility.Visible) return;
        _overlayCardHost.Child = null;
        _overlayHost.Visibility = Visibility.Collapsed;
    }

    public bool OverlayOpen => _overlayHost.Visibility == Visibility.Visible;

    // ---------------------------------------------------------------- 顶栏刷新

    private void ShowLanguageMenu()
    {
        var searchBox = new TextBox
        {
            FontSize = 13.5,
            FontFamily = Theme.UiFont,
            Foreground = Theme.TextPrimary,
            Background = Theme.FieldBg,
            BorderBrush = Theme.Line,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(10, 7, 10, 7),
            VerticalContentAlignment = VerticalAlignment.Center,
            CaretBrush = Theme.TextPrimary,
        };

        var searchGrid = new Grid { Margin = new Thickness(0, 8, 0, 0) };
        searchGrid.Children.Add(searchBox);
        var searchHint = Typo.Label("搜索语言…", 13.5, Theme.TextMuted);
        searchHint.Margin = new Thickness(12, 0, 12, 0);
        searchHint.IsHitTestVisible = false;
        searchHint.VerticalAlignment = VerticalAlignment.Center;
        searchHint.HorizontalAlignment = HorizontalAlignment.Left;
        searchGrid.Children.Add(searchHint);

        var headerStack = new StackPanel { Orientation = Orientation.Vertical };
        headerStack.Children.Add(Typo.Label("翻译目标语言", 12, Theme.TextMuted));
        headerStack.Children.Add(searchGrid);

        var header = new Border
        {
            BorderBrush = Theme.Line,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(12, 12, 12, 10),
            Child = headerStack,
        };

        var list = new StackPanel { Orientation = Orientation.Vertical, Margin = new Thickness(10, 8, 10, 10) };

        // 「其他语言」默认折叠：常用语种直接铺开，不常用的收在下面，但一样能选、能搜
        bool showOptional = Languages.IsOptional(Config.TargetLanguage);

        void AddRow(LanguageInfo language, bool optional)
        {
            var selected = language.Code == Config.TargetLanguage;

            var label = Typo.Label(language.Name, 13.5, selected ? Theme.AccentText : Theme.TextPrimary,
                selected ? FontWeights.SemiBold : FontWeights.Normal, wrap: false);
            label.Margin = new Thickness(8, 0, 0, 0);
            label.VerticalAlignment = VerticalAlignment.Center;

            var rowContent = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            rowContent.Children.Add(new FlagIcon(language.Flag, 14));
            rowContent.Children.Add(label);

            if (optional)
            {
                var tag = Typo.Label("其他", 11, Theme.TextMuted, wrap: false);
                tag.Margin = new Thickness(8, 0, 0, 0);
                tag.VerticalAlignment = VerticalAlignment.Center;
                rowContent.Children.Add(tag);
            }

            if (selected)
                rowContent.Children.Add(new Border
                {
                    Child = Icons.Create(IconKind.Check, 15, Theme.Accent, 2),
                    Margin = new Thickness(10, 0, 0, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                });

            var item = new HoverButton(rowContent, 8) { Padding = new Thickness(10, 7, 10, 7) };
            item.SetColors(selected ? Theme.AccentSoft : Theme.WindowBg, Theme.Hover, Theme.Pressed);
            string code = language.Code;
            item.Clicked += (_, _) =>
            {
                Config.TargetLanguage = code;
                SaveConfig();
                CloseOverlay();
                UpdateTargetPill();
                SetStatus($"目标语言已切换为 {language.Name}", "ok");
            };
            list.Children.Add(item);
        }

        void Rebuild()
        {
            list.Children.Clear();
            string keyword = searchBox.Text.Trim();

            // 搜索时常用语种和其他语言一起匹配：冷门语种直接打英文名/中文名就能找到
            if (keyword.Length > 0)
            {
                int shown = 0;
                foreach (var language in Languages.Everything())
                {
                    if (!Languages.Matches(language, keyword)) continue;
                    AddRow(language, !language.Common);
                    shown++;
                }

                if (shown == 0)
                    list.Children.Add(Typo.Muted("没有匹配的语言。", 12.5));
                return;
            }

            foreach (var language in Languages.Targets())
                AddRow(language, optional: false);

            // 当前目标就在「其他语言」里时，折叠着也把它单独显示出来，勾选状态才看得见
            var current = Languages.Find(Config.TargetLanguage);
            if (current is not null && !current.Common && !showOptional)
                AddRow(current, optional: true);

            list.Children.Add(new Border
            {
                Height = 1,
                Background = Theme.Line,
                Margin = new Thickness(10, 8, 10, 0),
            });

            var head = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            head.Children.Add(new Border
            {
                Child = Icons.Create(showOptional ? IconKind.ChevronDown : IconKind.ChevronRight, 13, Theme.TextMuted, 1.8),
                VerticalAlignment = VerticalAlignment.Center,
                Width = 13,
            });

            var headText = Typo.Label(showOptional ? "收起其他语言" : $"其他语言 · {Languages.Optionals().Count} 种", 12.5, Theme.TextMuted, wrap: false);
            headText.Margin = new Thickness(8, 0, 0, 0);
            headText.VerticalAlignment = VerticalAlignment.Center;
            head.Children.Add(headText);

            var toggle = new HoverButton(head, 8) { Padding = new Thickness(10, 7, 10, 7), Margin = new Thickness(0, 4, 0, 0) };
            toggle.SetColors(Theme.WindowBg, Theme.Hover, Theme.Pressed);
            toggle.Clicked += (_, _) =>
            {
                showOptional = !showOptional;
                Rebuild();
            };
            list.Children.Add(toggle);

            if (showOptional)
                foreach (var language in Languages.Optionals())
                    AddRow(language, optional: true);
        }

        searchBox.TextChanged += (_, _) =>
        {
            searchHint.Visibility = string.IsNullOrEmpty(searchBox.Text) ? Visibility.Visible : Visibility.Collapsed;
            Rebuild();
        };

        Rebuild();
        ShowOverlay(list, 320, OverlayAnchor.TopLeft, 92, header);
        searchBox.Focus();
    }

    private Pill MakePill(
        string text,
        double fontSize,
        FontWeight? weight,
        Brush background,
        Brush? textBrush = null,
        Brush? hover = null,
        Brush? pressed = null,
        FrameworkElement? leading = null,
        bool chevron = false,
        Brush? outline = null,
        Thickness? padding = null,
        bool trim = false)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        if (leading is not null) row.Children.Add(leading);

        var label = Typo.Label(text, fontSize, textBrush ?? Theme.TextPrimary, weight, wrap: false);
        if (trim)
        {
            label.TextTrimming = TextTrimming.CharacterEllipsis;
            label.MaxWidth = 300;
        }
        row.Children.Add(label);

        if (chevron)
        {
            var chevronIcon = Icons.Create(IconKind.ChevronDown, 14, textBrush ?? Theme.TextMuted, 1.8);
            chevronIcon.Margin = new Thickness(7, 0, 0, 0);
            row.Children.Add(chevronIcon);
        }

        var button = new HoverButton(row, 9)
        {
            Padding = padding ?? new Thickness(12, 6, 12, 6),
        };
        button.SetColors(background, hover ?? Theme.Hover, pressed ?? Theme.Pressed);
        if (outline is not null) button.SetOutline(outline);

        return new Pill { Button = button, Text = label, Row = row };
    }

    private sealed class Pill
    {
        public HoverButton Button = null!;
        public StackPanel Row = null!;
        public TextBlock Text = null!;
    }

    private void UpdateTargetPill()
    {
        var info = Languages.Find(Config.TargetLanguage) ?? Languages.Find(Languages.ZhCN)!;
        _targetFlagHost.Child = new FlagIcon(info.Flag, 15);
        _targetPill.Text.Text = info.Name;
    }

    private void UpdateModelPill()
    {
        var provider = Config.ActiveProvider();
        if (provider is null || string.IsNullOrWhiteSpace(Config.ActiveModel) || !Config.HasUsableModel())
        {
            _modelPill.Text.Text = "配置模型";
            _modelPill.Text.Foreground = Theme.Warning;
            _modelPill.Button.SetOutline(Theme.Warning);
            Health.MarkUnconfigured();
            return;
        }

        _modelPill.Text.Text = $"{provider.Name} · {Config.ActiveModel}";
        _modelPill.Text.Foreground = Theme.TextPrimary;
        _modelPill.Button.SetOutline(Theme.Line);
        Health.SyncTarget(provider.Name, Config.ActiveModel, LocalEndpoint.IsLocal(provider.BaseUrl));   // 换模型后状态从「未知」重新开始（本地/局域网用宽松阈值）
    }

    private void UpdateHealthDot()
    {
        _healthDot.Set(Health.Level);
        _healthButton.ToolTip = Health.Tooltip;
    }

    /// <summary>把当前推理档位画到顶栏胶囊上：没管（灰）/ 已关闭（强调色）/ 还在思考（正文色）。</summary>
    private void UpdateReasoningPill()
    {
        if (_reasoningPill is null) return;

        var level = Config.Options.ReasoningLevel;
        _reasoningPill.Text.Text = "推理 " + ReasoningControl.Label(level);
        _reasoningPill.Text.Foreground = level switch
        {
            ReasoningLevel.Off => Theme.TextMuted,
            ReasoningLevel.Disabled => Theme.AccentText,
            _ => Theme.TextPrimary,
        };

        var provider = Config.ActiveProvider();
        string style = provider is null
            ? ""
            : $" · {ReasoningControl.StyleName(ReasoningControl.Detect(Config.ActiveModel, provider.BaseUrl))}";
        string note = ReasoningControl.Note(Config.ActiveModel) is string warn ? "\n" + warn : "";
        _reasoningPill.Button.ToolTip =
            $"推理：{ReasoningControl.Label(level)}（{ReasoningControl.Hint(level)}）{style}{note}\n点击调整";
    }

    private void UpdateTranslateEnabled()
    {
        bool hasText = !string.IsNullOrWhiteSpace(_input.Text);
        bool hasImage = _image is not null;      // 只有图片、没有文字也允许翻译
        bool hasModel = Config.HasUsableModel();
        _translatePill.Button.SetEnabled((hasText || hasImage) && hasModel && !_running);
    }

    private void UpdatePlaceholders()
    {
        _inputPlaceholder.Text = _image is null ? "请输入文本…" : "也可以在这里补充要一起翻译的文字…";
        _inputPlaceholder.Visibility = string.IsNullOrEmpty(_input.Text) ? Visibility.Visible : Visibility.Collapsed;
        _outputHint.Visibility = string.IsNullOrEmpty(_output.Text) ? Visibility.Visible : Visibility.Collapsed;
    }

    // ---------------------------------------------------------------- Markdown 预览（右栏）

    /// <summary>右栏输出区的工具栏按钮：在「Markdown 原文」和「渲染后的富文本」之间切换，状态记在配置里。</summary>
    private void ToggleMarkdownPreview()
    {
        Config.Options.MarkdownPreview = !Config.Options.MarkdownPreview;
        SaveConfig();
        ApplyMarkdownMode();
        SetStatus(Config.Options.MarkdownPreview
            ? "已开启 Markdown 预览 · 再点一次回到原文"
            : "已回到 Markdown 原文", "ok");
    }

    /// <summary>刷新预览按钮的高亮状态，并按当前模式决定显示 TextBox 还是渲染视图。</summary>
    private void ApplyMarkdownMode()
    {
        if (_markdownButton is null) return;

        bool on = Config.Options.MarkdownPreview;
        _markdownButton.Child = Icons.Create(IconKind.Markdown, 17, on ? Theme.Accent : Theme.TextSecondary, 1.7);
        _markdownButton.SetColors(on ? Theme.AccentSoft : Theme.WindowBg, Theme.Hover, Theme.Pressed);
        _markdownButton.ToolTip = on
            ? "Markdown 预览已开启：当前显示的是渲染后的富文本。点一下回到原文。"
            : "Markdown 预览：把译文渲染成标题 / 列表 / 表格 / 代码块（再点一次看原文）";

        _markdownDirty = false;
        _markdownTimer.Stop();
        if (on) RenderMarkdownNow();
        else ShowPlainOutput();
    }

    private void ShowPlainOutput()
    {
        _markdownHost.Visibility = Visibility.Collapsed;
        _markdownView.Visibility = Visibility.Collapsed;
        _output.Visibility = Visibility.Visible;
    }

    /// <summary>输出文本变了：标脏并在节流定时器到点后重排（流式输出时最多约 3.5 次/秒）。</summary>
    private void ScheduleMarkdownRefresh()
    {
        _markdownDirty = true;
        if (!_markdownTimer.IsEnabled) _markdownTimer.Start();
    }

    /// <summary>把 <c>_output.Text</c> 重新渲染成 FlowDocument。任何异常都退回原文显示，不让预览把输出搞没。</summary>
    private void RenderMarkdownNow()
    {
        _markdownTimer.Stop();
        _markdownDirty = false;

        string text = _output.Text;
        bool show = Config.Options.MarkdownPreview && !string.IsNullOrEmpty(text);
        if (!show)
        {
            ShowPlainOutput();
            return;
        }

        try
        {
            _markdownView.Document = MarkdownView.Render(text, 15);
            _markdownView.Visibility = Visibility.Visible;
            _markdownHost.Visibility = Visibility.Visible;
            _output.Visibility = Visibility.Collapsed;
        }
        catch
        {
            ShowPlainOutput();
        }
    }

    private void UpdateCharCount()
    {
        int n = _input.Text.Length;
        _charCount.Text = _image is null
            ? $"{n} 字 · Ctrl+Enter 翻译"
            : $"图片 1 张 · {n} 字 · Ctrl+Enter 翻译";
    }

    public void SetStatus(string text, string kind = "muted")
    {
        _statusText.Text = text;
        _statusText.Foreground = kind switch
        {
            "ok" => Theme.AccentText,
            "error" => Theme.Danger,
            "warn" => Theme.Warning,
            _ => Theme.TextMuted,
        };
    }

    public void SetMeta(string text) => _metaText.Text = text;

    public void SaveConfig()
    {
        if (ConfigStore.TrySave(Config)) return;
        SetStatus("配置写入失败：目标目录不可写", "error");
    }

    public void RefreshFromConfig()
    {
        UpdateTargetPill();
        UpdateModelPill();
        UpdateReasoningPill();
        _tray?.SetTooltip(TrayTooltip());   // 托盘悬停提示跟着当前模型变
        UpdateImageChip();     // 模型 / 能力变了，胶囊的能力提示也要跟着变
        UpdateTranslateEnabled();
        UpdatePlaceholders();
    }

    /// <summary>
    /// 换主题强调色：只改共享画刷的颜色，引用它们的控件自动重绘；
    /// 自绘控件（开关圆钮、分段选择器）不会跟着 Brush 变，所以要把视觉树刷一遍。
    /// </summary>
    public void ApplyAccent(string? id)
    {
        Theme.Apply(id);
        Config.ThemeAccent = Theme.Current.Id;
        InvalidateVisualTree(this);
        Segmented.RefreshTheme();

        // 渲染出来的 Markdown 里链接/行内代码引用的是主题色，换主题后重排一次
        if (Config.Options.MarkdownPreview) RenderMarkdownNow();
    }

    private static void InvalidateVisualTree(DependencyObject node)
    {
        if (node is UIElement element) element.InvalidateVisual();

        int count = VisualTreeHelper.GetChildrenCount(node);
        for (int i = 0; i < count; i++) InvalidateVisualTree(VisualTreeHelper.GetChild(node, i));
    }

    /// <summary>最大化时窗口贴着屏幕边，再画 1px 描边反而多余。</summary>
    private void UpdateWindowFrame()
    {
        if (_windowFrame is null) return;
        _windowFrame.BorderThickness = WindowState == WindowState.Maximized ? new Thickness(0) : new Thickness(1);
    }

    public void ReloadConfig()
    {
        Config = ConfigStore.Load();
        RefreshFromConfig();
    }

    // ------------------------------------------------------------ 模型列表获取

    private readonly HashSet<string> _modelFetching = new(StringComparer.Ordinal);

    /// <summary>这个服务还没有模型时，自动向它要一次模型列表（默认全部启用）。</summary>
    public void AutoFetchModels(string providerId)
    {
        var live = Config.Providers.FirstOrDefault(p => p.Id == providerId);
        if (live is null) return;
        if (string.IsNullOrWhiteSpace(live.BaseUrl)) return;
        if (live.Models.Count > 0 || live.FetchedModels.Count > 0) return;

        // 没有 API Key 的公网服务就不用去敲门的了（多半只会拿到 401）；本机服务不需要 Key
        if (string.IsNullOrWhiteSpace(live.ApiKey) && !IsLocalAddress(live.BaseUrl)) return;

        _ = FetchModelsAsync(live, enableAllIfEmpty: true, commitToConfig: true);
    }

    private static bool IsLocalAddress(string url)
        => url.Contains("localhost", StringComparison.OrdinalIgnoreCase)
        || url.Contains("127.0.0.1", StringComparison.OrdinalIgnoreCase)
        || url.Contains("0.0.0.0", StringComparison.OrdinalIgnoreCase);

    /// <summary>切换当前使用的模型（设置面板和右上角选择器共用）。</summary>
    public void ActivateModel(string providerId, string model)
    {
        var live = Config.Providers.FirstOrDefault(p => p.Id == providerId);
        if (live is null || string.IsNullOrWhiteSpace(model)) return;

        if (!live.Models.Contains(model, StringComparer.Ordinal)) live.Models.Add(model.Trim());

        Config.ActiveProviderId = providerId;
        Config.ActiveModel = model.Trim();
        SaveConfig();
        RefreshFromConfig();
    }

    /// <summary>
    /// 调用 GET /models 拉取模型。commitToConfig=false 时只改传入对象（可能是设置面板的编辑副本），
    /// 由面板点“保存”时写回配置。
    /// </summary>
    public async Task<(List<string> Ids, string Detail)> FetchModelsAsync(
        ProviderProfile target, bool enableAllIfEmpty, bool commitToConfig)
    {
        if (target is null) return (new List<string>(), "没有找到这个服务");
        if (!_modelFetching.Add(target.Id)) return (new List<string>(), "正在获取中，请稍候");

        if (commitToConfig) SetStatus($"正在从 {target.Name} 获取模型列表…");

        try
        {
            var ids = await LlmClient.ListModelsAsync(target, System.Threading.CancellationToken.None);

            target.FetchedModels = ids;
            target.ModelsFetchedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm");

            if (enableAllIfEmpty && ids.Count > 0 && target.Models.Count == 0)
                target.Models = new List<string>(ids);

            if (commitToConfig)
            {
                FixActiveModel(target.Id);
                SaveConfig();
                RefreshFromConfig();
                SetStatus(
                    ids.Count > 0
                        ? $"已获取 {target.Name} 的 {ids.Count} 个模型（默认全部启用，可在设置里停用）"
                        : $"{target.Name} 的 /models 没有返回模型，可以手动填写模型名",
                    ids.Count > 0 ? "ok" : "warn");
            }

            return (ids, ids.Count > 0 ? $"找到 {ids.Count} 个模型" : "没有返回模型（这个服务可能不支持 /models）");
        }
        catch (LlmException ex)
        {
            if (commitToConfig) SetStatus($"获取模型失败：{ex.Message}", "error");
            return (new List<string>(), ex.Message);
        }
        catch (Exception ex)
        {
            if (commitToConfig) SetStatus($"获取模型失败：{ex.Message}", "error");
            return (new List<string>(), ex.Message);
        }
        finally
        {
            _modelFetching.Remove(target.Id);
        }
    }

    /// <summary>设置面板里的启用开关：即时写回配置并刷新右上角模型选择。</summary>
    public void ApplyModelEnablement(string providerId, IEnumerable<string> enabled)
    {
        var live = Config.Providers.FirstOrDefault(p => p.Id == providerId);
        if (live is null) return;

        live.Models = enabled
            .Where(m => !string.IsNullOrWhiteSpace(m))
            .Select(m => m.Trim())
            .Distinct(StringComparer.Ordinal)
            .ToList();

        FixActiveModel(providerId);
        SaveConfig();
        RefreshFromConfig();
    }

    private void FixActiveModel(string providerId)
    {
        if (Config.ActiveProviderId != providerId) return;
        var live = Config.Providers.FirstOrDefault(p => p.Id == providerId);
        if (live is null) return;
        if (!live.Models.Contains(Config.ActiveModel, StringComparer.Ordinal))
            Config.ActiveModel = live.Models.FirstOrDefault() ?? "";
    }

    // ---------------------------------------------------------------- 交互

    private void OnWindowKeyDown(object sender, KeyEventArgs e)
    {
        var ctrl = (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control;
        var shift = (Keyboard.Modifiers & ModifierKeys.Shift) == ModifierKeys.Shift;

        if (e.Key == Key.Escape)
        {
            if (OverlayOpen) { CloseOverlay(); e.Handled = true; return; }
            if (_running) { CancelRunning(); e.Handled = true; }
            return;
        }

        if (ctrl && e.Key == Key.Enter) { TranslateNow(); e.Handled = true; return; }
        if (ctrl && shift && e.Key == Key.C) { CopyOutput(); e.Handled = true; return; }
        if (ctrl && shift && e.Key == Key.S) { e.Handled = true; _ = StartScreenshotTranslateAsync(); return; }
        if (ctrl && shift && e.Key == Key.V) { PasteFromClipboard(); TranslateNow(); e.Handled = true; return; }

        // 普通 Ctrl+V：剪贴板里有图片就先贴图片（文本交给输入框自己处理）
        if (ctrl && !shift && e.Key == Key.V)
        {
            if (RejectIfBusy() || TryPasteImage()) e.Handled = true;
            return;
        }

        if (ctrl && e.Key == Key.L) { ClearAll(); e.Handled = true; return; }
        if (ctrl && e.Key == Key.H) { Panels.ShowHistory(this); e.Handled = true; return; }
        if (ctrl && e.Key == Key.OemComma) { Panels.ShowSettings(this); e.Handled = true; return; }
    }

    private void ToggleMaximize() =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void ClearAll()
    {
        _input.Clear();
        _output.Clear();
        _pending.Clear();
        _outputHint.Text = "译文将显示在这里";
        _outputHint.Foreground = Theme.TextMuted;
        CancelRunning();
        ClearImage(silent: true);   // 图片与它的 OCR 缓存一起清掉
        UpdateCharCount();
        UpdatePlaceholders();
        UpdateTranslateEnabled();
        SetStatus("已清空", "muted");
    }

    private void PasteFromClipboard()
    {
        if (RejectIfBusy()) return;
        if (TryPasteImage()) return;   // 有图片就贴图片，没有才按文本处理

        try
        {
            if (!Clipboard.ContainsText()) { SetStatus("剪贴板里没有文本或图片", "warn"); return; }
            var text = Clipboard.GetText();
            if (string.IsNullOrWhiteSpace(text)) { SetStatus("剪贴板文本为空", "warn"); return; }
            if (text.Length > 120_000) text = text[..120_000];
            _input.Text = text;
            _input.Focus();
            UpdateCharCount();
            UpdatePlaceholders();
            UpdateTranslateEnabled();
            SetStatus("已粘贴", "ok");
        }
        catch (Exception ex)
        {
            SetStatus("粘贴失败：" + ex.Message, "error");
        }
    }

    private void CopyOutput()
    {
        var text = _output.Text;
        if (string.IsNullOrWhiteSpace(text)) { SetStatus("没有可复制的译文", "muted"); return; }
        for (int i = 0; i < 3; i++)
        {
            try
            {
                Clipboard.SetText(text);
                SetStatus("译文已复制", "ok");
                return;
            }
            catch
            {
                System.Threading.Thread.Sleep(40);
            }
        }
        SetStatus("复制失败（剪贴板被占用）", "error");
    }

    // ---------------------------------------------------------------- 区域截图翻译

    /// <summary>
    /// 区域截图翻译：先把主窗口藏起来（免得挡住要截的内容）→ 全屏选区 → 把截到的区域当成普通图片放进左栏 →
    /// 走现有的图片翻译链路自动翻译（多模态直接看图 / 纯文本模型走系统 OCR / 开着「按原图排版」就回填译文）。
    /// 取消（Esc / 右键 / 拖得太小）时不改左栏内容，只把窗口恢复回来。
    /// </summary>
    private async Task StartScreenshotTranslateAsync()
    {
        if (_running || _ocrRunning)
        {
            SetStatus("正在翻译，等这次结束再截图", "warn");
            return;
        }

        if (!Config.HasUsableModel())
        {
            SetStatus("还没有配置模型，先在设置里填好服务与模型再截图翻译", "warn");
            Panels.ShowSettings(this, focus: "模型");
            return;
        }

        CloseOverlay();
        Hide();
        await Task.Delay(160);      // 等窗口真的从屏幕上消失，别把自己截进去

        BitmapSource? shot = null;
        try
        {
            shot = await ScreenshotOverlay.CaptureAsync();
        }
        catch
        {
            shot = null;
        }

        RestoreFromTray();          // 截完（或取消）都把主窗口叫回来

        if (shot is null)
        {
            SetStatus("已取消截图", "muted");
            return;
        }

        var payload = ImagePayload.FromBitmapSource(shot, $"截图-{DateTime.Now:HHmmss}.png");
        if (payload is null)
        {
            SetStatus("截图失败：图片编码出错", "error");
            return;
        }

        ApplyImage(payload, $"已截取 {shot.PixelWidth}×{shot.PixelHeight} 的区域");
        TranslateNow();
    }

    private void CancelRunning()
    {
        try { _cts?.Cancel(); } catch { /* 忽略 */ }
    }

    // ---------------------------------------------------------------- 系统 OCR

    /// <summary>取一张图的 OCR 文字：同一张图（Fingerprint）识别过一次就不再重复调用系统 OCR。</summary>
    private async Task<OcrOutcome> EnsureOcrTextAsync(ImagePayload image, CancellationToken token)
    {
        if (_ocrText is not null && _ocrFingerprint == image.Fingerprint)
            return new OcrOutcome(true, _ocrText, _ocrLanguage ?? "", _ocrElapsedMs, "");

        SetStatus("正在用系统 OCR 识别图片文字…", "muted");
        _ocrRunning = true;
        OcrOutcome outcome;
        try
        {
            // 小图先放大再交给系统 OCR（Windows OCR 对太小的字识别率很差）
            var ocrInput = image.ForOcr();
            outcome = await SystemOcr.RecognizeAsync(ocrInput.Bytes, ocrInput.Extension, token);
        }
        catch (Exception ex)
        {
            outcome = OcrOutcome.Failure(ex.Message);
        }
        finally
        {
            _ocrRunning = false;
        }

        if (outcome.Ok && string.IsNullOrWhiteSpace(outcome.Text))
            outcome = OcrOutcome.Failure("图片里没有识别到文字");

        if (outcome.Ok)
        {
            _ocrText = outcome.Text;
            _ocrFingerprint = image.Fingerprint;
            _ocrElapsedMs = outcome.ElapsedMs;
            _ocrLanguage = outcome.Language;
        }

        return outcome;
    }

    /// <summary>OCR 阶段：把界面切到「运行中」（可以点停止），结束后恢复按钮状态。</summary>
    private async Task<OcrOutcome> RunOcrPhaseAsync(ImagePayload image)
    {
        _running = true;
        var cts = new CancellationTokenSource();
        _cts = cts;
        SetRunningUi(true);
        try
        {
            return await EnsureOcrTextAsync(image, cts.Token);
        }
        finally
        {
            _running = false;
            _cts = null;
            SetRunningUi(false);
            ScheduleTrayTrim();
        }
    }

    /// <summary>胶囊上的「用 OCR 识别」：不管模型能不能看图，都强制走系统 OCR 把文字填进左栏。</summary>
    private async Task OcrImageNowAsync()
    {
        var image = _image;
        if (image is null) return;
        if (RejectIfBusy()) return;

        _ocrChipButton.SetEnabled(false);
        try
        {
            var outcome = await RunOcrPhaseAsync(image);
            if (!outcome.Ok)
            {
                ShowOcrFailure(outcome);
                return;
            }

            FillInputWithOcr(outcome.Text);
            SetStatus($"系统 OCR 识别 {outcome.Text.Length} 字 · 用时 {outcome.ElapsedMs} ms", "ok");
            SetMeta($"系统 OCR · {(string.IsNullOrWhiteSpace(outcome.Language) ? "系统语言" : outcome.Language)} · {outcome.ElapsedMs} ms");
        }
        finally
        {
            _ocrChipButton.SetEnabled(true);
        }
    }

    /// <summary>把 OCR 文本放进左栏：用户已经写下的文字排在后面、用空行隔开（重复点不会越叠越多）。</summary>
    private void FillInputWithOcr(string ocrText)
    {
        var userPart = ExtractUserText(_input.Text, ocrText);
        _input.Text = string.IsNullOrWhiteSpace(userPart) ? ocrText : ocrText + "\n\n" + userPart;
        _input.CaretIndex = _input.Text.Length;
        UpdateCharCount();
        UpdatePlaceholders();
        UpdateTranslateEnabled();
    }

    /// <summary>输入框里除去 OCR 文本之后、用户自己写的那部分。</summary>
    private static string ExtractUserText(string input, string ocrText)
    {
        var text = (input ?? "").Trim();
        if (text.Length == 0) return "";
        var ocr = (ocrText ?? "").Trim();
        if (ocr.Length == 0) return text;
        if (text.StartsWith(ocr, StringComparison.Ordinal)) return text[ocr.Length..].Trim();
        return text;
    }

    /// <summary>OCR 失败必须说清楚，不能静默：输出区红字 + 状态栏红色，并给下一步建议。</summary>
    private void ShowOcrFailure(OcrOutcome outcome)
    {
        string error = string.IsNullOrWhiteSpace(outcome.Error) ? "未知原因" : outcome.Error;
        if (error.Contains("已取消", StringComparison.Ordinal))
        {
            SetStatus("已停止", "muted");
            return;
        }

        var hint = $"⚠ 系统 OCR 失败：{error}";
        if (error.Contains("语言包", StringComparison.Ordinal))
            hint += "\n可以在「设置 → 时间和语言 → 语言 → 可选功能」里安装 OCR 语言包，装好后重试。";
        hint += "\n也可以换一个支持图片的模型，直接把图片发给模型。";

        _output.Clear();
        _outputHint.Text = hint;
        _outputHint.Foreground = Theme.Danger;
        _outputHint.Visibility = Visibility.Visible;
        SetStatus("系统 OCR 失败：" + error, "error");
        SetMeta("系统 OCR · 失败");
    }

    /// <summary>发给多模态模型的用户文本：一句明确的「翻译图片里的文字」指令；用户还写了字就附在后面。</summary>
    private static string BuildImageInstruction(string targetName, string userText)
    {
        var instruction = $"请把图片里的所有文字翻译成{targetName}，保持原有换行和顺序，只输出译文。";
        if (!string.IsNullOrWhiteSpace(userText))
            instruction += $"\n\n另外，把下面这段文字也翻译成{targetName}：\n{userText.Trim()}";
        return instruction;
    }

    /// <summary>一次请求的结果（图片被接口拒绝时可能要跑两次：多模态 → OCR → 纯文本）。</summary>
    private sealed record RunResult(string Result, string? Error, int ErrorStatus, long LatencyMs, long FirstTokenMs, string OutputText);

    // ---------------------------------------------------------------- 翻译流程

    private async void TranslateNow()
    {
        if (_running)
        {
            CancelRunning();
            return;
        }

        if (_ocrRunning)
        {
            SetStatus("正在识别图片文字，稍等一下", "warn");
            return;
        }

        var provider = Config.ActiveProvider();
        var model = Config.ActiveModel;
        var image = _image;
        string typedText = _input.Text;

        if (provider is null || string.IsNullOrWhiteSpace(model))
        {
            SetStatus("还没有配置模型", "warn");
            Panels.ShowSettings(this, focus: "模型");
            return;
        }

        if (image is null && string.IsNullOrWhiteSpace(typedText))
        {
            SetStatus("请输入要翻译的文本，或粘贴一张图片", "warn");
            return;
        }

        // 「按原图排版」：图片不走多模态，改成 OCR 出文字框 → 批量翻译 → 擦掉原文、译文写回原位
        if (image is not null && Config.Options.LayoutImage)
        {
            await TranslateImageLayoutAsync(provider, model, image);
            return;
        }

        // 模型能力：能看图就直接发图，不能看图（或未知）就先走系统 OCR
        bool vision = image is not null && ModelCapabilities.SupportsVision(Config, provider, model);

        string targetCode = Config.TargetLanguage;
        string sourceCode = Languages.Auto;
        string detectNote = "未检测";

        if (Config.Options.AutoDetect && !string.IsNullOrWhiteSpace(typedText))
        {
            var detected = LangDetect.Detect(typedText);
            sourceCode = detected.Code;
            detectNote = $"{Languages.DisplayName(detected.Code)}（{detected.Reason}）";

            if (Config.Options.Bidirectional)
            {
                var flipped = LangDetect.BidirectionalTarget(detected.Code, targetCode);
                if (flipped is not null && flipped != targetCode)
                {
                    targetCode = flipped;
                    Config.TargetLanguage = flipped;
                    SaveConfig();
                    UpdateTargetPill();
                    detectNote += $" → 双向切换为 {Languages.DisplayName(flipped)}";
                }
            }
        }

        var targetInfo = Languages.Find(targetCode) ?? Languages.Find(Languages.ZhCN)!;
        string systemPrompt = Config.Options.BuildSystemPrompt(targetInfo.Code, targetInfo.PromptName);

        ChatRequest BuildRequest(string userText, bool withImage, string? extraJson) => new()
        {
            Profile = provider,
            Model = model,
            SystemPrompt = systemPrompt,
            UserText = userText,
            Stream = Config.Options.Stream,
            Temperature = Config.Options.UseTemperature ? Config.Options.Temperature : null,
            TopP = Config.Options.UseTopP ? Config.Options.TopP : null,
            TimeoutSeconds = Math.Clamp(Config.Options.TimeoutSeconds, 5, 600),
            Image = withImage ? image : null,
            ExtraJson = extraJson,
        };

        // 推理档位 → 一串候选写法（最后一个一定是「什么参数都不带」）。服务端不认某个写法就降一档重试，
        // 所以「关掉推理」不会因为各家用词不一样而把翻译搞挂；试成功的写法会被记住，下次不再撞。
        var plan = ReasoningPlan(provider, model);
        string planKey = ReasoningKey(provider, model);

        async Task<RunResult> RunPlannedAsync(string text, bool withImage)
        {
            RunResult last = default!;
            for (int i = 0; i < plan.Count; i++)
            {
                last = await RunRequestAsync(BuildRequest(text, withImage, plan[i]));
                if (last.Error is null)
                {
                    _reasoningAccepted[planKey] = plan[i];
                    return last;
                }

                // 只有「服务端不认识这组参数」才值得换个写法；鉴权、限流、网络问题换写法没用，直接报错
                bool rejected = last.ErrorStatus is 400 or 415 or 422;
                if (!rejected || i + 1 >= plan.Count || !string.IsNullOrWhiteSpace(last.Result)) return last;

                SetStatus(i == 0 ? "服务端不接受这组推理参数，已自动换一种写法重试…" : "再降一档推理参数重试…", "warn");
            }
            return last;
        }

        // 历史里的原文：优先用户自己写的文字，其次 OCR 出来的文字，最后才是「[图片] 文件名」
        string historySource = typedText.Trim();
        string userText = vision ? BuildImageInstruction(targetInfo.Name, typedText) : typedText;

        bool usedOcr = false;
        bool imageRejected = false;

        // 模型不能看图：先用系统 OCR 把图片里的文字取出来放进左栏，再当普通文本翻译
        if (image is not null && !vision)
        {
            var outcome = await RunOcrPhaseAsync(image);
            if (!outcome.Ok)
            {
                ShowOcrFailure(outcome);
                return;
            }

            FillInputWithOcr(outcome.Text);
            usedOcr = true;
            SetStatus($"系统 OCR 识别 {outcome.Text.Length} 字 · 用时 {outcome.ElapsedMs} ms", "ok");
            userText = _input.Text;
            historySource = userText;
        }

        var run = await RunPlannedAsync(userText, vision);

        // 判定「支持图片」但接口回了 400/415/422（典型是「不支持 image 内容」）→ 改走 OCR + 纯文本重发一次。
        // 其它错误（401 / 404 / 5xx / 网络）保持原有报错行为，不重试。
        if (vision && image is not null && run.Error is not null && (run.ErrorStatus is 400 or 415 or 422))
        {
            var outcome = await RunOcrPhaseAsync(image);
            if (outcome.Ok)
            {
                FillInputWithOcr(outcome.Text);
                usedOcr = true;
                imageRejected = true;
                SetStatus("该模型没有接受图片，已改用系统 OCR + 文本翻译…", "warn");
                userText = _input.Text;
                historySource = userText;
                run = await RunPlannedAsync(userText, withImage: false);
            }
            else
            {
                // OCR 也没成：保留接口错误，同时把 OCR 失败原因写出来（不静默）
                var ocrError = string.IsNullOrWhiteSpace(outcome.Error) ? "未知原因" : outcome.Error;
                ShowOcrFailure(outcome);
                SetStatus($"该模型没有接受图片，系统 OCR 也失败了：{ocrError}", "error");
                SetMeta($"{model} · {run.LatencyMs} ms");
                return;
            }
        }

        var outputText = run.OutputText;
        var latency = run.LatencyMs;

        if (run.Error is not null)
        {
            if (run.Error == "已停止") Health.Cancelled();
            else Health.FinishFailure(run.Error, run.ErrorStatus);

            if (string.IsNullOrWhiteSpace(outputText))
            {
                _outputHint.Text = "⚠ " + run.Error;
                _outputHint.Foreground = Theme.Danger;
                _outputHint.Visibility = Visibility.Visible;
            }
            SetStatus(run.Error, "error");
            SetMeta($"{model} · {latency} ms");
            return;
        }

        if (string.IsNullOrWhiteSpace(outputText) && !string.IsNullOrWhiteSpace(run.Result))
        {
            _output.Text = run.Result;
            outputText = run.Result;
        }

        Health.FinishSuccess(latency, run.FirstTokenMs, Health.StallEpisodes, outputText.Length);

        UpdatePlaceholders();

        string suffix = imageRejected
            ? " · 该模型没有接受图片，已改用系统 OCR + 文本翻译"
            : usedOcr ? " · 系统 OCR + 文本翻译"
            : vision ? " · 图片已发送给模型"
            : "";
        string markdownHint = !Config.Options.MarkdownPreview && MarkdownView.LooksLikeMarkdown(outputText)
            ? " · 译文像 Markdown，点右上角 M↓ 可预览"
            : "";
        SetStatus($"完成 · {latency} ms{suffix}{markdownHint}", "ok");

        string inputSize = vision && string.IsNullOrWhiteSpace(typedText) ? "图片 1 张" : $"{historySource.Length} 字";
        SetMeta($"{Languages.DisplayName(sourceCode)} → {targetInfo.Name} · {inputSize} → {outputText.Length} 字 · {latency} ms");

        if (Config.Options.AutoCopy && !string.IsNullOrWhiteSpace(outputText)) CopyOutput();

        if (Config.Options.KeepHistory && !string.IsNullOrWhiteSpace(outputText))
        {
            // 只有图片、没有文字时，用「[图片] 文件名」当原文，避免历史里出现空条目
            var sourceForHistory = historySource;
            if (string.IsNullOrWhiteSpace(sourceForHistory) && image is not null)
                sourceForHistory = "[图片] " + (string.IsNullOrWhiteSpace(image.FileName) ? "剪贴板图片" : image.FileName);
            if (string.IsNullOrWhiteSpace(sourceForHistory)) sourceForHistory = typedText;

            History.Add(new HistoryItem
            {
                SourceLang = sourceCode,
                TargetLang = targetInfo.Code,
                SourceText = sourceForHistory,
                TranslatedText = outputText,
                Model = model,
                At = DateTime.Now,
                LatencyMs = (int)latency,
            });
        }

        _ = detectNote;
    }

    // ---------------------------------------------------------------- 按原图排版（图片）

    /// <summary>
    /// 「按原图排版」的图片翻译：系统 OCR 取词框 → 合并成段 → 一次批量翻译 →
    /// 擦掉原文、把译文写回原来的位置 → 弹出预览（可保存 PNG / 复制图片）。
    /// <para>整条链路不把图片发给模型，所以纯文本模型也能用，而且省 token；
    /// 右侧输出区仍然给出逐块译文文本，方便复制。</para>
    /// </summary>
    private async Task TranslateImageLayoutAsync(ProviderProfile provider, string model, ImagePayload image)
    {
        var targetInfo = Languages.Find(Config.TargetLanguage) ?? Languages.Find(Languages.ZhCN)!;

        _running = true;
        var cts = new CancellationTokenSource();
        _cts = cts;
        SetRunningUi(true);

        var total = Stopwatch.StartNew();
        _layoutImage = null;
        _layoutPng = null;

        try
        {
            SetStatus("正在识别图片里的文字…", "muted");
            SetMeta("排版翻译 · 识别中");

            var ocrInput = image.ForOcr();
            var ocr = await SystemOcr.RecognizeAsync(ocrInput.Bytes, ocrInput.Extension, cts.Token).ConfigureAwait(true);
            if (!ocr.Ok)
            {
                ShowOcrFailure(ocr);
                return;
            }

            var blocks = ImageLayout.BuildBlocks(ocr.Words ?? Array.Empty<OcrWordBox>());
            if (blocks.Count == 0)
            {
                SetStatus("没有找到可翻译的文字（图片可能是纯图形或照片）", "warn");
                SetMeta("排版翻译 · 无文字");
                return;
            }

            SetStatus($"识别到 {blocks.Count} 块文字，正在翻译…", "muted");

            // 擦除外挂和翻译并行跑：一个是本地 CPU 推理，一个是网络请求，互不抢资源。
            // 插件没装（或模型缺失）时 IsAvailable 为 false，这里直接跳过，后面回退到「模糊 + 底板」。
            var eraseRects = blocks.Select(b => (b.X, b.Y, b.W, b.H)).ToList();
            var eraseTask = InpaintBridge.IsAvailable
                ? InpaintBridge.TryEraseAsync(ocrInput.Bytes, eraseRects, cts.Token)
                : Task.FromResult<EraseResult?>(null);

            var translation = await LayoutTranslator.TranslateAsync(
                blocks, provider, model, Config.Options, targetInfo.Code, targetInfo.PromptName, cts.Token).ConfigureAwait(true);

            if (translation.Map.Count == 0)
            {
                SetStatus("翻译没有返回结果" + (translation.Note.Length > 0 ? "：" + translation.Note : ""), "error");
                return;
            }

            SetStatus("正在擦除原文并回填译文…", "muted");

            var erased = await eraseTask.ConfigureAwait(true);
            var canvas = ImageLayout.Decode(ocrInput.Bytes);
            BitmapSource? erasedBitmap = null;
            if (erased is not null)
            {
                try { erasedBitmap = ImageLayout.Decode(erased.Png); }
                catch { erasedBitmap = null; }
            }

            var outcome = ImageLayout.Render(canvas, blocks, translation.Map, erasedBitmap);
            total.Stop();

            _layoutImage = outcome.Image;
            _layoutPng = outcome.Png;

            var text = BuildLayoutText(blocks, translation.Map);
            _output.Text = text;
            UpdatePlaceholders();
            UpdateImageChip();

            string suffix = translation.Missing > 0 ? $" · {translation.Missing} 块保留原文" : "";
            if (erasedBitmap is not null) suffix += $" · 已用本地模型擦除原文（{erased!.Patches} 块）";
            else if (outcome.Photoish) suffix += " · 背景较复杂，擦除可能留痕";
            SetStatus($"排版完成 · {outcome.Painted}/{blocks.Count} 块 · {total.ElapsedMilliseconds} ms" + suffix, "ok");
            SetMeta($"排版 · {outcome.Width}×{outcome.Height} · OCR {ocr.ElapsedMs} ms · 翻译 {translation.ElapsedMs} ms"
                + (erasedBitmap is not null ? $" · 擦除 {erased!.ElapsedMs} ms" : ""));

            if (translation.Note.Length > 0) SetStatus(translation.Note, "warn");

            if (Config.Options.KeepHistory && text.Length > 0)
            {
                History.Add(new HistoryItem
                {
                    SourceLang = Languages.Auto,
                    TargetLang = targetInfo.Code,
                    SourceText = string.IsNullOrWhiteSpace(ocr.Text)
                        ? "[图片] " + (string.IsNullOrWhiteSpace(image.FileName) ? "剪贴板图片" : image.FileName)
                        : ocr.Text,
                    TranslatedText = text,
                    Model = model,
                    At = DateTime.Now,
                    LatencyMs = (int)total.ElapsedMilliseconds,
                });
            }

            if (Config.Options.AutoCopy && text.Length > 0) CopyOutput();

            ShowLayoutPreview();
        }
        catch (OperationCanceledException)
        {
            SetStatus("已停止", "muted");
        }
        catch (Exception ex)
        {
            SetStatus("排版翻译失败：" + ex.Message, "error");
        }
        finally
        {
            _running = false;
            _cts = null;
            SetRunningUi(false);
            UpdateTranslateEnabled();
            UpdateImageChip();
            ScheduleTrayTrim();
        }
    }

    /// <summary>把逐块译文拼成右侧输出区的文本（块之间空一行，方便直接复制）。</summary>
    private static string BuildLayoutText(IReadOnlyList<LayoutBlock> blocks, IReadOnlyDictionary<int, string> map)
    {
        var parts = new List<string>(blocks.Count);
        for (int i = 0; i < blocks.Count; i++)
            if (map.TryGetValue(i, out var translated) && !string.IsNullOrWhiteSpace(translated))
                parts.Add(translated.Trim());
        return string.Join("\n\n", parts);
    }

    /// <summary>弹出排版结果预览：大图按窗口缩放显示，底部可以保存 / 复制 / 关闭。</summary>
    private void ShowLayoutPreview()
    {
        if (_layoutImage is null)
        {
            SetStatus("还没有排版结果", "muted");
            return;
        }

        double maxWidth = Math.Max(320, ActualWidth - 160);
        double maxHeight = Math.Max(240, ActualHeight - 220);

        var image = new Image
        {
            Source = _layoutImage,
            Stretch = Stretch.Uniform,
            MaxWidth = maxWidth,
            MaxHeight = maxHeight,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };

        var body = new Border { Padding = new Thickness(14), Child = image };

        var header = new Border
        {
            BorderBrush = Theme.Line,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(14, 10, 14, 10),
            Child = Typo.Label($"排版结果 · {_layoutImage.PixelWidth}×{_layoutImage.PixelHeight}", 12, Theme.TextMuted),
        };

        var footer = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(14, 8, 14, 12),
        };
        footer.Children.Add(PreviewButton("保存 PNG", SaveLayoutImage, primary: true));
        footer.Children.Add(PreviewButton("复制图片", CopyLayoutImage));
        footer.Children.Add(PreviewButton("关闭", CloseOverlay));

        double cardWidth = Math.Min(Math.Max(520, _layoutImage.PixelWidth + 44), Math.Max(520, ActualWidth - 80));
        ShowOverlay(body, cardWidth, OverlayAnchor.Center, 92, header, footer);
    }

    private HoverButton PreviewButton(string text, Action onClick, bool primary = false)
    {
        var label = Typo.Label(text, 12.5, primary ? Brushes.White : Theme.TextPrimary, FontWeights.SemiBold, wrap: false);
        var button = new HoverButton(label, 8)
        {
            Padding = new Thickness(14, 7, 14, 7),
            Margin = new Thickness(8, 0, 0, 0),
        };
        button.SetColors(
            primary ? Theme.Accent : Theme.FieldBg,
            primary ? Theme.AccentDark : Theme.Hover,
            primary ? Theme.AccentDark : Theme.Pressed);
        if (!primary) button.SetOutline(Theme.Line);
        button.Clicked += (_, _) => onClick();
        return button;
    }

    private void SaveLayoutImage()
    {
        if (_layoutPng is null)
        {
            SetStatus("还没有排版结果", "muted");
            return;
        }

        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "保存排版结果",
            Filter = "PNG 图片 (*.png)|*.png",
            DefaultExt = ".png",
            AddExtension = true,
            FileName = SuggestedLayoutFileName(),
        };
        if (dialog.ShowDialog(this) != true) return;

        try
        {
            File.WriteAllBytes(dialog.FileName, _layoutPng);
            SetStatus("已保存 " + Path.GetFileName(dialog.FileName), "ok");
        }
        catch (Exception ex)
        {
            SetStatus("保存失败：" + ex.Message, "error");
        }
    }

    private string SuggestedLayoutFileName()
    {
        var name = string.IsNullOrWhiteSpace(_image?.FileName)
            ? "排版译文"
            : Path.GetFileNameWithoutExtension(_image.FileName) + "-译文";
        return name + ".png";
    }

    private void CopyLayoutImage()
    {
        if (_layoutImage is null) return;

        for (int attempt = 0; attempt < 3; attempt++)
        {
            try
            {
                Clipboard.SetImage(_layoutImage);
                SetStatus("排版结果已复制为图片", "ok");
                return;
            }
            catch
            {
                System.Threading.Thread.Sleep(40);
            }
        }
        SetStatus("复制图片失败（剪贴板被占用）", "error");
    }

    /// <summary>这次请求要依次尝试的推理参数（按降级顺序，最后一个一定是 null = 什么都不加）。</summary>
    private IReadOnlyList<string?> ReasoningPlan(ProviderProfile provider, string model)
    {
        if (_reasoningAccepted.TryGetValue(ReasoningKey(provider, model), out var learned))
            return learned is null ? new List<string?> { null } : new List<string?> { learned, null };

        return ReasoningControl.Plan(
            Config.Options.ReasoningLevel, model, provider.BaseUrl, Config.Options.ReasoningExtraJson);
    }

    /// <summary>「已经试出来的写法」按服务 + 模型 + 档位 + 额外参数缓存，改任何一项都重新探。</summary>
    private string ReasoningKey(ProviderProfile provider, string model)
        => $"{provider.Id}|{model}|{(int)Config.Options.ReasoningLevel}|{Config.Options.ReasoningExtraJson}";

    /// <summary>发一次请求并把流式结果刷到输出区，期间维护状态灯采样。返回结果，不向调用方抛异常。</summary>
    private async Task<RunResult> RunRequestAsync(ChatRequest request)
    {
        var cts = new CancellationTokenSource();
        _cts = cts;
        _running = true;
        _pending.Clear();
        _output.Clear();
        UpdatePlaceholders();
        SetRunningUi(true);
        _flushTimer.Start();
        SetStatus(Config.Options.Stream ? "正在生成…" : "正在请求…", "muted");
        _outputHint.Text = "正在生成…";
        _outputHint.Foreground = Theme.TextMuted;
        _outputHint.Visibility = Visibility.Visible;

        // 状态灯：开始采样首字延迟与流式停顿
        Health.Begin(request.Profile.Name, request.Model, LocalEndpoint.IsLocal(request.Profile.BaseUrl));
        _requestStartTicks = Stopwatch.GetTimestamp();
        _firstChunkTicks = 0;
        _lastChunkTicks = 0;
        _requestStreams = request.Stream;
        _healthTimer.Start();

        var sw = Stopwatch.StartNew();
        string result = "";
        string? error = null;
        int errorStatus = 0;

        try
        {
            result = await LlmClient.RunAsync(request, chunk =>
            {
                long now = Stopwatch.GetTimestamp();
                lock (_pendingLock)
                {
                    _pending.Append(chunk);
                    if (_firstChunkTicks == 0) _firstChunkTicks = now;
                    _lastChunkTicks = now;
                }
                return Task.CompletedTask;
            }, cts.Token);
        }
        catch (OperationCanceledException)
        {
            error = "已停止";
        }
        catch (LlmException ex)
        {
            error = ex.Message;
            errorStatus = ex.StatusCode;
        }
        catch (Exception ex)
        {
            error = "请求失败：" + ex.Message;
        }

        sw.Stop();
        _flushTimer.Stop();
        _healthTimer.Stop();
        FlushPending();

        _running = false;
        _cts = null;
        SetRunningUi(false);
        ScheduleTrayTrim();

        long firstTokenMs = _firstChunkTicks > 0 ? TicksToMs(_firstChunkTicks - _requestStartTicks) : 0;
        return new RunResult(result, error, errorStatus, sw.ElapsedMilliseconds, firstTokenMs, _output.Text);
    }

    private void SetRunningUi(bool running)
    {
        _translateIconHost.Child = Icons.Create(running ? IconKind.Stop : IconKind.Translate, 16, Brushes.White, 1.8);
        _translatePill.Text.Text = running ? "停止" : "翻译";
        _stopOutputButton.SetEnabled(running);

        if (!running)
        {
            _translatePill.Button.SetColors(Theme.Accent, Theme.AccentDark, Theme.AccentDark);
            UpdateTranslateEnabled();
            UpdatePlaceholders();
        }
    }

    private void FlushPending()
    {
        string text;
        lock (_pendingLock)
        {
            if (_pending.Length == 0) return;
            text = _pending.ToString();
            _pending.Clear();
        }

        if (text.Length == 0) return;
        _output.AppendText(text);
        _output.ScrollToEnd();
        if (_outputHint.Visibility == Visibility.Visible) _outputHint.Visibility = Visibility.Collapsed;
    }

    // ---------------------------------------------------------------- 健康状态

    private static long TicksToMs(long ticks) => (long)(ticks * 1000.0 / Stopwatch.Frequency);

    /// <summary>
    /// 请求过程中每 400 ms 采一次样：等首字太久、流式输出停顿太久 → 黄灯；恢复出字 → 回到绿灯。
    /// 本机 / 局域网模型用更宽松的一套阈值（首字 15 秒、停顿 8 秒），而且首字超时直接判红，不给黄灯。
    /// 只读本地计时，不产生额外网络请求。
    /// </summary>
    private void OnHealthTick(object? sender, EventArgs e)
    {
        if (!_running || _requestStartTicks == 0) return;

        long now = Stopwatch.GetTimestamp();
        long first = _firstChunkTicks;

        if (first == 0)
        {
            long waited = TicksToMs(now - _requestStartTicks);
            if (!_requestStreams)
            {
                if (waited > Health.ResponseLimitMs) Health.ResponseTimeout(waited);
                else Health.Waiting(waited, streaming: false);
            }
            else if (waited > Health.FirstTokenLimitMs)
            {
                Health.FirstTokenTimeout(waited);
            }
            else
            {
                Health.Waiting(waited, streaming: true);
            }
            return;
        }

        long idle = TicksToMs(now - _lastChunkTicks);
        if (idle > Health.StallLimitMs) Health.Stall(idle);
        else Health.Recovered(TicksToMs(first - _requestStartTicks));
    }

    /// <summary>「模型状态」面板里的「立即检测」：给当前服务和模型发一个最小请求。</summary>
    public async Task<(bool Ok, string Detail, int LatencyMs)> ProbeModelAsync()
    {
        var provider = Config.ActiveProvider();
        var model = Config.ActiveModel;
        if (provider is null || string.IsNullOrWhiteSpace(model) || !Config.HasUsableModel())
        {
            Health.MarkUnconfigured();
            return (false, "还没有配置可用的模型", 0);
        }

        Health.Begin(provider.Name, model, LocalEndpoint.IsLocal(provider.BaseUrl));
        SetStatus($"正在检测 {model}…", "muted");

        var (ok, detail, latencyMs) = await LlmClient.TestConnectionAsync(provider, model, CancellationToken.None);
        Health.ProbeResult(ok, latencyMs, detail);

        SetStatus(ok ? $"模型可用 · {latencyMs} ms" : "检测失败：" + detail, ok ? "ok" : "error");
        return (ok, detail, latencyMs);
    }

    /// <summary>设置页「测试连接」的结果：如果测的正是当前模型，顺带刷新顶部状态灯。</summary>
    public void ReportManualProbe(string providerId, string model, bool ok, string detail, int latencyMs)
    {
        var provider = Config.ActiveProvider();
        if (provider is null || provider.Id != providerId) return;
        if (!string.Equals(Config.ActiveModel, model, StringComparison.Ordinal)) return;
        Health.ProbeResult(ok, latencyMs, detail);
    }

    // ---------------------------------------------------------------- 历史回填

    public void LoadIntoPanes(HistoryItem item)
    {
        ClearImage(silent: true);   // 载入历史时不再沿用之前贴的图片，避免下次翻译意外带上它
        _input.Text = item.SourceText;
        _output.Text = item.TranslatedText;
        if (Languages.Find(item.TargetLang) is not null)
        {
            Config.TargetLanguage = item.TargetLang;
            SaveConfig();
            UpdateTargetPill();
        }
        UpdateCharCount();
        UpdatePlaceholders();
        UpdateTranslateEnabled();
        SetStatus("已载入历史条目", "ok");
    }

    public void ApplyTargetLanguage(string code)
    {
        Config.TargetLanguage = code;
        SaveConfig();
        UpdateTargetPill();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var handle = new WindowInteropHelper(this).Handle;
        HwndSource.FromHwnd(handle)?.AddHook(WindowProc);

        // 让 DWM 给这个无边框窗口补一层系统投影：白底窗口叠在别的白底软件上时才看得清边界。
        // 失败（远程桌面 / 关掉 DWM 的环境）也不影响使用，内容外面还有 1px 描边兜底。
        TryEnableDwmShadow(handle);

        // WindowChrome 处理完非客户区后可能覆盖掉上面那次，等窗口真正显示出来再补一次
        ContentRendered += (_, _) => TryEnableDwmShadow(new WindowInteropHelper(this).Handle);
    }

    private static void TryEnableDwmShadow(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return;

        try
        {
            var margins = new MARGINS { cxLeftWidth = 1, cxRightWidth = 1, cyTopHeight = 1, cyBottomHeight = 1 };
            DwmExtendFrameIntoClientArea(hwnd, ref margins);

            // 无边框窗口默认关掉非客户区渲染（= 没有投影），这里显式打开
            int policy = DWMNCRP_ENABLED;
            DwmSetWindowAttribute(hwnd, DWMWA_NCRENDERING_POLICY, ref policy, sizeof(int));
        }
        catch
        {
            // 没有 DWM 就只靠描边
        }
    }

    private const int DWMWA_NCRENDERING_POLICY = 2;
    private const int DWMNCRP_ENABLED = 2;

    private IntPtr WindowProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int WM_GETMINMAXINFO = 0x0024;
        if (msg == WM_GETMINMAXINFO)
        {
            WmGetMinMaxInfo(hwnd, lParam);
            handled = true;
        }
        return IntPtr.Zero;
    }

    private static void WmGetMinMaxInfo(IntPtr hwnd, IntPtr lParam)
    {
        var mmi = Marshal.PtrToStructure<MINMAXINFO>(lParam);
        IntPtr monitor = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);

        if (monitor != IntPtr.Zero)
        {
            var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
            if (GetMonitorInfo(monitor, ref info))
            {
                RECT work = info.rcWork;
                RECT monitorArea = info.rcMonitor;
                mmi.maxPosition.x = work.left - monitorArea.left;
                mmi.maxPosition.y = work.top - monitorArea.top;
                mmi.maxSize.x = work.right - work.left;
                mmi.maxSize.y = work.bottom - work.top;
                mmi.minTrackSize.x = 980;
                mmi.minTrackSize.y = 560;
            }
        }

        Marshal.StructureToPtr(mmi, lParam, true);
    }

    private const int MONITOR_DEFAULTTONEAREST = 0x00000002;

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int x, y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int left, top, right, bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MINMAXINFO
    {
        public POINT reservedSize;
        public POINT maxSize;
        public POINT maxPosition;
        public POINT minTrackSize;
        public POINT maxTrackSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    /// <summary>DwmExtendFrameIntoClientArea 的参数：四边的玻璃边框宽度。</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct MARGINS
    {
        public int cxLeftWidth;
        public int cxRightWidth;
        public int cyTopHeight;
        public int cyBottomHeight;
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd, ref MARGINS margins);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    [DllImport("psapi.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EmptyWorkingSet(IntPtr process);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr handle, int flags);

    [DllImport("user32.dll")]
    private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);
}
