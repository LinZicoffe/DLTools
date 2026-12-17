using Xunit;

namespace DLTools.Tests;

/// <summary>GitHub 加速真实公网联调开关：解析公开仓库 Release、节点测速、引擎下载与校验，全程走真实网络与第三方公共代理。</summary>
public sealed class GitHubIntegrationFactAttribute : FactAttribute
{
    public GitHubIntegrationFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("DLTOOLS_GITHUB_INTEGRATION") != "1")
            Skip = "设置 DLTOOLS_GITHUB_INTEGRATION=1 以执行 GitHub 加速真实公网联调（访问 GitHub 与第三方公共代理）。";
    }
}
