using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace LinguaLite.Core;

/// <summary>
/// 一块要翻译并回填的文字区域：可能是一行，也可能是一整段。
/// 坐标是图片像素坐标（和 OCR 出来的框同一套，所以回填不会错位）。
/// </summary>
public sealed record LayoutBlock(
    string Text,
    double X,
    double Y,
    double W,
    double H,
    double LineHeight,
    int LineCount,
    bool Centered);

/// <summary>排版结果：改好的图片 + 几个用来写状态栏的数字。</summary>
public sealed record LayoutOutcome(BitmapSource Image, byte[] Png, int Width, int Height, int Blocks, int Painted, int Panels, bool Photoish);

/// <summary>
/// 「按原图排版」的本地引擎：词框 → 行 → 段落 → 处理后把译文写回同一块区域。
/// <para>这里只做几何与绘制，不发任何网络请求；翻译由 <see cref="LayoutTranslator"/> 负责。</para>
/// <para>两种回填策略，按背景复杂度自动选：</para>
/// <list type="bullet">
///   <item>背景干净（截图 / 文档 / 纯色 / 平滑渐变）→ 擦掉原文，按左右两侧背景色做水平插值填充，再写译文，几乎无缝。</item>
///   <item>背景复杂（照片 / 纹理）→ 不擦，只在原位置盖一块半透明底板再写译文，避免把照片抹成一片横条。</item>
/// </list>
/// </summary>
public static class ImageLayout
{
    /// <summary>比这个还小的字基本是噪点/图标阴影，不参与翻译。</summary>
    private const double MinWordHeight = 5;

    /// <summary>一块最多合并多少行，避免把整页正文并成一个巨型块。</summary>
    private const int MaxRowsPerBlock = 16;

    private const string FontStack = "Microsoft YaHei UI, PingFang SC, Segoe UI, sans-serif";

    // ---------------------------------------------------------------- 1. 词框 → 行 → 段落

    private static bool debugRows = Environment.GetEnvironmentVariable("LL_LAYOUT_DEBUG") == "1";

    private static List<Row> BuildRows(IReadOnlyList<OcrWordBox> words)
    {
        var cleaned = new List<OcrWordBox>(words.Count);
        foreach (var w in words)
        {
            var text = (w.Text ?? "").Trim();
            if (text.Length == 0) continue;
            if (w.Height < MinWordHeight || w.Width < 1.5) continue;
            cleaned.Add(w with { Text = text });
        }
        if (cleaned.Count == 0) return new List<Row>();

        // 先按纵向中心聚成视觉行：只在最近的几行里找，避免整页文字被连成一串
        var sorted = cleaned.OrderBy(w => w.Y + w.Height / 2).ThenBy(w => w.X).ToList();
        var rows = new List<Row>();
        foreach (var word in sorted)
        {
            double center = word.Y + word.Height / 2;
            Row? best = null;
            double bestDelta = double.MaxValue;

            for (int i = rows.Count - 1; i >= 0 && i >= rows.Count - 8; i--)
            {
                var row = rows[i];
                double delta = Math.Abs(center - row.CenterY);
                double tolerance = Math.Max(3.5, row.Height * 0.55);
                if (delta <= tolerance && delta < bestDelta) { bestDelta = delta; best = row; }
            }

            if (best is null) rows.Add(new Row(word));
            else best.Words.Add(word);
        }

        // 行内按横向间隙切段：导航栏、分栏卡片要切开；「N A S A」这种大字距标题不能切。
        // 判据分两种：整行基本都是单字母（宽 < 0.85 行高）→ 按字母间距放宽容差；
        // 否则按「行内间隙中位数」的倍数切，导航栏那种大空档会被切开。
        var segments = new List<Row>();
        foreach (var row in rows)
        {
            row.Words.Sort((a, b) => a.X.CompareTo(b.X));

            double medianWordWidth = Median(row.Words.Select(w => w.Width));
            int tiny = row.Words.Count(w => w.Width < row.Height * 0.85);
            bool letterSpaced = row.Words.Count > 0 && tiny >= row.Words.Count * 0.7;

            var gaps = new List<double>(row.Words.Count);
            for (int i = 1; i < row.Words.Count; i++)
            {
                double gap = row.Words[i].X - (row.Words[i - 1].X + row.Words[i - 1].Width);
                if (gap > 0) gaps.Add(gap);
            }

            double medianGap = Median(gaps);
            double gapLimit = letterSpaced
                ? Math.Max(6, medianWordWidth * 6)
                : Math.Max(6, Math.Min(row.Height * 3.0, Math.Max(row.Height * 1.15, medianGap * 3.0)));

            if (debugRows)
                Console.WriteLine($"  row h={row.Height:0} words={row.Words.Count} tiny={tiny} letterSpaced={letterSpaced} medGap={medianGap:0.0} limit={gapLimit:0.0}");

            var current = new List<OcrWordBox>();
            foreach (var word in row.Words)
            {
                if (current.Count > 0)
                {
                    var prev = current[^1];
                    double gap = word.X - (prev.X + prev.Width);
                    if (gap > gapLimit)
                    {
                        segments.Add(new Row(current));
                        current = new List<OcrWordBox>();
                    }
                }
                current.Add(word);
            }

            if (current.Count > 0) segments.Add(new Row(current));
        }

        return segments;
    }

    /// <summary>把「行」按行距/对齐关系合并成段落，再输出成可以整块翻译和回填的块。</summary>
    public static List<LayoutBlock> BuildBlocks(IReadOnlyList<OcrWordBox> words)
    {
        var segments = BuildRows(words);
        if (segments.Count == 0) return new List<LayoutBlock>();

        segments.Sort((a, b) => a.Top != b.Top ? a.Top.CompareTo(b.Top) : a.Left.CompareTo(b.Left));

        var blocks = new List<Block>();
        foreach (var segment in segments)
        {
            Block? best = null;
            double bestGap = double.MaxValue;

            for (int i = blocks.Count - 1; i >= 0 && i >= blocks.Count - 12; i--)
            {
                var block = blocks[i];
                if (!block.CanAppend(segment)) continue;
                double gap = segment.Top - block.Bottom;
                if (gap < bestGap) { bestGap = gap; best = block; }
            }

            if (best is null) blocks.Add(new Block(segment));
            else best.Append(segment);
        }

        var result = new List<LayoutBlock>(blocks.Count);
        foreach (var block in blocks)
        {
            var layoutBlock = block.ToLayoutBlock();
            if (layoutBlock is not null) result.Add(layoutBlock);
        }

        // 兜底去重：OCR 偶尔会把同一处文字拆出互相重叠的两块，重叠超过 45% 就只留大的，
        // 否则回填时同一块区域会被擦两次、字也会叠两层。
        result.Sort((a, b) => (b.W * b.H).CompareTo(a.W * a.H));
        var kept = new List<LayoutBlock>(result.Count);
        foreach (var candidate in result)
        {
            bool overlaps = false;
            foreach (var other in kept)
            {
                double left = Math.Max(candidate.X, other.X);
                double top = Math.Max(candidate.Y, other.Y);
                double right = Math.Min(candidate.X + candidate.W, other.X + other.W);
                double bottom = Math.Min(candidate.Y + candidate.H, other.Y + other.H);
                if (right <= left || bottom <= top) continue;

                double intersection = (right - left) * (bottom - top);
                double smaller = Math.Min(candidate.W * candidate.H, other.W * other.H);
                if (smaller > 0 && intersection / smaller > 0.45) { overlaps = true; break; }
            }
            if (!overlaps) kept.Add(candidate);
        }

        kept.Sort((a, b) => a.Y != b.Y ? a.Y.CompareTo(b.Y) : a.X.CompareTo(b.X));
        return kept;
    }

    // ---------------------------------------------------------------- 2. 回填

    /// <summary>
    /// 把译文写回原图，返回新图片。
    /// <paramref name="translations"/> 用块的序号做 key；缺项（没翻译出来）就保持原样，不动它。
    /// </summary>
    public static LayoutOutcome Render(
        BitmapSource canvas,
        IReadOnlyList<LayoutBlock> blocks,
        IReadOnlyDictionary<int, string> translations,
        BitmapSource? erased = null,
        double pixelsPerDip = 1.0)
    {
        int width = canvas.PixelWidth;
        int height = canvas.PixelHeight;
        if (width <= 0 || height <= 0) throw new InvalidOperationException("画布尺寸无效");

        var baseImage = erased ?? canvas;
        var source = baseImage.Format == PixelFormats.Bgra32
            ? baseImage
            : new FormatConvertedBitmap(baseImage, PixelFormats.Bgra32, null, 0);

        int stride = width * 4;
        var pixels = new byte[stride * height];
        source.CopyPixels(pixels, stride, 0);

        var typeface = new Typeface(new FontFamily(FontStack), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        bool debug = Environment.GetEnvironmentVariable("LL_LAYOUT_DEBUG") == "1";

        var texts = new List<(FormattedText Text, double X, double Y, Brush Brush)>();
        var panels = new List<(Rect Rect, Brush Brush)>();

        int painted = 0, panelCount = 0;
        bool photoish = false;

        for (int i = 0; i < blocks.Count; i++)
        {
            if (!translations.TryGetValue(i, out var translated)) continue;
            if (string.IsNullOrWhiteSpace(translated)) continue;

            var block = blocks[i];
            var rect = Clamp(new Rect(block.X, block.Y, block.W, block.H), width, height);
            if (rect.Width < 4 || rect.Height < 3) continue;

            var sample = SampleRegion(pixels, stride, width, height, rect);
            var text = NormalizeForPaint(translated);
            if (text.Length == 0) continue;

            if (erased is not null)
            {
                // 原文已经被 inpainting 插件擦掉了：这里只负责把译文写回去
                bool darkArea = Luminance(sample.Background) < 0.55;
                var ink = darkArea ? Colors.White : Color.FromRgb(16, 16, 16);
                var halo = darkArea ? Color.FromArgb(110, 0, 0, 0) : Color.FromArgb(80, 255, 255, 255);

                var layout = FitText(text, block, Math.Max(12, rect.Width * (block.LineCount > 1 ? 1.0 : 1.14)),
                    Math.Max(12, rect.Height * (block.LineCount > 1 ? 1.03 : 1.45)), typeface, pixelsPerDip);
                if (layout is null) continue;

                double firstLine = block.LineCount > 1 && block.LineHeight > 0 ? block.LineHeight : rect.Height;
                double inkBaseline = rect.Y + firstLine * (MostlyCjk(block.Text) ? 0.92 : 0.80);
                double inkTop = inkBaseline - layout.Baseline;

                layout.SetForegroundBrush(new SolidColorBrush(ink));
                var haloText = FitText(text, block, Math.Max(12, rect.Width * (block.LineCount > 1 ? 1.0 : 1.14)),
                    Math.Max(12, rect.Height * (block.LineCount > 1 ? 1.03 : 1.45)), typeface, pixelsPerDip);
                haloText?.SetForegroundBrush(new SolidColorBrush(halo));

                if (debug)
                    Console.WriteLine($"  [erase] #{i} at=({rect.X:0},{inkTop:0}) wh=({layout.Width:0}x{layout.Height:0}) ink={ink}");

                if (haloText is not null) texts.Add((haloText, rect.X + 1, inkTop + 1, Brushes.Transparent));
                texts.Add((layout, rect.X, inkTop, Brushes.Transparent));
                painted++;
                continue;
            }

            if (sample.Busy)
            {
                // 背景是照片/纹理：不硬擦，先轻度模糊把文字边缘揉开，再盖一块「同色、高不透明度」的板，
                // 字写在板上。这样既盖住了原文，又保留了这块区域的真实色调（不会出现一块突兀的纯黑块）。
                photoish = true;

                int radius = (int)Math.Clamp(Math.Min(rect.Width, rect.Height) * 0.22, 5, 48);
                BlurRegion(pixels, stride, width, height, rect, radius);

                var blurred = SampleRegion(pixels, stride, width, height, rect);
                bool darkPatch = Luminance(blurred.Background) < 0.55;
                var foreground = darkPatch ? Colors.White : Color.FromRgb(16, 16, 16);
                var shadow = darkPatch ? Color.FromArgb(120, 0, 0, 0) : Color.FromArgb(90, 255, 255, 255);

                var plateColor = Color.FromArgb(238, blurred.Background.R, blurred.Background.G, blurred.Background.B);
                panels.Add((rect, new SolidColorBrush(plateColor)));

                double padX = Math.Max(3, rect.Height * 0.18);
                double maxWidth = Math.Min(width - rect.X - 2, Math.Max(rect.Width, rect.Width * 1.35));
                double maxHeight = Math.Max(rect.Height * 1.9, rect.Height + 8);

                var formatted = FitText(text, block, Math.Max(12, maxWidth - padX * 2),
                    Math.Max(12, maxHeight * 0.9), typeface, pixelsPerDip);
                if (formatted is null) continue;

                double x = rect.X + padX;
                double y = rect.Y + Math.Max(0, (rect.Height - formatted.Height) / 2);

                formatted.SetForegroundBrush(new SolidColorBrush(foreground));
                var shadowText = FitText(text, block, Math.Max(12, maxWidth - padX * 2),
                    Math.Max(12, maxHeight * 0.9), typeface, pixelsPerDip);
                shadowText?.SetForegroundBrush(new SolidColorBrush(shadow));

                if (debug)
                    Console.WriteLine($"  [plate] #{i} at=({x:0},{y:0}) wh=({formatted.Width:0}x{formatted.Height:0}) fg={foreground} plate={plateColor} rect={rect}");

                if (shadowText is not null) texts.Add((shadowText, x + 1, y + 1, Brushes.Transparent));
                texts.Add((formatted, x, y, Brushes.Transparent));
                painted++;
                continue;
            }

            // 背景干净：擦掉原文，按左右两侧的背景色插值填充
            FillRowWise(pixels, stride, width, height, rect, sample.Background);

            var fitted = FitText(text, block, Math.Max(12, rect.Width * (block.LineCount > 1 ? 1.0 : 1.14)),
                Math.Max(12, rect.Height * (block.LineCount > 1 ? 1.03 : 1.45)), typeface, pixelsPerDip);
            if (fitted is null) continue;

            double baselineFactor = MostlyCjk(block.Text) ? 0.92 : 0.80;
            double baselineLine = block.LineCount > 1 && block.LineHeight > 0 ? block.LineHeight : rect.Height;
            double baseline = rect.Y + baselineLine * baselineFactor;
            double top = baseline - fitted.Baseline;

            if (debug)
                Console.WriteLine($"  [fill ] #{i} at=({rect.X:0},{top:0}) wh=({fitted.Width:0}x{fitted.Height:0}) fg={sample.Foreground} bg={sample.Background} rect={rect}");

            fitted.SetForegroundBrush(new SolidColorBrush(sample.Foreground));
            texts.Add((fitted, rect.X, top, new SolidColorBrush(sample.Foreground)));
            painted++;
        }

        var bitmap = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, stride);
        bitmap.Freeze();

        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawImage(bitmap, new Rect(0, 0, width, height));

            foreach (var (panel, brush) in panels)
                dc.DrawRoundedRectangle(brush, null, panel, 5, 5);

            foreach (var (formatted, x, y, brush) in texts)
                dc.DrawText(formatted, new Point(x, y));
        }

        var target = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        target.Render(visual);
        target.Freeze();

        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(target));
        using var stream = new System.IO.MemoryStream();
        png.Save(stream);

        return new LayoutOutcome(target, stream.ToArray(), width, height, blocks.Count, painted, panelCount, photoish);
    }

    /// <summary>按原尺寸解码一张图片（回填必须用和 OCR 完全一致的像素坐标）。</summary>
    public static BitmapSource Decode(byte[] bytes)
    {
        using var stream = new System.IO.MemoryStream(bytes);
        var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        if (decoder.Frames.Count == 0) throw new InvalidOperationException("图片解码失败");
        var frame = decoder.Frames[0];
        frame.Freeze();
        return frame;
    }

    /// <summary>回填时只画一行：译文里的换行全部摊平成空格，避免把框撑爆。</summary>
    private static string NormalizeForPaint(string text)
    {
        var builder = new StringBuilder(text.Length);
        foreach (var ch in text.Replace("\r", " ").Replace("\n", " "))
        {
            if (char.IsWhiteSpace(ch))
            {
                if (builder.Length > 0 && builder[^1] != ' ') builder.Append(' ');
                continue;
            }
            builder.Append(ch);
        }
        return builder.ToString().Trim();
    }

    /// <summary>字号自适应：从原有字号估起，往小里收，直到放得进给定范围。</summary>
    private static FormattedText? FitText(
        string text, LayoutBlock block, double maxWidth, double maxHeight, Typeface typeface, double pixelsPerDip)
    {
        // OCR 的框是「墨迹」高度，不是字号：拉丁字母大约 0.72 em，CJK 大约 0.86 em。
        // 注意要用「单行高度」估字号，不能用整块高度——多行段落用整块高度会把字号估成 4 倍。
        double lineHeight = block.LineHeight > 0 ? block.LineHeight : block.H;
        double estimate = lineHeight / (MostlyCjk(block.Text) ? 0.86 : 0.72);
        double start = Math.Clamp(estimate, 7, 160);

        FormattedText Build(double size)
        {
            var formatted = new FormattedText(
                text,
                CultureInfo.CurrentUICulture,
                FlowDirection.LeftToRight,
                typeface,
                size,
                Brushes.Black,
                pixelsPerDip)
            {
                MaxTextWidth = Math.Max(8, maxWidth),
                TextAlignment = block.Centered ? TextAlignment.Center : TextAlignment.Left,
                Trimming = TextTrimming.None,
            };

            if (block.LineCount > 1 && block.LineHeight > 0)
                formatted.LineHeight = Math.Max(block.LineHeight, size * 1.02);

            return formatted;
        }

        double floor = Math.Min(start, 6.5);
        for (double size = start; size >= floor; size -= 0.5)
        {
            var candidate = Build(size);
            if (candidate.Height <= maxHeight) return candidate;
        }

        return Build(floor);   // 实在放不下：给最小字号，允许轻微溢出（比不显示好）
    }

    // ---------------------------------------------------------------- 3. 像素处理

    private readonly record struct RegionSample(Color Background, Color Foreground, bool Busy);

    /// <summary>
    /// 取区域信息：背景色（框外一圈的中位数）、文字色（框内与背景差异最大的一批像素）、
    /// 以及「背景复不复杂」（看框外一圈的明暗离散度：截图≈0，照片很大）。
    /// </summary>
    private static RegionSample SampleRegion(byte[] pixels, int stride, int width, int height, Rect rect)
    {
        int left = (int)Math.Floor(rect.X), top = (int)Math.Floor(rect.Y);
        int right = (int)Math.Ceiling(rect.Right), bottom = (int)Math.Ceiling(rect.Bottom);

        var ring = new List<(byte B, byte G, byte R)>(256);
        const int band = 3;
        for (int y = top; y < bottom; y++)
        {
            if (y < 0 || y >= height) continue;
            for (int k = 1; k <= band; k++)
            {
                AddPixel(ring, pixels, stride, width, height, left - k, y);
                AddPixel(ring, pixels, stride, width, height, right + k - 1, y);
            }
        }
        for (int x = left; x < right; x++)
        {
            if (x < 0 || x >= width) continue;
            for (int k = 1; k <= band; k++)
            {
                AddPixel(ring, pixels, stride, width, height, x, top - k);
                AddPixel(ring, pixels, stride, width, height, x, bottom + k - 1);
            }
        }

        Color background = ring.Count > 0 ? Median(ring) : Color.FromRgb(255, 255, 255);

        // 背景复不复杂：框外一圈里有多少像素明显偏离中位色。
        // 截图 / 纯色 / 平滑渐变几乎为 0；照片、纹理、花背景会超过一半。
        int outliers = 0;
        foreach (var pixel in ring)
        {
            if (Distance(Color.FromRgb(pixel.R, pixel.G, pixel.B), background) > 70) outliers++;
        }
        // 光看「明显偏离」还不够：深色照片整体都很暗，偏离幅度小但纹理很多。
        // 再加一个亮度四分位距（IQR）判据：截图/纯色≈0，照片通常 > 0.06。
        var lumas = new List<double>(ring.Count);
        foreach (var pixel in ring) lumas.Add(Luma(pixel.B, pixel.G, pixel.R));
        lumas.Sort();
        double q1 = lumas.Count > 0 ? lumas[(int)(lumas.Count * 0.25)] : 0;
        double q3 = lumas.Count > 0 ? lumas[Math.Min(lumas.Count - 1, (int)(lumas.Count * 0.75))] : 0;
        double iqr = q3 - q1;

        bool busy = ring.Count > 0 && (outliers > ring.Count * 0.45 || iqr > 0.06);
        if (debugRows) Console.WriteLine($"    ring: iqr={iqr:0.000} outliers={outliers}/{ring.Count} bg={background}");

        // 框内文字色：亮/暗两簇里离背景更远的那一簇（单取「最远 8%」会被照片里的极端像素带偏）
        var light = new List<(byte B, byte G, byte R)>(64);
        var dark = new List<(byte B, byte G, byte R)>(64);
        var inside = new List<(byte B, byte G, byte R, double Luma)>(256);

        int stepX = Math.Max(1, (right - left) / 240);
        int stepY = Math.Max(1, (bottom - top) / 80);
        for (int y = top; y < bottom; y += stepY)
        {
            if (y < 0 || y >= height) continue;
            for (int x = left; x < right; x += stepX)
            {
                if (x < 0 || x >= width) continue;
                int offset = y * stride + x * 4;
                byte b = pixels[offset], g = pixels[offset + 1], r = pixels[offset + 2];
                inside.Add((b, g, r, Luma(b, g, r)));
            }
        }

        Color foreground = Color.FromRgb(0, 0, 0);
        if (inside.Count > 0)
        {
            inside.Sort((a, b) => a.Luma.CompareTo(b.Luma));
            int take = Math.Max(1, inside.Count / 5);
            for (int i = 0; i < take; i++) dark.Add((inside[i].B, inside[i].G, inside[i].R));
            for (int i = inside.Count - take; i < inside.Count; i++) light.Add((inside[i].B, inside[i].G, inside[i].R));

            var darkMean = Average(dark);
            var lightMean = Average(light);

            double darkDistance = Distance(darkMean, background);
            double lightDistance = Distance(lightMean, background);

            foreground = darkDistance >= lightDistance ? darkMean : lightMean;
            if (Math.Max(darkDistance, lightDistance) < 60)
            {
                // 两边都不够远：按背景明暗直接给黑或白，保证能看清
                foreground = Luminance(background) > 0.55 ? Color.FromRgb(24, 24, 24) : Colors.White;
            }
        }

        return new RegionSample(background, foreground, busy);
    }

    private static byte Clamp8(double value) => (byte)Math.Clamp(Math.Round(value), 0, 255);

    /// <summary>
    /// 把矩形区域就地模糊（可分离 box blur）：照片上的文字被柔化到看不清，但底色和明暗还是这张照片。
    /// 取左右上下各多一个半径的边距参与计算，写回时只覆盖矩形内部，所以边缘不会出现硬切。
    /// </summary>
    private static void BlurRegion(byte[] pixels, int stride, int width, int height, Rect rect, int radius)
    {
        int x0 = Math.Clamp((int)Math.Floor(rect.X), 0, width);
        int x1 = Math.Clamp((int)Math.Ceiling(rect.Right), 0, width);
        int y0 = Math.Clamp((int)Math.Floor(rect.Y), 0, height);
        int y1 = Math.Clamp((int)Math.Ceiling(rect.Bottom), 0, height);
        if (x1 - x0 < 2 || y1 - y0 < 2) return;

        int sx0 = Math.Max(0, x0 - radius), sy0 = Math.Max(0, y0 - radius);
        int sx1 = Math.Min(width, x1 + radius), sy1 = Math.Min(height, y1 + radius);
        int sw = sx1 - sx0, sh = sy1 - sy0;
        if (sw < 2 || sh < 2) return;

        var source = new byte[sw * sh * 4];
        for (int y = 0; y < sh; y++)
            Buffer.BlockCopy(pixels, (sy0 + y) * stride + sx0 * 4, source, y * sw * 4, sw * 4);

        var horizontal = new byte[source.Length];
        var vertical = new byte[source.Length];

        // 水平方向滑动窗口
        for (int y = 0; y < sh; y++)
        {
            int row = y * sw * 4;
            int sumB = 0, sumG = 0, sumR = 0, count = 0;
            for (int x = 0; x <= Math.Min(radius, sw - 1); x++)
            {
                sumB += source[row + x * 4];
                sumG += source[row + x * 4 + 1];
                sumR += source[row + x * 4 + 2];
                count++;
            }

            for (int x = 0; x < sw; x++)
            {
                horizontal[row + x * 4] = (byte)(sumB / count);
                horizontal[row + x * 4 + 1] = (byte)(sumG / count);
                horizontal[row + x * 4 + 2] = (byte)(sumR / count);
                horizontal[row + x * 4 + 3] = 255;

                int remove = x - radius;
                int add = x + radius + 1;
                if (remove >= 0 && remove < sw)
                {
                    sumB -= source[row + remove * 4];
                    sumG -= source[row + remove * 4 + 1];
                    sumR -= source[row + remove * 4 + 2];
                    count--;
                }
                if (add >= 0 && add < sw)
                {
                    sumB += source[row + add * 4];
                    sumG += source[row + add * 4 + 1];
                    sumR += source[row + add * 4 + 2];
                    count++;
                }
            }
        }

        // 垂直方向滑动窗口
        for (int x = 0; x < sw; x++)
        {
            int sumB = 0, sumG = 0, sumR = 0, count = 0;
            for (int y = 0; y <= Math.Min(radius, sh - 1); y++)
            {
                int o = (y * sw + x) * 4;
                sumB += horizontal[o];
                sumG += horizontal[o + 1];
                sumR += horizontal[o + 2];
                count++;
            }

            for (int y = 0; y < sh; y++)
            {
                int o = (y * sw + x) * 4;
                vertical[o] = (byte)(sumB / count);
                vertical[o + 1] = (byte)(sumG / count);
                vertical[o + 2] = (byte)(sumR / count);
                vertical[o + 3] = 255;

                int remove = y - radius;
                int add = y + radius + 1;
                if (remove >= 0 && remove < sh)
                {
                    int r = (remove * sw + x) * 4;
                    sumB -= horizontal[r];
                    sumG -= horizontal[r + 1];
                    sumR -= horizontal[r + 2];
                    count--;
                }
                if (add >= 0 && add < sh)
                {
                    int a = (add * sw + x) * 4;
                    sumB += horizontal[a];
                    sumG += horizontal[a + 1];
                    sumR += horizontal[a + 2];
                    count++;
                }
            }
        }

        // 写回时在矩形边缘做羽化：边界处保留原像素、往里逐渐过渡到模糊结果，避免出现生硬的方块接缝
        int featherWidth = (int)Math.Clamp(Math.Min(x1 - x0, y1 - y0) * 0.22, 2, 24);
        for (int y = y0; y < y1; y++)
        {
            double wy = Math.Min(1.0, Math.Min(y - y0, y1 - 1 - y) / (double)featherWidth);
            int rowFrom = (y - sy0) * sw;
            int rowTo = y * stride;
            for (int x = x0; x < x1; x++)
            {
                double wx = Math.Min(1.0, Math.Min(x - x0, x1 - 1 - x) / (double)featherWidth);
                double weight = Math.Max(0, Math.Min(wx, wy));
                int from = (rowFrom + (x - sx0)) * 4;
                int to = rowTo + x * 4;
                pixels[to] = (byte)(pixels[to] * (1 - weight) + vertical[from] * weight);
                pixels[to + 1] = (byte)(pixels[to + 1] * (1 - weight) + vertical[from + 1] * weight);
                pixels[to + 2] = (byte)(pixels[to + 2] * (1 - weight) + vertical[from + 2] * weight);
                pixels[to + 3] = 255;
            }
        }
    }

    /// <summary>按行取左右两侧的背景色做水平插值填充，再轻微竖直平滑，避免出现色带接缝。</summary>
    private static void FillRowWise(byte[] pixels, int stride, int width, int height, Rect rect, Color fallback)
    {
        int left = (int)Math.Floor(rect.X), top = (int)Math.Floor(rect.Y);
        int right = (int)Math.Ceiling(rect.Right), bottom = (int)Math.Ceiling(rect.Bottom);
        if (right <= left || bottom <= top) return;

        var leftColors = new double[bottom - top, 3];
        var rightColors = new double[bottom - top, 3];

        for (int y = top; y < bottom; y++)
        {
            if (y < 0 || y >= height) continue;
            for (int c = 0; c < 3; c++)
            {
                leftColors[y - top, c] = SideAverage(pixels, stride, width, height, left, y, -1, c, fallback);
                rightColors[y - top, c] = SideAverage(pixels, stride, width, height, right - 1, y, +1, c, fallback);
            }
        }

        for (int y = top; y < bottom; y++)
        {
            if (y < 0 || y >= height) continue;
            int row = y - top;
            for (int x = left; x < right; x++)
            {
                if (x < 0 || x >= width) continue;
                double t = (right - left) <= 1 ? 0.5 : (x - left) / (double)(right - left);
                int offset = y * stride + x * 4;
                pixels[offset] = (byte)Math.Round(leftColors[row, 0] * (1 - t) + rightColors[row, 0] * t);
                pixels[offset + 1] = (byte)Math.Round(leftColors[row, 1] * (1 - t) + rightColors[row, 1] * t);
                pixels[offset + 2] = (byte)Math.Round(leftColors[row, 2] * (1 - t) + rightColors[row, 2] * t);
                pixels[offset + 3] = 255;
            }
        }

        // 竖直方向 1 像素的平滑：只动框内，避免跨过边界把外面的内容也糊掉
        int areaHeight = bottom - top;
        if (areaHeight < 3) return;
        var snapshot = new byte[(right - left) * 4];
        for (int y = top + 1; y < bottom - 1; y++)
        {
            if (y < 0 || y >= height) continue;
            int offset = y * stride + left * 4;
            if (offset < 0 || offset + snapshot.Length > pixels.Length) continue;
            Buffer.BlockCopy(pixels, offset, snapshot, 0, snapshot.Length);

            int up = (y - 1) * stride + left * 4;
            int down = (y + 1) * stride + left * 4;
            for (int x = 0; x < right - left; x++)
            {
                for (int c = 0; c < 3; c++)
                {
                    int index = x * 4 + c;
                    pixels[offset + index] = (byte)((pixels[up + index] + snapshot[index] * 2 + pixels[down + index]) / 4);
                }
            }
        }
    }

    private static double SideAverage(byte[] pixels, int stride, int width, int height, int x, int y, int direction, int channel, Color fallback)
    {
        double sum = 0;
        int count = 0;
        for (int k = 1; k <= 4; k++)
        {
            int sampleX = x + direction * k;
            if (sampleX < 0 || sampleX >= width || y < 0 || y >= height) continue;
            int offset = y * stride + sampleX * 4;
            sum += channel switch { 0 => pixels[offset], 1 => pixels[offset + 1], _ => pixels[offset + 2] };
            count++;
        }

        if (count == 0)
            return channel switch { 0 => fallback.B, 1 => fallback.G, _ => fallback.R };
        return sum / count;
    }

    private static void AddPixel(List<(byte B, byte G, byte R)> list, byte[] pixels, int stride, int width, int height, int x, int y)
    {
        if (x < 0 || y < 0 || x >= width || y >= height) return;
        int offset = y * stride + x * 4;
        list.Add((pixels[offset], pixels[offset + 1], pixels[offset + 2]));
    }

    private static Color Median(List<(byte B, byte G, byte R)> colors)
    {
        var bs = new byte[colors.Count];
        var gs = new byte[colors.Count];
        var rs = new byte[colors.Count];
        for (int i = 0; i < colors.Count; i++)
        {
            bs[i] = colors[i].B; gs[i] = colors[i].G; rs[i] = colors[i].R;
        }
        Array.Sort(bs); Array.Sort(gs); Array.Sort(rs);
        int middle = colors.Count / 2;
        return Color.FromRgb(rs[middle], gs[middle], bs[middle]);
    }

    private static Color Average(List<(byte B, byte G, byte R)> colors)
    {
        if (colors.Count == 0) return Colors.Black;
        long sb = 0, sg = 0, sr = 0;
        foreach (var (b, g, r) in colors) { sb += b; sg += g; sr += r; }
        return Color.FromRgb((byte)(sr / colors.Count), (byte)(sg / colors.Count), (byte)(sb / colors.Count));
    }

    private static double Distance(Color a, Color b)
        => Math.Abs(a.R - b.R) + Math.Abs(a.G - b.G) + Math.Abs(a.B - b.B);

    private static double Luma(byte b, byte g, byte r) => (0.299 * r + 0.587 * g + 0.114 * b) / 255.0;

    private static double Luminance(Color color) => Luma(color.B, color.G, color.R);

    private static double Median(IEnumerable<double> values)
    {
        var array = values.ToArray();
        if (array.Length == 0) return 0;
        Array.Sort(array);
        return array[array.Length / 2];
    }

    private static Rect Clamp(Rect rect, int width, int height)
    {
        double left = Math.Clamp(rect.X, 0, width);
        double top = Math.Clamp(rect.Y, 0, height);
        double right = Math.Clamp(rect.Right, 0, width);
        double bottom = Math.Clamp(rect.Bottom, 0, height);
        return new Rect(left, top, Math.Max(0, right - left), Math.Max(0, bottom - top));
    }

    private static bool MostlyCjk(string text)
    {
        int cjk = 0, letters = 0;
        foreach (var ch in text)
        {
            if (!char.IsLetter(ch)) continue;
            letters++;
            if (ch >= 0x2E80) cjk++;
        }
        return letters > 0 && cjk * 2 > letters;
    }

    // ---------------------------------------------------------------- 内部结构

    /// <summary>视觉上的一行（或一行里被大间隙切开的一段）。</summary>
    private sealed class Row
    {
        public readonly List<OcrWordBox> Words;

        public Row(OcrWordBox word) => Words = new List<OcrWordBox> { word };
        public Row(List<OcrWordBox> words) => Words = words;

        public double Left => Words.Min(w => w.X);
        public double Right => Words.Max(w => w.X + w.Width);
        public double Top => Words.Min(w => w.Y);
        public double Bottom => Words.Max(w => w.Y + w.Height);
        public double Width => Math.Max(1, Right - Left);
        public double Height => Math.Max(1, Bottom - Top);
        public double CenterY => Top + Height / 2;

        public string BuildText()
        {
            var builder = new StringBuilder();
            OcrWordBox? previous = null;
            foreach (var word in Words.OrderBy(w => w.X))
            {
                if (previous is not null && NeedSpace(previous.Text, word.Text)) builder.Append(' ');
                builder.Append(word.Text);
                previous = word;
            }
            return builder.ToString();
        }

        private static bool NeedSpace(string left, string right)
        {
            if (left.Length == 0 || right.Length == 0) return false;
            char a = left[^1], b = right[0];
            bool aCjk = a >= 0x2E80, bCjk = b >= 0x2E80;
            if (aCjk && bCjk) return false;
            if (aCjk != bCjk) return false;               // 中英混排时不额外补空格
            return true;
        }
    }

    /// <summary>若干相邻行组成的段落。</summary>
    private sealed class Block
    {
        private readonly List<Row> _rows = new();

        public Block(Row row) => _rows.Add(row);

        public double Left => _rows.Min(r => r.Left);
        public double Right => _rows.Max(r => r.Right);
        public double Top => _rows[0].Top;
        public double Bottom => _rows[^1].Bottom;
        public double Width => Math.Max(1, Right - Left);
        public double Height => Math.Max(1, Bottom - Top);
        public double LineHeight => _rows.Average(r => r.Height);

        public bool CanAppend(Row next)
        {
            if (_rows.Count >= MaxRowsPerBlock) return false;
            if (next.Top < Top) return false;                       // 只往下合并
            if (next.Top < Bottom - LineHeight * 0.3) return false; // 已经和本块的内容重叠了 → 另一块

            double lineHeight = LineHeight;
            double gap = next.Top - Bottom;
            if (gap > lineHeight * 0.75) return false;              // 行距太大 → 另一段

            double overlap = Math.Min(Right, next.Right) - Math.Max(Left, next.Left);
            if (overlap < Math.Min(Width, next.Width) * 0.25) return false;

            if (Math.Abs(next.Height - lineHeight) > lineHeight * 0.5) return false;   // 字号差太多 → 不是同一段
            return true;
        }

        public void Append(Row row) => _rows.Add(row);

        public LayoutBlock? ToLayoutBlock()
        {
            var text = string.Join(" ", _rows.Select(r => r.BuildText()).Where(t => t.Length > 0)).Trim();
            if (text.Length == 0) return null;
            if (!text.Any(char.IsLetter)) return null;              // 纯数字/符号（页码、装饰线）不动它

            bool centered = false;
            if (_rows.Count >= 2)
            {
                double center = (Left + Right) / 2;
                centered = _rows.All(r =>
                {
                    double rowCenter = (r.Left + r.Right) / 2;
                    return Math.Abs(rowCenter - center) <= Math.Max(3, Width * 0.06);
                });
            }

            return new LayoutBlock(text, Left, Top, Width, Height, LineHeight, _rows.Count, centered);
        }
    }
}
