using System.IO;
using Microsoft.Win32;

namespace LinguaLite.Core;

/// <summary>
/// 开机自启。只有用户在主界面主动打开开关时才写注册表，
/// 写的是当前用户的一份 HKCU\Software\Microsoft\Windows\CurrentVersion\Run\LinguaLite，
/// 不需要管理员权限，关掉开关就把这一项删掉。
/// （不用「启动文件夹快捷方式」：那要调 ShellLink 的 COM 接口，对便携版没必要。）
/// </summary>
public static class Autostart
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "LinguaLite";

    /// <summary>当前可执行文件；用 `dotnet LinguaLite.dll` 跑的时候退回同目录的 LinguaLite.exe。</summary>
    public static string? ExePath
    {
        get
        {
            try
            {
                var path = Environment.ProcessPath;
                if (!string.IsNullOrWhiteSpace(path)
                    && path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                    && !Path.GetFileName(path).Equals("dotnet.exe", StringComparison.OrdinalIgnoreCase)
                    && File.Exists(path))
                {
                    return path;
                }

                // dotnet exec LinguaLite.dll 这种方式没有自己的进程路径，用程序目录里的同名 exe
                var candidate = Path.Combine(AppContext.BaseDirectory, "LinguaLite.exe");
                return File.Exists(candidate) ? candidate : null;
            }
            catch
            {
                return null;
            }
        }
    }

    public static bool IsSupported => OperatingSystem.IsWindows() && ExePath is not null;

    /// <summary>注册表里有没有这一项（不管它指向哪个路径）。</summary>
    public static bool IsEnabled
    {
        get
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath);
                return !string.IsNullOrWhiteSpace(key?.GetValue(ValueName) as string);
            }
            catch
            {
                return false;
            }
        }
    }

    /// <summary>注册表里那一项是不是正好指向现在这个 exe（程序被挪过目录时会是 false）。</summary>
    public static bool PointsToCurrent
    {
        get
        {
            var exe = ExePath;
            if (exe is null) return false;

            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath);
                var value = key?.GetValue(ValueName) as string ?? "";
                return string.Equals(ExtractExePath(value), exe, StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }
    }

    /// <summary>从 "C:\…\LinguaLite.exe" --tray 这样的命令行里取出 exe 路径。</summary>
    private static string ExtractExePath(string command)
    {
        command = (command ?? "").Trim();
        if (command.Length == 0) return "";

        if (command[0] == '"')
        {
            int end = command.IndexOf('"', 1);
            return end > 1 ? command[1..end] : command.Trim('"');
        }

        int space = command.IndexOf(' ');
        return (space > 0 ? command[..space] : command).Trim();
    }

    /// <summary>打开 / 关闭开机自启。失败时给出中文原因。</summary>
    public static bool TrySet(bool enabled, out string error)
    {
        error = "";

        if (!OperatingSystem.IsWindows())
        {
            error = "只有 Windows 支持开机自启";
            return false;
        }

        var exe = ExePath;
        if (exe is null)
        {
            error = "当前不是以 LinguaLite.exe 运行的（例如用 dotnet 直接跑 dll），无法设置开机自启";
            return false;
        }

        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKeyPath, writable: true);
            if (key is null)
            {
                error = "打不开注册表启动项（HKCU\\…\\Run）";
                return false;
            }

            // --tray：登录自启时直接待在系统托盘里，不弹窗打扰
            if (enabled) key.SetValue(ValueName, "\"" + exe + "\" --tray", RegistryValueKind.String);
            else if (key.GetValue(ValueName) is not null) key.DeleteValue(ValueName, throwOnMissingValue: false);

            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    /// <summary>程序被挪到别的目录后，把注册表里的旧路径改成现在的（只在已启用时做）。</summary>
    public static void EnsureUpToDate()
    {
        try
        {
            if (!IsEnabled || PointsToCurrent) return;
            TrySet(true, out _);
        }
        catch
        {
            // 自愈失败不影响启动
        }
    }

    /// <summary>给界面 ToolTip 用的一句话。</summary>
    public static string Describe()
    {
        if (!IsSupported) return "当前不是以 LinguaLite.exe 运行的，无法设置开机自启。";
        return IsEnabled
            ? $"已开启：登录 Windows 后自动启动\n{ExePath}"
            : "关闭：登录 Windows 后不自动启动\n开启后会写入当前用户的启动项（HKCU），不需要管理员权限。";
    }
}
