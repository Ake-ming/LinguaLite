using System.Net;

namespace LinguaLite.Core;

/// <summary>
/// 判断一个 Base URL 是不是「本机 / 局域网」的模型服务。
/// 本地模型冷启动（要先把几 GB 权重读进显存）可能要十几秒，和公网 API 不是一个量级，
/// 所以状态灯对这类地址要更宽容。
/// </summary>
public static class LocalEndpoint
{
    /// <summary>localhost / 127.x / ::1 / 10.x / 172.16–31.x / 192.168.x / *.local / 不带点的主机名（局域网机器名）。</summary>
    public static bool IsLocal(string? baseUrl)
    {
        var host = HostOf(baseUrl);
        if (host is null) return false;
        return IsLocalHost(host);
    }

    /// <summary>把一个 BaseUrl 的主机名取出来（允许用户只填 "127.0.0.1:1234"）。</summary>
    public static string? HostOf(string? baseUrl)
    {
        var url = (baseUrl ?? "").Trim();
        if (url.Length == 0) return null;

        if (!url.Contains("://", StringComparison.Ordinal)) url = "http://" + url;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return null;
        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) return null;
        if (string.IsNullOrWhiteSpace(uri.Host)) return null;

        return uri.Host.Trim('[', ']').ToLowerInvariant();
    }

    public static bool IsLocalHost(string? host)
    {
        host = (host ?? "").Trim().Trim('[', ']').ToLowerInvariant();
        if (host.Length == 0) return false;

        if (host == "localhost" || host == "localhost.localdomain") return true;
        if (host.EndsWith(".local", StringComparison.Ordinal)) return true;

        // 不带点的主机名通常就是局域网机器名（api.example.com 这种一定带点）
        if (!host.Contains('.') && !host.Contains(':')) return true;

        if (IPAddress.TryParse(host, out var ip))
        {
            if (IPAddress.IsLoopback(ip)) return true;

            var bytes = ip.GetAddressBytes();
            if (ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork && bytes.Length == 4)
            {
                if (bytes[0] == 10) return true;                                   // 10.0.0.0/8
                if (bytes[0] == 172 && bytes[1] >= 16 && bytes[1] <= 31) return true; // 172.16.0.0/12
                if (bytes[0] == 192 && bytes[1] == 168) return true;               // 192.168.0.0/16
                if (bytes[0] == 169 && bytes[1] == 254) return true;               // 链路本地
            }

            // IPv6 唯一本地地址 fc00::/7
            if (ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6 && bytes.Length == 16)
                if ((bytes[0] & 0xFE) == 0xFC) return true;

            return false;
        }

        // 主机名带点但不是 IP：多半是公网域名
        return false;
    }

    /// <summary>给界面用的一句说明。</summary>
    public static string Describe(string? baseUrl)
    {
        var host = HostOf(baseUrl);
        if (host is null) return "地址为空";
        return IsLocalHost(host) ? $"本地/局域网服务（{host}）" : $"远程服务（{host}）";
    }
}
