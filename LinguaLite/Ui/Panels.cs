using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using LinguaLite.Core;

namespace LinguaLite.Ui;

/// <summary>模型选择、翻译设置、翻译历史三块面板。</summary>
public static class Panels
{
    // ------------------------------------------------------------------ 小构件

    private sealed class Field
    {
        public Grid Root = null!;
        public TextBox Box = null!;
    }

    private static Field TextField(
        string value,
        string? placeholder = null,
        double fontSize = 13.5,
        bool password = false,
        Action<string>? onChanged = null,
        double width = double.NaN,
        bool multiline = false,
        double minHeight = 0)
    {
        var grid = new Grid { Width = width };
        var box = new TextBox
        {
            Text = value,
            FontSize = fontSize,
            FontFamily = multiline ? Theme.TextFont : Theme.UiFont,
            Foreground = Theme.TextPrimary,
            Background = Theme.FieldBg,
            BorderBrush = Theme.Line,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(10, 7, 10, 7),
            VerticalContentAlignment = multiline ? VerticalAlignment.Top : VerticalAlignment.Center,
            CaretBrush = Theme.TextPrimary,
            AcceptsReturn = multiline,
            TextWrapping = multiline ? TextWrapping.Wrap : TextWrapping.NoWrap,
            VerticalScrollBarVisibility = multiline ? ScrollBarVisibility.Auto : ScrollBarVisibility.Hidden,
        };
        if (multiline && minHeight > 0) box.MinHeight = minHeight;
        box.Focusable = true;
        grid.Children.Add(box);

        if (placeholder is not null)
        {
            var hint = Typo.Label(placeholder, fontSize, Theme.TextMuted);
            hint.Margin = new Thickness(12, multiline ? 9 : 0, 12, 0);
            hint.IsHitTestVisible = false;
            hint.VerticalAlignment = multiline ? VerticalAlignment.Top : VerticalAlignment.Center;
            hint.HorizontalAlignment = HorizontalAlignment.Left;
            hint.Visibility = string.IsNullOrEmpty(value) ? Visibility.Visible : Visibility.Collapsed;
            grid.Children.Add(hint);
            box.TextChanged += (_, _) => hint.Visibility = string.IsNullOrEmpty(box.Text) ? Visibility.Visible : Visibility.Collapsed;
        }

        if (onChanged is not null) box.TextChanged += (_, _) => onChanged(box.Text);

        return new Field { Root = grid, Box = box };
    }

    private static HoverButton IconBtn(
        IconKind kind, string tip, Action onClick,
        double size = 30, double iconSize = 16, Brush? stroke = null, Brush? hover = null, double margin = 4)
    {
        var button = new HoverButton(Icons.Create(kind, iconSize, stroke ?? Theme.TextSecondary, 1.8), 7)
        {
            Width = size,
            Height = size,
            Margin = new Thickness(margin, 0, 0, 0),
            ToolTip = tip,
        };
        button.SetColors(Theme.WindowBg, hover ?? Theme.Hover, Theme.Pressed);
        button.Clicked += (_, _) => onClick();
        return button;
    }

    private static HoverButton TextBtn(string text, Action onClick, bool primary = false, Brush? foreground = null, double width = double.NaN)
    {
        var label = Typo.Label(text, 13, primary ? Brushes.White : foreground ?? Theme.TextSecondary,
            primary ? FontWeights.SemiBold : FontWeights.Normal, wrap: false);
        var button = new HoverButton(label, 8)
        {
            MinWidth = 78,
            Width = width,
            Padding = new Thickness(14, 8, 14, 8),
        };
        button.SetColors(primary ? Theme.Accent : Theme.FieldBg, primary ? Theme.AccentDark : Theme.Hover, primary ? Theme.AccentDark : Theme.Pressed);
        if (!primary) button.SetOutline(Theme.Line);
        button.Clicked += (_, _) => onClick();
        return button;
    }

    private static Border Rule(double margin = 14) => new()
    {
        Height = 1,
        Background = Theme.LineSoft,
        Margin = new Thickness(0, margin, 0, margin),
    };

    private static FrameworkElement SectionTitle(string text, string? note = null)
    {
        var stack = new StackPanel { Orientation = Orientation.Vertical };

        var block = Typo.Label(text, 12.5, Theme.TextSecondary, FontWeights.SemiBold, wrap: false);
        stack.Children.Add(block);

        if (note is not null)
        {
            var hint = Typo.Muted(note, 11.5);
            hint.Margin = new Thickness(0, 3, 0, 0);
            stack.Children.Add(hint);
        }

        stack.Margin = new Thickness(0, 8, 0, 8);
        return stack;
    }

    private static FrameworkElement Header(string title, MainWindow host, FrameworkElement? trailing = null)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var titleBlock = Typo.Label(title, 15.5, Theme.TextPrimary, FontWeights.SemiBold, wrap: false);
        titleBlock.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(titleBlock, 0);
        grid.Children.Add(titleBlock);

        var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
        if (trailing is not null) right.Children.Add(trailing);
        right.Children.Add(IconBtn(IconKind.Close, "关闭 (Esc)", host.CloseOverlay));
        Grid.SetColumn(right, 1);
        grid.Children.Add(right);

        return grid;
    }

    private static FrameworkElement ControlRow(string title, string? subtitle, FrameworkElement control)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var left = new StackPanel { Orientation = Orientation.Vertical, VerticalAlignment = VerticalAlignment.Center };
        left.Children.Add(Typo.Label(title, 13.5, Theme.TextPrimary, wrap: false));
        if (subtitle is not null)
        {
            var hint = Typo.Muted(subtitle, 11.5);
            hint.Margin = new Thickness(0, 3, 0, 0);
            left.Children.Add(hint);
        }
        Grid.SetColumn(left, 0);
        grid.Children.Add(left);

        if (control is FrameworkElement controlElement) controlElement.Margin = new Thickness(12, 0, 0, 0);
        control.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(control, 1);
        grid.Children.Add(control);

        return new Border
        {
            Child = grid,
            CornerRadius = new CornerRadius(10),
            Background = Theme.FieldBg,
            Padding = new Thickness(12, 10, 12, 10),
        };
    }

    private static ToggleSwitch Switch(bool initial, Action<bool> onChange)
    {
        var toggle = new ToggleSwitch(initial, 42, 23);
        toggle.Changed += (_, on) => onChange(on);
        return toggle;
    }

    private static FrameworkElement ToggleRow(string title, string? subtitle, bool initial, Action<bool> onChange) =>
        ControlRow(title, subtitle, Switch(initial, onChange));

    private static string Truncate(string text, int max)
    {
        text = text.Replace("\r\n", "\n");
        if (text.Length <= max) return text;
        return text[..max] + "…";
    }

    private static FlagIcon FlagOf(string? code, double size = 13)
    {
        var info = Languages.Find(code) ?? Languages.Find(Languages.ZhCN)!;
        return new FlagIcon(info.Flag, size);
    }

    /// <summary>
    /// 模型行右侧的「图片 ✓ / ✗ / ?」小标签：显示当前模型能不能看图，
    /// 点一下在 自动 → 支持 → 不支持 → 自动 之间循环，改完立刻生效（不用点保存）。
    /// </summary>
    private static HoverButton VisionChip(MainWindow host, ProviderProfile profile, string model, Action rerender, Action? onHandled = null)
    {
        var support = ModelCapabilities.Vision(host.Config, profile, model);
        var isManual = ModelCapabilities.GetOverride(profile, model) != VisionSupport.Unknown;

        // 「·自动」后缀很重要：自动判断的结果和手动设成「支持」看起来一样，
        // 不加后缀的话点第一下会“什么都没变”，用户会以为点坏了。
        var (text, foreground, background) = support switch
        {
            VisionSupport.Yes => ("图片 ✓" + (isManual ? "" : "·自动"), Theme.AccentText, Theme.AccentSoft),
            VisionSupport.No => ("图片 ✗" + (isManual ? "" : "·自动"), Theme.TextMuted, Theme.FieldBg),
            _ => ("图片 ?", Theme.TextMuted, Theme.FieldBg),
        };

        var chip = new HoverButton(Typo.Label(text, 11, foreground, FontWeights.Normal, wrap: false), 6)
        {
            Padding = new Thickness(7, 3, 7, 3),
            Margin = new Thickness(0, 0, 6, 0),
            VerticalAlignment = VerticalAlignment.Center,
            ToolTip = ModelCapabilities.DescribeVision(host.Config, profile, model)
                      + "\n点击切换：自动 → 支持 → 不支持 → 自动",
        };
        chip.SetColors(background, Theme.Hover, Theme.Pressed);

        chip.Clicked += (_, _) =>
        {
            onHandled?.Invoke();   // 告诉外层整行：这一下点击已经被标签消化了，别再当成「切换启用」
            var next = ModelCapabilities.GetOverride(profile, model) switch
            {
                VisionSupport.Unknown => VisionSupport.Yes,
                VisionSupport.Yes => VisionSupport.No,
                _ => VisionSupport.Unknown,
            };
            ModelCapabilities.SetOverride(profile, model, next);

            // 设置面板编辑的是配置副本：同步到正在生效的那份，主界面马上就能用上新设置
            var live = host.Config.Providers.FirstOrDefault(p => p.Id == profile.Id);
            if (live is not null && !ReferenceEquals(live, profile))
            {
                ModelCapabilities.SetOverride(live, model, next);
                host.SaveConfig();
            }

            host.RefreshFromConfig();
            rerender();
        };

        return chip;
    }

    /// <summary>把面板副本上刚探测到的图片能力写回正在生效的配置（主界面才能立刻知道能不能直接看图）。</summary>
    private static void SyncVisionCache(MainWindow host, ProviderProfile edited)
    {
        var live = host.Config.Providers.FirstOrDefault(p => p.Id == edited.Id);
        if (live is null || ReferenceEquals(live, edited)) return;

        live.VisionModels = new List<string>(edited.VisionModels);
        live.VisionCheckedAt = edited.VisionCheckedAt;
        host.SaveConfig();
    }

    // ------------------------------------------------------------------ 模型选择

    public static void ShowModelPicker(MainWindow host)
    {
        var body = new StackPanel { Orientation = Orientation.Vertical, Margin = new Thickness(12, 12, 12, 12) };
        body.Children.Add(Header("选择模型", host));

        var current = host.Config.ActiveProvider();
        var currentText = current is null
            ? "尚未配置模型服务"
            : $"当前：{current.Name} · {host.Config.ActiveModel}";
        var currentLabel = Typo.Muted(currentText, 11.5);
        currentLabel.Margin = new Thickness(0, 2, 0, 10);
        body.Children.Add(currentLabel);

        Action rebuild = null!;

        var search = TextField("", "搜索模型…", onChanged: _ => rebuild());
        body.Children.Add(search.Root);

        var listHost = new StackPanel { Orientation = Orientation.Vertical, Margin = new Thickness(0, 10, 0, 0) };
        body.Children.Add(listHost);

        body.Children.Add(new Border { Child = TextBtn("配置自定义模型", () => ShowSettings(host, "模型"), width: 356), Margin = new Thickness(0, 12, 0, 0) });

        rebuild = () =>
        {
            listHost.Children.Clear();
            string keyword = search.Box.Text.Trim();

            var all = host.Config.AllModels();
            var filtered = string.IsNullOrEmpty(keyword)
                ? all
                : all.Where(entry =>
                    entry.Model.Contains(keyword, StringComparison.OrdinalIgnoreCase) ||
                    entry.Profile.Name.Contains(keyword, StringComparison.OrdinalIgnoreCase) ||
                    entry.Profile.BaseUrl.Contains(keyword, StringComparison.OrdinalIgnoreCase)).ToList();

            if (filtered.Count == 0)
            {
                listHost.Children.Add(Typo.Muted(all.Count == 0 ? "还没有配置模型，点击下方「配置自定义模型」。" : "没有匹配的模型。", 12.5));
                return;
            }

            foreach (var group in filtered.GroupBy(entry => entry.Profile.Id))
            {
                var profile = group.First().Profile;
                bool isActiveProvider = profile.Id == host.Config.ActiveProviderId;

                var header = Typo.Label(profile.Name, 11.5, isActiveProvider ? Theme.AccentText : Theme.TextMuted, FontWeights.SemiBold, wrap: false);
                header.Margin = new Thickness(2, 8, 0, 4);
                listHost.Children.Add(header);

                foreach (var entry in group)
                {
                    bool isActive = isActiveProvider && entry.Model == host.Config.ActiveModel;

                    var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                    var label = Typo.Label(entry.Model, 13.5, isActive ? Theme.AccentText : Theme.TextPrimary,
                        isActive ? FontWeights.SemiBold : FontWeights.Normal, wrap: false);
                    label.TextTrimming = TextTrimming.CharacterEllipsis;
                    label.MaxWidth = 260;
                    row.Children.Add(label);

                    // 支持图片的模型加一个很小的「图片」徽标（能不能看图一眼就知道）
                    if (ModelCapabilities.SupportsVision(host.Config, profile, entry.Model))
                    {
                        row.Children.Add(new Border
                        {
                            CornerRadius = new CornerRadius(4),
                            Background = Theme.AccentSoft,
                            Padding = new Thickness(5, 1, 5, 1),
                            Margin = new Thickness(8, 0, 0, 0),
                            VerticalAlignment = VerticalAlignment.Center,
                            Child = Typo.Label("图片", 10.5, Theme.AccentText, FontWeights.SemiBold, wrap: false),
                            ToolTip = ModelCapabilities.DescribeVision(host.Config, profile, entry.Model),
                        });
                    }

                    if (isActive)
                        row.Children.Add(new Border
                        {
                            Child = Icons.Create(IconKind.Check, 15, Theme.Accent, 2),
                            Margin = new Thickness(8, 0, 0, 0),
                            VerticalAlignment = VerticalAlignment.Center,
                        });

                    var item = new HoverButton(row, 8) { Padding = new Thickness(10, 7, 10, 7) };
                    item.SetColors(isActive ? Theme.AccentSoft : Theme.WindowBg, Theme.Hover, Theme.Pressed);

                    string model = entry.Model, profileId = profile.Id;
                    item.Clicked += (_, _) =>
                    {
                        host.Config.ActiveProviderId = profileId;
                        host.Config.ActiveModel = model;
                        host.SaveConfig();
                        host.RefreshFromConfig();
                        host.CloseOverlay();
                        host.SetStatus($"已切换模型：{model}", "ok");
                    };

                    listHost.Children.Add(item);
                }
            }
        };

        rebuild();
        host.ShowOverlay(body, 392, OverlayAnchor.TopRight, 92);
    }

    // ------------------------------------------------------------------ 推理档位

    /// <summary>
    /// 顶栏「推理」胶囊的弹层：翻译时随手关掉思考，不用进设置面板。
    /// 改完立刻写回配置，下次翻译就按新档位发。
    /// </summary>
    public static void ShowReasoningPicker(MainWindow host)
    {
        var body = new StackPanel { Orientation = Orientation.Vertical, Margin = new Thickness(12, 12, 12, 12) };
        body.Children.Add(Header("推理 / 思考", host));

        var provider = host.Config.ActiveProvider();
        var model = host.Config.ActiveModel;

        var summary = Typo.Muted("翻译不需要推理：关掉首字更快，也少花推理 token", 11.5);
        summary.Margin = new Thickness(2, 2, 0, 4);
        body.Children.Add(summary);

        if (provider is not null && !string.IsNullOrWhiteSpace(model))
        {
            var styleLabel = Typo.Muted(
                $"当前 {model} · 写法：{ReasoningControl.StyleName(ReasoningControl.Detect(model, provider.BaseUrl))}", 11.5);
            styleLabel.Margin = new Thickness(2, 0, 0, 4);
            body.Children.Add(styleLabel);
        }

        var list = new StackPanel { Orientation = Orientation.Vertical, Margin = new Thickness(0, 8, 0, 0) };
        body.Children.Add(list);

        foreach (var level in ReasoningControl.Levels)
        {
            var current = host.Config.Options.ReasoningLevel;
            bool selected = current == level;

            var text = new StackPanel { Orientation = Orientation.Vertical, VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(Typo.Label(ReasoningControl.Label(level), 13.5,
                selected ? Theme.AccentText : Theme.TextPrimary,
                selected ? FontWeights.SemiBold : FontWeights.Normal, wrap: false));

            var hint = Typo.Muted(ReasoningControl.Hint(level), 11.5);
            hint.Margin = new Thickness(0, 2, 0, 0);
            text.Children.Add(hint);

            var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            row.Children.Add(text);

            if (selected)
                row.Children.Add(new Border
                {
                    Child = Icons.Create(IconKind.Check, 15, Theme.Accent, 2),
                    Margin = new Thickness(10, 0, 0, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                });

            var item = new HoverButton(row, 8) { Padding = new Thickness(10, 7, 10, 7), Margin = new Thickness(0, 0, 0, 4) };
            item.SetColors(selected ? Theme.AccentSoft : Theme.WindowBg, Theme.Hover, Theme.Pressed);

            var picked = level;
            item.Clicked += (_, _) =>
            {
                host.Config.Options.ReasoningLevel = picked;
                host.SaveConfig();
                host.RefreshFromConfig();
                host.CloseOverlay();
                host.SetStatus($"推理等级：{ReasoningControl.Label(picked)} · {ReasoningControl.Hint(picked)}", "ok");
            };

            list.Children.Add(item);
        }

        var note = Typo.Muted("服务端不支持时会自动退回普通请求，不会影响翻译。", 11.5);
        note.Margin = new Thickness(2, 8, 0, 0);
        body.Children.Add(note);

        host.ShowOverlay(body, 412, OverlayAnchor.TopRight, 92);
    }

    // ------------------------------------------------------------------ 翻译设置

    private static TranslateOptions CloneOptions(TranslateOptions source) => new()
    {
        AutoDetect = source.AutoDetect,
        Bidirectional = source.Bidirectional,
        Stream = source.Stream,
        AutoCopy = source.AutoCopy,
        UseTemperature = source.UseTemperature,
        Temperature = source.Temperature,
        UseTopP = source.UseTopP,
        TopP = source.TopP,
        ReasoningLevel = source.ReasoningLevel,
        ReasoningExtraJson = source.ReasoningExtraJson,
        SystemPrompt = source.SystemPrompt,
        KeepHistory = source.KeepHistory,
        TimeoutSeconds = source.TimeoutSeconds,
    };

    public static void ShowSettings(MainWindow host, string? focus = null)
    {
        var config = host.Config;
        var providers = config.Providers.Select(profile => profile.Clone()).ToList();
        if (!providers.Any(profile => profile.Id == config.ActiveProviderId))
        {
            var first = providers.FirstOrDefault();
            config.ActiveProviderId = first?.Id ?? "";
            config.ActiveModel = first?.Models.FirstOrDefault() ?? "";
        }
        string activeId = config.ActiveProviderId;
        string activeModel = config.ActiveModel;
        var options = CloneOptions(config.Options);

        // 「推理」那一行下面会自动识别当前模型该用哪种写法；它要在模型切换后跟着变，所以挂在这里
        TextBlock? styleNote = null;
        void RefreshStyleNote()
        {
            if (styleNote is null) return;

            var provider = providers.FirstOrDefault(p => p.Id == activeId);
            if (provider is null || string.IsNullOrWhiteSpace(activeModel))
            {
                styleNote.Text = "还没有选择模型。";
                return;
            }

            var style = ReasoningControl.Detect(activeModel, provider.BaseUrl);
            string text = $"自动识别的写法：{ReasoningControl.StyleName(style)}（{activeModel}）";
            if (ReasoningControl.Note(activeModel) is string warn) text += "\n" + warn;
            styleNote.Text = text;
        }

        var headerShell = new Border
        {
            BorderBrush = Theme.Line,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(18, 16, 18, 14),
            Child = Header("翻译设置", host),
        };

        var body = new StackPanel { Orientation = Orientation.Vertical, Margin = new Thickness(18, 14, 18, 14) };

        // 模型服务
        body.Children.Add(SectionTitle("模型服务", "只使用 OpenAI 兼容接口：Base URL + API Key + 模型名"));
        var providerHost = new StackPanel { Orientation = Orientation.Vertical };
        var providerCard = Layout.Card(providerHost, 12, background: Theme.WindowBg);
        providerCard.BorderBrush = Theme.LineSoft;
        providerCard.Padding = new Thickness(12);
        body.Children.Add(providerCard);

        if (focus == "模型") providerCard.BorderBrush = Theme.Accent;

        Action rebuild = null!;

        var addRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
        addRow.Children.Add(TextBtn("＋ 添加模型服务", () =>
        {
            var fresh = new ProviderProfile();
            providers.Add(fresh);
            activeId = fresh.Id;
            activeModel = "";
            rebuild();
        }));
        body.Children.Add(addRow);

        rebuild = () =>
        {
            providerHost.Children.Clear();

            if (providers.Count == 0)
            {
                providerHost.Children.Add(Typo.Muted("还没有模型服务。添加一个 OpenAI 兼容的服务即可开始翻译。", 12.5));
                RefreshStyleNote();
                return;
            }

            for (int index = 0; index < providers.Count; index++)
            {
                int captured = index;
                var profile = providers[captured];
                bool isActive = profile.Id == activeId;

                providerHost.Children.Add(BuildProviderCard(
                    host, profile, isActive,
                    () =>
                    {
                        activeId = profile.Id;
                        activeModel = profile.Models.FirstOrDefault() ?? "";
                        rebuild();
                    },
                    () =>
                    {
                        providers.RemoveAt(captured);
                        if (activeId == profile.Id)
                        {
                            var next = providers.FirstOrDefault();
                            activeId = next?.Id ?? "";
                            activeModel = next?.Models.FirstOrDefault() ?? "";
                        }
                        rebuild();
                    },
                    model =>
                    {
                        activeId = profile.Id;
                        activeModel = model;
                        rebuild();
                    }));
            }

            RefreshStyleNote();
        };
        rebuild();

        // 翻译行为
        body.Children.Add(SectionTitle("翻译行为"));
        var behaviorStack = new StackPanel { Orientation = Orientation.Vertical };
        behaviorStack.Children.Add(ToggleRow("自动检测源语言", "本地判断文字语种，不调用大模型", options.AutoDetect, v => options.AutoDetect = v));
        behaviorStack.Children.Add(ToggleRow("双向翻译", "检测到目标语言时自动反向翻译（中 ↔ 目标语言）", options.Bidirectional, v => options.Bidirectional = v));
        behaviorStack.Children.Add(ToggleRow("流式输出", "逐字显示译文，体感更快", options.Stream, v => options.Stream = v));
        behaviorStack.Children.Add(ToggleRow("自动复制译文", "完成后写入剪贴板", options.AutoCopy, v => options.AutoCopy = v));
        behaviorStack.Children.Add(ToggleRow("保留翻译历史", "本地保存，最多 400 条", options.KeepHistory, v => options.KeepHistory = v));
        foreach (UIElement child in behaviorStack.Children)
            if (child is FrameworkElement element) element.Margin = new Thickness(0, 0, 0, 6);
        body.Children.Add(behaviorStack);

        // 外观：强调色（点一下立刻生效并写盘，不用点保存、也不用重启）
        body.Children.Add(SectionTitle("外观", "强调色点一下立刻生效，并马上写进配置"));

        var swatchHost = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var accentName = Typo.Label(Theme.Current.Name, 12.5, Theme.TextSecondary, wrap: false);
        accentName.Margin = new Thickness(10, 0, 0, 0);
        accentName.VerticalAlignment = VerticalAlignment.Center;

        var appearanceControl = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        appearanceControl.Children.Add(swatchHost);
        appearanceControl.Children.Add(accentName);

        void RebuildSwatches()
        {
            swatchHost.Children.Clear();

            foreach (var palette in Theme.Palettes)
            {
                bool selected = palette.Id == Theme.Current.Id;
                var swatchBrush = new SolidColorBrush(Theme.ToColor(palette.Accent));

                var swatch = new Border
                {
                    Width = 22,
                    Height = 22,
                    CornerRadius = new CornerRadius(11),
                    Background = swatchBrush,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                };

                var ring = new Border
                {
                    Width = 30,
                    Height = 30,
                    CornerRadius = new CornerRadius(15),
                    BorderThickness = new Thickness(selected ? 2 : 1),
                    BorderBrush = selected ? swatchBrush : Theme.Line,
                    Margin = new Thickness(0, 0, 6, 0),
                    Cursor = System.Windows.Input.Cursors.Hand,
                    ToolTip = palette.Name,
                    Child = swatch,
                };

                ring.MouseLeftButtonUp += (_, args) =>
                {
                    host.ApplyAccent(palette.Id);
                    host.SaveConfig();
                    accentName.Text = Theme.Current.Name;
                    RebuildSwatches();
                    host.SetStatus($"主题色：{palette.Name}", "ok");
                    args.Handled = true;
                };

                swatchHost.Children.Add(ring);
            }
        }

        RebuildSwatches();
        var appearanceRow = ControlRow("主题色", null, appearanceControl);
        appearanceRow.Margin = new Thickness(0, 0, 0, 6);
        body.Children.Add(appearanceRow);

        // 生成参数
        body.Children.Add(SectionTitle("生成参数", "仅在模型支持时生效"));

        var temperatureBox = InputBoxes.Numeric(options.Temperature.ToString("0.##"), 84, 2.0);
        temperatureBox.LostFocus += (_, _) =>
        {
            if (double.TryParse(temperatureBox.Text, out var parsed))
            {
                options.Temperature = Math.Clamp(parsed, 0, 2);
                temperatureBox.Text = options.Temperature.ToString("0.##");
            }
        };
        var temperatureRow = ControlRow("Temperature", "0–2，越低越稳定",
            Layout.H(Switch(options.UseTemperature, v => options.UseTemperature = v), temperatureBox));
        temperatureRow.Margin = new Thickness(0, 0, 0, 6);
        body.Children.Add(temperatureRow);

        var topPBox = InputBoxes.Numeric(options.TopP.ToString("0.##"), 84, 1.0);
        topPBox.LostFocus += (_, _) =>
        {
            if (double.TryParse(topPBox.Text, out var parsed))
            {
                options.TopP = Math.Clamp(parsed, 0, 1);
                topPBox.Text = options.TopP.ToString("0.##");
            }
        };
        var topPRow = ControlRow("Top-P", "0–1",
            Layout.H(Switch(options.UseTopP, v => options.UseTopP = v), topPBox));
        topPRow.Margin = new Thickness(0, 0, 0, 6);
        body.Children.Add(topPRow);

        var timeoutBox = InputBoxes.Numeric(options.TimeoutSeconds.ToString(), 84, 600);
        var timeoutRow = ControlRow("请求超时（秒）", "5–600，默认 180", timeoutBox);
        timeoutRow.Margin = new Thickness(0, 0, 0, 6);
        body.Children.Add(timeoutRow);

        // 推理 / 思考：翻译是确定性的文本搬运，思考只会让首字更慢、token 更贵，默认一个字段都不发
        body.Children.Add(SectionTitle("推理 / 思考", "关掉推理能让首字快很多、也省推理 token（不同服务商写法不同，这里自动适配）"));

        var levelNote = Typo.Muted(ReasoningControl.Hint(options.ReasoningLevel), 11.5);
        levelNote.Margin = new Thickness(2, 6, 0, 8);

        var levelPicker = new Segmented(
            ReasoningControl.Levels.Select(ReasoningControl.Label).ToArray(),
            Math.Max(0, Array.IndexOf(ReasoningControl.Levels, options.ReasoningLevel)));
        levelPicker.Selected += (_, index) =>
        {
            int safe = Math.Clamp(index, 0, ReasoningControl.Levels.Length - 1);
            options.ReasoningLevel = ReasoningControl.Levels[safe];
            levelNote.Text = ReasoningControl.Hint(options.ReasoningLevel);
        };

        var levelRow = ControlRow("推理等级", null, levelPicker);
        levelRow.Margin = new Thickness(0, 0, 0, 0);
        body.Children.Add(levelRow);
        body.Children.Add(levelNote);

        var extraField = TextField(
            options.ReasoningExtraJson,
            "可选，如 {\"enable_thinking\": false}",
            12.5,
            width: 272,
            onChanged: text => options.ReasoningExtraJson = text);
        var extraRow = ControlRow("额外参数（JSON）", "合并进请求体，同名字段会覆盖程序自动生成的", extraField.Root);
        extraRow.Margin = new Thickness(0, 0, 0, 0);
        body.Children.Add(extraRow);

        styleNote = Typo.Muted("", 11.5);
        styleNote.Margin = new Thickness(2, 6, 0, 8);
        body.Children.Add(styleNote);
        RefreshStyleNote();

        // 提示词
        body.Children.Add(SectionTitle("翻译提示词", "可用占位符：{{target_lang}} · {{target_name}}"));
        var promptField = TextField(options.SystemPrompt, multiline: true, minHeight: 150, onChanged: text => options.SystemPrompt = text);
        promptField.Root.Width = double.NaN;
        body.Children.Add(promptField.Root);

        var promptTools = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        promptTools.Children.Add(TextBtn("恢复默认提示词", () =>
        {
            promptField.Box.Text = TranslateOptions.DefaultSystemPrompt;
            options.SystemPrompt = TranslateOptions.DefaultSystemPrompt;
        }));
        var promptNote = Typo.Muted("默认提示词已包含“只输出译文”的约束。", 11.5);
        promptNote.Margin = new Thickness(12, 0, 0, 0);
        promptNote.VerticalAlignment = VerticalAlignment.Center;
        promptTools.Children.Add(promptNote);
        body.Children.Add(promptTools);

        // 保存
        var footer = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        footer.Children.Add(TextBtn("取消", host.CloseOverlay));
        footer.Children.Add(TextBtn("保存", () =>
        {
            if (!providers.Any(profile => profile.Id == activeId))
            {
                var first = providers.FirstOrDefault();
                activeId = first?.Id ?? "";
                activeModel = first?.Models.FirstOrDefault() ?? "";
            }

            var activeProvider = providers.FirstOrDefault(profile => profile.Id == activeId);
            if (activeProvider is not null && !activeProvider.Models.Contains(activeModel))
                activeModel = activeProvider.Models.FirstOrDefault() ?? "";

            foreach (var profile in providers)
            {
                profile.Name = string.IsNullOrWhiteSpace(profile.Name) ? "模型服务" : profile.Name.Trim();
                profile.BaseUrl = profile.BaseUrl.Trim();
                profile.ApiKey = profile.ApiKey.Trim();
            }

            int timeoutSeconds = options.TimeoutSeconds;
            if (int.TryParse(timeoutBox.Text, out var parsedTimeout))
                timeoutSeconds = Math.Clamp(parsedTimeout, 5, 600);
            options.TimeoutSeconds = timeoutSeconds;

            // 额外参数写坏了就别存：宁可让用户改掉，也不要让每次翻译都静默丢掉这行配置
            string extraJson = (options.ReasoningExtraJson ?? "").Trim();
            if (!ReasoningControl.IsValidObject(extraJson))
            {
                host.SetStatus("「推理 · 额外参数」不是合法的 JSON 对象，请改好再保存", "error");
                return;
            }
            options.ReasoningExtraJson = extraJson;

            config.Providers = providers;
            config.ActiveProviderId = activeId;
            config.ActiveModel = activeModel;
            config.Options = options;

            host.SaveConfig();
            host.AutoFetchModels(config.ActiveProvider()?.Id ?? "");   // 没有模型的服务：保存后自动去要一次列表
            host.RefreshFromConfig();
            host.CloseOverlay();
            host.SetStatus("设置已保存", "ok");
        }, primary: true));
        var footerShell = new Border
        {
            BorderBrush = Theme.Line,
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(18, 12, 18, 14),
            Child = footer,
        };

        host.ShowOverlay(body, 660, OverlayAnchor.Center, 92, headerShell, footerShell);
    }

    private static FrameworkElement BuildProviderCard(
        MainWindow host,
        ProviderProfile profile,
        bool isActive,
        Action onSelect,
        Action onDelete,
        Action<string> onModelPick)
    {
        var stack = new StackPanel { Orientation = Orientation.Vertical };

        var head = new Grid();
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var nameField = TextField(profile.Name, "服务名称", 13.5, onChanged: text => profile.Name = text);
        nameField.Root.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(nameField.Root, 0);
        head.Children.Add(nameField.Root);

        var headRight = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
        var pickBtn = TextBtn(isActive ? "当前使用" : "设为当前", onSelect, primary: isActive);
        pickBtn.Margin = new Thickness(8, 0, 0, 0);
        headRight.Children.Add(pickBtn);
        headRight.Children.Add(IconBtn(IconKind.Trash, "删除该服务", onDelete, 32, 16, Theme.Danger, Theme.DangerSoft));
        Grid.SetColumn(headRight, 1);
        head.Children.Add(headRight);
        stack.Children.Add(head);

        var baseUrl = TextField(profile.BaseUrl, "https://api.example.com/v1", onChanged: text => profile.BaseUrl = text);
        baseUrl.Root.Margin = new Thickness(0, 10, 0, 0);
        stack.Children.Add(baseUrl.Root);
        var baseUrlHint = Typo.Muted("接口地址：填到 /v1 即可，程序会自动补 /chat/completions。", 11.5);
        baseUrlHint.Margin = new Thickness(2, 4, 0, 0);
        stack.Children.Add(baseUrlHint);

        var keyHost = new Grid();
        keyHost.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        keyHost.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var keyFieldHost = new Grid();
        Grid.SetColumn(keyFieldHost, 0);
        keyHost.Children.Add(keyFieldHost);

        var maskedKey = new PasswordBox
        {
            FontFamily = Theme.TextFont,
            FontSize = 13,
            Padding = new Thickness(11, 9, 11, 9),
            Background = Theme.FieldBg,
            BorderBrush = Theme.Line,
            BorderThickness = new Thickness(1),
            Foreground = Theme.TextPrimary,
            VerticalContentAlignment = VerticalAlignment.Center,
            Password = profile.ApiKey,
        };

        var plainKey = new TextBox
        {
            FontFamily = Theme.TextFont,
            FontSize = 13,
            Padding = new Thickness(11, 9, 11, 9),
            Background = Theme.FieldBg,
            BorderBrush = Theme.Line,
            BorderThickness = new Thickness(1),
            Foreground = Theme.TextPrimary,
            VerticalContentAlignment = VerticalAlignment.Center,
            Text = profile.ApiKey,
            Visibility = Visibility.Collapsed,
        };

        // 密钥栏的空状态提示：叠在两个输入框之上，但 IsHitTestVisible=false，点击会穿透到下面的输入框
        var keyHint = Typo.Label("粘贴服务商的 API Key，例如 sk-…（本地服务可留空）", 13, Theme.TextMuted, wrap: false);
        keyHint.FontFamily = Theme.UiFont;
        keyHint.Margin = new Thickness(12, 0, 12, 0);
        keyHint.VerticalAlignment = VerticalAlignment.Center;
        keyHint.HorizontalAlignment = HorizontalAlignment.Left;
        keyHint.TextTrimming = TextTrimming.CharacterEllipsis;
        keyHint.IsHitTestVisible = false;

        void SyncKeyHint()
        {
            // 只按「当前可见的那个输入框」判断有没有内容
            bool revealed = plainKey.Visibility == Visibility.Visible;
            bool empty = revealed ? plainKey.Text.Length == 0 : maskedKey.Password.Length == 0;
            keyHint.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        }

        maskedKey.PasswordChanged += (_, _) =>
        {
            profile.ApiKey = maskedKey.Password;
            SyncKeyHint();
        };
        plainKey.TextChanged += (_, _) =>
        {
            profile.ApiKey = plainKey.Text;
            SyncKeyHint();
        };

        // 提示必须加在两个输入框之后，才会盖在它们上面
        keyFieldHost.Children.Add(maskedKey);
        keyFieldHost.Children.Add(plainKey);
        keyFieldHost.Children.Add(keyHint);
        SyncKeyHint();

        Action revealToggle = null!;
        var reveal = TextBtn("显示", () => revealToggle());
        revealToggle = () =>
        {
            bool hiding = maskedKey.Visibility == Visibility.Visible;
            maskedKey.Visibility = hiding ? Visibility.Collapsed : Visibility.Visible;
            plainKey.Visibility = hiding ? Visibility.Visible : Visibility.Collapsed;
            // 切换前把内容带到另一边，两边始终一致（否则提示的「空 / 非空」判断会和看到的对不上）
            if (hiding)
            {
                plainKey.Text = maskedKey.Password;
                plainKey.Focus();
            }
            else
            {
                maskedKey.Password = plainKey.Text;
            }
            if (reveal.Child is TextBlock label) label.Text = hiding ? "显示" : "隐藏";
            SyncKeyHint();
        };

        reveal.Margin = new Thickness(8, 0, 0, 0);
        reveal.MinWidth = 62;
        Grid.SetColumn(reveal, 1);
        keyHost.Children.Add(reveal);
        keyHost.Margin = new Thickness(0, 8, 0, 0);
        stack.Children.Add(keyHost);

        // ---- 模型：向服务端要列表，再用开关决定启用哪些（只有启用的能翻译，开关即时生效）
        var pool = new List<string>();

        void EnsureKnown(string model)
        {
            if (string.IsNullOrWhiteSpace(model)) return;
            model = model.Trim();
            if (!profile.FetchedModels.Contains(model, StringComparer.Ordinal)) profile.FetchedModels.Add(model);
        }

        void RebuildPool()
        {
            pool.Clear();
            void Add(string model)
            {
                if (string.IsNullOrWhiteSpace(model)) return;
                model = model.Trim();
                if (!pool.Contains(model, StringComparer.Ordinal)) pool.Add(model);
            }
            foreach (var model in profile.FetchedModels) Add(model);
            foreach (var model in profile.Models) Add(model);
        }

        Action renderModelRows = null!;

        var modelSearch = TextField("", "搜索模型…", 12.5);
        var manualField = TextField("", "手动添加模型名（这个服务不提供 /models 时用）", 12.5);

        void ApplyEnabledModels() => host.ApplyModelEnablement(profile.Id, profile.Models);

        void SetModelEnabled(string model, bool on)
        {
            if (on)
            {
                if (!profile.Models.Contains(model, StringComparer.Ordinal)) profile.Models.Add(model);
            }
            else
            {
                profile.Models.RemoveAll(m => m == model);
                EnsureKnown(model);   // 停用的也留在列表里，方便重新打开
            }
            ApplyEnabledModels();
            renderModelRows();
        }

        void SetAllModels(bool on)
        {
            RebuildPool();
            if (on)
            {
                profile.Models = new List<string>(pool);
            }
            else
            {
                profile.Models.Clear();
                foreach (var model in pool) EnsureKnown(model);
            }
            ApplyEnabledModels();
            renderModelRows();
        }

        void AddManualModels()
        {
            var pieces = manualField.Box.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (pieces.Length == 0) return;
            foreach (var raw in pieces)
            {
                string model = raw.Trim();
                if (model.Length == 0) continue;
                EnsureKnown(model);
                if (!profile.Models.Contains(model, StringComparer.Ordinal)) profile.Models.Add(model);
            }
            manualField.Box.Text = "";
            ApplyEnabledModels();
            renderModelRows();
        }

        var modelArea = new StackPanel { Orientation = Orientation.Vertical, Margin = new Thickness(0, 12, 0, 0) };
        modelArea.Children.Add(Typo.Muted("模型：点「获取模型列表」自动取；右边的开关决定启用哪些，只有启用的能用来翻译，开关即时生效。", 11.5));

        var modelToolRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        var fetchBtn = TextBtn("获取模型列表", () => { });
        var allOnBtn = TextBtn("全部启用", () => SetAllModels(true));
        var allOffBtn = TextBtn("全部停用", () => SetAllModels(false));
        allOnBtn.Margin = new Thickness(8, 0, 0, 0);
        allOffBtn.Margin = new Thickness(8, 0, 0, 0);
        var modelCount = Typo.Muted("", 11.5);
        modelCount.VerticalAlignment = VerticalAlignment.Center;
        modelCount.Margin = new Thickness(12, 0, 0, 0);
        modelToolRow.Children.Add(fetchBtn);
        modelToolRow.Children.Add(allOnBtn);
        modelToolRow.Children.Add(allOffBtn);
        modelToolRow.Children.Add(modelCount);
        modelArea.Children.Add(modelToolRow);

        modelSearch.Root.Margin = new Thickness(0, 8, 0, 0);
        modelArea.Children.Add(modelSearch.Root);

        var modelState = Typo.Muted(
            profile.ModelsFetchedAt.Length > 0 ? $"上次更新 {profile.ModelsFetchedAt}" : "", 11.5);
        modelState.Margin = new Thickness(2, 6, 0, 0);
        modelState.TextWrapping = TextWrapping.Wrap;
        modelArea.Children.Add(modelState);

        // 一个能看图的模型都没有时的小字提示（只在拉取 / 探测过之后显示）
        var visionNote = Typo.Label(
            "该服务没有检测到支持图片的模型：粘贴图片时会先用系统 OCR 提取文字。", 11.5, Theme.Warning);
        visionNote.Margin = new Thickness(2, 4, 0, 0);
        visionNote.Visibility = Visibility.Collapsed;
        modelArea.Children.Add(visionNote);

        var rowsHost = new StackPanel { Orientation = Orientation.Vertical };
        var modelCard = new Border
        {
            Child = new ScrollViewer
            {
                MaxHeight = 230,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Content = rowsHost,
            },
            CornerRadius = new CornerRadius(9),
            Background = Theme.FieldBg,
            BorderBrush = Theme.LineSoft,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(8),
            Margin = new Thickness(0, 6, 0, 0),
        };
        modelArea.Children.Add(modelCard);

        const int RowLimit = 200;

        renderModelRows = () =>
        {
            rowsHost.Children.Clear();
            RebuildPool();

            string keyword = modelSearch.Box.Text.Trim();
            List<string> shown = keyword.Length == 0
                ? pool
                : pool.Where(m => m.Contains(keyword, StringComparison.OrdinalIgnoreCase)).ToList();

            modelCount.Text = $"启用 {profile.Models.Count} / 共 {pool.Count}";

            // 探测过能力、但一个能看图的模型都没有 → 提示用户会走系统 OCR
            // （只用 VisionCheckedAt 判断：仅拉过模型列表、还没探测能力时不吓唬人）
            bool checkedVision = profile.VisionCheckedAt.Length > 0;
            bool anyVision = pool.Any(m => ModelCapabilities.Vision(host.Config, profile, m) == VisionSupport.Yes);
            visionNote.Visibility = checkedVision && pool.Count > 0 && !anyVision ? Visibility.Visible : Visibility.Collapsed;

            if (pool.Count == 0)
            {
                rowsHost.Children.Add(Typo.Muted("这里还没有模型。点上面「获取模型列表」自动取，或在下面手动填一个。", 12));
                return;
            }

            int rendered = 0;
            foreach (var model in shown)
            {
                if (rendered >= RowLimit) break;
                rendered++;

                bool enabled = profile.Models.Contains(model, StringComparer.Ordinal);
                bool current = isActive && model == host.Config.ActiveModel;
                string captured = model;

                var rowGrid = new Grid();
                rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var toggle = new ToggleSwitch(enabled);
                // 开关自己会处理鼠标按下（Flip + Handled），但外层整行也是可点区域：
                // 点在开关上时，行按钮的 Clicked 随后仍会跑一次，会把刚翻好的再翻回去（看起来「点开关没反应」）。
                // 记一个标记，让这一下点击只生效一次（「图片」标签同理）。
                bool clickHandledInner = false;
                toggle.Changed += (_, value) =>
                {
                    clickHandledInner = true;
                    SetModelEnabled(captured, value);
                };
                Grid.SetColumn(toggle, 0);
                rowGrid.Children.Add(toggle);

                var nameText = new TextBlock
                {
                    Text = captured,
                    FontFamily = Theme.TextFont,
                    FontSize = 12.5,
                    Foreground = enabled ? Theme.TextPrimary : Theme.TextMuted,
                    TextWrapping = TextWrapping.Wrap,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(10, 3, 10, 3),
                };
                Grid.SetColumn(nameText, 1);
                rowGrid.Children.Add(nameText);

                var rowRight = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                rowRight.Children.Add(VisionChip(host, profile, captured, renderModelRows, () => clickHandledInner = true));   // 图片能力标签（可点，即时生效）
                if (current)
                {
                    var badge = Typo.Label("使用中", 11, Theme.AccentText, FontWeights.SemiBold, wrap: false);
                    badge.Margin = new Thickness(0, 0, 4, 0);
                    rowRight.Children.Add(badge);
                }
                else if (enabled)
                {
                    rowRight.Children.Add(TextBtn("设为使用", () =>
                    {
                        clickHandledInner = true;   // 同上：点「设为使用」不该顺带把开关也翻一下
                        host.ActivateModel(profile.Id, captured);
                        onModelPick(captured);
                    }));
                }
                Grid.SetColumn(rowRight, 2);
                rowGrid.Children.Add(rowRight);

                var rowButton = new HoverButton(rowGrid, 7) { Padding = new Thickness(8, 4, 8, 4) };
                rowButton.SetColors(Theme.WindowBg, Theme.Hover, Theme.Pressed);
                rowButton.Clicked += (_, _) =>
                {
                    if (clickHandledInner)
                    {
                        clickHandledInner = false;   // 这一下已经在开关/能力标签里处理过了，别再翻一次
                        return;
                    }
                    toggle.Flip();
                };
                rowsHost.Children.Add(rowButton);
            }

            if (shown.Count > rendered)
                rowsHost.Children.Add(Typo.Muted($"只列出前 {rendered} 个（共 {shown.Count} 个匹配），用上面的搜索缩小范围。", 11.5));
        };

        renderModelRows();

        var searchTimer = new System.Windows.Threading.DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(200),
        };
        searchTimer.Tick += (_, _) =>
        {
            searchTimer.Stop();
            renderModelRows();
        };
        modelSearch.Box.TextChanged += (_, _) =>
        {
            searchTimer.Stop();
            searchTimer.Start();
        };
        modelCard.Unloaded += (_, _) => searchTimer.Stop();

        var manualRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        manualField.Root.Margin = new Thickness(0);
        manualField.Root.VerticalAlignment = VerticalAlignment.Center;
        manualRow.Children.Add(manualField.Root);
        var addBtn = TextBtn("＋ 添加", AddManualModels);
        addBtn.Margin = new Thickness(8, 0, 0, 0);
        manualRow.Children.Add(addBtn);
        modelArea.Children.Add(manualRow);

        bool fetching = false;
        fetchBtn.Clicked += async (_, _) =>
        {
            if (string.IsNullOrWhiteSpace(profile.BaseUrl))
            {
                modelState.Text = "请先填写 Base URL";
                modelState.Foreground = Theme.Warning;
                return;
            }
            if (fetching) return;

            fetching = true;
            modelState.Text = "正在请求 " + LlmClient.BuildModelsEndpoint(profile);
            modelState.Foreground = Theme.TextMuted;

            var (ids, detail) = await host.FetchModelsAsync(profile, enableAllIfEmpty: true, commitToConfig: false);
            if (ids.Count > 0) ApplyEnabledModels();   // 拉到的模型马上就能用，不用先点保存

            string stateText = detail;
            if (ids.Count > 0)
            {
                // 顺手探测一次「这个服务里哪些模型支持图片」，结果补进状态文案
                modelState.Text = detail + " · 正在识别哪些模型支持图片…";
                modelState.Foreground = Theme.TextMuted;
                try
                {
                    var (found, visionDetail) = await ModelCapabilities.DetectAsync(profile, System.Threading.CancellationToken.None);
                    if (found && !string.IsNullOrWhiteSpace(visionDetail))
                    {
                        // visionDetail 形如「10 个模型，其中 5 个支持图片 · LM Studio」，
                        // 前面已经有「找到 10 个模型」了，这里只取「其中…」那半句，别重复数模型
                        var brief = visionDetail;
                        int cut = brief.IndexOf("其中", StringComparison.Ordinal);
                        if (cut > 0) brief = brief[cut..];
                        stateText = detail + " · " + brief;
                        SyncVisionCache(host, profile);
                    }
                }
                catch
                {
                    // 能力探测失败不影响模型列表本身，保持原文案
                }
            }

            modelState.Text = stateText;
            modelState.Foreground = ids.Count > 0 ? Theme.AccentText : Theme.Danger;
            renderModelRows();
            fetching = false;
        };

        manualField.Box.KeyDown += (_, e) =>
        {
            if (e.Key == System.Windows.Input.Key.Enter)
            {
                AddManualModels();
                e.Handled = true;
            }
        };

        stack.Children.Add(modelArea);

        var testHost = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
        var testBtn = TextBtn("测试连接", () => { });
        var testResult = Typo.Muted("", 12);
        testResult.VerticalAlignment = VerticalAlignment.Center;
        testResult.Margin = new Thickness(12, 0, 0, 0);
        testResult.TextTrimming = TextTrimming.CharacterEllipsis;
        testResult.MaxWidth = 320;
        testBtn.Clicked += async (_, _) =>
        {
            if (string.IsNullOrWhiteSpace(profile.BaseUrl)) { testResult.Text = "请先填写 Base URL"; testResult.Foreground = Theme.Warning; return; }
            var model = profile.Models.FirstOrDefault();
            if (string.IsNullOrWhiteSpace(model)) { testResult.Text = "请先填写模型名"; testResult.Foreground = Theme.Warning; return; }

            testResult.Text = "正在测试…";
            testResult.Foreground = Theme.TextMuted;
            var (ok, detail, latency) = await LlmClient.TestConnectionAsync(profile, model, System.Threading.CancellationToken.None);
            testResult.Text = ok ? $"连接成功 · {latency} ms" : detail;
            testResult.Foreground = ok ? Theme.AccentText : Theme.Danger;
            host.ReportManualProbe(profile.Id, model, ok, detail, latency);   // 手动测过之后，顶部的状态点也跟着变
        };
        testHost.Children.Add(testBtn);
        testHost.Children.Add(testResult);
        stack.Children.Add(testHost);

        var card = new Border
        {
            Child = stack,
            CornerRadius = new CornerRadius(11),
            Background = Theme.WindowBg,
            BorderBrush = isActive ? Theme.Accent : Theme.Line,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(12),
            Margin = new Thickness(0, 0, 0, 8),
        };
        return card;
    }

    // ------------------------------------------------------------------ 模型状态

    /// <summary>顶栏圆点打开的「模型状态」面板：当前状态、最近几次调用、手动检测。</summary>
    public static void ShowHealth(MainWindow host)
    {
        Action rebuild = null!;

        var headerShell = new Border
        {
            BorderBrush = Theme.Line,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(18, 16, 18, 14),
            Child = Header("模型状态", host),
        };

        var body = new StackPanel { Orientation = Orientation.Vertical, Margin = new Thickness(18, 14, 18, 14) };

        var contentHost = new StackPanel { Orientation = Orientation.Vertical };
        body.Children.Add(contentHost);

        // 手动检测的反馈（放在底部固定区，rebuild 不会清掉，也不用滚动才看得见）
        var probeLabel = Typo.Label("", 12, Theme.TextSecondary, wrap: false);
        probeLabel.VerticalAlignment = VerticalAlignment.Center;
        probeLabel.TextTrimming = TextTrimming.CharacterEllipsis;
        probeLabel.MaxWidth = 250;
        probeLabel.Margin = new Thickness(0, 0, 12, 0);
        probeLabel.Visibility = Visibility.Collapsed;

        bool probing = false;

        rebuild = () =>
        {
            contentHost.Children.Clear();
            var health = host.Health;

            // ---- 当前状态：圆点 + 标题 + 副标题
            var statusRow = new Grid();
            statusRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            statusRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var dot = new HealthDot(18);
            dot.Set(health.Level);
            dot.VerticalAlignment = VerticalAlignment.Top;
            dot.Margin = new Thickness(0, 3, 0, 0);
            Grid.SetColumn(dot, 0);
            statusRow.Children.Add(dot);

            var statusText = new StackPanel { Orientation = Orientation.Vertical, Margin = new Thickness(12, 0, 0, 0) };
            var title = Typo.Label(health.Title, 16.5, Theme.HealthBrush(health.Level), FontWeights.SemiBold, wrap: false);
            title.TextTrimming = TextTrimming.CharacterEllipsis;
            statusText.Children.Add(title);

            var detail = Typo.Label(health.Detail, 13, Theme.TextSecondary);
            detail.Margin = new Thickness(0, 4, 0, 0);
            statusText.Children.Add(detail);

            Grid.SetColumn(statusText, 1);
            statusRow.Children.Add(statusText);
            contentHost.Children.Add(statusRow);

            // ---- 指标
            var metrics = new StackPanel { Orientation = Orientation.Vertical };
            metrics.Children.Add(HealthMetricRow("服务商", string.IsNullOrWhiteSpace(health.Provider) ? "—" : health.Provider));
            metrics.Children.Add(HealthMetricRow("模型", string.IsNullOrWhiteSpace(health.Model) ? "—" : health.Model));
            metrics.Children.Add(HealthMetricRow("首字延迟", ModelHealth.FormatMs(health.LastFirstTokenMs)));
            metrics.Children.Add(HealthMetricRow("总耗时", ModelHealth.FormatMs(health.LastTotalMs)));
            metrics.Children.Add(HealthMetricRow("停顿次数",
                health.LastCallAt is null && health.LastStalls == 0 ? "—" : $"{health.LastStalls} 次"));
            var lastCall = HealthMetricRow("最近调用", health.LastCallAt is { } at ? at.ToString("HH:mm:ss") : "—");
            lastCall.Margin = new Thickness(0);
            metrics.Children.Add(lastCall);

            contentHost.Children.Add(new Border
            {
                Child = metrics,
                CornerRadius = new CornerRadius(11),
                Background = Theme.FieldBg,
                Padding = new Thickness(14, 12, 14, 12),
                Margin = new Thickness(0, 14, 0, 0),
            });

            // ---- 最近记录
            contentHost.Children.Add(SectionTitle("最近记录", health.Recent.Count == 0 ? null : $"最近 {health.Recent.Count} 次调用"));

            if (health.Recent.Count == 0)
            {
                contentHost.Children.Add(new Border
                {
                    Child = Typo.Muted("还没有调用记录，翻译一次就会出现在这里。", 12.5),
                    CornerRadius = new CornerRadius(10),
                    Background = Theme.FieldBg,
                    Padding = new Thickness(14, 12, 14, 12),
                });
            }
            else
            {
                var recentHost = new StackPanel { Orientation = Orientation.Vertical };
                foreach (var sample in health.Recent.Take(ModelHealth.RecentLimit))
                    recentHost.Children.Add(HealthSampleRow(sample));
                contentHost.Children.Add(recentHost);
            }

            // ---- 判定规则（本机/局域网模型用的是另一套更宽松的阈值，文案跟着变）
            var rule = Typo.Muted(health.ThresholdSummary, 11.5);
            rule.Margin = new Thickness(0, 10, 0, 0);
            contentHost.Children.Add(rule);
        };

        var probeBtn = TextBtn("立即检测", () => { }, primary: true);
        probeBtn.Margin = new Thickness(0, 0, 8, 0);
        probeBtn.Clicked += async (_, _) =>
        {
            if (probing) return;
            probing = true;
            probeBtn.SetEnabled(false);
            if (probeBtn.Child is TextBlock buttonLabel) buttonLabel.Text = "检测中…";

            probeLabel.Visibility = Visibility.Visible;
            probeLabel.Foreground = Theme.TextMuted;
            probeLabel.Text = "正在向模型发一次最小请求，请稍候…";

            bool ok = false;
            string detail = "没有返回结果";
            int latency = 0;
            try
            {
                var (probeOk, probeDetail, probeLatency) = await host.ProbeModelAsync();
                ok = probeOk;
                detail = probeDetail ?? "";
                latency = probeLatency;
            }
            catch (Exception ex)
            {
                ok = false;
                detail = "检测出错：" + ex.Message;
            }

            if (ok)
            {
                probeLabel.Foreground = Theme.AccentText;
                probeLabel.Text = $"检测通过 · {latency} ms";
                probeLabel.ToolTip = detail.Length == 0 ? probeLabel.Text : $"检测通过 · {detail}";
            }
            else
            {
                probeLabel.Foreground = Theme.Danger;
                probeLabel.Text = detail.Length == 0 ? "检测失败。" : $"检测失败：{detail}";
                probeLabel.ToolTip = probeLabel.Text;
            }

            if (probeBtn.Child is TextBlock doneLabel) doneLabel.Text = "立即检测";
            probeBtn.SetEnabled(true);
            probing = false;
            rebuild();
        };

        var settingsBtn = TextBtn("打开翻译设置", () => ShowSettings(host, "模型"));
        settingsBtn.Margin = new Thickness(0, 0, 8, 0);

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
        };
        buttons.Children.Add(probeBtn);
        buttons.Children.Add(settingsBtn);
        buttons.Children.Add(TextBtn("关闭", host.CloseOverlay));

        var footer = new Grid();
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(probeLabel, 0);
        footer.Children.Add(probeLabel);
        Grid.SetColumn(buttons, 1);
        footer.Children.Add(buttons);

        var footerShell = new Border
        {
            BorderBrush = Theme.Line,
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(18, 12, 18, 14),
            Child = footer,
        };

        rebuild();
        host.ShowOverlay(body, 520, OverlayAnchor.Center, 92, headerShell, footerShell);
    }

    /// <summary>「模型状态」指标区的一行：左边灰标签、右边值。</summary>
    private static Grid HealthMetricRow(string label, string value)
    {
        var grid = new Grid { Margin = new Thickness(0, 0, 0, 6) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var name = Typo.Label(label, 12.5, Theme.TextMuted, wrap: false);
        name.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(name, 0);
        grid.Children.Add(name);

        var text = Typo.Label(value, 12.5, Theme.TextPrimary, wrap: false);
        text.TextAlignment = TextAlignment.Right;
        text.TextTrimming = TextTrimming.CharacterEllipsis;
        text.MaxWidth = 330;
        text.VerticalAlignment = VerticalAlignment.Center;
        text.Margin = new Thickness(12, 0, 0, 0);
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);

        return grid;
    }

    /// <summary>「模型状态」里一条最近调用：颜色点 + 时间 + 标题 + 首字/总耗时。</summary>
    private static FrameworkElement HealthSampleRow(HealthSample sample)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var dot = new Border
        {
            Width = 8,
            Height = 8,
            CornerRadius = new CornerRadius(4),
            Background = Theme.HealthBrush(sample.Level),
            VerticalAlignment = VerticalAlignment.Center,
        };
        Grid.SetColumn(dot, 0);
        grid.Children.Add(dot);

        var time = Typo.Label(sample.At.ToString("HH:mm"), 11.5, Theme.TextMuted, wrap: false);
        time.VerticalAlignment = VerticalAlignment.Center;
        time.Margin = new Thickness(8, 0, 8, 0);
        Grid.SetColumn(time, 1);
        grid.Children.Add(time);

        var title = Typo.Label(sample.Title, 12.5, Theme.TextPrimary, wrap: false);
        title.TextTrimming = TextTrimming.CharacterEllipsis;
        title.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(title, 2);
        grid.Children.Add(title);

        var timing = Typo.Label(
            $"{ModelHealth.FormatMs(sample.FirstTokenMs)} / {ModelHealth.FormatMs(sample.TotalMs)}", 11.5, Theme.TextMuted, wrap: false);
        timing.VerticalAlignment = VerticalAlignment.Center;
        timing.Margin = new Thickness(10, 0, 0, 0);
        Grid.SetColumn(timing, 3);
        grid.Children.Add(timing);

        return new Border
        {
            Child = grid,
            CornerRadius = new CornerRadius(9),
            Background = Theme.FieldBg,
            Padding = new Thickness(12, 7, 12, 7),
            Margin = new Thickness(0, 0, 0, 6),
        };
    }

    // ------------------------------------------------------------------ 翻译历史

    public static void ShowHistory(MainWindow host)
    {
        Action rebuild = null!;

        var segmented = new Segmented(new[] { "全部", "只看收藏" }, 0);
        bool starredOnly = false;
        segmented.Selected += (_, index) =>
        {
            starredOnly = index == 1;
            rebuild();
        };

        var countLabel = Typo.Muted("", 12);
        countLabel.Margin = new Thickness(0, 2, 0, 0);

        var search = TextField("", "搜索原文 / 译文 / 模型", onChanged: _ => rebuild());
        search.Root.Margin = new Thickness(0, 10, 0, 0);

        var headerTop = new StackPanel { Orientation = Orientation.Vertical };
        headerTop.Children.Add(Header("翻译历史", host, trailing: segmented));
        headerTop.Children.Add(countLabel);
        headerTop.Children.Add(search.Root);

        var headerShell = new Border
        {
            BorderBrush = Theme.Line,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(18, 16, 18, 14),
            Child = headerTop,
        };

        var body = new StackPanel { Orientation = Orientation.Vertical, Margin = new Thickness(18, 12, 18, 14) };
        var listHost = new StackPanel { Orientation = Orientation.Vertical };
        body.Children.Add(listHost);

        rebuild = () =>
        {
            listHost.Children.Clear();
            var items = host.History.Search(search.Box.Text, starredOnly);
            countLabel.Text = $"共 {host.History.Items.Count} 条，当前显示 {items.Count} 条";

            if (items.Count == 0)
            {
                listHost.Children.Add(new Border
                {
                    Child = Typo.Muted(host.History.Items.Count == 0 ? "还没有翻译记录。翻译一次就会出现在这里。" : "没有匹配的记录。", 13),
                    CornerRadius = new CornerRadius(10),
                    Background = Theme.FieldBg,
                    Padding = new Thickness(16),
                });
                return;
            }

            foreach (var item in items)
                listHost.Children.Add(BuildHistoryRow(host, item, rebuild));
        };
        rebuild();

        var footer = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        footer.Children.Add(ConfirmBtn("清空未收藏", () =>
        {
            host.History.ClearUnstarred();
            rebuild();
            host.SetStatus("已清空未收藏的记录", "ok");
        }));
        footer.Children.Add(ConfirmBtn("清空全部", () =>
        {
            host.History.ClearAll();
            rebuild();
            host.SetStatus("已清空全部记录", "ok");
        }, Theme.Danger));
        footer.Children.Add(TextBtn("关闭", host.CloseOverlay));
        var footerShell = new Border
        {
            BorderBrush = Theme.Line,
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(18, 12, 18, 14),
            Child = footer,
        };

        host.ShowOverlay(body, 720, OverlayAnchor.Center, 92, headerShell, footerShell);
    }

    private static HoverButton ConfirmBtn(string text, Action confirm, Brush? foreground = null)
    {
        bool armed = false;
        var label = Typo.Label(text, 13, foreground ?? Theme.TextSecondary, wrap: false);
        var button = new HoverButton(label, 8) { MinWidth = 78, Padding = new Thickness(14, 8, 14, 8) };
        button.SetColors(Theme.FieldBg, Theme.Hover, Theme.Pressed);
        button.SetOutline(Theme.Line);
        button.Clicked += (_, _) =>
        {
            if (!armed)
            {
                armed = true;
                label.Text = "再点一次确认";
                label.Foreground = Theme.Danger;
                return;
            }
            label.Text = text;
            label.Foreground = foreground ?? Theme.TextSecondary;
            confirm();
        };
        button.Margin = new Thickness(0, 0, 6, 0);
        return button;
    }

    private static FrameworkElement BuildHistoryRow(MainWindow host, HistoryItem item, Action reload)
    {
        var stack = new StackPanel { Orientation = Orientation.Vertical };

        var head = new Grid();
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var langs = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        langs.Children.Add(FlagOf(item.SourceLang, 14));
        langs.Children.Add(NameLabel(item.SourceLang));
        var arrow = Icons.Create(IconKind.ArrowRight, 13, Theme.TextMuted, 1.8);
        arrow.Margin = new Thickness(7, 0, 7, 0);
        arrow.VerticalAlignment = VerticalAlignment.Center;
        langs.Children.Add(arrow);
        langs.Children.Add(FlagOf(item.TargetLang, 14));
        langs.Children.Add(NameLabel(item.TargetLang));
        Grid.SetColumn(langs, 0);
        head.Children.Add(langs);

        var meta = Typo.Muted($"{FormatTime(item.At)} · {item.Model}{(item.LatencyMs > 0 ? " · " + item.LatencyMs + " ms" : "")}", 11.5);
        meta.VerticalAlignment = VerticalAlignment.Center;
        meta.TextTrimming = TextTrimming.CharacterEllipsis;
        meta.MaxWidth = 280;
        Grid.SetColumn(meta, 1);
        head.Children.Add(meta);

        stack.Children.Add(head);

        var source = Typo.Label(Truncate(item.SourceText, 240), 13, Theme.TextSecondary, lineHeight: 20);
        source.Margin = new Thickness(0, 8, 0, 0);
        stack.Children.Add(source);

        var translated = Typo.Label(Truncate(item.TranslatedText, 320), 13.5, Theme.TextPrimary, lineHeight: 21);
        translated.Margin = new Thickness(0, 6, 0, 0);
        stack.Children.Add(translated);

        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 0) };
        actions.Children.Add(IconBtn(item.Starred ? IconKind.StarFilled : IconKind.Star, item.Starred ? "取消收藏" : "收藏", () =>
        {
            host.History.ToggleStar(item);
            reload();
        }, 28, 15, item.Starred ? Theme.Warning : Theme.TextMuted));
        actions.Children.Add(IconBtn(IconKind.Trash, "删除这条记录", () =>
        {
            host.History.Remove(item);
            reload();
        }, 28, 15, Theme.TextMuted, Theme.DangerSoft));
        stack.Children.Add(actions);

        var card = new HoverButton(stack, 11) { Padding = new Thickness(13, 11, 13, 11), Margin = new Thickness(0, 0, 0, 8) };
        card.SetColors(Theme.WindowBg, Theme.Hover, Theme.Pressed);
        card.SetOutline(Theme.Line);
        card.Clicked += (_, _) =>
        {
            host.LoadIntoPanes(item);
            host.CloseOverlay();
        };

        return card;
    }

    private static TextBlock NameLabel(string code)
    {
        var label = Typo.Label(Languages.DisplayName(code), 12, Theme.TextSecondary, wrap: false);
        label.Margin = new Thickness(5, 0, 0, 0);
        label.VerticalAlignment = VerticalAlignment.Center;
        return label;
    }

    private static string FormatTime(DateTime at)
    {
        var today = DateTime.Today;
        if (at.Date == today) return "今天 " + at.ToString("HH:mm");
        if (at.Date == today.AddDays(-1)) return "昨天 " + at.ToString("HH:mm");
        return at.ToString("M月d日 HH:mm");
    }
}
