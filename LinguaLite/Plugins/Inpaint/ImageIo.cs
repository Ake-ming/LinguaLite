using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace LinguaLite.Plugins.Inpaint;

/// <summary>读写 PNG，统一成 32 位 BGRA，方便按像素干活。</summary>
internal static class ImageIo
{
    public static byte[] Load(string path, out int width, out int height)
    {
        using var stream = File.OpenRead(path);
        var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        if (decoder.Frames.Count == 0) throw new InvalidOperationException("图片解码失败");

        var frame = decoder.Frames[0];
        width = frame.PixelWidth;
        height = frame.PixelHeight;

        System.Windows.Media.Imaging.BitmapSource converted = frame.Format == PixelFormats.Bgra32
            ? frame
            : new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);

        var pixels = new byte[width * height * 4];
        converted.CopyPixels(pixels, width * 4, 0);
        return pixels;
    }

    public static void Save(string path, byte[] pixels, int width, int height)
    {
        var bitmap = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));

        var folder = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);

        using var stream = File.Create(path);
        encoder.Save(stream);
    }
}
