using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;

namespace LinguaLite.Core;

/// <summary>一次擦除的结果：改好的 PNG 字节 + 用时。</summary>
public sealed record EraseResult(byte[] Png, long ElapsedMs, int Patches);

/// <summary>
/// 「文字擦除」外挂的桥：主程序不引用 ONNX，也不常驻加载模型。
/// <para>只有用户开着「按原图排版」、并且真的走到图片翻译时，才会去启动
/// <c>Plugins\Inpaint\</c> 里那个独立的小程序；没装插件就返回 null，上层自动回落到
/// 「模糊 + 同色底板」的老做法，不会报错、不影响其它功能。</para>
/// <para>插件目录结构：<c>Inpaint.dll / Inpaint.exe、onnxruntime.dll、models\migan.onnx</c>
/// （MI-GAN 512，MIT，约 28 MB）。模型缺失时同样当作「不可用」。</para>
/// </summary>
public static class InpaintBridge
{
    private const string RelativeFolder = "Plugins/Inpaint";
    private const string ModelFileName = "migan.onnx";

    /// <summary>插件是否就位：可执行文件、运行时、模型三样齐了才算。</summary>
    public static bool IsAvailable => Locate() is not null;

    public static string PluginFolder => Path.Combine(AppPaths.Root, "Plugins", "Inpaint");

    /// <summary>插件缺什么（给设置面板/状态栏用一句话说明）。</summary>
    public static string Status
    {
        get
        {
            var folder = PluginFolder;
            if (!Directory.Exists(folder)) return "未安装（把 Plugins\\Inpaint 放进程目录即可）";

            var entry = Locate();
            if (entry is null) return "缺少 Inpaint.dll / Inpaint.exe 或 onnxruntime.dll";

            if (!File.Exists(Path.Combine(folder, "models", ModelFileName)))
                return "缺少 models\\migan.onnx（约 28 MB）";

            return "已就位";
        }
    }

    /// <summary>
    /// 把 <paramref name="rects"/> 这些区域里的文字擦掉，返回处理后的 PNG。
    /// 插件不可用、超时、报错一律返回 null（调用方保持原样）。
    /// </summary>
    public static async Task<EraseResult?> TryEraseAsync(
        byte[] pngBytes, IReadOnlyList<(double X, double Y, double W, double H)> rects, CancellationToken ct)
    {
        var entry = Locate();
        if (entry is null || rects.Count == 0) return null;

        var modelPath = Path.Combine(PluginFolder, "models", ModelFileName);
        if (!File.Exists(modelPath)) return null;

        var folder = Path.Combine(Path.GetTempPath(), "LinguaLite", "inpaint");
        Directory.CreateDirectory(folder);
        var stamp = Guid.NewGuid().ToString("n");
        var inPath = Path.Combine(folder, "in-" + stamp + ".png");
        var outPath = Path.Combine(folder, "out-" + stamp + ".png");
        var rectsPath = Path.Combine(folder, "rects-" + stamp + ".json");

        try
        {
            await File.WriteAllBytesAsync(inPath, pngBytes, ct).ConfigureAwait(false);
            await File.WriteAllTextAsync(rectsPath, BuildRectsJson(rects), new UTF8Encoding(false), ct).ConfigureAwait(false);

            var psi = new ProcessStartInfo(entry.Value.FileName)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
                WorkingDirectory = Path.GetDirectoryName(entry.Value.FileName) ?? PluginFolder,
            };

            foreach (var argument in entry.Value.PrefixArguments) psi.ArgumentList.Add(argument);
            psi.ArgumentList.Add("--in");
            psi.ArgumentList.Add(inPath);
            psi.ArgumentList.Add("--out");
            psi.ArgumentList.Add(outPath);
            psi.ArgumentList.Add("--rects-file");
            psi.ArgumentList.Add(rectsPath);
            psi.ArgumentList.Add("--model");
            psi.ArgumentList.Add(modelPath);

            var watch = Stopwatch.StartNew();
            using var process = new Process { StartInfo = psi };
            if (!process.Start()) return null;

            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(180));
            try
            {
                await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                try { process.Kill(entireProcessTree: true); } catch { /* 忽略 */ }
                return null;
            }

            watch.Stop();
            _ = await stderr.ConfigureAwait(false);

            if (process.ExitCode != 0 || !File.Exists(outPath))
                return null;

            var result = await File.ReadAllBytesAsync(outPath, ct).ConfigureAwait(false);
            var patches = ParsePatchCount(await stdout.ConfigureAwait(false));
            return new EraseResult(result, watch.ElapsedMilliseconds, patches);
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch
        {
            return null;
        }
        finally
        {
            foreach (var path in new[] { inPath, outPath, rectsPath })
            {
                try { File.Delete(path); } catch { /* 临时文件删不掉不影响结果 */ }
            }
        }
    }

    /// <summary>找入口：优先 Inpaint.exe（apphost，双击就能跑），否则用 dotnet Inpaint.dll。</summary>
    private static (string FileName, string[] PrefixArguments)? Locate()
    {
        var folder = PluginFolder;
        if (!Directory.Exists(folder)) return null;
        if (!File.Exists(Path.Combine(folder, "onnxruntime.dll"))) return null;

        var exe = Path.Combine(folder, "Inpaint.exe");
        if (File.Exists(exe)) return (exe, Array.Empty<string>());

        var dll = Path.Combine(folder, "Inpaint.dll");
        if (File.Exists(dll)) return ("dotnet", new[] { dll });

        return null;
    }

    private static string BuildRectsJson(IReadOnlyList<(double X, double Y, double W, double H)> rects)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartArray();
            foreach (var (x, y, w, h) in rects)
            {
                writer.WriteStartArray();
                writer.WriteNumberValue(Math.Round(x));
                writer.WriteNumberValue(Math.Round(y));
                writer.WriteNumberValue(Math.Round(w));
                writer.WriteNumberValue(Math.Round(h));
                writer.WriteEndArray();
            }
            writer.WriteEndArray();
        }
        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private static int ParsePatchCount(string stdout)
    {
        if (string.IsNullOrWhiteSpace(stdout)) return 0;
        try
        {
            using var doc = JsonDocument.Parse(stdout.Trim());
            return doc.RootElement.TryGetProperty("patches", out var patches) && patches.TryGetInt32(out var value)
                ? value
                : 0;
        }
        catch
        {
            return 0;
        }
    }
}
