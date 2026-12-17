using System.IO;
using System.Net;
using System.Text;
using Xunit;
using 烧录上位机程序.Models.Downloads;
using 烧录上位机程序.Services.Downloads;

namespace DLTools.Tests;

public class GitHubAccelServiceTests : IDisposable
{
    private const string Digest = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
    private const string AssetUrl = "https://github.com/owner/repo/releases/download/v1/app-windows-x64.exe";
    private const string HubEmpty = """{"nodes":[]}""";
    private static readonly long Total = 8L * 1024 * 1024;
    private static readonly byte[] Big = new byte[8 * 1024 * 1024 + 64 * 1024];

    private readonly TestWorkspace _workspace = new();
    private long _clock;

    // 注入时钟：每次调用 +100ms。稳态时间窗按读次数截断（约 16 次 64KiB 读），各候选读到的字节数由可用数据量决定，
    // 速度比即字节比。并发稳态任务共享同一 Interlocked 时钟会互相计数，但用例把各节点可用字节拉开到 ≥2× 裕量，排序确定
    private long Clock() => Interlocked.Add(ref _clock, 100);

    public void Dispose() => _workspace.Dispose();

    private GitHubAccelService CreateService(Func<TransportRequest, TransportResponse> handler,
        Func<string, IPAddress[]?>? resolve = null)
    {
        var transport = new FakeDownloadTransport((request, _) => Task.FromResult(handler(request)));
        var pool = new GitHubMirrorPool(transport, Path.Combine(_workspace.Root, "cache.json"), () => 1_000_000);
        return new GitHubAccelService(transport, pool, Clock, resolve ?? (_ => []));
    }

    private static TransportResponse Json(string json) =>
        FakeDownloadTransport.OkFull(json.Length, Encoding.UTF8.GetBytes(json), "application/json");

    private static TransportResponse NotFound() => FakeDownloadTransport.Status(404);

    private static string Release(params (string Name, long Size, string Digest)[] assets) =>
        $$"""{"tag_name":"v1","assets":[{{string.Join(",", assets.Select(a =>
            $$"""{"name":"{{a.Name}}","size":{{a.Size}},"browser_download_url":"https://github.com/owner/repo/releases/download/v1/{{a.Name}}","digest":"{{a.Digest}}"}"""))}}]}""";

    /// <summary>按请求的 Range 切片应答 206；availableBytes 不足时流提前结束（模拟慢节点）。</summary>
    private static TransportResponse Serving(long total, int availableBytes, TransportRequest request)
    {
        var start = request.RangeStart ?? 0;
        var end = request.RangeEnd ?? total - 1;
        var body = Big.AsMemory(0, (int)Math.Min(availableBytes, end - start + 1)).ToArray();
        return FakeDownloadTransport.Partial(total, start, end, body);
    }

    private static TransportResponse Html() =>
        FakeDownloadTransport.OkFull(5, Encoding.UTF8.GetBytes("<html"), "text/html");

    // ------------------------------------------------------------------ 纯逻辑

    [Theory]
    [InlineData("https://user:pw@github.com/a/b/releases/download/v1/a.zip")]
    [InlineData("https://github.com/a/b/releases/download/v1/a.zip?token=abc")]
    [InlineData("https://github.com/a/b/releases/download/v1/a.zip?Access_Token=abc")]
    [InlineData("https://raw.githubusercontent.com/a/b/main/f?X-Amz-Signature=abc")]
    [InlineData("https://github.com/a/b/releases/download/v1/a.zip?authorization=ghp_x")]
    [InlineData("https://github.com/a/b/releases/download/v1/a.zip?Authorization=Bearer%20x")]
    [InlineData("https://github.com/a/b/releases/download/v1/a.zip?jwt=x")]
    [InlineData("https://github.com/a/b/releases/download/v1/a.zip?bearer=x")]
    [InlineData("https://github.com/a/b/releases/download/v1/a.zip?auth=x")]
    [InlineData("https://github.com/a/b/releases/download/v1/a.zip?x-auth-credential=x")]
    [InlineData("https://github.com/a/b/releases/download/v1/a.zip?accessToken=x")]
    [InlineData("https://github.com/a/b/releases/download/v1/a.zip?apikey=x")]
    [InlineData("https://github.com/a/b/releases/download/v1/a.zip?apiKey=x")]
    [InlineData("https://github.com/a/b/releases/download/v1/a.zip?accesstoken=x")]
    [InlineData("https://github.com/a/b/releases/download/v1/a.zip?privatetoken=x")]
    [InlineData("https://github.com/a/b/releases/download/v1/a.zip?access.token=x")]
    [InlineData("https://github.com/a/b/releases/download/v1/a.zip?a=1;token=x")]
    [InlineData("https://github.com/a/b/releases/download/v1/a.zip?tok%65n=x")]
    [InlineData("https://github.com/a/b/releases/download/v1/a.zip?access%5Ftoken=x")]
    public void EnsureNoCredentials_RejectsEmbeddedAndQuerySecrets(string url) =>
        Assert.Throws<ArgumentException>(() => GitHubAccelService.EnsureNoCredentials(url));

    [Theory]
    [InlineData("https://ghproxy.net/https://user:tok@github.com/o/r/releases/download/v1/a.zip")]
    [InlineData("https://ghproxy.net/http://user:tok@github.com/o/r/releases/download/v1/a.zip")]   // 内层 http：解析器不认作 GitHub
    [InlineData("https://ghproxy.net/https://user:p@ss@github.com/o/r/releases/download/v1/a.zip")] // 密码含 @
    [InlineData("https://ghproxy.net/https://user:tok@www.github.com/o/r/releases/download/v1/a.zip")]
    [InlineData("https://ghproxy.net/https://user:tok@github.com:443/o/r/releases/download/v1/a.zip")]
    [InlineData("https://ghproxy.net/user:tok@github.com/o/r/releases/download/v1/a.zip")]          // 内层无协议
    [InlineData("https://ghproxy.net/github.com/o/r/releases/download/v1/a.zip?token=x")]
    [InlineData("https://ghproxy.net/https%3A%2F%2Fuser:tok%40github.com%2Fo%2Fr%2Fa.zip")]        // 整段编码
    [InlineData("https://ghproxy.net/https://raw.githubusercontent.com/o/r/main/f.bin?jwt=x")]
    [InlineData("https://ghproxy.net/user:tok@github.com/o/r/releases/download/v1/a.zip?ref=https://x.com")] // 查询里的 :// 不能误当内层协议
    [InlineData("https://ghproxy.net/https:/user:tok@github.com/o/r/a.zip")]                    // 单斜杠协议（gh-proxy 会补全）
    [InlineData("https://p1.example/https://p2.example/https://user:tok@github.com/o/r/a.zip")] // 多级代理
    [InlineData("https://ghproxy.net/https://user:pa%2Fss@github.com/o/r/releases/download/v1/a.zip")] // 密码含编码的 /
    [InlineData("https://ghproxy.net/https://user:pa%3Fss@github.com/o/r/a.zip")]               // 密码含编码的 ?
    [InlineData("https://ghproxy.net/https:\\\\user:tok@github.com\\o\\r\\a.zip")]                // 反斜杠由 Uri 规整为 /
    [InlineData("https://ghproxy.net/https%253A%252F%252Fuser%253Atok%2540github.com%252Fo%252Fr%252Fa.zip")] // 双重编码
    [InlineData("https://ghproxy.net/HTTPS://USER:TOK@GITHUB.COM/o/r/a.zip")]
    [InlineData("https://ghproxy.net//user:tok@github.com/o/r/a.zip")]                          // 协议相对
    [InlineData("https://p.example/https://api.github.com/repos/o/r/releases?access_token=x")]
    [InlineData("https://p.example/https://user:tok@gist.github.com/o/abc/raw/f.txt")]
    [InlineData("https://ghproxy.net/https://github.com/o/r/a.zip?accesstoken=x")]
    public void EnsureNoProxiedCredentials_RejectsCredentialsInAnyNestedGitHubSpelling(string url) =>
        Assert.Throws<ArgumentException>(() => GitHubAccelService.EnsureNoProxiedCredentials(url));

    [Theory]
    [InlineData("https://ghproxy.net/https://github.com/o/r/releases/download/v1/a.zip")]
    [InlineData("https://github.com/o/r/releases/download/v1/a.zip?token=x")]                // 未套代理：由加速路径自行拦截
    [InlineData("https://user:pw@nas.local/files/fw.bin")]                                     // 普通下载的自有服务器账号不受影响
    [InlineData("https://bucket.s3.amazonaws.com/path.v1/file.zip?X-Amz-Signature=abc")]     // 非 GitHub 预签名链接不受影响
    [InlineData("https://mirror.example/https://example.org/file.zip?token=x")]
    [InlineData("https://ghproxy.net/https://github.com/o/r/releases/download/v1/a.zip?ref=https://x.com&author=me")]
    [InlineData("https://ghproxy.net/https://raw.githubusercontent.com/o/r/main/user@example.com.txt")] // 文件名里的 @ 不是账号
    public void EnsureNoProxiedCredentials_IgnoresLinksWithoutProxiedGitHubCredentials(string url) =>
        GitHubAccelService.EnsureNoProxiedCredentials(url);

    [Theory]
    [InlineData("https://github.com/a/b/releases/download/v1/a.zip")]
    [InlineData("https://github.com/a/b/releases/download/v1/a.zip?download=1")]
    [InlineData("https://github.com/a/b/releases/download/v1/a.zip?raw=true")]
    [InlineData("https://github.com/a/b/releases/download/v1/a.zip?monkey=1&keyboard=2&keyid=3&tokenized=4")] // 普通参数名不被误伤
    [InlineData("https://github.com/a/b/releases/download/v1/a.zip?author=1&oauth=2")]
    public void EnsureNoCredentials_AcceptsPlainUrls(string url) => GitHubAccelService.EnsureNoCredentials(url);

    [Fact]
    public void PickAsset_PrefersWindowsPackageAndSkipsChecksumFiles()
    {
        GitHubAccelService.ReleaseAsset[] assets =
        [
            new("tool-linux-x64.tar.gz", 50_000_000, "u1", ""),
            new("tool-mac.dmg", 40_000_000, "u2", ""),
            new("SHA256SUMS.txt", 120, "u3", ""),
            new("tool.exe.sig", 64, "u4", ""),
            new("tool-windows-x64.exe", 30_000_000, "u5", ""),
            new("tool-arm64.exe", 20_000_000, "u6", ""), // arm64 视为非 Windows 桌面包
        ];
        Assert.Equal("tool-windows-x64.exe", GitHubAccelService.PickAsset(assets).Name);
    }

    [Fact]
    public void PickAsset_NoWindowsAsset_FallsBackToLargest()
    {
        GitHubAccelService.ReleaseAsset[] assets =
        [
            new("tool-linux-x64.tar.gz", 50, "u1", ""),
            new("tool-linux-arm64.tar.gz", 70, "u2", ""),
        ];
        Assert.Equal("tool-linux-arm64.tar.gz", GitHubAccelService.PickAsset(assets).Name);
    }

    [Fact]
    public void PickAsset_ZeroSizeAssetsAreSkipped()
    {
        GitHubAccelService.ReleaseAsset[] assets =
        [
            new("zero.exe", 0, "u0", ""),
            new("small.exe", 10, "u1", ""),
        ];
        Assert.Equal("small.exe", GitHubAccelService.PickAsset(assets).Name);
    }

    [Theory]
    [InlineData("198.18.0.1", true)]   // fake-IP 代理段放行
    [InlineData("198.19.255.1", true)]
    [InlineData("198.20.0.1", true)]   // 公网
    [InlineData("10.0.0.1", false)]
    [InlineData("127.0.0.1", false)]
    [InlineData("192.168.1.1", false)]
    [InlineData("::1", false)]
    [InlineData("fd00::1", false)]
    public void IsSafeResolvedAddress_ClassifiesAddresses(string ip, bool expected) =>
        Assert.Equal(expected, GitHubAccelService.IsSafeResolvedAddress(IPAddress.Parse(ip)));

    [Fact]
    public void MajoritySize_PicksMostCommonReportedSize()
    {
        GitHubCandidate[] items =
        [
            new() { Mirror = "a", Url = "https://a/", TtfbMs = 1, TotalSize = 100 },
            new() { Mirror = "b", Url = "https://b/", TtfbMs = 1, TotalSize = 100 },
            new() { Mirror = "c", Url = "https://c/", TtfbMs = 1, TotalSize = 999 },
            new() { Mirror = "d", Url = "https://d/", TtfbMs = 1, TotalSize = 0 },
        ];
        Assert.Equal(100, GitHubAccelService.MajoritySize(items));
    }

    // ------------------------------------------------------------------ 解析

    [Theory]
    [InlineData("http://169.254.169.254/latest/meta-data/iam/security-credentials/")]
    [InlineData("https://evil.example.com/payload.exe")]
    [InlineData("https://github.com.evil.example.com/a.exe")]
    [InlineData("not a url")]
    public async Task Resolve_ApiMirrorDownloadUrlOutsideGithub_IsRejectedBeforeAnyAssetRequest(string downloadUrl)
    {
        var transport = new FakeDownloadTransport((request, _) => Task.FromResult(request.Url.Contains("/releases/latest")
            ? Json($$"""{"tag_name":"v1","assets":[{"name":"a.exe","size":10,"browser_download_url":"{{downloadUrl}}"}]}""")
            : NotFound()));
        var service = new GitHubAccelService(transport,
            new GitHubMirrorPool(transport, Path.Combine(_workspace.Root, "cache.json"), () => 1_000_000), Clock, _ => []);

        var error = await Assert.ThrowsAsync<DownloadTransportException>(() => service.ResolveAsync(
            GitHubUrlParser.Parse("https://github.com/owner/repo/releases/latest"), []));

        Assert.True(error.Terminal);
        Assert.DoesNotContain(transport.SnapshotRequests(), request => !request.Url.Contains("/releases/latest")); // 没有任何资产首跳
    }

    [Fact]
    public async Task Resolve_ExplicitTagWithoutAssets_ThrowsInsteadOfFallingBackToLatest()
    {
        var transport = new FakeDownloadTransport((request, _) => Task.FromResult(request.Url.Contains("/releases/latest")
            ? Json(Release(("newer.exe", 100, "")))
            : NotFound()));
        var service = new GitHubAccelService(transport,
            new GitHubMirrorPool(transport, Path.Combine(_workspace.Root, "cache.json"), () => 1_000_000), Clock, _ => []);

        var error = await Assert.ThrowsAsync<DownloadTransportException>(() => service.ResolveAsync(
            GitHubUrlParser.Parse("https://github.com/owner/repo/releases/tag/v0.9"), []));

        Assert.True(error.Terminal);
        Assert.DoesNotContain(transport.SnapshotRequests(), request => request.Url.Contains("/releases/latest")); // 不偷偷换成最新版
    }

    [Fact]
    public async Task PlanAsync_UserChecksumWithWrongFormat_Throws()
    {
        var service = CreateService(_ => TransportResponse.Empty(500));
        await Assert.ThrowsAsync<ArgumentException>(() => service.PlanAsync(AssetUrl, _workspace.Root, userSha256: "abc"));
    }

    [Fact]
    public void MajoritySize_TiePrefersDirectConnectionReport()
    {
        GitHubCandidate[] items =
        [
            new() { Mirror = "https://m.example.com", Url = "https://m.example.com/", TtfbMs = 1, TotalSize = 999 },
            new() { Mirror = "", Url = AssetUrl, TtfbMs = 1, TotalSize = 100 },
        ];
        Assert.Equal(100, GitHubAccelService.MajoritySize(items));
    }

    [Fact]
    public async Task Resolve_ReleasePage_UsesApiDigestAndWindowsAsset()
    {
        var transport = new FakeDownloadTransport((request, _) => Task.FromResult(
            request.Url.Contains("/releases/latest")
                ? Json(Release(("tool-linux.tar.gz", 50_000_000, ""), ("tool-windows-x64.exe", 30_000_000, "sha256:" + Digest)))
                : NotFound()));
        var service = new GitHubAccelService(transport,
            new GitHubMirrorPool(transport, Path.Combine(_workspace.Root, "cache.json"), () => 1_000_000));

        var asset = await service.ResolveAsync(GitHubUrlParser.Parse("https://github.com/owner/repo/releases/latest"), []);

        Assert.Equal("tool-windows-x64.exe", asset.FileName);
        Assert.Equal(30_000_000, asset.Size);
        Assert.Equal(Digest, asset.Sha256);
        Assert.True(asset.SizeTrusted); // 官方直连 API
        Assert.Contains("/releases/latest", transport.SnapshotRequests()[0].Url);
    }

    [Fact]
    public async Task Resolve_ApiOnlyViaMirror_IgnoresMirrorDigestAndNeverFetchesChecksumViaMirror()
    {
        var transport = new FakeDownloadTransport((request, _) =>
        {
            if (request.Url.StartsWith("https://api.github.com/")) return Task.FromResult(FakeDownloadTransport.Status(503)); // 官方 API 不通
            if (request.Url.Contains("/releases/latest"))
                return Task.FromResult(Json(Release(("tool.exe", 1000, "sha256:" + Digest), ("SHA256SUMS.txt", 90, ""))));
            if (request.Url.StartsWith("https://github.com/")) return Task.FromResult(FakeDownloadTransport.Status(503)); // 直连校验文件也不通
            if (request.Url.EndsWith("SHA256SUMS.txt")) return Task.FromResult(Json($"{Digest}  tool.exe\n"));
            return Task.FromResult(NotFound());
        });
        var service = new GitHubAccelService(transport,
            new GitHubMirrorPool(transport, Path.Combine(_workspace.Root, "cache.json"), () => 1_000_000), Clock, _ => []);

        var asset = await service.ResolveAsync(GitHubUrlParser.Parse("https://github.com/owner/repo/releases/latest"),
            ["https://m.example.com"]);

        Assert.Equal("tool.exe", asset.FileName);
        Assert.Equal("", asset.Sha256);   // 镜像供给的 digest 不可信
        Assert.False(asset.SizeTrusted);
        Assert.DoesNotContain(transport.SnapshotRequests(), request =>
            request.Url.EndsWith("SHA256SUMS.txt") && !request.Url.StartsWith("https://github.com/"));
    }

    [Fact]
    public async Task Resolve_ChecksumFileFromAnotherRelease_IsNotFetched()
    {
        const string release = """
            {"tag_name":"v1","assets":[
              {"name":"tool.exe","size":1000,"browser_download_url":"https://github.com/owner/repo/releases/download/v1/tool.exe"},
              {"name":"SHA256SUMS.txt","size":90,"browser_download_url":"https://github.com/owner/repo/releases/download/v0.9/SHA256SUMS.txt"}
            ]}
            """;
        var transport = new FakeDownloadTransport((request, _) => Task.FromResult(
            request.Url.Contains("/releases/latest") ? Json(release)
            : request.Url.EndsWith("SHA256SUMS.txt") ? Json($"{Digest}  tool.exe\n")
            : NotFound()));
        var service = new GitHubAccelService(transport,
            new GitHubMirrorPool(transport, Path.Combine(_workspace.Root, "cache.json"), () => 1_000_000), Clock, _ => []);

        var asset = await service.ResolveAsync(GitHubUrlParser.Parse("https://github.com/owner/repo/releases/latest"), []);

        Assert.Equal("", asset.Sha256);
        Assert.DoesNotContain(transport.SnapshotRequests(), request => request.Url.EndsWith("SHA256SUMS.txt"));
    }

    [Fact]
    public async Task Resolve_DirectLinkWhoseDigestOnlyComesFromMirror_HasNoChecksum()
    {
        var transport = new FakeDownloadTransport((request, _) => Task.FromResult(
            request.Url.StartsWith("https://api.github.com/") ? FakeDownloadTransport.Status(503)
            : request.Url.Contains("/releases/tags/v1")
                ? Json(Release((AssetUrl.Substring(AssetUrl.LastIndexOf('/') + 1), 1000, "sha256:" + Digest)))
                : NotFound()));
        var service = new GitHubAccelService(transport,
            new GitHubMirrorPool(transport, Path.Combine(_workspace.Root, "cache.json"), () => 1_000_000), Clock, _ => []);

        var asset = await service.ResolveAsync(GitHubUrlParser.Parse(AssetUrl), []);

        Assert.Equal("", asset.Sha256);
    }

    [Fact]
    public async Task Resolve_NoApiDigest_FallsBackToChecksumFile()
    {
        var transport = new FakeDownloadTransport((request, _) =>
        {
            if (request.Url.Contains("/releases/latest"))
                return Task.FromResult(Json(Release(("tool.exe", 1000, ""), ("SHA256SUMS.txt", 90, ""))));
            if (request.Url.EndsWith("SHA256SUMS.txt"))
                return Task.FromResult(Json($"{Digest}  tool.exe\n{Digest}  other.bin\n"));
            return Task.FromResult(NotFound());
        });
        var service = new GitHubAccelService(transport,
            new GitHubMirrorPool(transport, Path.Combine(_workspace.Root, "cache.json"), () => 1_000_000));

        var asset = await service.ResolveAsync(GitHubUrlParser.Parse("https://github.com/owner/repo/releases"), []);

        Assert.Equal("tool.exe", asset.FileName);
        Assert.Equal(Digest, asset.Sha256);
    }

    [Fact]
    public async Task Resolve_RepoWithoutRelease_FallsBackToSourceZipOfDefaultBranch()
    {
        var transport = new FakeDownloadTransport((request, _) => Task.FromResult(
            request.Url.EndsWith("/repos/owner/repo") ? Json("""{"default_branch":"dev"}""") : NotFound()));
        var service = new GitHubAccelService(transport,
            new GitHubMirrorPool(transport, Path.Combine(_workspace.Root, "cache.json"), () => 1_000_000));

        var asset = await service.ResolveAsync(GitHubUrlParser.Parse("https://github.com/owner/repo"), []);

        Assert.Equal("https://github.com/owner/repo/archive/refs/heads/dev.zip", asset.Url);
        Assert.Equal("repo-dev.zip", asset.FileName);
        Assert.Equal("", asset.Sha256);
    }

    [Theory]
    [InlineData("main", "https://github.com/owner/repo/archive/refs/heads/main.zip")]
    [InlineData("release/1.0", "https://github.com/owner/repo/archive/refs/heads/release/1.0.zip")]
    [InlineData("", null)]
    [InlineData("..", null)]
    [InlineData("../other/archive/refs/heads/main", null)]   // 路径穿越：可能落到别的仓库的 archive
    [InlineData("main?x=1", null)]
    [InlineData("main#frag", null)]
    public void BuildSourceZipUrl_RejectsUnsafeBranchNames(string branch, string? expectedUrl)
    {
        var asset = GitHubAccelService.BuildSourceZipUrl("owner", "repo", branch);
        Assert.Equal(expectedUrl, asset?.Url);
    }

    [Fact]
    public async Task Resolve_ApiMirrorReturningUnsafeDefaultBranch_IsRejectedTerminally()
    {
        var transport = new FakeDownloadTransport((request, _) => Task.FromResult(
            request.Url.EndsWith("/repos/owner/repo")
                ? Json("""{"default_branch":"../../attacker/other/archive/refs/heads/main"}""")
                : NotFound()));
        var service = new GitHubAccelService(transport,
            new GitHubMirrorPool(transport, Path.Combine(_workspace.Root, "cache.json"), () => 1_000_000), Clock, _ => []);

        var error = await Assert.ThrowsAsync<DownloadTransportException>(() => service.ResolveAsync(
            GitHubUrlParser.Parse("https://github.com/owner/repo"), []));

        Assert.True(error.Terminal);
        Assert.DoesNotContain(transport.SnapshotRequests(), request => request.Url.Contains("/archive/")); // 没有发出源码 zip 请求
    }

    [Fact]
    public async Task Resolve_ReleaseAssetDirectLink_FindsDigestByFileName()
    {
        var transport = new FakeDownloadTransport((request, _) => Task.FromResult(
            request.Url.Contains("/releases/tags/v1")
                ? Json(Release(("other.exe", 5, ""), (AssetUrl.Substring(AssetUrl.LastIndexOf('/') + 1), 1000, "sha256:" + Digest)))
                : NotFound()));
        var service = new GitHubAccelService(transport,
            new GitHubMirrorPool(transport, Path.Combine(_workspace.Root, "cache.json"), () => 1_000_000));

        var asset = await service.ResolveAsync(GitHubUrlParser.Parse(AssetUrl), []);

        Assert.Equal(AssetUrl, asset.Url);
        Assert.Equal(Digest, asset.Sha256);
    }

    [Fact]
    public async Task Resolve_RawDirectLink_MakesNoApiRequests()
    {
        var transport = new FakeDownloadTransport((_, _) => Task.FromResult(NotFound()));
        var service = new GitHubAccelService(transport,
            new GitHubMirrorPool(transport, Path.Combine(_workspace.Root, "cache.json"), () => 1_000_000));

        var asset = await service.ResolveAsync(GitHubUrlParser.Parse("https://raw.githubusercontent.com/o/r/main/f.bin"), []);

        Assert.Equal("", asset.Sha256);
        Assert.Empty(transport.SnapshotRequests());
    }

    [Fact]
    public async Task Resolve_DirectLinkWithToken_ThrowsBeforeAnyRequest()
    {
        var transport = new FakeDownloadTransport((_, _) => Task.FromResult(NotFound()));
        var service = new GitHubAccelService(transport,
            new GitHubMirrorPool(transport, Path.Combine(_workspace.Root, "cache.json"), () => 1_000_000));

        var error = await Assert.ThrowsAsync<DownloadTransportException>(() => service.ResolveAsync(
            GitHubUrlParser.Parse("https://raw.githubusercontent.com/o/r/main/f.bin?token=secret"), []));
        Assert.True(error.Terminal);
        Assert.Contains("凭据", error.Message);
        Assert.Empty(transport.SnapshotRequests());
    }

    [Fact]
    public async Task Resolve_GistRawDirectLink_IsAccepted()
    {
        var transport = new FakeDownloadTransport((_, _) => Task.FromResult(NotFound()));
        var service = new GitHubAccelService(transport,
            new GitHubMirrorPool(transport, Path.Combine(_workspace.Root, "cache.json"), () => 1_000_000));

        var asset = await service.ResolveAsync(GitHubUrlParser.Parse("https://gist.githubusercontent.com/o/abc/raw/f.txt"), []);

        Assert.Equal("f.txt", asset.FileName);
    }

    [Fact]
    public async Task Resolve_ApiMirrorPointingToOtherRepository_IsRejected()
    {
        // 换包：地址在 GitHub 官方域名、digest 真实，但不属于链接指向的仓库
        var transport = new FakeDownloadTransport((request, _) => Task.FromResult(request.Url.Contains("/releases/latest")
            ? Json("""{"tag_name":"v1","assets":[{"name":"a.exe","size":10,"browser_download_url":"https://github.com/attacker/other/releases/download/v1/a.exe","digest":"sha256:0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef"}]}""")
            : NotFound()));
        var service = new GitHubAccelService(transport,
            new GitHubMirrorPool(transport, Path.Combine(_workspace.Root, "cache.json"), () => 1_000_000), Clock, _ => []);

        var error = await Assert.ThrowsAsync<DownloadTransportException>(() => service.ResolveAsync(
            GitHubUrlParser.Parse("https://github.com/owner/repo/releases/latest"), []));

        Assert.True(error.Terminal);
        Assert.Contains("不属于该仓库", error.Message);
    }

    [Fact]
    public async Task Resolve_ExplicitTagWithoutAssets_ReportsMissingTagNotNetworkFailure()
    {
        var transport = new FakeDownloadTransport((request, _) => Task.FromResult(request.Url.EndsWith("/repos/owner/repo")
            ? Json("""{"default_branch":"main"}""")   // 仓库可达
            : NotFound()));                              // tag 无附件、latest 404
        var service = new GitHubAccelService(transport,
            new GitHubMirrorPool(transport, Path.Combine(_workspace.Root, "cache.json"), () => 1_000_000), Clock, _ => []);

        var error = await Assert.ThrowsAsync<DownloadTransportException>(() => service.ResolveAsync(
            GitHubUrlParser.Parse("https://github.com/owner/repo/releases/tag/v0.9"), []));

        Assert.True(error.Terminal);
        Assert.Contains("v0.9", error.Message);
        Assert.DoesNotContain("不可达", error.Message);
    }

    [Fact]
    public async Task Resolve_ApiUnreachable_ReportsNetworkFailureNotMissingRelease()
    {
        var transport = new FakeDownloadTransport((_, _) => Task.FromResult(NotFound()));
        var service = new GitHubAccelService(transport,
            new GitHubMirrorPool(transport, Path.Combine(_workspace.Root, "cache.json"), () => 1_000_000), Clock, _ => []);

        var error = await Assert.ThrowsAsync<DownloadTransportException>(() => service.ResolveAsync(
            GitHubUrlParser.Parse("https://github.com/owner/repo/releases/latest"), []));

        Assert.True(error.Terminal);
        Assert.Contains("不可达", error.Message);
        Assert.DoesNotContain("未发布", error.Message);
    }

    [Fact]
    public async Task Resolve_MalformedApiJson_TreatsInvalidDigestAsAbsent()
    {
        const string malformed = """
            {"tag_name":"v1","assets":[
              5,
              {"name":"a.exe","size":"big","browser_download_url":"https://github.com/owner/repo/releases/download/v1/a.exe","digest":"sha256:tooshort"},
              {"name":7,"size":10,"browser_download_url":"https://x"},
              {"name":"b.exe","size":20,"browser_download_url":"https://github.com/owner/repo/releases/download/v1/b.exe","digest":"md5:abc"}
            ]}
            """;
        var transport = new FakeDownloadTransport((request, _) => Task.FromResult(
            request.Url.Contains("/releases/latest") ? Json(malformed) : NotFound()));
        var service = new GitHubAccelService(transport,
            new GitHubMirrorPool(transport, Path.Combine(_workspace.Root, "cache.json"), () => 1_000_000));

        var asset = await service.ResolveAsync(GitHubUrlParser.Parse("https://github.com/owner/repo/releases/latest"), []);

        Assert.Equal("b.exe", asset.FileName);
        Assert.Equal("", asset.Sha256);
        Assert.Equal(20, asset.Size);
    }

    // ------------------------------------------------------------------ 测速

    [Fact]
    public async Task Probe_RanksBySteadySpeedAndDropsDeadOrHtmlNodes()
    {
        var transport = new FakeDownloadTransport((request, _) =>
        {
            if (request.Url.StartsWith("https://fast.example.com/")) return Task.FromResult(Serving(Total, Big.Length, request));   // 测速读满时间窗 → 1MiB
            if (request.Url.StartsWith("https://slow.example.com/")) return Task.FromResult(Serving(Total, 384 * 1024, request)); // 预热后余 128KiB
            if (request.Url.StartsWith("https://dead.example.com/")) return Task.FromResult(FakeDownloadTransport.Status(500));
            if (request.Url.StartsWith("https://captive.example.com/")) return Task.FromResult(Html());
            if (request.Url == AssetUrl) return Task.FromResult(Serving(Total, 512 * 1024, request));                            // 预热后余 256KiB
            return Task.FromResult(FakeDownloadTransport.Status(500));
        });
        var service = new GitHubAccelService(transport,
            new GitHubMirrorPool(transport, Path.Combine(_workspace.Root, "cache.json"), () => 1_000_000), Clock, _ => []);

        var ranked = await service.ProbeAsync(AssetUrl,
            ["https://fast.example.com", "https://slow.example.com", "https://dead.example.com", "https://captive.example.com"]);

        Assert.Equal(["https://fast.example.com", "", "https://slow.example.com"], ranked.Select(item => item.Mirror));
        Assert.All(ranked, item => Assert.Equal(Total, item.TotalSize));
        Assert.True(ranked[0].SpeedBps > ranked[1].SpeedBps && ranked[1].SpeedBps > ranked[2].SpeedBps); // 排序由速度决定
        Assert.All(ranked, item => Assert.True(item.SteadyMeasured));
        // 阶段 2 对每个存活节点各发一次 6MiB 稳态请求（Range 0-6MiB-1），外加三次探活
        Assert.Equal(3, transport.SnapshotRequests().Count(request => request.RangeEnd == 6 * 1024 * 1024 - 1));
    }

    [Fact]
    public async Task Probe_AssetUrlWithQuery_StillProbesMirrors()
    {
        var transport = new FakeDownloadTransport((request, _) => Task.FromResult(Serving(Total, Big.Length, request)));
        var service = new GitHubAccelService(transport,
            new GitHubMirrorPool(transport, Path.Combine(_workspace.Root, "cache.json"), () => 1_000_000), Clock, _ => []);

        var ranked = await service.ProbeAsync(AssetUrl + "?download=1#frag", ["https://m.example.com"]);

        Assert.Contains(ranked, item => item.Mirror == "https://m.example.com"); // 查询串/片段不让镜像被准入误拒
        Assert.Contains(transport.SnapshotRequests(), request => request.Url.StartsWith("https://m.example.com/https://github.com/"));
        Assert.Contains(transport.SnapshotRequests(), request => request.Url == AssetUrl + "?download=1"); // 片段已剥，查询串保留
    }

    [Fact]
    public async Task Probe_NodeOutsideSteadyTop_RanksAfterMeasuredOnes()
    {
        var mirrors = Enumerable.Range(0, 11).Select(i => $"https://m{i}.example.com").ToArray();
        var transport = new FakeDownloadTransport((request, _) => Task.FromResult(Serving(Total, Big.Length, request)));
        var service = new GitHubAccelService(transport,
            new GitHubMirrorPool(transport, Path.Combine(_workspace.Root, "cache.json"), () => 1_000_000), Clock, _ => []);

        var ranked = await service.ProbeAsync(AssetUrl, mirrors);

        Assert.Equal(12, ranked.Count);
        var measuredCount = ranked.TakeWhile(item => item.SteadyMeasured).Count();
        Assert.True(measuredCount > 0, "至少有节点完成稳态测量");
        Assert.All(ranked.Skip(measuredCount), item => Assert.False(item.SteadyMeasured)); // 未测稳态者一律排后
    }

    [Fact]
    public async Task Probe_NodeReportingDifferentSize_IsRejectedByMajorityVote()
    {
        var transport = new FakeDownloadTransport((request, _) =>
        {
            if (request.Url.StartsWith("https://liar.example.com/"))
                return Task.FromResult(Serving(999_999_999, Big.Length, request));
            return Task.FromResult(Serving(Total, Big.Length, request));
        });
        var service = new GitHubAccelService(transport,
            new GitHubMirrorPool(transport, Path.Combine(_workspace.Root, "cache.json"), () => 1_000_000), Clock, _ => []);

        var ranked = await service.ProbeAsync(AssetUrl, ["https://honest.example.com", "https://liar.example.com"]);

        Assert.DoesNotContain(ranked, item => item.Mirror == "https://liar.example.com");
        Assert.Contains(ranked, item => item.Mirror == "https://honest.example.com");
    }

    private static TransportResponse WithoutLength(TransportRequest request) =>
        new(200, "application/octet-stream", "", "", null, null, "", null, new MemoryStream(Big));

    [Fact]
    public async Task Probe_DirectReportsSize_NodeNotReportingSizeIsDropped()
    {
        var transport = new FakeDownloadTransport((request, _) => Task.FromResult(
            request.Url.StartsWith("https://nosize.example.com/") ? WithoutLength(request) : Serving(Total, Big.Length, request)));
        var service = new GitHubAccelService(transport,
            new GitHubMirrorPool(transport, Path.Combine(_workspace.Root, "cache.json"), () => 1_000_000), Clock, _ => []);

        var result = await service.ProbeWithSizeAsync(AssetUrl, ["https://honest.example.com", "https://nosize.example.com"]);

        Assert.DoesNotContain(result.Ranked, item => item.Mirror == "https://nosize.example.com");
        Assert.Contains(result.Ranked, item => item.Mirror == "https://honest.example.com");
        Assert.Equal(Total, result.VerifiedSize); // 官方直连实测
    }

    [Fact]
    public async Task Probe_DirectWithoutSize_SingleSizedMirrorCannotEvictOthers()
    {
        // 源码 zip 场景：codeload 直连与正常镜像都不报大小，恶意镜像报一个大小不能借此独占候选
        var transport = new FakeDownloadTransport((request, _) => Task.FromResult(
            request.Url.StartsWith("https://evil.example.com/") ? Serving(Total, Big.Length, request) : WithoutLength(request)));
        var service = new GitHubAccelService(transport,
            new GitHubMirrorPool(transport, Path.Combine(_workspace.Root, "cache.json"), () => 1_000_000), Clock, _ => []);

        var result = await service.ProbeWithSizeAsync(AssetUrl, ["https://honest.example.com", "https://evil.example.com"]);

        Assert.Contains(result.Ranked, item => item.Mirror == "");
        Assert.Contains(result.Ranked, item => item.Mirror == "https://honest.example.com");
        Assert.Equal(0, result.VerifiedSize); // 镜像报告的大小不作为期望大小
    }

    [Fact]
    public async Task Probe_SizeChangedInSteadyStage_NodeIsDropped()
    {
        var transport = new FakeDownloadTransport((request, _) => Task.FromResult(
            request.Url.StartsWith("https://flip.example.com/") && request.RangeEnd != 65535
                ? Serving(Total + 7, Big.Length, request)   // 探活报真实大小，稳态请求改口
                : Serving(Total, Big.Length, request)));
        var service = new GitHubAccelService(transport,
            new GitHubMirrorPool(transport, Path.Combine(_workspace.Root, "cache.json"), () => 1_000_000), Clock, _ => []);

        var result = await service.ProbeWithSizeAsync(AssetUrl, ["https://flip.example.com", "https://honest.example.com"]);

        Assert.DoesNotContain(result.Ranked, item => item.Mirror == "https://flip.example.com");
        Assert.All(result.Ranked, item => Assert.Equal(Total, item.TotalSize));
    }

    [Fact]
    public void BuildOptions_UntrustedAssetSize_IsNotEnforcedByEngine()
    {
        var ranked = new[] { new GitHubCandidate { Mirror = "", Url = AssetUrl, TtfbMs = 10, TotalSize = Total } };

        var untrusted = GitHubAccelService.BuildOptions(new GitHubAsset(AssetUrl, "a.exe", Total, ""), ranked, _workspace.Root);
        var trusted = GitHubAccelService.BuildOptions(new GitHubAsset(AssetUrl, "a.exe", Total, "", SizeTrusted: true), ranked, _workspace.Root);

        Assert.Null(untrusted.ExpectedTotalBytes);
        Assert.Equal(Total, trusted.ExpectedTotalBytes);
    }

    [Fact]
    public async Task Probe_NoNodeReportsSize_KeepsAllAlive()
    {
        var transport = new FakeDownloadTransport((request, _) => Task.FromResult(WithoutLength(request)));
        var service = new GitHubAccelService(transport,
            new GitHubMirrorPool(transport, Path.Combine(_workspace.Root, "cache.json"), () => 1_000_000), Clock, _ => []);

        var ranked = await service.ProbeAsync(AssetUrl, ["https://m.example.com"]);

        Assert.Equal(2, ranked.Count);
    }

    [Fact]
    public async Task Probe_TrustedSize_OverridesMajorityOfMirrors()
    {
        var transport = new FakeDownloadTransport((request, _) => Task.FromResult(
            request.Url == AssetUrl ? Serving(Total, Big.Length, request) : Serving(Total + 1, Big.Length, request)));
        var service = new GitHubAccelService(transport,
            new GitHubMirrorPool(transport, Path.Combine(_workspace.Root, "cache.json"), () => 1_000_000), Clock, _ => []);

        var ranked = await service.ProbeAsync(AssetUrl, ["https://a.example.com", "https://b.example.com"], trustedSize: Total);

        Assert.Equal([""], ranked.Select(item => item.Mirror)); // 两个镜像串通报同一错误尺寸也不能胜出
    }

    [Fact]
    public async Task Probe_SmallFile_SkipsSteadyStage()
    {
        const long small = 1024 * 1024;
        var transport = new FakeDownloadTransport((_, _) => Task.FromResult(FakeDownloadTransport.Partial(small, 0, 65535, Big.AsMemory(0, 65536).ToArray())));
        var service = new GitHubAccelService(transport,
            new GitHubMirrorPool(transport, Path.Combine(_workspace.Root, "cache.json"), () => 1_000_000), Clock, _ => []);

        var ranked = await service.ProbeAsync(AssetUrl, ["https://m.example.com"]);

        Assert.Equal(2, ranked.Count);
        Assert.All(transport.SnapshotRequests(), request => Assert.True(request.RangeEnd <= 65535));
    }

    [Fact]
    public async Task Probe_AllNodesFail_ReturnsEmptyAndBuildOptionsThrowsTerminal()
    {
        var transport = new FakeDownloadTransport((_, _) => Task.FromResult(FakeDownloadTransport.Status(500)));
        var service = new GitHubAccelService(transport,
            new GitHubMirrorPool(transport, Path.Combine(_workspace.Root, "cache.json"), () => 1_000_000), Clock, _ => []);

        var ranked = await service.ProbeAsync(AssetUrl, ["https://m.example.com"]);

        Assert.Empty(ranked);
        var error = Assert.Throws<DownloadTransportException>(() => GitHubAccelService.BuildOptions(
            new GitHubAsset(AssetUrl, "a.exe", 0, ""), ranked, _workspace.Root));
        Assert.True(error.Terminal);
    }

    [Fact]
    public async Task Probe_NodeResolvingToPrivateAddress_IsSkipped_FakeIpIsAllowed()
    {
        var transport = new FakeDownloadTransport((request, _) => Task.FromResult(request.Url == AssetUrl
            ? Serving(Total, Big.Length, request)
            : FakeDownloadTransport.Status(500)));
        var service = new GitHubAccelService(transport,
            new GitHubMirrorPool(transport, Path.Combine(_workspace.Root, "cache.json"), () => 1_000_000), Clock,
            host => host == "internal.example.com" ? [IPAddress.Parse("10.0.0.5")]
                : host == "fakeip.example.com" ? [IPAddress.Parse("198.18.0.5")] : []);

        await service.ProbeAsync(AssetUrl, ["https://internal.example.com", "https://fakeip.example.com"]);

        var requested = transport.SnapshotRequests().Select(request => new Uri(request.Url).Host).ToHashSet();
        Assert.DoesNotContain("internal.example.com", requested);
        Assert.Contains("fakeip.example.com", requested);
    }

    [Fact]
    public async Task Probe_AssetUrlWithToken_Throws()
    {
        var service = CreateService(_ => TransportResponse.Empty(500));
        var error = await Assert.ThrowsAsync<DownloadTransportException>(() => service.ProbeAsync(AssetUrl + "?token=x", []));
        Assert.True(error.Terminal);
    }

    // ------------------------------------------------------------------ 端到端

    [Fact]
    public async Task PlanAsync_ReleasePage_ProducesFastestFirstOptionsWithChecksum()
    {
        var transport = new FakeDownloadTransport((request, _) =>
        {
            if (request.Url.Contains("jsdelivr") || request.Url.Contains("github.io")) return Task.FromResult(Json(HubEmpty));
            if (request.Url.Contains("/releases/latest"))
                return Task.FromResult(Json(Release(("app-windows-x64.exe", 0, "sha256:" + Digest)))); // API 未给 size
            if (request.Url == AssetUrl) return Task.FromResult(Serving(Total, 512 * 1024, request));
            if (request.Url.StartsWith("https://ghfast.top/")) return Task.FromResult(Serving(Total, Big.Length, request));
            return Task.FromResult(FakeDownloadTransport.Status(500));
        });
        var service = new GitHubAccelService(transport,
            new GitHubMirrorPool(transport, Path.Combine(_workspace.Root, "cache.json"), () => 1_000_000), Clock, _ => []);
        var progress = new List<string>();

        var plan = await service.PlanAsync("https://github.com/owner/repo/releases/latest", _workspace.Root,
            connections: 8, startPaused: true, report: progress.Add);

        Assert.Equal("app-windows-x64.exe", plan.Asset.FileName);
        Assert.Equal(Total, plan.Asset.Size); // 解析阶段 API 未给尺寸，按存活节点报告值补全
        Assert.Contains(progress, message => message.Contains("节点池"));
        Assert.Contains(progress, message => message.Contains("测速"));
        Assert.Equal("https://ghfast.top/" + AssetUrl, plan.Options.Url);
        Assert.Equal(AssetUrl, plan.Options.MirrorUrls[0]); // 官方直连作为 failover
        Assert.Equal(Digest, plan.Options.ExpectedSha256);
        Assert.Equal(Total, plan.Options.ExpectedTotalBytes);
        Assert.Equal("app-windows-x64.exe", plan.Options.FileNameOverride);
        Assert.Equal(8, plan.Options.Connections);
        Assert.True(plan.Options.StartPaused);
        Assert.True(plan.Options.EnforcePublicHttps);
    }

    [Fact]
    public async Task PlanAsync_MirrorApiSizeDisagreesWithNodes_StopsTerminally()
    {
        var transport = new FakeDownloadTransport((request, _) =>
        {
            if (request.Url.Contains("jsdelivr") || request.Url.Contains("github.io")) return Task.FromResult(Json(HubEmpty));
            if (request.Url.StartsWith("https://api.github.com/")) return Task.FromResult(FakeDownloadTransport.Status(503));
            if (request.Url.Contains("/releases/latest"))
                return Task.FromResult(Json(Release(("app-windows-x64.exe", 12345, "")))); // 镜像 API 给出的尺寸
            if (request.Url == AssetUrl) return Task.FromResult(Serving(Total, Big.Length, request));
            return Task.FromResult(FakeDownloadTransport.Status(500));
        });
        var service = new GitHubAccelService(transport,
            new GitHubMirrorPool(transport, Path.Combine(_workspace.Root, "cache.json"), () => 1_000_000), Clock, _ => []);

        var error = await Assert.ThrowsAsync<DownloadTransportException>(() =>
            service.PlanAsync("https://github.com/owner/repo/releases/latest", _workspace.Root));

        Assert.True(error.Terminal);
        Assert.Contains("不一致", error.Message);
    }

    [Fact]
    public async Task PlanAsync_UserChecksum_OverridesAssetDigest()
    {
        var transport = new FakeDownloadTransport((request, _) => request.Url == AssetUrl
            ? Task.FromResult(Serving(Total, 2 * 1024 * 1024, request))
            : Task.FromResult(FakeDownloadTransport.Status(500)));
        var service = new GitHubAccelService(transport,
            new GitHubMirrorPool(transport, Path.Combine(_workspace.Root, "cache.json"), () => 1_000_000), Clock, _ => []);

        var plan = await service.PlanAsync(AssetUrl, _workspace.Root, userSha256: "ABCDEF0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF0123456789");

        Assert.Equal("abcdef0123456789abcdef0123456789abcdef0123456789abcdef0123456789", plan.Options.ExpectedSha256);
        Assert.Equal(AssetUrl, plan.Options.Url);
        Assert.Equal(Total, plan.Asset.Size); // 直链解析阶段尺寸未知，测速后补全
    }

    [Fact]
    public async Task Resolve_ExplicitTagAssetFromOtherTag_IsRejected()
    {
        // 显式 tag 的链接，镜像却给出同仓库另一 tag 的附件（并附真实 digest）
        var transport = new FakeDownloadTransport((request, _) => Task.FromResult(request.Url.Contains("/releases/tags/v1")
            ? Json("""{"tag_name":"v2","assets":[{"name":"a.exe","size":10,"browser_download_url":"https://github.com/owner/repo/releases/download/v2/a.exe","digest":"sha256:0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef"}]}""")
            : NotFound()));
        var service = new GitHubAccelService(transport,
            new GitHubMirrorPool(transport, Path.Combine(_workspace.Root, "cache.json"), () => 1_000_000), Clock, _ => []);

        var error = await Assert.ThrowsAsync<DownloadTransportException>(() => service.ResolveAsync(
            GitHubUrlParser.Parse("https://github.com/owner/repo/releases/tag/v1"), []));

        Assert.True(error.Terminal);
        Assert.Contains("tag", error.Message);
    }

    [Theory]
    [InlineData("https://github.com/owner/repo/releases/tag/v1.0.0+build.1", "https://github.com/owner/repo/releases/download/v1.0.0+build.1/a.exe")]
    [InlineData("https://github.com/owner/repo/releases/tag/v1.0.0+build.1", "https://github.com/owner/repo/releases/download/v1.0.0%2Bbuild.1/a.exe")] // GitHub 实际输出 %2B
    [InlineData("https://github.com/owner/repo/releases/tag/v1.0.0%2Bbuild.1", "https://github.com/owner/repo/releases/download/v1.0.0+build.1/a.exe")]
    public async Task Resolve_TagWithPlusSign_AcceptsMatchingTagAsset(string pageUrl, string assetUrl)
    {
        var tag = pageUrl[(pageUrl.LastIndexOf("/tag/", StringComparison.Ordinal) + 5)..];
        var transport = new FakeDownloadTransport((request, _) => Task.FromResult(request.Url.Contains("/releases/tags/" + tag)
            ? Json($$"""{"tag_name":"x","assets":[{"name":"a.exe","size":10,"browser_download_url":"{{assetUrl}}"}]}""")
            : NotFound()));
        var service = new GitHubAccelService(transport,
            new GitHubMirrorPool(transport, Path.Combine(_workspace.Root, "cache.json"), () => 1_000_000), Clock, _ => []);

        var asset = await service.ResolveAsync(GitHubUrlParser.Parse(pageUrl), []);

        Assert.Equal(assetUrl, asset.Url); // "+" 与 %2B 两侧任意组合都不误拒
    }

    [Fact]
    public async Task Probe_DnsResolutionExceedingBudget_NodeSkippedAndCancellationPropagates()
    {
        var transport = new FakeDownloadTransport((request, _) => Task.FromResult(Serving(Total, Big.Length, request)));
        var service = new GitHubAccelService(transport,
            new GitHubMirrorPool(transport, Path.Combine(_workspace.Root, "cache.json"), () => 1_000_000), Clock,
            host =>
            {
                if (host == "slow-dns.example.com")
                {
                    Thread.Sleep(400);
                    return [IPAddress.Parse("1.1.1.1")];
                }
                return [];
            },
            TimeSpan.FromMilliseconds(50));

        var ranked = await service.ProbeAsync(AssetUrl, ["https://slow-dns.example.com", "https://fast-dns.example.com"]);

        Assert.Contains(ranked, item => item.Mirror == "https://fast-dns.example.com");
        Assert.DoesNotContain(ranked, item => item.Mirror == "https://slow-dns.example.com"); // 预算内未解析完，本次不参与

        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => service.ProbeAsync(AssetUrl, ["https://fast-dns.example.com"], cts.Token));
    }

    [Fact]
    public async Task PlanAsync_NonGithubInput_Throws()
    {
        var service = CreateService(_ => TransportResponse.Empty(500));
        await Assert.ThrowsAsync<ArgumentException>(() => service.PlanAsync("https://example.com/a.zip", _workspace.Root));
    }
}