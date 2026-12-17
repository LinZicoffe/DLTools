using System.IO;
using System.Text;
using Xunit;
using 烧录上位机程序.Services.Downloads;

namespace DLTools.Tests;

public class GitHubMirrorPoolTests : IDisposable
{
    private const string HubJson = """
        {"nodes":[
          {"category":"universal_proxy","url":"https://new.example.com/","capabilities":["release"]},
          {"category":"universal_proxy","url":"https://ghfast.top"},
          {"category":"universal_proxy","domain":"domain-only.example.com"},
          {"category":"universal_proxy","url":"http://insecure.example.com"},
          {"category":"release_only","url":"https://wrong-category.example.com"},
          {"category":"universal_proxy","url":"https://archive-only.example.com","capabilities":["archive"]}
        ]}
        """;

    private readonly TestWorkspace _workspace = new();
    private long _now = 1_000_000;

    private string CachePath => Path.Combine(_workspace.Root, "mirrors-cache.json");

    private GitHubMirrorPool CreatePool(Func<TransportRequest, TransportResponse> handler) =>
        new(new FakeDownloadTransport((request, _) => Task.FromResult(handler(request))), CachePath, () => _now);

    private static TransportResponse Json(string json) =>
        FakeDownloadTransport.OkFull(json.Length, Encoding.UTF8.GetBytes(json), "application/json");

    public void Dispose() => _workspace.Dispose();

    [Fact]
    public void BuildProxyUrl_EmptyMirror_ReturnsOriginalUrl()
    {
        Assert.Equal("https://github.com/a/b", GitHubMirrorPool.BuildProxyUrl("", "https://github.com/a/b"));
        Assert.Equal("https://gh.example.com/https://github.com/a/b",
            GitHubMirrorPool.BuildProxyUrl("https://gh.example.com/", "https://github.com/a/b"));
    }

    [Fact]
    public async Task Load_HubNodes_OnlineFirstThenFallbackAndDeduped()
    {
        var pool = CreatePool(_ => Json(HubJson));
        var mirrors = await pool.LoadAsync();

        Assert.Equal("https://new.example.com", mirrors[0]);                  // 在线节点在前
        Assert.Contains("https://domain-only.example.com", mirrors);          // domain 补 https
        Assert.DoesNotContain("http://insecure.example.com", mirrors);        // 仅 https
        Assert.DoesNotContain("https://wrong-category.example.com", mirrors);
        Assert.DoesNotContain("https://archive-only.example.com", mirrors);   // 无 release/clone 能力
        var onlineIndex = Enumerable.Range(0, mirrors.Count).First(i => mirrors[i] == "https://domain-only.example.com");
        var fallbackIndex = Enumerable.Range(0, mirrors.Count).First(i => mirrors[i] == GitHubMirrorPool.FallbackMirrors[0]);
        Assert.True(onlineIndex < fallbackIndex);                                  // 全部在线节点排在兜底之前
        Assert.Equal(mirrors.Count, mirrors.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.True(File.Exists(CachePath));
    }

    [Fact]
    public async Task Load_FreshCache_SkipsNetwork()
    {
        var transport = new FakeDownloadTransport((_, _) => Task.FromResult(Json(HubJson)));
        var first = new GitHubMirrorPool(transport, CachePath, () => _now);
        await first.LoadAsync();
        var requestsAfterFirst = transport.SnapshotRequests().Count;
        Assert.True(requestsAfterFirst > 0);

        var second = new GitHubMirrorPool(transport, CachePath, () => _now);
        var mirrors = await second.LoadAsync();
        Assert.Equal(requestsAfterFirst, transport.SnapshotRequests().Count); // 缓存命中零请求
        Assert.Contains("https://new.example.com", mirrors);
    }

    [Fact]
    public async Task Load_ExpiredCache_Refetches()
    {
        var pool = CreatePool(_ => Json(HubJson));
        await pool.LoadAsync();

        _now += 6 * 3600 + 1;
        var refreshed = CreatePool(_ => Json("""{"nodes":[{"category":"universal_proxy","url":"https://fresh.example.com"}]}"""));
        var mirrors = await refreshed.LoadAsync();
        Assert.Contains("https://fresh.example.com", mirrors);
        Assert.DoesNotContain("https://new.example.com", mirrors);
    }

    [Fact]
    public async Task Load_ForceRefresh_IgnoresFreshCache()
    {
        var pool = CreatePool(_ => Json(HubJson));
        await pool.LoadAsync();

        var refreshed = CreatePool(_ => Json("""{"nodes":[{"category":"universal_proxy","url":"https://forced.example.com"}]}"""));
        var mirrors = await refreshed.LoadAsync(forceRefresh: true);
        Assert.Contains("https://forced.example.com", mirrors);
        Assert.DoesNotContain("https://new.example.com", mirrors);
    }

    [Fact]
    public async Task Load_CorruptCache_IsIgnoredAndRefetched()
    {
        File.WriteAllText(CachePath, "not json{{{");
        var pool = CreatePool(_ => Json(HubJson));
        var mirrors = await pool.LoadAsync();
        Assert.Contains("https://new.example.com", mirrors);
    }

    [Theory]
    [InlineData("[]")]                                          // 根非对象
    [InlineData("""{"ts":"1000000","mirrors":[]}""")]           // ts 非数字
    [InlineData("""{"ts":1000000.5,"mirrors":[]}""")]           // ts 小数
    [InlineData("""{"ts":1000000,"mirrors":[5]}""")]            // 节点元素非字符串
    [InlineData("""{"ts":1000000,"mirrors":{}}""")]             // mirrors 非数组
    public async Task Load_CacheValidJsonButWrongShape_IsIgnoredAndRefetched(string cacheJson)
    {
        File.WriteAllText(CachePath, cacheJson);
        var pool = CreatePool(_ => Json(HubJson));
        var mirrors = await pool.LoadAsync();
        Assert.Contains("https://new.example.com", mirrors);
    }

    [Fact]
    public async Task Load_ClockRolledBack_TreatsCacheAsExpired()
    {
        _now = 2_000_000;
        var pool = CreatePool(_ => Json(HubJson));
        await pool.LoadAsync();

        _now = 1_000_000; // 时钟回拨：缓存 ts 在未来
        var refreshed = CreatePool(_ => Json("""{"nodes":[{"category":"universal_proxy","url":"https://rolled.example.com"}]}"""));
        var mirrors = await refreshed.LoadAsync();
        Assert.Contains("https://rolled.example.com", mirrors);
        Assert.DoesNotContain("https://new.example.com", mirrors);
    }

    [Fact]
    public async Task Load_HubMalformedNodes_SkipsBadNodesKeepsGood()
    {
        const string malformedHub = """
            {"nodes":[
              5,
              {"category":7},
              {"category":"universal_proxy","url":9},
              {"category":"universal_proxy","domain":3},
              {"category":"universal_proxy","capabilities":[7]},
              {"category":"universal_proxy","url":"https://good.example.com"}
            ]}
            """;
        var pool = CreatePool(_ => Json(malformedHub));
        var mirrors = await pool.LoadAsync();
        Assert.Contains("https://good.example.com", mirrors);
        Assert.Equal(GitHubMirrorPool.FallbackMirrors.Length + 1, mirrors.Count);
    }

    [Fact]
    public async Task Load_AllRequests_EnforcePublicHttps()
    {
        var transport = new FakeDownloadTransport((_, _) => Task.FromResult(Json(HubJson)));
        var pool = new GitHubMirrorPool(transport, CachePath, () => _now);
        await pool.LoadAsync();
        Assert.All(transport.SnapshotRequests(), request => Assert.True(request.EnforcePublicHttps));
    }

    [Fact]
    public async Task Load_OversizedHubPayload_FallsThroughToNextSource()
    {
        var oversized = new byte[1024 * 1024 + 1];
        var pool = CreatePool(request => request.Url.Contains("jsdelivr")
            ? FakeDownloadTransport.OkFull(oversized.Length, oversized, "application/json")
            : Json(HubJson));
        var mirrors = await pool.LoadAsync();
        Assert.Contains("https://new.example.com", mirrors); // 超限源被弃，github.io 兜住
    }

    [Fact]
    public async Task Load_TwentyNodes_StopsAtFirstSource()
    {
        var nodes = string.Join(",", Enumerable.Range(0, 25)
            .Select(i => $$"""{"category":"universal_proxy","url":"https://n{{i}}.example.com"}"""));
        var transport = new FakeDownloadTransport((_, _) => Task.FromResult(Json($"{{\"nodes\":[{nodes}]}}")));
        var pool = new GitHubMirrorPool(transport, CachePath, () => _now);
        var mirrors = await pool.LoadAsync();
        Assert.Single(transport.SnapshotRequests()); // ≥20 即截断，不再打后续源
        Assert.Contains("https://n19.example.com", mirrors);
        Assert.DoesNotContain("https://n20.example.com", mirrors); // 合并时在线节点截断 20
        Assert.True(Enumerable.Range(0, mirrors.Count).First(i => mirrors[i] == "https://n19.example.com")
            < Enumerable.Range(0, mirrors.Count).First(i => mirrors[i] == GitHubMirrorPool.FallbackMirrors[0])); // 兜底仍进入列表
    }

    [Fact]
    public async Task Load_SourceThrowsOperationCanceledWithoutOuterCancel_FallsThrough()
    {
        var pool = CreatePool(request => request.Url.Contains("jsdelivr")
            ? throw new OperationCanceledException()
            : Json(HubJson));
        var mirrors = await pool.LoadAsync();
        Assert.Contains("https://new.example.com", mirrors);
    }

    [Fact]
    public async Task Load_HubUnsafeNodes_AreRejectedAtCollection()
    {
        const string hostileHub = """
            {"nodes":[
              {"category":"universal_proxy","url":"https://127.0.0.1"},
              {"category":"universal_proxy","url":"https://192.168.1.1"},
              {"category":"universal_proxy","url":"https://10.0.0.1"},
              {"category":"universal_proxy","url":"https://localhost"},
              {"category":"universal_proxy","url":"https://[::1]"},
              {"category":"universal_proxy","url":"https://user@evil.example.com"},
              {"category":"universal_proxy","url":"https://evil.example.com/p?x=1"},
              {"category":"universal_proxy","url":"https://evil.example.com/#f"},
              {"category":"universal_proxy","domain":"evil.example.com/?x=1"},
              {"category":"universal_proxy","url":"https://public-ip.example.com"},
              {"category":"universal_proxy","url":"https://1.1.1.1"}
            ]}
            """;
        var mirrors = await CreatePool(_ => Json(hostileHub)).LoadAsync();
        Assert.Contains("https://public-ip.example.com", mirrors);
        Assert.Contains("https://1.1.1.1", mirrors); // 公网 IP 字面量放行
        Assert.Equal(GitHubMirrorPool.FallbackMirrors.Length + 2, mirrors.Count);
    }

    [Fact]
    public async Task Load_TamperedCacheWithUnsafeNodes_IsFilteredWithoutNetwork()
    {
        File.WriteAllText(CachePath,
            $$"""{"ts":{{_now}},"mirrors":["https://127.0.0.1","http://evil.example.com","https://cached-good.example.com"]}""");
        var transport = new FakeDownloadTransport((_, _) => Task.FromResult(FakeDownloadTransport.Status(500)));
        var mirrors = await new GitHubMirrorPool(transport, CachePath, () => _now).LoadAsync();
        Assert.Empty(transport.SnapshotRequests()); // 缓存新鲜，不打网络
        Assert.Contains("https://cached-good.example.com", mirrors);
        Assert.DoesNotContain("https://127.0.0.1", mirrors);
        Assert.DoesNotContain("http://evil.example.com", mirrors);
    }

    [Fact]
    public void FallbackMirrors_AllPassAdmission()
    {
        Assert.All(GitHubMirrorPool.FallbackMirrors, mirror => Assert.True(GitHubMirrorPool.IsAcceptableNode(mirror)));
    }

    [Fact]
    public async Task FetchApi_AllRequests_EnforcePublicHttps()
    {
        var transport = new FakeDownloadTransport((_, _) => Task.FromResult(Json("""{"default_branch":"main"}""")));
        var pool = new GitHubMirrorPool(transport, CachePath, () => _now);
        using var document = await pool.FetchApiAsync("/repos/owner/repo");
        var request = Assert.Single(transport.SnapshotRequests());
        Assert.True(request.EnforcePublicHttps);
    }

    [Theory]
    [InlineData("https://127\u30020\u30020\u30021")]     // U+3002 全角句号
    [InlineData("https://127\uFF0E0\uFF0E0\uFF0E1")]     // U+FF0E 全角句点
    [InlineData("https://127\uFF610\uFF610\uFF611")]     // U+FF61 半角片假名句号
    [InlineData("https://localhost.")]                  // 尾点域名
    [InlineData("https://LOCALHOST.")]
    [InlineData("https://127.0.0.1.")]                  // 尾点 IP
    [InlineData("https://[fe80::1%25eth0]/")]           // 链路本地 + scope
    [InlineData("https://[::1%251]/")]                  // 环回 + scope
    [InlineData("https://[::ffff:127.0.0.1]/")]         // IPv4 映射环回
    [InlineData("https://192.168.1.1:443/")]            // 带端口私网
    [InlineData("https://./")]
    [InlineData("https://user:pw@proxy.example.com/")]
    [InlineData("https://proxy.example.com/?q=1")]
    [InlineData("http://proxy.example.com/")]
    [InlineData("not a url")]
    [InlineData("")]
    public void IsAcceptableNode_RejectsUnsafeHosts(string url) =>
        Assert.False(GitHubMirrorPool.IsAcceptableNode(url));

    [Theory]
    [InlineData("https://ghfast.top")]
    [InlineData("https://gh-proxy.com:8443")]
    [InlineData("https://gh-proxy.com/sub/path")]
    [InlineData("https://xn--fiqs8s.example.com")]      // punycode 域名
    [InlineData("https://1.1.1.1")]                     // 公网 IPv4 字面量
    [InlineData("https://[2606:4700:4700::1111]/")]     // 公网 IPv6 字面量
    public void IsAcceptableNode_AcceptsSafeNodes(string url) =>
        Assert.True(GitHubMirrorPool.IsAcceptableNode(url));

    [Fact]
    public void ApiMirrors_NonEmptyEntriesPassAdmission()
    {
        Assert.All(GitHubMirrorPool.ApiMirrors.Where(mirror => mirror.Length > 0),
            mirror => Assert.True(GitHubMirrorPool.IsAcceptableNode(mirror)));
    }

    [Fact]
    public async Task Load_AllSourcesFail_ReturnsFallbackOnlyWithoutCache()
    {
        var pool = CreatePool(_ => throw new DownloadTransportException("连接失败", connectionFault: true));
        var mirrors = await pool.LoadAsync();
        Assert.Equal(GitHubMirrorPool.FallbackMirrors.Length, mirrors.Count);
        Assert.False(File.Exists(CachePath));
    }

    [Fact]
    public async Task Load_HubErrorStatus_FallsThroughToNextSource()
    {
        var pool = CreatePool(request => request.Url.Contains("jsdelivr")
            ? FakeDownloadTransport.Status(500)
            : Json(HubJson));
        var mirrors = await pool.LoadAsync();
        Assert.Contains("https://new.example.com", mirrors); // 第三个源（github.io）兜住
    }

    [Fact]
    public async Task Load_CancelledToken_PropagatesCancellation()
    {
        var pool = CreatePool(_ => Json(HubJson));
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pool.LoadAsync(cancellationToken: cts.Token));
    }

    [Fact]
    public async Task FetchApi_Direct404_ReturnsNullWithoutTryingMirrors()
    {
        var transport = new FakeDownloadTransport((_, _) => Task.FromResult(FakeDownloadTransport.Status(404)));
        var pool = new GitHubMirrorPool(transport, CachePath, () => _now);
        Assert.Null(await pool.FetchApiAsync("/repos/owner/repo"));
        var request = Assert.Single(transport.SnapshotRequests());
        Assert.Equal("https://api.github.com/repos/owner/repo", request.Url);
    }

    [Fact]
    public async Task FetchApi_DirectFails_MirrorSucceeds()
    {
        var transport = new FakeDownloadTransport((request, _) => request.Url.StartsWith("https://api.github.com")
            ? throw new DownloadTransportException("直连失败", connectionFault: true)
            : Task.FromResult(Json("""{"default_branch":"dev"}""")));
        var pool = new GitHubMirrorPool(transport, CachePath, () => _now);
        using var document = await pool.FetchApiAsync("/repos/owner/repo");
        Assert.NotNull(document);
        Assert.Equal("dev", document.RootElement.GetProperty("default_branch").GetString());
        Assert.True(transport.SnapshotRequests().Count >= 2);
    }

    [Fact]
    public async Task FetchApi_AllMirrorsFail_ReturnsNull()
    {
        var pool = CreatePool(_ => throw new DownloadTransportException("连接失败", connectionFault: true));
        Assert.Null(await pool.FetchApiAsync("/repos/owner/repo/releases/latest"));
    }
}