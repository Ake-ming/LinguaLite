using System.IO;
using System.Text.Json;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace LinguaLite.Plugins.Inpaint;

/// <summary>
/// LinguaLite 的「文字擦除」外挂：一个独立的小程序，主程序需要时才启动它（不用图片翻译时完全不参与）。
/// <para>用法：<c>Inpaint.exe --in 原图.png --out 结果.png --rects-file 矩形.json [--model models/migan.onnx]</c></para>
/// <para>矩形 JSON 是 [[x,y,w,h], ...]，表示要擦掉的文字区域；矩形外的像素一个都不动。</para>
/// <para>模型是 MI-GAN 512（MIT，约 28 MB 的 ONNX）：输入 uint8 RGB + 遮罩，输出 uint8 RGB。</para>
/// </summary>
internal static class Program
{
    /// <summary>模型单次推理的最大边长（MI-GAN 按 512 训练）。</summary>
    private const int MaxSide = 512;

    /// <summary>在文字块外面多留一圈像素给模型做参考，修补结果更连续。</summary>
    private const int Context = 48;

    /// <summary>切块步长：小于 MaxSide，保证相邻块有重叠，不会漏掉区域。</summary>
    private const int Stride = MaxSide;   // 不重叠切块：每块各写各的像素，可以并行

    /// <summary>遮罩向外扩几像素，把文字的抗锯齿边缘一起盖住。</summary>
    private const int MaskDilate = 3;

    private static int Main(string[] args)
    {
        try
        {
            var options = CliOptions.Parse(args);
            if (options.Probe) return Probe(options);

            if (options.InputPath is null || options.OutputPath is null)
            {
                Console.Error.WriteLine("缺少 --in / --out");
                return 2;
            }
            if (!File.Exists(options.InputPath))
            {
                Console.Error.WriteLine("找不到输入图片：" + options.InputPath);
                return 3;
            }

            var rects = LoadRects(options);
            if (rects.Count == 0)
            {
                Console.Error.WriteLine("没有要擦除的区域");
                return 4;
            }

            var image = ImageIo.Load(options.InputPath, out int width, out int height);

            var modelPath = options.ModelPath ?? Path.Combine(AppContext.BaseDirectory, "models", "migan.onnx");
            if (!File.Exists(modelPath))
            {
                Console.Error.WriteLine("找不到模型：" + modelPath);
                return 5;
            }

            using var session = CreateSession(modelPath);
            int patches = EraseRects(session, image, width, height, rects);

            ImageIo.Save(options.OutputPath, image, width, height);
            Console.WriteLine(JsonSerializer.Serialize(new { ok = true, patches, width, height }));
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex.GetType().Name + ": " + ex.Message);
            Console.WriteLine(JsonSerializer.Serialize(new { ok = false, error = ex.Message }));
            return 1;
        }
    }

    // ---------------------------------------------------------------- 推理

    private static InferenceSession CreateSession(string modelPath)
    {
        var options = new SessionOptions
        {
            GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL,
            IntraOpNumThreads = Math.Clamp(Environment.ProcessorCount - 1, 1, 8),
            InterOpNumThreads = 1,
            EnableCpuMemArena = true,
        };
        return new InferenceSession(modelPath, options);
    }

    private static int Probe(CliOptions options)
    {
        var modelPath = options.ModelPath ?? Path.Combine(AppContext.BaseDirectory, "models", "migan.onnx");
        using var session = CreateSession(modelPath);
        foreach (var (name, meta) in session.InputMetadata)
            Console.WriteLine($"input  {name}: {meta.ElementType} [{string.Join(",", meta.Dimensions)}]");
        foreach (var (name, meta) in session.OutputMetadata)
            Console.WriteLine($"output {name}: {meta.ElementType} [{string.Join(",", meta.Dimensions)}]");
        return 0;
    }

    /// <summary>一块待修补的区域：位置、尺寸、遮罩（0 = 要修补，255 = 保留）。</summary>
    private sealed record Patch(int X, int Y, int Width, int Height, byte[] Mask);

    /// <summary>
    /// 每个文字块单独处理：只裁「块 + 一圈上下文」这一小块送进模型，块与块之间不重叠，可以并行跑。
    /// 比整图切 512 瓦片快得多，也不会有瓦片接缝。
    /// </summary>
    private static int EraseRects(InferenceSession session, byte[] image, int width, int height, List<Rect> rects)
    {
        var patches = BuildPatches(image, width, height, rects);
        if (patches.Count == 0) return 0;

        var inputs = session.InputMetadata.Keys.ToArray();
        var outputs = session.OutputMetadata.Keys.ToArray();
        string imageInput = inputs[0];
        string maskInput = inputs.Length > 1 ? inputs[1] : inputs[0];
        string outputName = outputs[0];

        var options = new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount - 1, 1, 8) };
        Parallel.ForEach(patches, options, patch => RunPatch(session, image, width, height, patch, imageInput, maskInput, outputName));

        return patches.Count;
    }

    /// <summary>用文字块外圈像素的中位亮度当作这块区域的背景亮度。</summary>
    private static double EstimateBackgroundLuma(byte[] image, int width, int height, Rect rect)
    {
        var samples = new List<double>(256);
        int x0 = Math.Max(0, rect.X - 6), y0 = Math.Max(0, rect.Y - 6);
        int x1 = Math.Min(width, rect.X + rect.W + 6), y1 = Math.Min(height, rect.Y + rect.H + 6);

        for (int y = y0; y < y1; y++)
        {
            for (int x = x0; x < x1; x++)
            {
                bool inside = x >= rect.X - 2 && x < rect.X + rect.W + 2 && y >= rect.Y - 2 && y < rect.Y + rect.H + 2;
                if (inside) continue;
                int offset = (y * width + x) * 4;
                samples.Add((0.299 * image[offset + 2] + 0.587 * image[offset + 1] + 0.114 * image[offset]) / 255.0);
            }
        }

        if (samples.Count == 0) return 0.5;
        samples.Sort();
        return samples[samples.Count / 2];
    }

    private static List<Patch> BuildPatches(byte[] image, int width, int height, List<Rect> rects)
    {
        var patches = new List<Patch>();

        foreach (var rect in rects)
        {
            int x0 = Math.Max(0, rect.X - Context);
            int y0 = Math.Max(0, rect.Y - Context);
            int x1 = Math.Min(width, rect.X + rect.W + Context);
            int y1 = Math.Min(height, rect.Y + rect.H + Context);

            for (int ty = y0; ty < y1; ty += MaxSide)
            {
                for (int tx = x0; tx < x1; tx += MaxSide)
                {
                    int tileW = Math.Min(MaxSide, x1 - tx);
                    int tileH = Math.Min(MaxSide, y1 - ty);
                    if (tileW < 16 || tileH < 16) continue;

                    // 遮罩只盖「文字本身的像素」，而不是整个矩形：
                    // 用这块区域外圈的中位色当背景，块内和背景差别够大的像素算文字，再向外扩几像素。
                    // 洞越小、贴合字形，MI-GAN 补出来的背景越可信（整块涂掉它只会乱编内容）。
                    var mask = new byte[tileW * tileH];
                    Array.Fill(mask, (byte)255);

                    int mx0 = Math.Max(0, rect.X - MaskDilate) - tx;
                    int my0 = Math.Max(0, rect.Y - MaskDilate) - ty;
                    int mx1 = Math.Min(width, rect.X + rect.W + MaskDilate) - tx;
                    int my1 = Math.Min(height, rect.Y + rect.H + MaskDilate) - ty;

                    double backgroundLuma = EstimateBackgroundLuma(image, width, height, rect);
                    var hole = new bool[tileW * tileH];

                    int hx0 = Math.Max(0, mx0), hy0 = Math.Max(0, my0);
                    int hx1 = Math.Min(tileW, mx1), hy1 = Math.Min(tileH, my1);

                    for (int y = hy0; y < hy1; y++)
                    {
                        int imageY = ty + y;
                        for (int x = hx0; x < hx1; x++)
                        {
                            int imageX = tx + x;
                            int offset = (imageY * width + imageX) * 4;
                            double luma = (0.299 * image[offset + 2] + 0.587 * image[offset + 1] + 0.114 * image[offset]) / 255.0;
                            if (Math.Abs(luma - backgroundLuma) > 0.13) hole[y * tileW + x] = true;
                        }
                    }

                    // 向外扩几像素，连抗锯齿边缘一起盖住
                    var dilated = new bool[tileW * tileH];
                    for (int y = hy0; y < hy1; y++)
                    {
                        for (int x = hx0; x < hx1; x++)
                        {
                            if (!hole[y * tileW + x]) continue;
                            for (int dy = -MaskDilate; dy <= MaskDilate; dy++)
                            {
                                int ny = y + dy;
                                if (ny < hy0 || ny >= hy1) continue;
                                for (int dx = -MaskDilate; dx <= MaskDilate; dx++)
                                {
                                    int nx = x + dx;
                                    if (nx < hx0 || nx >= hx1) continue;
                                    dilated[ny * tileW + nx] = true;
                                }
                            }
                        }
                    }

                    bool hasHole = false;
                    for (int y = hy0; y < hy1; y++)
                    {
                        int row = y * tileW;
                        for (int x = hx0; x < hx1; x++)
                        {
                            if (!dilated[row + x]) continue;
                            mask[row + x] = 0;
                            hasHole = true;
                        }
                    }

                    if (hasHole) patches.Add(new Patch(tx, ty, tileW, tileH, mask));
                }
            }
        }

        return patches;
    }

    private static void RunPatch(
        InferenceSession session, byte[] image, int width, int height, Patch patch,
        string imageInput, string maskInput, string outputName)
    {
        int tileW = patch.Width, tileH = patch.Height, tx = patch.X, ty = patch.Y;

        var imageTensor = new DenseTensor<byte>(new[] { 1, 3, tileH, tileW });
        var maskTensor = new DenseTensor<byte>(new[] { 1, 1, tileH, tileW });

        for (int y = 0; y < tileH; y++)
        {
            int sourceY = Math.Clamp(ty + y, 0, height - 1);
            for (int x = 0; x < tileW; x++)
            {
                int sourceX = Math.Clamp(tx + x, 0, width - 1);
                int source = (sourceY * width + sourceX) * 4;

                imageTensor[0, 0, y, x] = image[source + 2];   // R
                imageTensor[0, 1, y, x] = image[source + 1];   // G
                imageTensor[0, 2, y, x] = image[source];       // B
                maskTensor[0, 0, y, x] = patch.Mask[y * tileW + x];
            }
        }

        var feeds = new List<NamedOnnxValue>
        {
            NamedOnnxValue.CreateFromTensor(imageInput, imageTensor),
            NamedOnnxValue.CreateFromTensor(maskInput, maskTensor),
        };

        using var results = session.Run(feeds);
        var result = results.First(r => r.Name == outputName).AsTensor<byte>();

        for (int y = 0; y < tileH; y++)
        {
            int targetY = ty + y;
            if (targetY < 0 || targetY >= height) continue;

            for (int x = 0; x < tileW; x++)
            {
                if (patch.Mask[y * tileW + x] != 0) continue;    // 只写回「洞」里的像素

                int targetX = tx + x;
                if (targetX < 0 || targetX >= width) continue;

                int offset = (targetY * width + targetX) * 4;
                image[offset + 2] = result[0, 0, y, x];
                image[offset + 1] = result[0, 1, y, x];
                image[offset] = result[0, 2, y, x];
                image[offset + 3] = 255;
            }
        }
    }

    // ---------------------------------------------------------------- 参数与几何

    private static List<Rect> LoadRects(CliOptions options)
    {
        var list = new List<Rect>();
        string? json = options.RectsJson;
        if (json is null && options.RectsPath is not null && File.Exists(options.RectsPath))
            json = File.ReadAllText(options.RectsPath);
        if (string.IsNullOrWhiteSpace(json)) return list;

        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Array) return list;

        foreach (var item in doc.RootElement.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.Array && item.GetArrayLength() >= 4)
            {
                var values = item.EnumerateArray().Select(v => v.GetDouble()).ToArray();
                list.Add(new Rect((int)values[0], (int)values[1], (int)values[2], (int)values[3]));
            }
            else if (item.ValueKind == JsonValueKind.Object)
            {
                list.Add(new Rect(
                    (int)(item.TryGetProperty("x", out var x) ? x.GetDouble() : 0),
                    (int)(item.TryGetProperty("y", out var y) ? y.GetDouble() : 0),
                    (int)(item.TryGetProperty("w", out var w) ? w.GetDouble() : 0),
                    (int)(item.TryGetProperty("h", out var h) ? h.GetDouble() : 0)));
            }
        }

        return list.Where(r => r.W > 0 && r.H > 0).ToList();
    }

    internal readonly record struct Rect(int X, int Y, int W, int H);

    private sealed class CliOptions
    {
        public string? InputPath { get; private set; }
        public string? OutputPath { get; private set; }
        public string? ModelPath { get; private set; }
        public string? RectsJson { get; private set; }
        public string? RectsPath { get; private set; }
        public bool Probe { get; private set; }

        public static CliOptions Parse(string[] args)
        {
            var options = new CliOptions();
            for (int i = 0; i < args.Length; i++)
            {
                string current = args[i];
                string? Next() => i + 1 < args.Length ? args[++i] : null;

                switch (current)
                {
                    case "--in": options.InputPath = Next(); break;
                    case "--out": options.OutputPath = Next(); break;
                    case "--model": options.ModelPath = Next(); break;
                    case "--rects": options.RectsJson = Next(); break;
                    case "--rects-file": options.RectsPath = Next(); break;
                    case "--probe": options.Probe = true; break;
                }
            }
            return options;
        }
    }
}
