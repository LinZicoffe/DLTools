// 移植自 github-fast-download（MIT License, Copyright (c) 2026 黄鑫俊 shimu-huang666），有删改。
using System.IO;
using System.Net;
using System.Text.Json;

namespace 烧录上位机程序.Services.Downloads;

/// <summary>GitHub API 查询结果；FromOfficial 为 true 表示取自 api.github.com 直连。释放时释放 Document。</summary>
public sealed record GitHubApiResult(JsonDocument Document, bool FromOfficial) : IDisposable
{
    public void Dispose() => Document.Dispose();
}

/// <summary>GitHub 公共前缀代理节点池：内置兜底节点 + MirrorHub 在线节点（6 小时本地缓存）。
/// 代理 URL 形如 {mirror}/{github_url}。公共代理是不可信第三方：节点仅收 https，
/// 内容可信度由上层兜底：校验值与期望大小只采信官方直连取得的（API digest / SHA256SUMS / 直连实测尺寸），镜像间仅做尺寸表决。传输经 IDownloadTransport 注入。</summary>
public sealed class GitHubMirrorPool
{
    private const long CacheTtlSeconds = 6 * 3600;
    private const int MaxPayloadBytes = 1024 * 1024;
    private static readonly TimeSpan SourceTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan ApiTimeout = TimeSpan.FromSeconds(6);

    private static readonly string[] MirrorHubUrls =
    [
        "https://cdn.jsdelivr.net/gh/mihsian77/MirrorHub@main/active-nodes.json",
        "https://cdn.jsdelivr.net/gh/mihsian77/MirrorHub@main/mirrors.json",
        "https://mihsian77.github.io/MirrorHub/active-nodes.json"
    ];

    // 实测高可用通用前缀代理兜底列表（均为 {mirror}/{github_url} 格式）
    internal static readonly string[] FallbackMirrors =
    [
        "https://gh.idayer.com",
        "https://fastfile.asfd.cn",
        "https://github.mlmle.cn",
        "https://edgeone.gh-proxy.org",
        "https://gh.linkseek.net.cn",
        "https://ghproxy.monkeyray.net",
        "https://ghfile.geekertao.top",
        "https://ghfast.top",
        "https://v6.gh-proxy.org",
        "https://v4.gh-proxy.org",
        "https://gh-proxy.org",
        "https://github.lsdfxdk.nyc.mn",
        "https://github.ihnic.com",
        "https://gh.dpik.top",
        "https://gh.noki.eu.org",
        "https://github.cnxiaobai.com",
        "https://cors.isteed.cc",
        "https://github.ednovas.xyz",
        "https://gh.39.al",
        "https://gh-proxy.com",
        "https://ghproxy.mirror.skybyte.me",
        "https://proxy.baguoyuyan.com",
        "https://gh.noki.icu",
        "https://gitproxy.127731.xyz",
        "https://proxy.vvvv.ee"
    ];

    // API 请求官方直连优先（小 JSON 直连通常可达），失败再走代理
    internal static readonly string[] ApiMirrors =
    [
        "",
        "https://v6.gh-proxy.org",
        "https://gh-proxy.org",
        "https://edgeone.gh-proxy.org",
        "https://ghfast.top"
    ];

    private readonly IDownloadTransport _transport;
    private readonly Func<long> _clock;

    public string CacheFilePath { get; }

    public GitHubMirrorPool(IDownloadTransport transport, string? cacheFilePath = null, Func<long>? clock = null)
    {
        ArgumentNullException.ThrowIfNull(transport);
        _transport = transport;
        _clock = clock ?? (static () => DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        CacheFilePath = Path.GetFullPath(cacheFilePath ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "JLinkRTTViewer", "downloads", "github-mirrors-cache.json"));
    }

    public static string BuildProxyUrl(string mirror, string githubUrl) =>
        mirror.Length == 0 ? githubUrl : $"{mirror.TrimEnd('/')}/{githubUrl}";

    /// <summary>在线节点（最多 20 个）在前、内置兜底在后合并去重（MirrorHub 维护的是当前活跃节点；兜底是历史可用节点，
    /// 排后保证在线节点能进入测速候选）。在线拉取全部失败时仅返回兜底列表。</summary>
    public async Task<IReadOnlyList<string>> LoadAsync(bool forceRefresh = false,
        CancellationToken cancellationToken = default)
    {
        List<string> remote = forceRefresh ? [] : ReadCache();
        if (remote.Count == 0)
        {
            remote = await FetchHubNodesAsync(cancellationToken).ConfigureAwait(false);
            if (remote.Count > 0) TryWriteCache(remote);
        }

        var merged = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        // 在线节点截断 20：测速候选上限 30，留出位置给内置兜底（兜底节点历经实测，在线节点时效未知）
        foreach (var item in remote.Take(20).Concat(FallbackMirrors))
        {
            var clean = item.Trim().TrimEnd('/');
            if (clean.Length > 0 && IsAcceptableNode(clean) && seen.Add(clean)) merged.Add(clean);
        }
        return merged;
    }

    /// <summary>经 API 镜像链取 GitHub API JSON；官方直连 404 视为"不存在"直接返回 null，
    /// 其余失败切换下一镜像；全部失败返回 null。返回的 JsonDocument 由调用方释放。</summary>
    public async Task<JsonDocument?> FetchApiAsync(string apiPath, CancellationToken cancellationToken = default) =>
        (await FetchApiResultAsync(apiPath, cancellationToken).ConfigureAwait(false))?.Document;

    /// <summary>同 FetchApiAsync，并标明结果是否来自官方直连：镜像返回的内容（尤其 asset.digest）不可信，
    /// 镜像可同时供给篡改文件与匹配的校验值。</summary>
    public async Task<GitHubApiResult?> FetchApiResultAsync(string apiPath, CancellationToken cancellationToken = default)
    {
        var target = $"https://api.github.com{apiPath}";
        foreach (var mirror in ApiMirrors)
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(ApiTimeout);
            try
            {
                await using var response = await _transport.SendAsync(
                    new TransportRequest(BuildProxyUrl(mirror, target), null, null, null, EnforcePublicHttps: true),
                    cts.Token).ConfigureAwait(false);
                if (response.StatusCode == 404 && mirror.Length == 0) return null;
                if (response.StatusCode is < 200 or > 299) continue;
                var payload = await ReadCappedAsync(response.Content, cts.Token).ConfigureAwait(false);
                return new GitHubApiResult(JsonDocument.Parse(payload), FromOfficial: mirror.Length == 0);
            }
            catch (Exception error) when (error is DownloadTransportException or JsonException
                || (error is OperationCanceledException && !cancellationToken.IsCancellationRequested))
            {
                // 该镜像不可用，切换下一个
            }
        }
        return null;
    }

    private List<string> ReadCache()
    {
        try
        {
            if (!File.Exists(CacheFilePath)) return [];
            using var document = JsonDocument.Parse(File.ReadAllText(CacheFilePath));
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return [];
            if (!root.TryGetProperty("ts", out var ts) || ts.ValueKind != JsonValueKind.Number
                || !ts.TryGetInt64(out var stamp))
                return [];
            var age = _clock() - stamp;
            if (age < 0 || age >= CacheTtlSeconds) return []; // 时钟回拨同样按过期处理
            if (!root.TryGetProperty("mirrors", out var mirrors) || mirrors.ValueKind != JsonValueKind.Array)
                return [];
            var result = new List<string>();
            foreach (var element in mirrors.EnumerateArray())
            {
                if (element.ValueKind != JsonValueKind.String) continue;
                var value = element.GetString();
                // 本地缓存可被篡改，与在线节点同一准入标准复检
                if (!string.IsNullOrWhiteSpace(value) && IsAcceptableNode(value)) result.Add(value);
            }
            return result;
        }
        catch (Exception error) when (error is IOException or JsonException or UnauthorizedAccessException
            or InvalidOperationException or FormatException)
        {
            return []; // 损坏缓存视为无缓存
        }
    }

    private void TryWriteCache(List<string> mirrors)
    {
        try
        {
            var directory = Path.GetDirectoryName(CacheFilePath);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
            using var stream = new MemoryStream();
            using (var writer = new Utf8JsonWriter(stream))
            {
                writer.WriteStartObject();
                writer.WriteNumber("ts", _clock());
                writer.WriteStartArray("mirrors");
                foreach (var mirror in mirrors) writer.WriteStringValue(mirror);
                writer.WriteEndArray();
                writer.WriteEndObject();
            }
            File.WriteAllBytes(CacheFilePath, stream.ToArray());
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // 缓存写失败不影响本次下载
        }
    }

    private async Task<List<string>> FetchHubNodesAsync(CancellationToken cancellationToken)
    {
        var collected = new List<string>();
        foreach (var url in MirrorHubUrls)
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(SourceTimeout);
            try
            {
                await using var response = await _transport.SendAsync(
                    new TransportRequest(url, null, null, null, EnforcePublicHttps: true),
                    cts.Token).ConfigureAwait(false);
                if (response.StatusCode is < 200 or > 299) continue;
                var payload = await ReadCappedAsync(response.Content, cts.Token).ConfigureAwait(false);
                using var document = JsonDocument.Parse(payload);
                CollectNodes(document.RootElement, collected);
                if (collected.Count >= 20) break;
            }
            catch (Exception error) when (error is DownloadTransportException or JsonException
                or InvalidOperationException or FormatException
                || (error is OperationCanceledException && !cancellationToken.IsCancellationRequested))
            {
                // 该源不可用，切换下一个
            }
        }
        return collected;
    }

    internal static void CollectNodes(JsonElement root, List<string> collected)
    {
        if (root.ValueKind != JsonValueKind.Object
            || !root.TryGetProperty("nodes", out var nodes) || nodes.ValueKind != JsonValueKind.Array)
            return;
        foreach (var node in nodes.EnumerateArray())
        {
            // 远端 JSON 不可信：逐节点判 ValueKind，坏节点跳过而不是击穿整个源
            if (node.ValueKind != JsonValueKind.Object) continue;
            var category = node.TryGetProperty("category", out var categoryElement)
                && categoryElement.ValueKind == JsonValueKind.String
                ? categoryElement.GetString() : null;
            if (category != "universal_proxy") continue;

            if (node.TryGetProperty("capabilities", out var capabilities)
                && capabilities.ValueKind == JsonValueKind.Array && capabilities.GetArrayLength() > 0)
            {
                var capable = false;
                foreach (var capability in capabilities.EnumerateArray())
                {
                    var value = capability.ValueKind == JsonValueKind.String ? capability.GetString() : null;
                    if (value is "release" or "clone") { capable = true; break; }
                }
                if (!capable) continue;
            }

            string? rawUrl = null;
            if (node.TryGetProperty("url", out var urlElement) && urlElement.ValueKind == JsonValueKind.String)
                rawUrl = urlElement.GetString();
            if (string.IsNullOrWhiteSpace(rawUrl)
                && node.TryGetProperty("domain", out var domainElement)
                && domainElement.ValueKind == JsonValueKind.String)
                rawUrl = $"https://{domainElement.GetString()}";

            rawUrl = rawUrl?.Trim().TrimEnd('/');
            if (!string.IsNullOrEmpty(rawUrl)
                && IsAcceptableNode(rawUrl)
                && !collected.Contains(rawUrl, StringComparer.OrdinalIgnoreCase))
            {
                collected.Add(rawUrl);
            }
        }
    }

    /// <summary>节点准入（零 DNS 成本）：https、无内嵌账号、无查询串/片段（否则拼接 github_url 会被吞）、
    /// host 非 localhost、IP 字面量须公网。host 按 IdnHost 判定并剥尾点/IPv6 scope：SocketsHttpHandler 以 IdnHost 建连，
    /// Unicode 变体分隔符（U+3002/U+FF0E/U+FF61）在 Host 中保留原样、在 IdnHost 中规范化为 "."。
    /// 域名节点解析后的公网校验由使用方在首跳前完成。</summary>
    internal static bool IsAcceptableNode(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
            return false;
        if (uri.UserInfo.Length > 0 || uri.Query.Length > 0 || uri.Fragment.Length > 0)
            return false;
        string idnHost;
        try { idnHost = uri.IdnHost; }
        catch (UriFormatException) { return false; }
        // 剥方括号仅为防御：.NET 8 的 IdnHost 对 IPv6 已不带括号，此处防实现差异导致 IPAddress.TryParse 失败而放行环回
        var host = idnHost.TrimEnd('.').Trim('[', ']').Split('%')[0];
        if (host.Length == 0 || host.Equals("localhost", StringComparison.OrdinalIgnoreCase))
            return false;
        if (IPAddress.TryParse(host, out var address) && !DownloadUrlGuard.IsPublicAddress(address))
            return false;
        return true;
    }

    private static async Task<byte[]> ReadCappedAsync(Stream stream, CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[64 * 1024];
        while (true)
        {
            var read = await stream.ReadAsync(chunk, cancellationToken).ConfigureAwait(false);
            if (read == 0) break;
            buffer.Write(chunk, 0, read);
            if (buffer.Length > MaxPayloadBytes)
                throw new DownloadTransportException("镜像源响应超过 1 MiB 上限，已中止读取。", terminal: true);
        }
        return buffer.ToArray();
    }
}