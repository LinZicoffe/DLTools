using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using Xunit;
using Xunit.Abstractions;
using 烧录上位机程序.Models.Downloads;
using 烧录上位机程序.Services.Downloads;

namespace DLTools.Tests;

/// <summary>GitHub 加速真实公网联调：公开仓库 Release 页 → 解析（API 镜像）→ 节点测速 → 引擎下载 → 校验。
/// 候选节点、耗时与结果写入 TestResults/高速下载-GitHub加速-*.json 作为验收证据。</summary>
public class DownloadGitHubIntegrationTests(ITestOutputHelper output)
{
    private static readonly TimeSpan Budget = TimeSpan.FromMinutes(4);

    [GitHubIntegrationFact]
    public async Task RealNetwork_PublicReleasePage_ResolvesProbesDownloadsAndVerifies()
    {
        using var workspace = new TestWorkspace();
        using var cts = new CancellationTokenSource(Budget);
        var transport = new DownloadHttpTransport();
        var service = new GitHubAccelService(transport);
        var progress = new List<string>();
        var started = DateTimeOffset.UtcNow;

        var plan = await service.PlanAsync("https://github.com/BurntSushi/ripgrep/releases/latest", workspace.Root,
            connections: 8, report: message => { lock (progress) progress.Add(message); }, cancellationToken: cts.Token);
        var planMs = (long)(DateTimeOffset.UtcNow - started).TotalMilliseconds;

        output.WriteLine($"资产：{plan.Asset.FileName}（{plan.Asset.Size} 字节）sha256={(plan.Asset.Sha256.Length == 64 ? "有" : "无")}");
        foreach (var candidate in plan.Candidates)
            output.WriteLine($"候选：{candidate.Label,-40} ttfb={candidate.TtfbMs,5}ms  {(candidate.SteadyMeasured ? "稳态" : "突发")} {candidate.SpeedBps / 1024 / 1024,7:F2} MB/s  size={candidate.TotalSize}");
        foreach (var message in progress) output.WriteLine("进度：" + message);

        Assert.NotEmpty(plan.Candidates);
        Assert.Contains("windows", plan.Asset.FileName, StringComparison.OrdinalIgnoreCase); // 跨平台项目优选 Windows 包
        Assert.All(plan.Candidates, candidate => Assert.Equal(plan.Asset.Size, candidate.TotalSize)); // 尺寸多数表决后一致
        Assert.Equal(plan.Candidates[0].Url, plan.Options.Url);

        var engine = new DownloadEngine(transport);
        var result = await engine.DownloadAsync(plan.Options, _ => Task.CompletedTask, cts.Token);
        var totalMs = (long)(DateTimeOffset.UtcNow - started).TotalMilliseconds;

        Assert.True(result.Completed, result.Error);
        var file = new FileInfo(result.FilePath!);
        Assert.Equal(plan.Asset.Size, file.Length);
        await using var content = file.OpenRead();
        var actualSha256 = Convert.ToHexString(await SHA256.HashDataAsync(content, cts.Token)).ToLowerInvariant();
        if (plan.Options.ExpectedSha256.Length == 64) Assert.Equal(plan.Options.ExpectedSha256, actualSha256);

        var evidence = new
        {
            asset = plan.Asset.FileName, plan.Asset.Size, plan.Asset.Sha256,
            selected = plan.Candidates[0].Label,
            failover = plan.Options.MirrorUrls.Count,
            candidates = plan.Candidates.Select(c => new { c.Label, c.TtfbMs, c.SteadyMeasured, mbps = Math.Round(c.SpeedBps / 1024 / 1024, 2) }),
            progress, planMs, totalMs, actualSha256, resumed = result.Resumed
        };
        var directory = Path.Combine(AppContext.BaseDirectory, "TestResults");
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, $"高速下载-GitHub加速-{DateTime.Now:yyyyMMdd-HHmmss}.json");
        await File.WriteAllTextAsync(path, JsonSerializer.Serialize(evidence, new JsonSerializerOptions { WriteIndented = true }), cts.Token);
        output.WriteLine("证据：" + path);
    }
}
