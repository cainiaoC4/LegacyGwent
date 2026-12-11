using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
#if UNITY_ANDROID && !UNITY_EDITOR
using UnityEngine.Networking;
#endif

/// <summary>
/// 客户端连接地址配置：地址来自随包发布的 Assets/StreamingAssets/server.ini。
/// 发布方在出包前写好这个文件（域名 / 端口 / 协议），玩家拿到包直接连，
/// 不需要填地址、不需要设环境变量、不需要改任何东西。
/// 换服务器只需替换包里的 server.ini 再重新压缩分发，不必重跑 Unity 构建。
/// Host 可以是域名也可以是 IP；不要用 Dns.GetHostEntry 提前解析成 IP，
/// SignalR 的 HttpClient 会自己解析域名（AddressList[0] 还可能是 IPv6，拼进 URL 会非法）。
/// </summary>
public static class ServerConfig
{
    public const string DefaultEndpoint = "gwent.example.com:5005";
    private const string IniFileName = "server.ini";
    private const string HubPath = "/hub/gwent";
    private const int DefaultPort = 5005;
    private const int DefaultHttpsPort = 443;

    private static string _baseUrl = "http://" + DefaultEndpoint;

    /// <summary>本次启动生效的完整 SignalR 地址。整个进程内保持不变。</summary>
    public static string Url { get { return _baseUrl + HubPath; } }
    public static string Host { get; private set; }
    public static int Port { get; private set; }
    public static string Scheme { get; private set; }
    public static string Endpoint { get { return Host + ":" + Port; } }

    /// <summary>随包 ini 的路径。桌面端是真实文件，Android 在 APK 内。</summary>
    public static string IniPath { get { return Path.Combine(Application.streamingAssetsPath, IniFileName); } }

    private struct EndpointInfo
    {
        public string Scheme;
        public string Host;
        public int Port;
        public string BaseUrl;
    }

    /// <summary>在 Bootstrapper.Awake 里调用一次，只读、不写任何文件。</summary>
    public static void Load()
    {
        var ini = ReadBundledIni();
        string host, port, scheme, iniUrl;
        ini.TryGetValue("host", out host);
        ini.TryGetValue("port", out port);
        ini.TryGetValue("scheme", out scheme);
        ini.TryGetValue("url", out iniUrl);
        if (string.IsNullOrWhiteSpace(host)) host = "gwent.example.com";
        if (string.IsNullOrWhiteSpace(port)) port = DefaultPort.ToString();
        if (string.IsNullOrWhiteSpace(scheme)) scheme = "http";

        // 仅开发/回归测试用的覆盖（见 AGENTS.md）。玩家不设置它，包内 ini 就是唯一来源。
        var envUrl = Environment.GetEnvironmentVariable("GWENT_SERVER_URL");
        var raw = !string.IsNullOrWhiteSpace(envUrl) ? envUrl
                : !string.IsNullOrWhiteSpace(iniUrl) ? iniUrl
                : BuildBaseUrl(scheme, host, port);

        EndpointInfo info;
        if (!TryParse(raw, out info))
        {
            Debug.LogWarning("[ServerConfig] invalid endpoint '" + raw + "', falling back to " + DefaultEndpoint);
            TryParse(DefaultEndpoint, out info);
        }
        Apply(info);
        Debug.Log("[ServerConfig] " + Url + " (bundled ini: " + IniPath + ")");
    }

    private static void Apply(EndpointInfo info)
    {
        Scheme = info.Scheme;
        Host = info.Host;
        Port = info.Port;
        _baseUrl = info.BaseUrl;
    }

    private static string BuildBaseUrl(string scheme, string host, string port)
    {
        var h = (host ?? "").Trim().TrimEnd('/');
        var p = (port ?? "").Trim();
        var s = string.IsNullOrWhiteSpace(scheme) ? "http" : scheme.Trim();

        // 容错：ini 的 Host 里误填了 http://xxx 时，取其中的 host / 端口，而不是拼成 http://http://...
        var marker = h.IndexOf("://", StringComparison.Ordinal);
        if (marker >= 0)
        {
            Uri uri;
            if (Uri.TryCreate(h, UriKind.Absolute, out uri))
            {
                s = uri.Scheme;
                h = uri.Host;
                if (!uri.IsDefaultPort) p = uri.Port.ToString();
            }
            else
            {
                h = h.Substring(marker + 3);
            }
        }

        int number;
        if (!int.TryParse(p, out number) || number <= 0 || number > 65535)
            number = (s == "https") ? DefaultHttpsPort : DefaultPort;
        return s + "://" + h + ":" + number;
    }

    /// <summary>接受 gwent.example.com / gwent.example.com:5005 / http://gwent.example.com:5005 / 1.2.3.4:5005。</summary>
    private static bool TryParse(string raw, out EndpointInfo info)
    {
        info = default(EndpointInfo);
        if (string.IsNullOrWhiteSpace(raw)) return false;
        var text = raw.Trim().TrimEnd('/');
        if (text.IndexOf("://", StringComparison.Ordinal) < 0) text = "http://" + text;

        Uri uri;
        if (!Uri.TryCreate(text, UriKind.Absolute, out uri)) return false;
        if (uri.Scheme != "http" && uri.Scheme != "https") return false;
        if (string.IsNullOrEmpty(uri.Host)) return false;

        // 没写端口时：http 用 5005（Kestrel 默认），https 用 443（Nginx 终止 TLS 的端口）
        var port = uri.IsDefaultPort ? (uri.Scheme == "https" ? DefaultHttpsPort : DefaultPort) : uri.Port;
        var host = uri.Host;
        if (uri.HostNameType == UriHostNameType.IPv6 && host.IndexOf('[') < 0)
            host = "[" + host + "]";

        info.Scheme = uri.Scheme;
        info.Host = host;
        info.Port = port;
        info.BaseUrl = uri.Scheme + "://" + host + ":" + port;
        return true;
    }

    private static Dictionary<string, string> ReadBundledIni()
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        // Android 的 StreamingAssets 在 APK 内（jar:file://.../base.apk!/assets），
        // 不是文件系统路径，必须走 UnityWebRequest；本地资源在同一帧内完成，忙等即可。
        var request = UnityWebRequest.Get(IniPath);
        request.SendWebRequest();
        while (!request.isDone) { }
        string text;
        if (request.isNetworkError || request.isHttpError)
        {
            Debug.LogWarning("[ServerConfig] cannot read bundled ini " + IniPath + ": " + request.error);
            text = null;
        }
        else
        {
            text = request.downloadHandler.text;
        }
        request.Dispose();
        return ParseIni(text);
#else
        if (!File.Exists(IniPath))
        {
            Debug.LogWarning("[ServerConfig] bundled ini missing: " + IniPath);
            return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }
        string contents;
        try
        {
            contents = File.ReadAllText(IniPath);
        }
        catch (Exception e)
        {
            Debug.LogWarning("[ServerConfig] cannot read " + IniPath + ": " + e.Message);
            return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }
        return ParseIni(contents);
#endif
    }

    private static Dictionary<string, string> ParseIni(string text)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrEmpty(text)) return result;
        foreach (var raw in text.Split(new char[] { '\n', '\r' }))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line[0] == ';' || line[0] == '#' || line[0] == '[') continue;
            var i = line.IndexOf('=');
            if (i <= 0) continue;
            result[line.Substring(0, i).Trim()] = line.Substring(i + 1).Trim();
        }
        return result;
    }
}
