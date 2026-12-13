using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace LinguaLite.Core;

/// <summary>OCR 识别出的一个词（或 CJK 单字）及其在图片里的像素位置。</summary>
public sealed record OcrWordBox(string Text, double X, double Y, double Width, double Height);

/// <summary>系统 OCR 的结果。Words 只有要求带坐标时才会有值（图片排版用）。</summary>
public sealed record OcrOutcome(
    bool Ok,
    string Text,
    string Language,
    long ElapsedMs,
    string Error,
    IReadOnlyList<OcrWordBox>? Words = null,
    int PixelWidth = 0,
    int PixelHeight = 0)
{
    public static OcrOutcome Failure(string error) => new(false, "", "", 0, error);
}

/// <summary>
/// 调用 Windows 自带的 OCR 引擎（Windows.Media.Ocr）。
///
/// 为什么不当场在 .NET 8 里调用：WinRT 投影需要 Microsoft.Windows.SDK.NET（离线环境下装不上，
/// 而且那是十几 MB 的程序集，和「轻量」相冲突）。这里改用一个更省的办法：把图片放到临时目录，
/// 交给系统自带的 Windows PowerShell 5.1 跑一段固定的脚本（它天生能直接用 Windows.Media.Ocr），
/// 拿回 JSON。整段脚本是我们自己的固定文本，不读用户的任何输入当代码，只传一个临时文件路径。
///
/// 只在这两种情况下才会被调用：当前模型不支持图片输入（或用户主动要求），所以正常翻译不会产生额外开销。
/// </summary>
public static class SystemOcr
{
    private const int TimeoutMs = 25000;

    /// <summary>系统里有没有可用的 PowerShell（Windows 10/11 默认都有）。</summary>
    public static bool IsAvailable => File.Exists(PowerShellPath);

    private static string PowerShellPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "WindowsPowerShell", "v1.0", "powershell.exe");

    /// <summary>把图片字节交给系统 OCR，返回识别到的文字（已做中文空格清理）。</summary>
    public static async Task<OcrOutcome> RecognizeAsync(byte[] imageBytes, string extension, CancellationToken ct)
    {
        if (!IsAvailable) return OcrOutcome.Failure("找不到 Windows PowerShell，无法使用系统 OCR");
        if (imageBytes is null || imageBytes.Length == 0) return OcrOutcome.Failure("图片内容为空");

        var suffix = NormalizeExtension(extension);
        var folder = Path.Combine(Path.GetTempPath(), "LinguaLite");
        var path = Path.Combine(folder, "ocr-" + Guid.NewGuid().ToString("n") + suffix);

        try
        {
            Directory.CreateDirectory(folder);
            await File.WriteAllBytesAsync(path, imageBytes, ct).ConfigureAwait(false);
            return await RunScriptAsync(path, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return OcrOutcome.Failure("已取消");
        }
        catch (Exception ex)
        {
            return OcrOutcome.Failure(ex.Message);
        }
        finally
        {
            try { File.Delete(path); } catch { /* 临时文件删不掉不影响结果 */ }
        }
    }

    /// <summary>
    /// 对磁盘上已有的图片直接跑系统 OCR（不复制、不搬家）。
    /// 正常翻译流程走 <see cref="RecognizeAsync"/>（字节进、结果出），这个入口给内部测试和「已经有文件路径」的场景用。
    /// </summary>
    public static async Task<OcrOutcome> RecognizeFileAsync(string imagePath, CancellationToken ct)
    {
        if (!IsAvailable) return OcrOutcome.Failure("找不到 Windows PowerShell，无法使用系统 OCR");
        if (string.IsNullOrWhiteSpace(imagePath) || !File.Exists(imagePath))
            return OcrOutcome.Failure("图片文件不存在");

        try
        {
            return await RunScriptAsync(imagePath, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return OcrOutcome.Failure("已取消");
        }
        catch (Exception ex)
        {
            return OcrOutcome.Failure(ex.Message);
        }
    }

    private static string NormalizeExtension(string extension)
    {
        extension = (extension ?? "").Trim();
        if (extension.Length == 0) return ".png";
        if (!extension.StartsWith('.')) extension = "." + extension;
        return extension.ToLowerInvariant() switch
        {
            ".png" or ".jpg" or ".jpeg" or ".bmp" or ".gif" or ".tif" or ".tiff" => extension.ToLowerInvariant(),
            _ => ".png",
        };
    }

    private static async Task<OcrOutcome> RunScriptAsync(string imagePath, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        string scriptPath;
        try
        {
            scriptPath = await WriteScriptAsync(ct).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            return OcrOutcome.Failure("写入 OCR 脚本失败：" + ex.Message);
        }

        var psi = new ProcessStartInfo(PowerShellPath)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        psi.ArgumentList.Add("-NoProfile");
        psi.ArgumentList.Add("-NonInteractive");
        psi.ArgumentList.Add("-ExecutionPolicy");
        psi.ArgumentList.Add("Bypass");
        psi.ArgumentList.Add("-File");
        psi.ArgumentList.Add(scriptPath);
        psi.ArgumentList.Add("-Path");
        psi.ArgumentList.Add(imagePath);

        using var process = new Process { StartInfo = psi };
        try
        {
            process.Start();
        }
        catch (Exception ex)
        {
            return OcrOutcome.Failure("启动 PowerShell 失败：" + ex.Message);
        }

        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeoutMs);

        try
        {
            await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); } catch { /* 忽略 */ }
            return OcrOutcome.Failure(ct.IsCancellationRequested ? "已取消" : "系统 OCR 超时");
        }

        string output = (await stdout.ConfigureAwait(false))?.Trim() ?? "";
        string error = (await stderr.ConfigureAwait(false))?.Trim() ?? "";
        sw.Stop();

        // 脚本只会输出一行 JSON；保险起见取最后一个 { 开头、} 结尾的片段
        int start = output.IndexOf('{');
        int end = output.LastIndexOf('}');
        if (start < 0 || end <= start)
            return OcrOutcome.Failure(error.Length > 0 ? error : "系统 OCR 没有返回结果");

        var json = output[start..(end + 1)];
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            bool ok = root.TryGetProperty("ok", out var okElement) && okElement.ValueKind == JsonValueKind.True;
            if (!ok)
            {
                var message = root.TryGetProperty("error", out var errElement) && errElement.ValueKind == JsonValueKind.String
                    ? errElement.GetString() ?? "系统 OCR 失败"
                    : "系统 OCR 失败";
                return OcrOutcome.Failure(message);
            }

            string text = root.TryGetProperty("text", out var textElement) && textElement.ValueKind == JsonValueKind.String
                ? textElement.GetString() ?? ""
                : "";
            string lang = root.TryGetProperty("lang", out var langElement) && langElement.ValueKind == JsonValueKind.String
                ? langElement.GetString() ?? ""
                : "";

            int pixelWidth = ReadInt(root, "w");
            int pixelHeight = ReadInt(root, "h");

            var words = new List<OcrWordBox>();
            if (root.TryGetProperty("words", out var wordsElement) && wordsElement.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in wordsElement.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object) continue;
                    if (!item.TryGetProperty("t", out var tElement) || tElement.ValueKind != JsonValueKind.String) continue;

                    var word = (tElement.GetString() ?? "").Trim();
                    if (word.Length == 0) continue;

                    words.Add(new OcrWordBox(
                        word,
                        ReadDouble(item, "x"),
                        ReadDouble(item, "y"),
                        ReadDouble(item, "w"),
                        ReadDouble(item, "h")));

                    if (words.Count >= 1500) break;
                }
            }

            return new OcrOutcome(true, Tidy(text), lang, sw.ElapsedMilliseconds, "", words, pixelWidth, pixelHeight);
        }
        catch (JsonException)
        {
            return OcrOutcome.Failure("系统 OCR 返回了无法解析的内容");
        }
    }

    /// <summary>
    /// 把 OCR 脚本写到临时目录（带 BOM 的 UTF-8，PowerShell 5.1 才认得中文）。
    /// 用 -File 而不是 -EncodedCommand：实测同一条脚本后者要慢 1–2 秒。
    /// </summary>
    private static async Task<string> WriteScriptAsync(CancellationToken ct)
    {
        var folder = Path.Combine(Path.GetTempPath(), "LinguaLite");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, "ocr.ps1");
        await File.WriteAllTextAsync(path, Script, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true), ct).ConfigureAwait(false);
        return path;
    }

    private const string Script =
"""
param([string]$Path)
$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [Text.Encoding]::UTF8
try {
    Add-Type -AssemblyName System.Runtime.WindowsRuntime
    $asTask = ([System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object {
        $_.Name -eq 'AsTask' -and $_.GetParameters().Count -eq 1 -and
        $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperation`1' })[0]
    if ($null -eq $asTask) { '{"ok":false,"error":"当前 PowerShell 不支持 WinRT 异步调用"}'; exit 0 }

    function Await($op, $type) {
        $task = $asTask.MakeGenericMethod($type).Invoke($null, @($op))
        $task.Wait(20000) | Out-Null
        return $task.Result
    }

    [Windows.Storage.StorageFile, Windows.Storage, ContentType=WindowsRuntime] | Out-Null
    [Windows.Graphics.Imaging.BitmapDecoder, Windows.Graphics.Imaging, ContentType=WindowsRuntime] | Out-Null
    [Windows.Media.Ocr.OcrEngine, Windows.Foundation, ContentType=WindowsRuntime] | Out-Null

    $file = Await ([Windows.Storage.StorageFile]::GetFileFromPathAsync($Path)) ([Windows.Storage.StorageFile])
    $stream = Await ($file.OpenAsync([Windows.Storage.FileAccessMode]::Read)) ([Windows.Storage.Streams.IRandomAccessStream])
    $decoder = Await ([Windows.Graphics.Imaging.BitmapDecoder]::CreateAsync($stream)) ([Windows.Graphics.Imaging.BitmapDecoder])
    $bitmap = Await ($decoder.GetSoftwareBitmapAsync()) ([Windows.Graphics.Imaging.SoftwareBitmap])

    $engine = [Windows.Media.Ocr.OcrEngine]::TryCreateFromUserProfileLanguages()
    if ($null -eq $engine) { '{"ok":false,"error":"系统没有安装可用的 OCR 语言包（设置 → 时间和语言 → 语言 → 可选功能）"}'; exit 0 }

    $result = Await ($engine.RecognizeAsync($bitmap)) ([Windows.Media.Ocr.OcrResult])
    $lines = @()
    $words = New-Object System.Collections.ArrayList
    foreach ($line in $result.Lines) {
        $lines += $line.Text
        foreach ($word in $line.Words) {
            $r = $word.BoundingRect
            if ($r.Width -le 0 -or $r.Height -le 0) { continue }
            [void]$words.Add([ordered]@{
                t = $word.Text
                x = [math]::Round($r.X, 1)
                y = [math]::Round($r.Y, 1)
                w = [math]::Round($r.Width, 1)
                h = [math]::Round($r.Height, 1)
            })
            if ($words.Count -ge 1500) { break }
        }
        if ($words.Count -ge 1500) { break }
    }
    [ordered]@{
        ok = $true
        lang = $engine.RecognizerLanguage.LanguageTag
        text = ($lines -join "`n")
        w = $bitmap.PixelWidth
        h = $bitmap.PixelHeight
        words = $words
    } | ConvertTo-Json -Compress -Depth 4
}
catch {
    # 取最内层的原因：外层常常只是 "调用 Wait 时发生异常"，真正的原因在里面
    $ex = $_.Exception
    while ($null -ne $ex.InnerException) { $ex = $ex.InnerException }
    $msg = $ex.Message
    if (-not $msg) { $msg = $_.Exception.Message }
    if ($msg) { $msg = $msg.Replace('\', '/').Replace('"', "'") } else { $msg = 'unknown' }
    '{"ok":false,"error":"' + $msg + '"}'
}
""";

    /// <summary>读一个数字字段；缺失、类型不对、NaN/Inf 都当 0（不让一行脏数据毁掉整张图）。</summary>
    private static double ReadDouble(JsonElement parent, string name)
    {
        if (!parent.TryGetProperty(name, out var value)) return 0;
        double result = value.ValueKind switch
        {
            JsonValueKind.Number => value.TryGetDouble(out var d) ? d : 0,
            JsonValueKind.String => double.TryParse(value.GetString(), System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var parsed) ? parsed : 0,
            _ => 0,
        };
        return double.IsFinite(result) ? result : 0;
    }

    private static int ReadInt(JsonElement parent, string name)
    {
        double value = ReadDouble(parent, name);
        if (value <= 0 || value > 100_000) return 0;
        return (int)Math.Round(value);
    }

    /// <summary>Windows OCR 会把中文按单字拆开加空格（"你 好 ，世 界"），这里把 CJK 之间的空格去掉。</summary>
    private static string Tidy(string text)    {
        if (string.IsNullOrEmpty(text)) return "";
        text = text.Replace("\r\n", "\n").Replace('\r', '\n');
        // 只清理「中文/中文标点 之间」的空格，英文单词之间的空格要保留
        text = Regex.Replace(text,
            @"(?<=[\u3400-\u4dbf\u4e00-\u9fff\u3000-\u303f\uff01-\uff60])[ \t]+(?=[\u3400-\u4dbf\u4e00-\u9fff\u3000-\u303f\uff01-\uff60])",
            "");
        // 行首行尾的空格
        var lines = text.Split('\n');
        for (int i = 0; i < lines.Length; i++) lines[i] = lines[i].Trim();
        return string.Join("\n", lines).Trim();
    }
}
