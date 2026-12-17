using System.IO;
using System.Text;
using System.Windows.Threading;
using Xunit;
using 烧录上位机程序.Models.Downloads;
using 烧录上位机程序.Services.Downloads;
using 烧录上位机程序.ViewModels;

namespace DLTools.Tests;

public class DownloadViewModelTests : IDisposable
{
    private readonly TestWorkspace _workspace = new();

    private static byte[] TestData(int size, int seed = 11)
    {
        var data = new byte[size];
        new Random(seed).NextBytes(data);
        return data;
    }

    private DownloadScheduler CreateScheduler()
    {
        var server = new FakeSegmentServer(TestData(512 * 1024)); // 单流路径，测试更快
        var transport = new FakeDownloadTransport((request, _) => Task.FromResult(server.Serve(request)));
        return new DownloadScheduler(() => new DownloadEngine(transport,
            retryDelay: (_, _) => Task.CompletedTask), maxConcurrentTasks: 2);
    }

    [Fact]
    public Task AddDownload_InvalidUrl_ShowsHintAndKeepsQueueEmpty() => OnStaAsync(() =>
    {
        var scheduler = CreateScheduler();
        var vm = new DownloadViewModel(scheduler, Path.Combine(_workspace.Root, "settings.json"))
        {
            DownloadUrl = "file://C:/fw.bin",
            DestinationDirectory = Path.Combine(_workspace.Root, "out")
        };

        vm.AddDownloadCommand.Execute(null);
        Assert.Contains("http/https", vm.StatusText);
        Assert.Empty(scheduler.Tasks);
        return Task.CompletedTask;
    });

    [Fact]
    public Task AddDownload_InvalidSha256_ShowsHintWithoutEnqueue() => OnStaAsync(() =>
    {
        var scheduler = CreateScheduler();
        var vm = new DownloadViewModel(scheduler, Path.Combine(_workspace.Root, "settings.json"))
        {
            DownloadUrl = "http://8.8.8.8/fw.bin",
            DestinationDirectory = Path.Combine(_workspace.Root, "out"),
            Sha256Text = "zz"
        };

        vm.AddDownloadCommand.Execute(null);
        Assert.Contains("SHA-256", vm.StatusText);
        Assert.Empty(scheduler.Tasks);
        return Task.CompletedTask;
    });

    [Fact]
    public Task AddDownload_CreatesMissingDirectory_QueuesTaskAndClearsUrl() => OnStaAsync(() =>
    {
        var scheduler = CreateScheduler();
        var destination = Path.Combine(_workspace.Root, "brand-new", "dir");
        var vm = new DownloadViewModel(scheduler, Path.Combine(_workspace.Root, "settings.json"))
        {
            DownloadUrl = "http://8.8.8.8/fw.bin",
            DestinationDirectory = destination
        };

        vm.AddDownloadCommand.Execute(null);
        Assert.True(Directory.Exists(destination));
        var task = Assert.Single(scheduler.Tasks);
        Assert.Equal("http://8.8.8.8/fw.bin", task.Options.Url);
        Assert.Equal(Path.GetFullPath(destination), task.Options.DestinationDirectory);
        Assert.Empty(vm.DownloadUrl);
        Assert.Contains("队列", vm.StatusText);
        return Task.CompletedTask;
    });

    [Fact]
    public Task SchedulerEvents_CreateAndRefreshRowsOnUiThread() => OnStaAsync(async () =>
    {
        var scheduler = CreateScheduler();
        var vm = new DownloadViewModel(scheduler, Path.Combine(_workspace.Root, "settings.json"))
        {
            DownloadUrl = "http://8.8.8.8/fw.bin",
            DestinationDirectory = Path.Combine(_workspace.Root, "out")
        };
        Directory.CreateDirectory(vm.DestinationDirectory);

        vm.AddDownloadCommand.Execute(null);
        await WaitForAsync(() => vm.Tasks.Count == 1, "任务行应出现在列表");
        var row = vm.Tasks[0];

        await WaitForAsync(() => row.State == DownloadTaskState.Completed, "下载应完成");
        Assert.Equal(100, row.ProgressPercent);
        Assert.Equal("已完成", row.StateText);
        Assert.Equal("fw.bin", row.DisplayName); // 完成后显示文件名
        Assert.Contains("fw.bin", row.Message);
    });

    [Fact]
    public Task SaveSettings_PersistsStoreAndAppliesConcurrencyToScheduler() => OnStaAsync(() =>
    {
        var scheduler = CreateScheduler();
        var settingsPath = Path.Combine(_workspace.Root, "settings.json");
        var vm = new DownloadViewModel(scheduler, settingsPath)
        {
            DefaultConnections = 6,
            MaxConcurrentTasks = 2,
            MaxRateKB = 2048,
            ProxyHost = "proxy.example",
            ProxyPort = 8080
        };

        vm.SaveSettingsCommand.Execute(null);
        Assert.Contains("已保存", vm.StatusText);
        var reloaded = new DownloadSettingsStore(settingsPath).Load();
        Assert.Equal(6, reloaded.DefaultConnections);
        Assert.Equal(2, reloaded.MaxConcurrentTasks);
        Assert.Equal(2048, reloaded.MaxRateKB);
        Assert.Equal("proxy.example", reloaded.ProxyHost);
        Assert.Equal(8080, reloaded.ProxyPort);
        Assert.Equal(2, scheduler.MaxConcurrentTasks);
        return Task.CompletedTask;
    });

    [Fact]
    public Task LoadManifest_ThenImportSelected_EnqueuesWithForcedSha256AndCompletes() => OnStaAsync(async () =>
    {
        var data = TestData(512 * 1024);
        var sha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(data)).ToLowerInvariant();
        var json = "{\"schemaVersion\":1,\"files\":[{\"name\":\"vmfw.bin\",\"size\":" + data.Length
            + ",\"sha256\":\"" + sha256 + "\",\"urls\":[\"https://8.8.8.8/vmfw.bin\"]}]}";
        var manifestService = new MirrorManifestService(new FakeDownloadTransport(ServeManifest));
        var scheduler = CreateScheduler();
        var vm = new DownloadViewModel(scheduler, Path.Combine(_workspace.Root, "settings.json"),
            manifestService: manifestService)
        {
            ManifestUrl = "https://8.8.8.8/manifest.json",
            DestinationDirectory = Path.Combine(_workspace.Root, "out")
        };
        Directory.CreateDirectory(vm.DestinationDirectory);

        await vm.LoadManifestCommand.ExecuteAsync(null);
        Assert.Single(vm.ManifestFiles);
        Assert.True(vm.ManifestLoaded);
        Assert.Equal(1, vm.SelectedFileCount);

        await vm.ImportSelectedCommand.ExecuteAsync(null);
        var task = Assert.Single(scheduler.Tasks);
        Assert.Equal("https://8.8.8.8/vmfw.bin", task.Options.Url);
        Assert.Equal(sha256, task.Options.ExpectedSha256); // 清单分发强制校验
        Assert.Contains("已导入", vm.StatusText);

        await WaitForAsync(() => task.State == DownloadTaskState.Completed, "清单任务应下载完成");
        Assert.True(File.Exists(Path.Combine(vm.DestinationDirectory, "vmfw.bin")));

        return;

        Task<TransportResponse> ServeManifest(TransportRequest request, CancellationToken _)
        {
            var response = request.Url.Contains("manifest")
                ? FakeDownloadTransport.OkFull(json.Length, System.Text.Encoding.UTF8.GetBytes(json))
                : FakeDownloadTransport.Partial(data.Length, 0, 0, [data[0]]);
            return Task.FromResult(response);
        }
    });

    [Fact]
    public Task RemoveRunningTask_FromRowCommand_SwallowsSchedulerRefusal() => OnStaAsync(async () =>
    {
        // 行状态经 Dispatcher 投递可能滞后，行内"移除"可能在任务已运行时被点到：
        // 调度器的拒绝必须被命令吞掉，不允许穿透到全局未处理异常弹窗
        var server = new FakeSegmentServer(TestData(512 * 1024));
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var transport = new FakeDownloadTransport(async (request, ct) =>
        {
            if (request.RangeEnd != 0) await gate.Task.WaitAsync(ct); // 闸住传输让任务保持运行
            return server.Serve(request);
        });
        var scheduler = new DownloadScheduler(() => new DownloadEngine(transport,
            retryDelay: (_, _) => Task.CompletedTask), maxConcurrentTasks: 2);
        var vm = new DownloadViewModel(scheduler, Path.Combine(_workspace.Root, "settings.json"))
        {
            DownloadUrl = "http://8.8.8.8/fw.bin",
            DestinationDirectory = Path.Combine(_workspace.Root, "out")
        };

        vm.AddDownloadCommand.Execute(null);
        await WaitForAsync(() => vm.Tasks.Count == 1, "行创建");
        var task = Assert.Single(scheduler.Tasks);
        await WaitForAsync(() => task.State is DownloadTaskState.Connecting or DownloadTaskState.Downloading,
            "任务进入运行态");

        var row = Assert.Single(vm.Tasks);
        row.RemoveCommand.Execute(null); // 运行中移除：命令内部捕获拒绝，不抛出
        Assert.Single(scheduler.Tasks); // 任务未被移除

        gate.TrySetResult();
        await WaitForAsync(() => task.State == DownloadTaskState.Completed, "放行后下载完成");
    });

    private const string GitHubDigest = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
    private const string GitHubAssetUrl = "https://github.com/owner/repo/releases/download/v1/app.exe";

    /// <summary>GitHub 加速服务假传输：API 返回带 digest 的 Release，资产直连可下，其余（代理节点）一律 500。</summary>
    private GitHubAccelService CreateGitHubAccel(bool reachable = true)
    {
        var transport = new FakeDownloadTransport((request, _) =>
        {
            if (!reachable) return Task.FromResult(FakeDownloadTransport.Status(500));
            if (request.Url.Contains("jsdelivr") || request.Url.Contains("github.io"))
                return Task.FromResult(FakeDownloadTransport.OkFull(12, Encoding.UTF8.GetBytes("""{"nodes":[]}"""), "application/json"));
            if (request.Url.Contains("/releases/latest"))
                return Task.FromResult(FakeDownloadTransport.OkFull(0, Encoding.UTF8.GetBytes(
                    $$"""{"tag_name":"v1","assets":[{"name":"app.exe","size":524288,"browser_download_url":"{{GitHubAssetUrl}}","digest":"sha256:{{GitHubDigest}}"}]}"""),
                    "application/json"));
            if (request.Url == GitHubAssetUrl)
                return Task.FromResult(FakeDownloadTransport.Partial(524288, request.RangeStart ?? 0,
                    request.RangeEnd ?? 524287, TestData(64 * 1024)));
            return Task.FromResult(FakeDownloadTransport.Status(500));
        });
        var pool = new GitHubMirrorPool(transport, Path.Combine(_workspace.Root, "gh-cache.json"), () => 1_000_000);
        return new GitHubAccelService(transport, pool, () => 0, _ => []);
    }

    [Fact]
    public Task AddDownload_GitHubReleasePage_ResolvesAndEnqueuesWithChecksum() => OnStaAsync(async () =>
    {
        var scheduler = CreateScheduler();
        var vm = new DownloadViewModel(scheduler, Path.Combine(_workspace.Root, "settings.json"),
            gitHubAccel: CreateGitHubAccel())
        {
            DownloadUrl = "https://github.com/owner/repo/releases/latest",
            DestinationDirectory = Path.Combine(_workspace.Root, "out")
        };
        Directory.CreateDirectory(vm.DestinationDirectory);

        vm.AddDownloadCommand.Execute(null);
        Assert.True(vm.IsResolvingGitHub);                 // 解析期间按钮禁用
        Assert.False(vm.AddDownloadCommand.CanExecute(null));
        Assert.Empty(vm.DownloadUrl);                     // 立即清空防重复提交
        Assert.Empty(scheduler.Tasks);

        await WaitForAsync(() => scheduler.Tasks.Count == 1, "GitHub 解析完成后应入队");

        var options = scheduler.Tasks[0].Options;
        Assert.Equal(GitHubAssetUrl, options.Url);        // 代理节点全不可用时选官方直连
        Assert.Equal(GitHubDigest, options.ExpectedSha256);
        Assert.Equal("app.exe", options.FileNameOverride);
        Assert.True(options.EnforcePublicHttps);
        Assert.Equal(Path.GetFullPath(vm.DestinationDirectory), options.DestinationDirectory);
        Assert.False(vm.IsResolvingGitHub);                // 解析结束后状态复位（URL 已清空，按钮随 CanExecute 规则禁用）
        Assert.False(vm.AddDownloadCommand.CanExecute(null));
        Assert.Contains("GitHub 加速", vm.StatusText);
        await WaitForAsync(() => scheduler.Tasks[0].State is DownloadTaskState.Completed or DownloadTaskState.Failed,
            "任务应进入终态后再释放工作区"); // 假 digest 会使校验失败，这里只关心已入队
    });

    [Fact]
    public Task AddDownload_GitHubLinkWithAccelDisabled_UsesPlainPath() => OnStaAsync(async () =>
    {
        var scheduler = CreateScheduler();
        var vm = new DownloadViewModel(scheduler, Path.Combine(_workspace.Root, "settings.json"),
            gitHubAccel: CreateGitHubAccel())
        {
            DownloadUrl = GitHubAssetUrl,
            DestinationDirectory = Path.Combine(_workspace.Root, "out"),
            GitHubAccelEnabled = false
        };
        Directory.CreateDirectory(vm.DestinationDirectory);

        vm.AddDownloadCommand.Execute(null);

        var options = Assert.Single(scheduler.Tasks).Options;
        Assert.Equal(GitHubAssetUrl, options.Url);        // 不解析、不换节点
        Assert.Equal("", options.ExpectedSha256);
        Assert.False(vm.IsResolvingGitHub);
        await WaitForAsync(() => scheduler.Tasks[0].State == DownloadTaskState.Completed, "下载应完成");
    });

    [Fact]
    public Task AddDownload_GitHubLinkWithToken_ShowsCredentialErrorAndKeepsQueueEmpty() => OnStaAsync(async () =>
    {
        var scheduler = CreateScheduler();
        var vm = new DownloadViewModel(scheduler, Path.Combine(_workspace.Root, "settings.json"),
            gitHubAccel: CreateGitHubAccel())
        {
            DownloadUrl = "https://raw.githubusercontent.com/o/r/main/f.bin?token=secret",
            DestinationDirectory = Path.Combine(_workspace.Root, "out")
        };
        Directory.CreateDirectory(vm.DestinationDirectory);

        vm.AddDownloadCommand.Execute(null);
        await WaitForAsync(() => !vm.IsResolvingGitHub, "凭据拦截应立即结束解析");

        Assert.Empty(scheduler.Tasks);
        Assert.Contains("凭据", vm.StatusText);
        Assert.Contains("GitHub 加速失败", vm.StatusText);
        Assert.Equal("https://raw.githubusercontent.com/o/r/main/f.bin?token=secret", vm.DownloadUrl); // 失败回填便于修改
    });

    [Theory]
    [InlineData(true, "https://ghproxy.net/https://user:ghp_SECRET@github.com/owner/repo/releases/download/v1/a.zip")]
    [InlineData(false, "https://ghproxy.net/https://user:ghp_SECRET@github.com/owner/repo/releases/download/v1/a.zip")]
    [InlineData(true, "https://ghproxy.net/http://user:ghp_SECRET@github.com/owner/repo/releases/download/v1/a.zip")]
    [InlineData(false, "https://ghproxy.net/http://user:ghp_SECRET@github.com/owner/repo/releases/download/v1/a.zip")]
    public Task AddDownload_ProxyWrappedGitHubLinkWithCredentials_IsRejectedRegardlessOfAccelSwitch(bool accelEnabled, string leaky) =>
        OnStaAsync(async () =>
    {
        var scheduler = CreateScheduler();
        var vm = new DownloadViewModel(scheduler, Path.Combine(_workspace.Root, "settings.json"),
            gitHubAccel: CreateGitHubAccel())
        {
            DownloadUrl = leaky,
            DestinationDirectory = Path.Combine(_workspace.Root, "out"),
            GitHubAccelEnabled = accelEnabled
        };
        Directory.CreateDirectory(vm.DestinationDirectory);

        vm.AddDownloadCommand.Execute(null);
        await WaitForAsync(() => !vm.IsResolvingGitHub, "凭据拦截应立即结束");

        Assert.Empty(scheduler.Tasks);                     // 关闭加速时原样入队同样会把凭据发给代理
        Assert.Contains("凭据", vm.StatusText);
        Assert.False(vm.IsResolvingGitHub);
    });

    [Fact]
    public Task AddDownload_GitHubIssuesPage_IsRejectedInsteadOfDownloadingLatestRelease() => OnStaAsync(async () =>
    {
        var scheduler = CreateScheduler();
        var vm = new DownloadViewModel(scheduler, Path.Combine(_workspace.Root, "settings.json"),
            gitHubAccel: CreateGitHubAccel())
        {
            DownloadUrl = "https://github.com/owner/repo/issues/42",
            DestinationDirectory = Path.Combine(_workspace.Root, "out"),
            GitHubAccelEnabled = true
        };
        Directory.CreateDirectory(vm.DestinationDirectory);

        vm.AddDownloadCommand.Execute(null);
        await WaitForAsync(() => !vm.IsResolvingGitHub, "应立即结束解析");

        Assert.Empty(scheduler.Tasks);
        Assert.Contains("不是可下载的文件或 Release", vm.StatusText);
    });

    [Fact]
    public Task AddDownload_GitHubUnreachable_ShowsFailureAndReenablesButton() => OnStaAsync(async () =>
    {
        var scheduler = CreateScheduler();
        var vm = new DownloadViewModel(scheduler, Path.Combine(_workspace.Root, "settings.json"),
            gitHubAccel: CreateGitHubAccel(reachable: false))
        {
            DownloadUrl = "https://github.com/owner/repo/releases/latest",
            DestinationDirectory = Path.Combine(_workspace.Root, "out")
        };
        Directory.CreateDirectory(vm.DestinationDirectory);

        vm.AddDownloadCommand.Execute(null);
        await WaitForAsync(() => !vm.IsResolvingGitHub, "失败后应结束解析");

        Assert.Empty(scheduler.Tasks);
        Assert.Contains("GitHub 加速失败", vm.StatusText);
        Assert.Contains("不可达", vm.StatusText);
        Assert.Equal("https://github.com/owner/repo/releases/latest", vm.DownloadUrl); // 失败回填
        Assert.True(vm.AddDownloadCommand.CanExecute(null));                           // 回填后可直接重试，解析状态不再阻塞
    });

    private static async Task WaitForAsync(Func<bool> condition, string hint)
    {
        var deadline = Environment.TickCount64 + 10_000;
        while (!condition())
        {
            if (Environment.TickCount64 > deadline) throw new TimeoutException("等待超时：" + hint);
            // 让 Dispatcher 队列里的 InvokeAsync 回调（行刷新）先执行
            await Task.Delay(15);
        }
    }

    private static Task OnStaAsync(Func<Task> action)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            System.Threading.SynchronizationContext.SetSynchronizationContext(
                new DispatcherSynchronizationContext(dispatcher));
            dispatcher.InvokeAsync(async () =>
            {
                try { await action(); completion.TrySetResult(); }
                catch (Exception error) { completion.TrySetException(error); }
                finally { dispatcher.BeginInvokeShutdown(DispatcherPriority.Background); }
            });
            Dispatcher.Run();
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return completion.Task.WaitAsync(TimeSpan.FromSeconds(30));
    }

    public void Dispose() => _workspace.Dispose();
}
