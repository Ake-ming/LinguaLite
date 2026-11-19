using System.IO;
using System.Security.Cryptography;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace LinguaLite.Core;

/// <summary>
/// 一张待翻译（或待 OCR）的图片：负责把各种来源的图压到合适大小、编码成 data URL 给多模态模型用。
/// 只在粘贴 / 拖入图片时创建一次，之后复用同一份字节，重复翻译不会重新编码。
/// </summary>
public sealed class ImagePayload
{
    /// <summary>送给模型前把长边压到这个像素以内（既省 token 又不影响识图）。</summary>
    public const int MaxEdge = 1600;

    /// <summary>系统 OCR 对太小的字识别率明显变差：长边小于这个值就先放大再识别。</summary>
    public const int OcrMinEdge = 1600;

    /// <summary>放大后的长边上限（再大只会更慢，不会更准）。</summary>
    public const int OcrMaxEdge = 3000;

    /// <summary>编码后超过这个大小就改存 JPEG（PNG 处理照片会很大）。</summary>
    public const long MaxPngBytes = 2_000_000;

    private ImagePayload(byte[] bytes, string mimeType, int width, int height, string fileName)
    {
        Bytes = bytes;
        MimeType = mimeType;
        Width = width;
        Height = height;
        FileName = fileName ?? "";
    }

    public byte[] Bytes { get; }
    public string MimeType { get; }
    public int Width { get; }
    public int Height { get; }
    public string FileName { get; }

    public long SizeBytes => Bytes.LongLength;

    /// <summary>OpenAI 兼容接口的图片写法：data:image/png;base64,xxxx。</summary>
    public string DataUrl => "data:" + MimeType + ";base64," + Convert.ToBase64String(Bytes);

    /// <summary>图片内容指纹，用来缓存同一张图的 OCR 结果。</summary>
    public string Fingerprint
    {
        get
        {
            Span<byte> hash = stackalloc byte[32];
            SHA256.HashData(Bytes, hash);
            return Convert.ToHexString(hash)[..16];
        }
    }

    public string SizeText => SizeBytes >= 1024 * 1024
        ? $"{SizeBytes / 1024.0 / 1024.0:0.0} MB"
        : $"{Math.Max(1, SizeBytes / 1024)} KB";

    public string Summary => $"{Width}×{Height} · {SizeText}";

    /// <summary>OCR 传给系统时用的扩展名。</summary>
    public string Extension => MimeType.Contains("jpeg", StringComparison.OrdinalIgnoreCase) ? ".jpg" : ".png";

    /// <summary>界面缩略图用（解码到小尺寸，不占内存）。</summary>
    public BitmapSource ToThumbnail(int decodeWidth = 96)
    {
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.DecodePixelWidth = Math.Max(16, decodeWidth);
        image.StreamSource = new MemoryStream(Bytes);
        image.EndInit();
        image.Freeze();
        return image;
    }

    /// <summary>从磁盘加载（拖入文件、剪贴板里的图片文件都走这里）。</summary>
    public static ImagePayload FromFile(string path)
    {
        var bytes = File.ReadAllBytes(path);
        var decoded = Decode(bytes, Path.GetFileName(path));
        if (decoded is not null) return decoded;

        // 解码不了（少见格式）就原样保留字节，让模型自己试
        return new ImagePayload(bytes, GuessMime(Path.GetExtension(path)), 0, 0, Path.GetFileName(path));
    }

    public static ImagePayload? FromBytes(byte[] bytes, string fileName = "")
    {
        if (bytes is null || bytes.Length == 0) return null;
        return Decode(bytes, fileName) ?? new ImagePayload(bytes, GuessMime(Path.GetExtension(fileName)), 0, 0, fileName);
    }

    /// <summary>剪贴板里的图片（BitmapSource / DIB）走这里。</summary>
    public static ImagePayload? FromBitmapSource(BitmapSource source, string fileName = "")
    {
        if (source is null) return null;

        var frame = Normalize(source);
        if (frame is null) return null;

        var encoded = Encode(frame);
        return new ImagePayload(encoded.Bytes, encoded.MimeType, frame.PixelWidth, frame.PixelHeight, fileName);
    }

    private static ImagePayload? Decode(byte[] bytes, string fileName)
    {
        try
        {
            using var stream = new MemoryStream(bytes);
            var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            if (decoder.Frames.Count == 0) return null;

            var frame = Normalize(decoder.Frames[0]);
            if (frame is null) return null;

            var encoded = Encode(frame);
            return new ImagePayload(encoded.Bytes, encoded.MimeType, frame.PixelWidth, frame.PixelHeight, fileName);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>统一成 32 位 BGRA、必要时等比缩小，避免后续编码/转换各走一条分支。</summary>
    private static BitmapSource? Normalize(BitmapSource source)
    {
        try
        {
            BitmapSource current = source;

            int maxEdge = Math.Max(current.PixelWidth, current.PixelHeight);
            if (maxEdge > MaxEdge)
            {
                double scale = MaxEdge / (double)maxEdge;
                var scaled = new TransformedBitmap(current, new ScaleTransform(scale, scale));
                scaled.Freeze();
                current = scaled;
            }

            if (current.Format != PixelFormats.Bgra32 && current.Format != PixelFormats.Bgr32)
            {
                var converted = new FormatConvertedBitmap();
                converted.BeginInit();
                converted.Source = current;
                converted.DestinationFormat = PixelFormats.Bgra32;
                converted.EndInit();
                converted.Freeze();
                current = converted;
            }

            return current;
        }
        catch
        {
            return null;
        }
    }

    private static (byte[] Bytes, string MimeType) Encode(BitmapSource frame)
    {
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(frame));
        using (var stream = new MemoryStream())
        {
            png.Save(stream);
            var bytes = stream.ToArray();
            if (bytes.LongLength <= MaxPngBytes) return (bytes, "image/png");
        }

        // PNG 太大（照片类图片）→ 换成 JPEG，透明区域铺白底
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(Brushes.White, null, new System.Windows.Rect(0, 0, frame.PixelWidth, frame.PixelHeight));
            dc.DrawImage(frame, new System.Windows.Rect(0, 0, frame.PixelWidth, frame.PixelHeight));
        }

        var rendered = new RenderTargetBitmap(frame.PixelWidth, frame.PixelHeight, 96, 96, PixelFormats.Pbgra32);
        rendered.Render(visual);
        rendered.Freeze();

        var jpeg = new JpegBitmapEncoder { QualityLevel = 88 };
        jpeg.Frames.Add(BitmapFrame.Create(rendered));
        using (var stream = new MemoryStream())
        {
            jpeg.Save(stream);
            return (stream.ToArray(), "image/jpeg");
        }
    }

    private static string GuessMime(string extension) => (extension ?? "").ToLowerInvariant() switch
    {
        ".jpg" or ".jpeg" => "image/jpeg",
        ".gif" => "image/gif",
        ".bmp" => "image/bmp",
        ".webp" => "image/webp",
        _ => "image/png",
    };

    /// <summary>是不是一张可以贴的图片文件。</summary>
    public static bool IsImageFile(string path)
    {
        return (Path.GetExtension(path) ?? "").ToLowerInvariant() is ".png" or ".jpg" or ".jpeg" or ".bmp" or ".gif" or ".webp" or ".tif" or ".tiff";
    }

    /// <summary>
    /// 交给系统 OCR 用的字节：小图先放大（实测 760px 宽的截图会把「Release」整个丢掉，
    /// 放大到 1500px 就全对了）。已经够大就原样返回，不浪费这 100ms。
    /// </summary>
    public (byte[] Bytes, string Extension) ForOcr()
    {
        int maxEdge = Math.Max(Width, Height);
        if (maxEdge == 0 || maxEdge >= OcrMinEdge) return (Bytes, Extension);

        try
        {
            var source = new BitmapImage();
            source.BeginInit();
            source.CacheOption = BitmapCacheOption.OnLoad;
            source.StreamSource = new MemoryStream(Bytes);
            source.EndInit();
            source.Freeze();

            double scale = Math.Min(2.0, OcrMaxEdge / (double)maxEdge);
            if (scale <= 1.05) return (Bytes, Extension);

            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                double w = source.PixelWidth * scale;
                double h = source.PixelHeight * scale;
                dc.DrawRectangle(Brushes.White, null, new System.Windows.Rect(0, 0, w, h));   // 透明区域铺白，避免被识别成黑块
                dc.DrawImage(source, new System.Windows.Rect(0, 0, w, h));
            }

            var rendered = new RenderTargetBitmap(
                (int)Math.Round(source.PixelWidth * scale),
                (int)Math.Round(source.PixelHeight * scale),
                96, 96, PixelFormats.Pbgra32);
            rendered.Render(visual);
            rendered.Freeze();

            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(rendered));
            using var stream = new MemoryStream();
            png.Save(stream);
            return (stream.ToArray(), ".png");
        }
        catch
        {
            return (Bytes, Extension);   // 放大失败就用原图，不影响 OCR 本身
        }
    }
}
