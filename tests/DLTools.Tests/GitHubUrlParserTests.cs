using Xunit;
using 烧录上位机程序.Services.Downloads;

namespace DLTools.Tests;

public class GitHubUrlParserTests
{
    [Fact]
    public void Parse_ReleaseAssetDirectLink_KeepsUrlAndExtractsMetadata()
    {
        var link = GitHubUrlParser.Parse("https://github.com/owner/repo/releases/download/v1.2/app-setup.exe");
        Assert.Equal(GitHubLinkKind.DirectFile, link.Kind);
        Assert.True(link.IsGitHub);
        Assert.Equal("https://github.com/owner/repo/releases/download/v1.2/app-setup.exe", link.Url);
        Assert.Equal("owner", link.Owner);
        Assert.Equal("repo", link.Repo);
        Assert.Equal("v1.2", link.Tag);
        Assert.Equal("app-setup.exe", link.FileName);
    }

    [Fact]
    public void Parse_ArchiveLink_SynthesizesRepoPrefixedFileName()
    {
        var link = GitHubUrlParser.Parse("https://github.com/owner/repo/archive/refs/heads/main.zip");
        Assert.Equal(GitHubLinkKind.DirectFile, link.Kind);
        Assert.True(link.IsGitHub);
        Assert.Equal("repo-main.zip", link.FileName);
    }

    [Fact]
    public void Parse_BlobPage_ConvertsToRawUrl()
    {
        var link = GitHubUrlParser.Parse("https://github.com/owner/repo/blob/main/src/app.cs?raw=true");
        Assert.Equal(GitHubLinkKind.DirectFile, link.Kind);
        Assert.Equal("https://raw.githubusercontent.com/owner/repo/main/src/app.cs", link.Url);
        Assert.Equal("app.cs", link.FileName); // 查询串不进文件名
    }

    [Theory]
    [InlineData("https://raw.githubusercontent.com/owner/repo/main/file.bin")]
    [InlineData("https://codeload.github.com/owner/repo/zip/refs/heads/main")]
    [InlineData("https://objects.githubusercontent.com/github-production-release-asset/file.bin")]
    public void Parse_DirectGitHubHosts_AreGitHubDirectFiles(string url)
    {
        var link = GitHubUrlParser.Parse(url);
        Assert.Equal(GitHubLinkKind.DirectFile, link.Kind);
        Assert.True(link.IsGitHub);
        Assert.Equal(url, link.Url);
    }

    [Fact]
    public void Parse_ReleasesLatestPage_IsReleasePageWithoutTag()
    {
        var link = GitHubUrlParser.Parse("https://github.com/owner/repo/releases/latest");
        Assert.Equal(GitHubLinkKind.ReleasePage, link.Kind);
        Assert.True(link.IsGitHub);
        Assert.Equal("", link.Tag);
    }

    [Fact]
    public void Parse_ReleasesTagPage_ExtractsTag()
    {
        var link = GitHubUrlParser.Parse("https://github.com/owner/repo/releases/tag/v2.0");
        Assert.Equal(GitHubLinkKind.ReleasePage, link.Kind);
        Assert.Equal("v2.0", link.Tag);
    }

    [Theory]
    [InlineData("https://github.com/owner/repo", "repo", "")]
    [InlineData("https://github.com/owner/repo.git", "repo", "")]
    [InlineData("https://www.github.com/owner/repo/tree/dev", "repo", "dev")]
    public void Parse_RepoUrls_NormalizeRepoAndBranch(string url, string repo, string branch)
    {
        var link = GitHubUrlParser.Parse(url);
        Assert.Equal(GitHubLinkKind.Repo, link.Kind);
        Assert.True(link.IsGitHub);
        Assert.Equal("https://github.com/owner/repo", link.Url);
        Assert.Equal(repo, link.Repo);
        Assert.Equal(branch, link.Branch);
    }

    [Fact]
    public void Parse_OwnerRepoShorthand_ExpandsToRepoUrl()
    {
        var link = GitHubUrlParser.Parse("owner/repo");
        Assert.Equal(GitHubLinkKind.Repo, link.Kind);
        Assert.Equal("https://github.com/owner/repo", link.Url);
    }

    [Fact]
    public void Parse_UrlEmbeddedInText_IsExtracted()
    {
        var link = GitHubUrlParser.Parse("请下载 https://github.com/owner/repo/releases/download/v1/a.zip 谢谢");
        Assert.Equal(GitHubLinkKind.DirectFile, link.Kind);
        Assert.Equal("https://github.com/owner/repo/releases/download/v1/a.zip", link.Url);
    }

    [Fact]
    public void Parse_TrailingPeriod_IsTrimmed()
    {
        var link = GitHubUrlParser.Parse("https://github.com/owner/repo/releases/download/v1/a.zip.");
        Assert.Equal("https://github.com/owner/repo/releases/download/v1/a.zip", link.Url);
    }

    [Fact]
    public void Parse_NestedProxyPrefix_IsStripped()
    {
        var link = GitHubUrlParser.Parse(
            "https://ghproxy.net/https://github.com/owner/repo/releases/download/v1/a.zip");
        Assert.Equal("https://github.com/owner/repo/releases/download/v1/a.zip", link.Url);
        Assert.Equal(GitHubLinkKind.DirectFile, link.Kind);
    }

    [Fact]
    public void Parse_PairedTrailingParenthesis_IsPartOfFileName()
    {
        var link = GitHubUrlParser.Parse("(see https://raw.githubusercontent.com/o/r/main/Page_(note).md)");
        Assert.Equal("Page_(note).md", link.FileName); // 成对括号不是句子标点
    }

    [Fact]
    public void Parse_UnpairedTrailingParenthesis_IsPunctuation()
    {
        var link = GitHubUrlParser.Parse("download (https://raw.githubusercontent.com/o/r/main/a.md)");
        Assert.Equal("a.md", link.FileName);
    }

    [Fact]
    public void Parse_EncodedFileName_IsDecoded()
    {
        var link = GitHubUrlParser.Parse("https://raw.githubusercontent.com/o/r/main/My%20App%20Setup.zip");
        Assert.Equal("My App Setup.zip", link.FileName); // 不落盘为 My%20App%20Setup.zip，按名比对校验值也不失配
    }

    [Theory]
    [InlineData("http://github.com/owner/repo/releases/download/v1/a.zip")]
    [InlineData("http://raw.githubusercontent.com/o/r/main/f.bin")]
    [InlineData("http://github.com/owner/repo")]
    public void Parse_HttpGitHubLinks_AreNotAccelerated(string url)
    {
        var link = GitHubUrlParser.Parse(url);
        Assert.False(link.IsGitHub); // 按普通直链处理，不在加速路径被 https 要求终态拒绝
    }

    [Theory]
    [InlineData("https://raw.githubusercontent.com/o/r/main/NUL.txt", "_NUL.txt")]
    [InlineData("https://raw.githubusercontent.com/o/r/main/CON", "_CON")]
    [InlineData("https://raw.githubusercontent.com/o/r/main/com1.exe", "_com1.exe")]
    [InlineData("https://raw.githubusercontent.com/o/r/main/name.?raw=true", "name")]   // 不能以点结尾
    public void Parse_WindowsUnsafeFileNames_AreSanitized(string url, string expectedFileName)
    {
        Assert.Equal(expectedFileName, GitHubUrlParser.Parse(url).FileName);
    }

    [Fact]
    public void Parse_QuotedUrl_IsUnwrapped()
    {
        var link = GitHubUrlParser.Parse("\"https://github.com/owner/repo\"");
        Assert.Equal(GitHubLinkKind.Repo, link.Kind);
    }

    [Fact]
    public void Parse_NonGitHubHttpUrl_IsPlainDirectFile()
    {
        var link = GitHubUrlParser.Parse("https://example.com/files/tool.bin");
        Assert.Equal(GitHubLinkKind.DirectFile, link.Kind);
        Assert.False(link.IsGitHub);
        Assert.Equal("tool.bin", link.FileName);
    }

    [Theory]
    [InlineData("", GitHubLinkKind.Empty)]
    [InlineData("ftp://example.com/file.bin", GitHubLinkKind.Invalid)]
    [InlineData("not a url", GitHubLinkKind.Invalid)]
    public void Parse_EmptyOrUnsupportedInput_ReturnsNonDownloadKind(string input, GitHubLinkKind expected)
    {
        Assert.Equal(expected, GitHubUrlParser.Parse(input).Kind);
    }
}