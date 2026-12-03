using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

/// <summary>
/// 客户端连接地址配置，代码里不再写死任何 IP / 域名。
/// 优先级：GWENT_SERVER_URL 或 GWENT_SERVER_HOST + GWENT_SERVER_PORT 环境变量
///         > server.ini > 内置默认。
/// Host 可以是域名也可以是 IP；不要用 Dns.GetHostEntry 提前解析成 IP，
/// SignalR 的 HttpClient 会自己解析域名（AddressList[0] 还可能是 IPv6，拼进 URL 会非法）。
/// </summary>
public static class ServerConfig
{
    public const string DefaultEndpoint = "gwent.example.com:5005";
    private const string IniFileName = "server.ini";
    private const string HubPath = "/hub/gwent";
    private const int DefaultPort = 5005;

    private static string _baseUrl = "http://" + DefaultEndpoint;

    /// <summary>本次启动生效的地址。整个进程内保持不变，改配置需重启客户端。</summary>
    public static string Url { get { return _baseUrl + HubPath; } }
    public static string Host { get; private set; }
    public static int Port { get; private set; }
    public static string Scheme { get; private set; }
    public static string Endpoint { get { return Host + ":" + Port; } }
    public static string IniPath { get { return Path.Combine(Application.persistentDataPath, IniFileName); } }

    private struct EndpointInfo
    {
        public string Scheme;
        public string Host;
        public int Port;
        public string BaseUrl;
    }

    /// <summary>在 Bootstrapper.Awake 里调用一次。</summary>
    public static void Load()
    {
        EnsureIni();
        var ini = ReadIni(IniPath);
        string host, port, scheme, iniUrl;
        ini.TryGetValue("host", out host);
        ini.TryGetValue("port", out port);
        ini.TryGetValue("scheme", out scheme);
        ini.TryGetValue("url", out iniUrl);
        if (string.IsNullOrWhiteSpace(host)) host = "gwent.example.com";
        if (string.IsNullOrWhiteSpace(port)) port = DefaultPort.ToString();
        if (string.IsNullOrWhiteSpace(scheme)) scheme = "http";

        var envUrl = Environment.GetEnvironmentVariable("GWENT_SERVER_URL");
        var envHost = Environment.GetEnvironmentVariable("GWENT_SERVER_HOST");
        var envPort = Environment.GetEnvironmentVariable("GWENT_SERVER_PORT");
        if (!string.IsNullOrWhiteSpace(envHost)) host = envHost;
        if (!string.IsNullOrWhiteSpace(envPort)) port = envPort;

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
        Debug.Log("[ServerConfig] " + Url + " (ini: " + IniPath + ")");
    }

    /// <summary>保存新地址到 server.ini。只写文件，本次启动仍用旧连接；重启后生效。</summary>
    public static bool Save(string endpoint)
    {
        EndpointInfo info;
        if (!TryParse(endpoint, out info)) return false;
        try
        {
            var dir = Application.persistentDataPath;
            if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
            File.WriteAllLines(IniPath, new string[]
            {
                "; LegacyGwent private server endpoint -- CHANGE THIS before first launch.",
                "; Host accepts a domain name or an IP address (no http://, no port here).",
                "; A full URL in Url= or GWENT_SERVER_URL also works.",
                "; Changes take effect after the client restarts.",
                "[Server]",
                "Host=" + info.Host,
                "Port=" + info.Port,
                "Scheme=" + info.Scheme,
                ""
            });
            return true;
        }
        catch (Exception e)
        {
            Debug.LogWarning("[ServerConfig] cannot write " + IniPath + ": " + e.Message);
            return false;
        }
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
        if (!int.TryParse(p, out number) || number <= 0 || number > 65535) number = DefaultPort;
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

        // 没写端口时用 5005（而不是 http 的 80），服务端 Kestrel 默认监听 5005
        var port = uri.IsDefaultPort ? DefaultPort : uri.Port;
        var host = uri.Host;
        if (uri.HostNameType == UriHostNameType.IPv6 && host.IndexOf('[', StringComparison.Ordinal) < 0)
            host = "[" + host + "]";

        info.Scheme = uri.Scheme;
        info.Host = host;
        info.Port = port;
        info.BaseUrl = uri.Scheme + "://" + host + ":" + port;
        return true;
    }

    private static void EnsureIni()
    {
        try
        {
            if (!File.Exists(IniPath)) Save(DefaultEndpoint);
        }
        catch (Exception e)
        {
            Debug.LogWarning("[ServerConfig] cannot create ini: " + e.Message);
        }
    }

    private static Dictionary<string, string> ReadIni(string path)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var raw in File.ReadAllLines(path))
            {
                var line = raw.Trim();
                if (line.Length == 0 || line[0] == ';' || line[0] == '#' || line[0] == '[') continue;
                var i = line.IndexOf('=');
                if (i <= 0) continue;
                result[line.Substring(0, i).Trim()] = line.Substring(i + 1).Trim();
            }
        }
        catch (Exception e)
        {
            Debug.LogWarning("[ServerConfig] cannot read " + path + ": " + e.Message);
        }
        return result;
    }
}
