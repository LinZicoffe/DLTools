// 移植自 github-fast-download（MIT License, Copyright (c) 2026 黄鑫俊 shimu-huang666），有删改：
// 两阶段稳态测速、尺寸多数表决、资产排除表与 SHA256SUMS 解析取自其 DownloadEngine.cs / MirrorPool.cs，数值参数为本项目自有取值。
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using 烧录上位机程序.Models.Downloads;

namespace 烧录上位机程序.Services.Downloads;

/// <summary>解析出的 GitHub 可下载资产。Size 为 0 表示解析阶段未知（测速阶段按多数表决补全）。</summary>
/// <summary>SizeTrusted：Size 取自官方 API 直连或官方直连实测，测速时以它为准而非节点多数表决，并作为下载引擎的期望大小。</summary>
public sealed record GitHubAsset(string Url, string FileName, long Size, string Sha256, bool SizeTrusted = false);

/// <summary>测速结果；VerifiedSize 大于 0 表示经可信来源确认的文件大小（官方 API 或官方直连实测），0 表示未知。</summary>
internal sealed record GitHubProbeResult(IReadOnlyList<GitHubCandidate> Ranked, long VerifiedSize);

/// <summary>测速候选节点。Mirror 为空串表示官方直连；TtfbMs 为探活首字节耗时，SpeedBps 为稳态吞吐。</summary>
public sealed class GitHubCandidate
{
    public required string Mirror { get; init; }
    public required string Url { get; init; }
    public required long TtfbMs { get; init; }
    public long TotalSize { get; set; }
    public bool RangeOk { get; set; }
    /// <summary>已测得稳态吞吐（阶段 2 读满 64KiB 以上）；false 表示 SpeedBps 仍是阶段 1 的 64KiB 突发速度。</summary>
    public bool SteadyMeasured { get; set; }
    public double SpeedBps { get; set; }
    public string Label => Mirror.Length == 0 ? "GitHub直连" : Mirror.Replace("https://", "");
}

/// <summary>一次 GitHub 加速下载的完整计划：资产、排序后的候选与可直接入队的下载选项。</summary>
public sealed record GitHubAccelPlan(GitHubAsset Asset, IReadOnlyList<GitHubCandidate> Candidates, DownloadOptions Options);

/// <summary>GitHub 加速服务：链接解析（Release/仓库主页经 API 镜像取资产，优选 Windows 包，取校验值）、
/// 两阶段稳态测速（64KiB 探活淘汰失效/错误页节点 → 前 10 名跳过慢启动预热测稳态吞吐）、尺寸多数表决、
/// 候选地址首跳前公网校验（兼容 fake-IP DNS 环境），产出"最快节点 + failover"的 DownloadOptions。
/// 公共代理是不可信第三方：含凭据的链接拒绝走代理；无校验值的资产只有尺寸表决与引擎长度对账兜底。</summary>
public sealed partial class GitHubAccelService
{
    private const int AliveBytes = 64 * 1024;
    private const int SteadyTop = 10;
    private const int SteadyConcurrency = 4;
    private const int WarmupBytes = 256 * 1024;
    private const int SteadyMaxBytes = 6 * 1024 * 1024;
    private const int SteadyMinBytes = 64 * 1024;
    private const int MinAliveBytes = 1024;
    private const long SmallFileBytes = 2 * 1024 * 1024;
    private const int ProbeConcurrency = 16;
    private const int IoBufferBytes = 64 * 1024;
    private static readonly TimeSpan AliveTimeout = TimeSpan.FromSeconds(3.5);
    private static readonly TimeSpan AliveReadWindow = TimeSpan.FromSeconds(2.5);
    private static readonly TimeSpan SteadyTimeout = TimeSpan.FromSeconds(4.5);
    private static readonly TimeSpan WarmupWindow = TimeSpan.FromSeconds(1.2);
    private static readonly TimeSpan SteadyWindow = TimeSpan.FromSeconds(1.6);
    private static readonly TimeSpan ChecksumTimeout = TimeSpan.FromSeconds(5);

    private static readonly string[] SkipAssetExtensions =
        [".txt", ".sha256", ".sha512", ".md5", ".sig", ".asc", ".json", ".yml", ".yaml", ".pem"];
    private static readonly string[] NonWindowsMarkers =
        ["linux", "darwin", "macos", "-mac", "_mac", ".mac", "osx", "android", "aarch64", "arm64", ".dmg", ".pkg", ".deb", ".rpm", ".appimage"];
    private static readonly string[] CredentialQueryKeys =
        ["token", "access_token", "key", "sig", "signature", "password", "secret", "authorization", "auth", "jwt", "bearer", "credential", "credentials", "apikey"];

    private readonly IDownloadTransport _transport;
    private readonly GitHubMirrorPool _pool;
    private readonly Func<long> _clockMs;
    private readonly Func<string, IPAddress[]?> _resolveHost;
    private readonly TimeSpan _dnsBudget;

    public GitHubAccelService(IDownloadTransport transport, GitHubMirrorPool? pool = null, Func<long>? clockMs = null,
        Func<string, IPAddress[]?>? resolveHost = null, TimeSpan? dnsBudget = null)
    {
        ArgumentNullException.ThrowIfNull(transport);
        _transport = transport;
        _pool = pool ?? new GitHubMirrorPool(transport);
        _clockMs = clockMs ?? (static () => Environment.TickCount64);
        _resolveHost = resolveHost ?? ResolveHost;
        _dnsBudget = dnsBudget ?? DefaultDnsBudget;
    }

    private static IPAddress[] ResolveHost(string host)
    {
        try { return Dns.GetHostAddresses(host); }
        catch (Exception error) when (error is SocketException or ArgumentException) { return []; }
    }

    /// <summary>一站式：识别链接 → 载入节点池 → 解析资产 → 测速 → 组装下载选项。userSha256 非空时优先于资产自带校验值。
    /// report 在各阶段开始时收到进度说明（可能来自线程池线程，调用方自行切回 UI 线程）。</summary>
    public async Task<GitHubAccelPlan> PlanAsync(string rawInput, string destinationDirectory, int? connections = null,
        long? maxRateKBps = null, bool startPaused = false, string? userSha256 = null, Action<string>? report = null,
        CancellationToken cancellationToken = default)
    {
        var link = GitHubUrlParser.Parse(rawInput);
        if (link.Kind is GitHubLinkKind.Empty or GitHubLinkKind.Invalid || !link.IsGitHub)
            throw new ArgumentException("无法识别为 GitHub 链接，请检查输入。");
        if (link.Kind == GitHubLinkKind.Unsupported)
            throw new ArgumentException("该 GitHub 页面不是可下载的文件或 Release（如 issues、pull request），请粘贴仓库主页、Release 页或附件链接。");
        NormalizeUserSha256(userSha256); // 输入错误先于任何网络请求报出
        if (link.Kind == GitHubLinkKind.DirectFile) EnsureGitHubAssetUrl(link.Url); // 用户直链先校验，再去等节点池网络

        report?.Invoke("正在加载 GitHub 镜像节点池…");
        var mirrors = await _pool.LoadAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        report?.Invoke("正在解析 GitHub 链接（经 API 镜像查询 Release 信息）…");
        var asset = await ResolveAsync(link, mirrors, cancellationToken).ConfigureAwait(false);
        var (ranked, verifiedSize) = await ProbeWithSizeAsync(asset.Url, mirrors, cancellationToken, report,
            asset.SizeTrusted ? asset.Size : 0).ConfigureAwait(false);
        // 镜像 API 给出的尺寸与官方直连实测不符：API 镜像在说谎（可能与下载镜像串通），停止而不是择一采信
        if (!asset.SizeTrusted && asset.Size > 0 && verifiedSize > 0 && asset.Size != verifiedSize)
            throw new DownloadTransportException(
                $"Release 信息给出的文件大小（{asset.Size} 字节）与官方直连实测（{verifiedSize} 字节）不一致，可能被篡改，已停止。请关闭加速改用官方直连。",
                terminal: true);
        if (verifiedSize > 0) asset = asset with { Size = verifiedSize, SizeTrusted = true };
        else if (asset.Size == 0 && ranked.FirstOrDefault(item => item.TotalSize > 0) is { } reported)
            asset = asset with { Size = reported.TotalSize }; // 仅供展示：镜像表决结果，不作为期望大小
        var options = BuildOptions(asset, ranked, destinationDirectory, connections, maxRateKBps, startPaused, userSha256);
        return new GitHubAccelPlan(asset, ranked, options);
    }

    /// <summary>组装下载选项：最快节点为 Url，其余节点（含官方直连）为 failover。全部候选不可用时抛终态错误。</summary>
    public static DownloadOptions BuildOptions(GitHubAsset asset, IReadOnlyList<GitHubCandidate> ranked,
        string destinationDirectory, int? connections = null, long? maxRateKBps = null, bool startPaused = false,
        string? userSha256 = null)
    {
        if (ranked.Count == 0)
            throw new DownloadTransportException("所有加速节点与官方直连均无法访问该文件，请检查链接是否有效或是否为私有仓库。", terminal: true);
        var userDigest = NormalizeUserSha256(userSha256);
        var expected = userDigest.Length > 0 ? userDigest : asset.Sha256;
        return new DownloadOptions
        {
            Url = ranked[0].Url,
            MirrorUrls = ranked.Skip(1).Select(item => item.Url).ToArray(),
            DestinationDirectory = destinationDirectory,
            FileNameOverride = asset.FileName,
            Connections = connections,
            MaxRateKBps = maxRateKBps,
            ExpectedSha256 = expected,
            // 只有可信尺寸才交给引擎强制：镜像 API 与下载镜像串通时，不可信尺寸会让诚实节点被判不符
            ExpectedTotalBytes = asset.SizeTrusted && asset.Size > 0 ? asset.Size : null,
            StartPaused = startPaused,
            EnforcePublicHttps = true
        };
    }

    /// <summary>用户手填校验值：空表示用资产自带的；非空必须是 64 位十六进制，返回小写。任何网络请求之前先校验。</summary>
    internal static string NormalizeUserSha256(string? userSha256)
    {
        var digest = (userSha256 ?? "").Trim();
        if (digest.Length == 0) return "";
        if (digest.Length != 64 || digest.Any(c => c is not (>= '0' and <= '9' or >= 'a' and <= 'f' or >= 'A' and <= 'F')))
            throw new ArgumentException("SHA-256 应为 64 位十六进制字符，留空表示使用资产自带校验值。");
        return digest.ToLowerInvariant();
    }

    // ------------------------------------------------------------------ 解析

    /// <summary>解析 GitHub 链接为可下载资产。直链类直接使用；Release 页/仓库主页经 API 镜像取资产并优选。</summary>
    public async Task<GitHubAsset> ResolveAsync(GitHubLink link, IReadOnlyList<string> mirrors,
        CancellationToken cancellationToken = default)
    {
        if (link.Kind == GitHubLinkKind.DirectFile)
        {
            EnsureGitHubAssetUrl(link.Url);
            var digest = link.Owner.Length > 0 && link.Tag.Length > 0
                ? await FindAssetDigestAsync(link.Owner, link.Repo, link.Tag, link.FileName, cancellationToken).ConfigureAwait(false)
                : "";
            return new GitHubAsset(link.Url, link.FileName, 0, digest);
        }
        if (link.Kind is not (GitHubLinkKind.ReleasePage or GitHubLinkKind.Repo))
            throw new ArgumentException("该链接不是可下载的 GitHub 资产。");

        // 显式指定 tag 时不回退 latest：用户指定的版本不能被静默换成最新版
        var release = link.Tag.Length > 0
            ? await FetchReleaseAsync(link.Owner, link.Repo, link.Tag, cancellationToken).ConfigureAwait(false)
            : await FetchLatestReleaseAsync(link.Owner, link.Repo, cancellationToken).ConfigureAwait(false);
        if (release is not null && release.Assets.Count > 0)
        {
            var picked = PickAsset(release.Assets);
            EnsureOwnedAssetUrl(picked.DownloadUrl, link.Owner, link.Repo, link.Tag);
            // 仅官方直连的 API 结果提供可信 digest 与尺寸；镜像结果的 digest 已在解析时丢弃
            var digest = picked.Digest.Length == 64 ? picked.Digest
                : await FetchChecksumFileAsync(release.Assets, picked, link.Owner, link.Repo, cancellationToken).ConfigureAwait(false);
            return new GitHubAsset(picked.DownloadUrl, picked.Name, picked.Size, digest, SizeTrusted: release.FromOfficial);
        }
        if (link.Kind == GitHubLinkKind.Repo)
        {
            var branch = link.Branch.Length > 0 ? link.Branch
                : await FetchDefaultBranchAsync(link.Owner, link.Repo, cancellationToken).ConfigureAwait(false);
            var sourceZip = BuildSourceZipUrl(link.Owner, link.Repo, branch);
            if (sourceZip is not null)
                return sourceZip;
            throw new DownloadTransportException("GitHub API 不可达、仓库不存在或返回了非法的默认分支名，请检查网络与链接后重试。", terminal: true);
        }
        // Release 页：区分"API 不可达"（网络故障）与"仓库可达但没有资产"，避免网络问题被报成未发布 Release
        using var reachability = await _pool.FetchApiAsync($"/repos/{link.Owner}/{link.Repo}", cancellationToken).ConfigureAwait(false);
        if (reachability is null)
            throw new DownloadTransportException("GitHub API 不可达或仓库不存在，请检查网络与链接后重试。", terminal: true);
        throw new DownloadTransportException(link.Tag.Length > 0
            ? $"指定的 tag（{link.Tag}）没有附件，请改用其他 tag 或源码压缩包链接。"
            : "该仓库未发布 Release，请改用仓库主页链接（自动下载源码 ZIP）。", terminal: true);
    }

    /// <summary>源码 zip 地址由分支名拼接而成，而分支名来自不可信的 API 镜像：拒绝含路径穿越与查询/片段字符的分支名，
    /// 并复核最终路径仍落在目标仓库的 archive 下（Uri 会折叠字面 ".." 段，单靠字符串检查不够）。</summary>
    internal static GitHubAsset? BuildSourceZipUrl(string owner, string repo, string branch)
    {
        if (branch.Length == 0 || branch.Contains("..") || branch.IndexOfAny(['?', '#', '\\', ' ', '%']) >= 0)
            return null;
        var url = $"https://github.com/{owner}/{repo}/archive/refs/heads/{branch}.zip";
        if (!new Uri(url).AbsolutePath.StartsWith($"/{owner}/{repo}/archive/refs/heads/", StringComparison.Ordinal))
            return null;
        return new GitHubAsset(url, $"{repo}-{branch}.zip", 0, "");
    }

    /// <summary>含访问凭据的链接不得经第三方代理：代理会记录完整 URL。</summary>
    internal static void EnsureNoCredentials(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
            throw new ArgumentException("链接无法解析，请检查输入。");
        if (uri.UserInfo.Length > 0)
            throw new ArgumentException("链接包含内嵌账号信息，经第三方加速节点会泄露凭据，请去掉 user:pass@ 部分或改用官方直连。");
        foreach (var part in uri.Query.TrimStart('?').Split(['&', ';'], StringSplitOptions.RemoveEmptyEntries))
        {
            var key = part.Split('=')[0];
            if (IsCredentialQueryKey(key))
                throw new ArgumentException($"链接查询串含访问凭据（{key}），经第三方加速节点会泄露，请移除后重试或改用官方直连。");
        }
    }

    /// <summary>预签名 URL 的键名是复合形式（X-Amz-Signature / X-Amz-Security-Token / accessToken），按分隔符与驼峰拆段后精确匹配，
    /// 避免 "key" 这类短词做包含匹配误伤普通参数；全小写拼接（accesstoken / apitoken）按后缀兜底。</summary>
    private static bool IsCredentialQueryKey(string key)
    {
        string decoded;
        try { decoded = Uri.UnescapeDataString(key); }
        catch (UriFormatException) { decoded = key; }
        var segments = CamelBoundaryRegex().Replace(decoded, "_").Split(['-', '_', '.', ' '], StringSplitOptions.RemoveEmptyEntries);
        if (segments.Any(segment => CredentialQueryKeys.Contains(segment, StringComparer.OrdinalIgnoreCase)))
            return true;
        return CredentialKeySuffixes.Any(suffix => decoded.EndsWith(suffix, StringComparison.OrdinalIgnoreCase));
    }

    private static readonly string[] CredentialKeySuffixes = ["token", "secret", "password", "signature", "apikey"];

    /// <summary>外层地址的路径里嵌着 GitHub 地址（第三方代理前缀写法）时，按原样下载请求会先到外层代理：
    /// 内层带账号或凭据查询参数一律拒绝。不做结构化解析（代理对单斜杠协议、反斜杠、编码分隔符、多级嵌套的容忍度各不相同），
    /// 而是对外层路径与查询的每一级解码结果做特征扫描：出现 "@GitHub 域名" 或凭据类查询键即拒绝。</summary>
    internal static void EnsureNoProxiedCredentials(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
            return;
        var text = uri.PathAndQuery + uri.Fragment;
        for (var round = 0; round < 5; round++)
        {
            var normalized = text.Replace('\\', '/');
            if (GitHubFamilyHostRegex().IsMatch(normalized))
            {
                if (ProxiedUserInfoRegex().IsMatch(normalized))
                    throw new ArgumentException("链接包含内嵌账号信息，经第三方加速节点会泄露凭据，请去掉 user:pass@ 部分或改用官方直连。");
                foreach (Match match in ProxiedQueryKeyRegex().Matches(normalized))
                {
                    var key = match.Groups[1].Value;
                    if (IsCredentialQueryKey(key))
                        throw new ArgumentException($"链接查询串含访问凭据（{key}），经第三方加速节点会泄露，请移除后重试或改用官方直连。");
                }
            }
            string next;
            try { next = Uri.UnescapeDataString(text); }
            catch (UriFormatException) { return; }
            if (next == text) return;
            text = next;
        }
    }

    private static readonly HashSet<string> GitHubHosts = new(StringComparer.OrdinalIgnoreCase)
    {
        "github.com", "www.github.com", "objects.githubusercontent.com", "raw.githubusercontent.com",
        "gist.githubusercontent.com", "release-assets.githubusercontent.com", "codeload.github.com"
    };

    /// <summary>下载地址在首跳前校验：必须 https 且落在 GitHub 官方域名，且不含访问凭据。
    /// 传输层不校验首跳：恶意 API 镜像可借此让首跳请求打到任意地址（含内网），用户直链同样要拦。
    /// 凭据问题一并包装为终态异常：校验文件抓取等后台路径只按终态异常降级。</summary>
    internal static void EnsureGitHubAssetUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps || !GitHubHosts.Contains(uri.Host))
            throw new DownloadTransportException("下载地址不在 GitHub 官方域名内或未使用 https，已拒绝访问。", terminal: true);
        try { EnsureNoCredentials(url); }
        catch (ArgumentException error) { throw new DownloadTransportException(error.Message, terminal: true); }
    }

    /// <summary>API 镜像返回的资产须属于链接指向的仓库（显式 tag 时还须是该 tag 的附件）：
    /// 只防 SSRF 不防"换包"——恶意镜像可把地址指向 GitHub 上任意他人文件并附真实 digest，直连下载校验必过。</summary>
    internal static void EnsureOwnedAssetUrl(string url, string owner, string repo, string tag = "")
    {
        EnsureGitHubAssetUrl(url);
        // 两侧都还原后再比对：GitHub 对含 "+" 的 tag 输出 %2B，而用户手敲 "+" 的链接在 AbsolutePath 中原样保留
        var path = Uri.UnescapeDataString(new Uri(url).AbsolutePath);
        var expectedPrefix = $"/{owner}/{repo}/releases/download/" + (tag.Length > 0 ? Uri.UnescapeDataString(tag) + "/" : "");
        if (!path.StartsWith(expectedPrefix, StringComparison.OrdinalIgnoreCase))
            throw new DownloadTransportException(
                tag.Length > 0
                    ? $"解析出的下载地址不属于该仓库 tag（{tag}）的 Release 资产，已拒绝访问。"
                    : "解析出的下载地址不属于该仓库的 Release 资产，已拒绝访问。", terminal: true);
    }

    /// <summary>资产优选：剔除校验/签名文件，Windows 包优先（跨平台项目避免下到 Linux/macOS 包），同组取最大。
    /// Windows 包需正向命中（名字含 win，或 .exe/.msi 结尾）且不带其他平台标记，避免"未知架构"包被误当 Windows。</summary>
    internal static ReleaseAsset PickAsset(IReadOnlyList<ReleaseAsset> assets)
    {
        var candidates = assets.Where(asset => asset.Size > 0
            && !SkipAssetExtensions.Any(ext => asset.Name.EndsWith(ext, StringComparison.OrdinalIgnoreCase))).ToList();
        if (candidates.Count == 0) candidates = assets.Where(asset => asset.Size > 0).ToList();
        if (candidates.Count == 0) return assets[0];

        var windows = candidates.Where(asset => MentionsWindows(asset.Name) && !MentionsOtherPlatform(asset.Name)).ToList();
        return (windows.Count > 0 ? windows : candidates).MaxBy(asset => asset.Size)!;
    }

    private static bool MentionsWindows(string name) =>
        name.Contains("win", StringComparison.OrdinalIgnoreCase)
        || name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
        || name.EndsWith(".msi", StringComparison.OrdinalIgnoreCase);

    private static bool MentionsOtherPlatform(string name) =>
        NonWindowsMarkers.Any(marker => name.Contains(marker, StringComparison.OrdinalIgnoreCase));

    private async Task<ReleaseInfo?> FetchLatestReleaseAsync(string owner, string repo, CancellationToken cancellationToken)
    {
        using var latest = await _pool.FetchApiResultAsync($"/repos/{owner}/{repo}/releases/latest", cancellationToken).ConfigureAwait(false);
        var release = ParseRelease(latest?.Document.RootElement ?? default, latest?.FromOfficial == true);
        if (release is not null && release.Assets.Count > 0) return release;
        // latest 无正式版（仅预发布）：兜底取 releases 列表第一条
        using var list = await _pool.FetchApiResultAsync($"/repos/{owner}/{repo}/releases", cancellationToken).ConfigureAwait(false);
        var root = list?.Document.RootElement ?? default;
        if (root.ValueKind != JsonValueKind.Array || root.GetArrayLength() == 0)
            return release;
        var first = ParseRelease(root[0], list!.FromOfficial);
        return first is not null && first.Assets.Count > 0 ? first : release;
    }

    private async Task<ReleaseInfo?> FetchReleaseAsync(string owner, string repo, string tag, CancellationToken cancellationToken)
    {
        using var result = await _pool.FetchApiResultAsync($"/repos/{owner}/{repo}/releases/tags/{tag}", cancellationToken).ConfigureAwait(false);
        return ParseRelease(result?.Document.RootElement ?? default, result?.FromOfficial == true);
    }

    /// <summary>附件直链的校验值只认官方直连 API：镜像可同时供给篡改文件与匹配的 digest。</summary>
    private async Task<string> FindAssetDigestAsync(string owner, string repo, string tag, string fileName,
        CancellationToken cancellationToken)
    {
        using var result = await _pool.FetchApiResultAsync($"/repos/{owner}/{repo}/releases/tags/{tag}", cancellationToken).ConfigureAwait(false);
        var release = ParseRelease(result?.Document.RootElement ?? default, result?.FromOfficial == true);
        return release?.Assets.FirstOrDefault(asset =>
            string.Equals(asset.Name, fileName, StringComparison.OrdinalIgnoreCase) && DigestValid(asset.Digest))?.Digest ?? "";
    }

    private async Task<string> FetchDefaultBranchAsync(string owner, string repo, CancellationToken cancellationToken)
    {
        using var document = await _pool.FetchApiAsync($"/repos/{owner}/{repo}", cancellationToken).ConfigureAwait(false);
        var root = document?.RootElement ?? default;
        if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("default_branch", out var branch)
            && branch.ValueKind == JsonValueKind.String)
            return branch.GetString() ?? "";
        return "";
    }

    /// <summary>Release 附带 SHA256SUMS 类文件时经官方直连抓取并按文件名取校验值（API 无可信 digest 时的次选来源）。
    /// 只走直连：校验值经镜像抓取时镜像可同时供给篡改文件与匹配的校验值，"校验通过"就成了虚假保证；直连不通则按无校验值处理。</summary>
    private async Task<string> FetchChecksumFileAsync(IReadOnlyList<ReleaseAsset> assets, ReleaseAsset picked,
        string owner, string repo, CancellationToken cancellationToken)
    {
        var fileName = picked.Name;
        var checksumAsset = assets.FirstOrDefault(asset =>
            asset.Name.Contains("sha256", StringComparison.OrdinalIgnoreCase) && asset.Size is > 0 and < 256 * 1024);
        if (checksumAsset is null) return "";
        try { EnsureOwnedAssetUrl(checksumAsset.DownloadUrl, owner, repo); }
        catch (DownloadTransportException) { return ""; } // 校验文件地址异常：不抓取，按无校验值处理
        // 校验文件须与所选资产同属一个 Release 目录：镜像 API 可把它指向同仓库旧版本的 SHA256SUMS（同名文件哈希不同）
        if (!string.Equals(ReleaseDirectoryOf(checksumAsset.DownloadUrl), ReleaseDirectoryOf(picked.DownloadUrl), StringComparison.Ordinal))
            return "";

        cancellationToken.ThrowIfCancellationRequested();
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(ChecksumTimeout);
        try
        {
            await using var response = await _transport.SendAsync(
                new TransportRequest(checksumAsset.DownloadUrl, null, null, null, EnforcePublicHttps: true), cts.Token).ConfigureAwait(false);
            if (response.StatusCode is < 200 or > 299
                || response.ContentType.Contains("text/html", StringComparison.OrdinalIgnoreCase)) return "";
            var text = Encoding.UTF8.GetString(await ReadCappedAsync(response.Content, 256 * 1024, cts.Token).ConfigureAwait(false));
            foreach (var line in text.Split('\n'))
            {
                var match = ChecksumLineRegex().Match(line);
                if (match.Success
                    && string.Equals(Path.GetFileName(match.Groups[2].Value.Trim()), fileName, StringComparison.OrdinalIgnoreCase))
                    return match.Groups[1].Value.ToLowerInvariant();
            }
        }
        catch (Exception error) when (error is DownloadTransportException or IOException
            || (error is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            // 直连取不到校验文件：按无校验值处理
        }
        return "";
    }

    private static string ReleaseDirectoryOf(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) ? uri.AbsolutePath[..(uri.AbsolutePath.LastIndexOf('/') + 1)] : url;

    /// <summary>fromOfficial 为 false（镜像供给）时丢弃 digest：镜像可同时供给篡改文件与匹配的校验值。</summary>
    private static ReleaseInfo? ParseRelease(JsonElement root, bool fromOfficial)
    {
        if (root.ValueKind != JsonValueKind.Object
            || !root.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array)
            return null;
        var list = new List<ReleaseAsset>();
        foreach (var element in assets.EnumerateArray())
        {
            if (element.ValueKind != JsonValueKind.Object) continue;
            var name = StringProperty(element, "name");
            var url = StringProperty(element, "browser_download_url");
            if (name.Length == 0 || url.Length == 0) continue;
            long size = 0;
            if (element.TryGetProperty("size", out var sizeElement) && sizeElement.ValueKind == JsonValueKind.Number)
                sizeElement.TryGetInt64(out size);
            var digestText = StringProperty(element, "digest");
            var digest = digestText.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)
                ? digestText["sha256:".Length..].ToLowerInvariant() : "";
            list.Add(new ReleaseAsset(name, size, url, fromOfficial && DigestValid(digest) ? digest : ""));
        }
        return new ReleaseInfo(list, fromOfficial);
    }

    private static bool DigestValid(string digest) =>
        digest.Length == 64 && digest.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');

    private static string StringProperty(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : "";

    // ------------------------------------------------------------------ 测速

    /// <summary>两阶段测速，返回已测稳态的候选在前、按稳态速度降序（含官方直连）。全部不可用返回空列表。
    /// 阶段 1：并发 64KiB 探活，淘汰失效节点与返回网页的错误页节点，并按探活耗时取低延迟前 10 名；
    /// 阶段 2：跳过 256KiB 慢启动预热测稳态吞吐。尺寸规则见 ProbeWithSizeAsync。</summary>
    public async Task<IReadOnlyList<GitHubCandidate>> ProbeAsync(string assetUrl, IReadOnlyList<string> mirrors,
        CancellationToken cancellationToken = default, Action<string>? report = null, long trustedSize = 0) =>
        (await ProbeWithSizeAsync(assetUrl, mirrors, cancellationToken, report, trustedSize).ConfigureAwait(false)).Ranked;

    /// <summary>测速并给出可信尺寸。参考尺寸可信（trustedSize 来自官方 API，或官方直连存活且报告了大小）时严格比对：
    /// 不报大小或大小不符的节点一律剔除，VerifiedSize 即该尺寸。否则只能做镜像间多数表决（平票偏直连）：
    /// 不报大小的节点保留——源码 zip 等场景下直连与正常镜像本就不报大小，剔除它们会让单个报大小的恶意镜像独占候选；
    /// 此时 VerifiedSize 为 0，表决结果不作为下载引擎的期望大小。阶段 2 报告的大小同样复核，不能覆盖阶段 1 的表决。</summary>
    internal async Task<GitHubProbeResult> ProbeWithSizeAsync(string assetUrl, IReadOnlyList<string> mirrors,
        CancellationToken cancellationToken = default, Action<string>? report = null, long trustedSize = 0)
    {
        var hashIndex = assetUrl.IndexOf('#');
        if (hashIndex >= 0) assetUrl = assetUrl[..hashIndex]; // 片段拼进代理 URL 会被截断，先剥掉
        EnsureGitHubAssetUrl(assetUrl); // 直连首跳兜底校验（解析阶段已校验过，这里兜住直接调用方）

        // 候选上限 30：节点池在线节点（≤20）在前、兜底在后，保证在线节点全部进入测速
        var candidates = new List<string> { "" };
        candidates.AddRange(await FilterSafeMirrorsAsync(mirrors.Take(30), cancellationToken).ConfigureAwait(false));
        report?.Invoke($"正在测速 {candidates.Count} 个节点（探活 + 稳态吞吐）…");

        var alive = new System.Collections.Concurrent.ConcurrentBag<GitHubCandidate>();
        using (var gate = new SemaphoreSlim(Math.Min(ProbeConcurrency, candidates.Count)))
        {
            var tasks = candidates.Select(async mirror =>
            {
                await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
                try
                {
                    if (await QuickAliveAsync(mirror, assetUrl, cancellationToken).ConfigureAwait(false) is { } result)
                        alive.Add(result);
                }
                finally { gate.Release(); }
            });
            await Task.WhenAll(tasks).ConfigureAwait(false);
        }
        if (alive.Count == 0) return new GitHubProbeResult([], 0);

        var directSize = alive.FirstOrDefault(item => item.Mirror.Length == 0)?.TotalSize ?? 0;
        var verifiedSize = trustedSize > 0 ? trustedSize : directSize;
        var majoritySize = verifiedSize > 0 ? verifiedSize : MajoritySize(alive);
        bool Consistent(GitHubCandidate item) => verifiedSize > 0
            ? item.TotalSize == verifiedSize
            : item.TotalSize <= 0 || item.TotalSize == majoritySize;
        var consistent = alive.Where(Consistent).ToList();
        if (consistent.Count == 0) return new GitHubProbeResult([], verifiedSize);
        if (majoritySize > 0 && majoritySize < SmallFileBytes) return new GitHubProbeResult(Rank(consistent), verifiedSize);

        var top = consistent.OrderBy(item => item.TtfbMs).Take(SteadyTop).ToList();
        if (top.All(item => item.Mirror.Length > 0)
            && consistent.FirstOrDefault(item => item.Mirror.Length == 0) is { } direct)
            top.Add(direct);
        using (var gate = new SemaphoreSlim(Math.Min(SteadyConcurrency, top.Count)))
        {
            var tasks = top.Select(async item =>
            {
                await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
                try { await SteadyProbeAsync(item, assetUrl, majoritySize, cancellationToken).ConfigureAwait(false); }
                finally { gate.Release(); }
            });
            await Task.WhenAll(tasks).ConfigureAwait(false);
        }
        // 阶段 1 无人报大小时不复核：此时大小仅供展示，复核只会把阶段 2 才报大小的诚实节点（含直连）误剔
        return new GitHubProbeResult(Rank(majoritySize > 0 ? consistent.Where(Consistent) : consistent), verifiedSize);
    }

    /// <summary>未进阶段 2 或稳态测量数据不足的候选保留阶段 1 的 64KiB 突发速度，与稳态不可比：已测稳态者一律排前。</summary>
    private static List<GitHubCandidate> Rank(IEnumerable<GitHubCandidate> items) =>
        items.OrderByDescending(item => item.SteadyMeasured).ThenByDescending(item => item.SpeedBps).ToList();

    private static readonly TimeSpan DefaultDnsBudget = TimeSpan.FromSeconds(10);

    /// <summary>节点准入 + 域名解析后的公网校验，保持传入顺序。准入只看节点本身（拼接 URL 带资产查询串会被
    /// "无查询串"规则误拒）。DNS 解析同步阻塞且不可取消：并行执行并设整体预算，预算内未完成的节点本次不参与。</summary>
    private async Task<IReadOnlyList<string>> FilterSafeMirrorsAsync(IEnumerable<string> mirrors, CancellationToken cancellationToken)
    {
        var admitted = mirrors.Where(GitHubMirrorPool.IsAcceptableNode).ToArray();
        var checks = admitted.Select(mirror => Task.Run(
            () => (Mirror: mirror, Safe: IsSafeResolvedHost(new Uri(mirror).IdnHost)), cancellationToken)).ToArray();
        await Task.WhenAny(Task.WhenAll(checks), Task.Delay(_dnsBudget, cancellationToken)).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        return checks.Where(task => task.IsCompletedSuccessfully && task.Result.Safe).Select(task => task.Result.Mirror).ToArray();
    }

    private async Task<GitHubCandidate?> QuickAliveAsync(string mirror, string assetUrl, CancellationToken cancellationToken)
    {
        var url = GitHubMirrorPool.BuildProxyUrl(mirror, assetUrl);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(AliveTimeout);
        var startedMs = _clockMs();
        try
        {
            await using var response = await _transport.SendAsync(
                new TransportRequest(url, 0, AliveBytes - 1, null, EnforcePublicHttps: true), cts.Token).ConfigureAwait(false);
            if (response.StatusCode is not (200 or 206)
                || response.ContentType.Contains("text/html", StringComparison.OrdinalIgnoreCase))
                return null;
            var totalSize = ParseTotalSize(response);
            var rangeOk = response.StatusCode == 206;
            var (bytes, _) = await ReadWithinAsync(response.Content, AliveBytes, AliveReadWindow, cts.Token).ConfigureAwait(false);
            var elapsedMs = Math.Max(_clockMs() - startedMs, 10);
            if (bytes < MinAliveBytes && totalSize is not (> 0 and < MinAliveBytes)) return null;
            return new GitHubCandidate
            {
                Mirror = mirror, Url = url, TtfbMs = elapsedMs, TotalSize = totalSize, RangeOk = rangeOk,
                SpeedBps = bytes * 1000.0 / elapsedMs
            };
        }
        catch (Exception error) when (error is DownloadTransportException or IOException
            || (error is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            return null;
        }
    }

    private async Task SteadyProbeAsync(GitHubCandidate item, string assetUrl, long majoritySize, CancellationToken cancellationToken)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(SteadyTimeout);
        try
        {
            long? rangeEnd = item.RangeOk ? SteadyMaxBytes - 1 : null;
            if (rangeEnd is { } end && majoritySize > 0 && majoritySize <= SteadyMaxBytes) rangeEnd = majoritySize - 1;
            await using var response = await _transport.SendAsync(
                new TransportRequest(item.Url, rangeEnd is null ? null : 0, rangeEnd, null, EnforcePublicHttps: true),
                cts.Token).ConfigureAwait(false);
            if (response.StatusCode is not (200 or 206)
                || response.ContentType.Contains("text/html", StringComparison.OrdinalIgnoreCase))
                return;
            var totalSize = ParseTotalSize(response);
            await ReadWithinAsync(response.Content, WarmupBytes, WarmupWindow, cts.Token).ConfigureAwait(false); // 预热：等 TCP 拥塞窗口打开
            var (bytes, _, measureMs) = await MeasureWithinAsync(response.Content, SteadyMaxBytes, SteadyWindow, cts.Token).ConfigureAwait(false);
            if (totalSize > 0) item.TotalSize = totalSize;
            item.RangeOk = response.StatusCode == 206;
            if (bytes >= SteadyMinBytes)
            {
                item.SpeedBps = bytes * 1000.0 / Math.Max(measureMs, 10);
                item.SteadyMeasured = true;
            }
        }
        catch (Exception error) when (error is DownloadTransportException or IOException
            || (error is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            // 保留阶段 1 的测速值
        }
    }

    private async Task<(long Bytes, bool EndOfStream, long ElapsedMs)> MeasureWithinAsync(Stream stream, int maxBytes,
        TimeSpan window, CancellationToken cancellationToken)
    {
        var startedMs = _clockMs();
        var (bytes, endOfStream) = await ReadWithinAsync(stream, maxBytes, window, cancellationToken).ConfigureAwait(false);
        return (bytes, endOfStream, Math.Max(_clockMs() - startedMs, 1));
    }

    /// <summary>读到 maxBytes、时间窗结束或流结束为止（时间窗按注入时钟判定，硬超时由调用方的 CTS 兜底）。</summary>
    private async Task<(long Bytes, bool EndOfStream)> ReadWithinAsync(Stream stream, int maxBytes, TimeSpan window,
        CancellationToken cancellationToken)
    {
        var buffer = new byte[IoBufferBytes];
        long total = 0;
        var deadline = _clockMs() + (long)window.TotalMilliseconds;
        while (total < maxBytes)
        {
            var want = (int)Math.Min(buffer.Length, maxBytes - total);
            var read = await stream.ReadAsync(buffer.AsMemory(0, want), cancellationToken).ConfigureAwait(false);
            if (read == 0) return (total, true);
            total += read;
            if (_clockMs() >= deadline) break;
        }
        return (total, false);
    }

    private static async Task<byte[]> ReadCappedAsync(Stream stream, int capBytes, CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[IoBufferBytes];
        while (true)
        {
            var read = await stream.ReadAsync(chunk, cancellationToken).ConfigureAwait(false);
            if (read == 0) break;
            buffer.Write(chunk, 0, read);
            if (buffer.Length > capBytes)
                throw new DownloadTransportException("校验文件超过大小上限，已中止读取。", terminal: true);
        }
        return buffer.ToArray();
    }

    private static long ParseTotalSize(TransportResponse response)
    {
        if (response.StatusCode == 206)
            return RangeProbe.TryParseContentRange(response.ContentRange, out _, out _, out var total) && total is > 0 ? total.Value : 0;
        return response.ContentLength is > 0 ? response.ContentLength.Value : 0;
    }

    internal static long MajoritySize(IEnumerable<GitHubCandidate> items)
    {
        var sizes = items.Select(item => item.TotalSize).ToList();
        var directSize = items.FirstOrDefault(item => item.Mirror.Length == 0)?.TotalSize ?? 0;
        var counted = sizes.Where(size => size > 0);
        if (!counted.Any()) return 0;
        // 平票偏直连：仅直连与一个镜像存活且尺寸不同时，官方直连的报告不应被镜像否决
        return counted.GroupBy(size => size)
            .OrderByDescending(group => group.Count())
            .ThenBy(group => group.Key == directSize ? 0 : 1)
            .First().Key;
    }

    /// <summary>域名节点解析后的公网校验：拒环回/私网/链路本地；198.18/15 基准测试段放行——
    /// fake-IP 代理环境（Clash TUN 等）把所有域名解析到该段由代理转发，按公网拒会把全部节点误清空。
    /// 与 DownloadUrlGuard.EnsureManifestUrl（重定向跳校验）同口径，探活、下载与重定向才闭环。
    /// 解析失败不拦（交给传输层报错），与 DownloadUrlGuard 口径一致。</summary>
    internal bool IsSafeResolvedHost(string host)
    {
        var cleaned = host.TrimEnd('.').Trim('[', ']').Split('%')[0];
        if (IPAddress.TryParse(cleaned, out var literal)) return IsSafeResolvedAddress(literal);
        IPAddress[]? addresses;
        try { addresses = _resolveHost(cleaned); }
        catch (Exception error) when (error is SocketException or ArgumentException) { return true; } // 非法主机名：交给传输层报错
        return addresses is null || addresses.Length == 0 || addresses.All(IsSafeResolvedAddress);
    }

    internal static bool IsSafeResolvedAddress(IPAddress address) =>
        DownloadUrlGuard.IsPublicAddress(address) || DownloadUrlGuard.IsBenchmarkRange(address);

    internal sealed record ReleaseAsset(string Name, long Size, string DownloadUrl, string Digest);
    private sealed record ReleaseInfo(List<ReleaseAsset> Assets, bool FromOfficial);

    [GeneratedRegex(@"^\s*([0-9a-fA-F]{64})\s+\*?(.+?)\s*$")]
    private static partial Regex ChecksumLineRegex();

    [GeneratedRegex(@"(?<=[a-z0-9])(?=[A-Z])")]
    private static partial Regex CamelBoundaryRegex();

    [GeneratedRegex(@"(?<![a-z0-9-])(?:[a-z0-9-]+\.)*(?:github\.com|githubusercontent\.com)\.?(?![a-z0-9-])", RegexOptions.IgnoreCase)]
    private static partial Regex GitHubFamilyHostRegex();

    [GeneratedRegex(@"@(?:[a-z0-9-]+\.)*(?:github\.com|githubusercontent\.com)\.?(?=[/:?#]|$)", RegexOptions.IgnoreCase)]
    private static partial Regex ProxiedUserInfoRegex();

    [GeneratedRegex(@"[?&;]([^=&;?#/]+)=")]
    private static partial Regex ProxiedQueryKeyRegex();
}