using System.IO;

namespace LinguaLite.Core;

/// <summary>
/// 绿色便携版：所有数据都放在程序旁边，不写注册表、不写 %AppData%。
/// </summary>
public static class AppPaths
{
    public static string Root { get; } = AppContext.BaseDirectory;

    public static string Config => Path.Combine(Root, "config.json");
    public static string History => Path.Combine(Root, "history.json");

    /// <summary>程序所在目录是否可写（放 Program Files 时会退回到用户目录）。</summary>
    public static string WritableRoot
    {
        get
        {
            try
            {
                var probe = Path.Combine(Root, ".write-test");
                File.WriteAllText(probe, "1");
                File.Delete(probe);
                return Root;
            }
            catch
            {
                var fallback = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LinguaLite");
                Directory.CreateDirectory(fallback);
                return fallback;
            }
        }
    }

    private static string? _root;

    public static string DataRoot => _root ??= WritableRoot;

    public static string ConfigFile => Path.Combine(DataRoot, "config.json");
    public static string HistoryFile => Path.Combine(DataRoot, "history.json");
}
