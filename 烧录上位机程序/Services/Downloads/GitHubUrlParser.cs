// 移植自 github-fast-download（MIT License, Copyright (c) 2026 黄鑫俊 shimu-huang666），有删改。
using System.IO;
using System.Text.RegularExpressions;

namespace 烧录上位机程序.Services.Downloads;

public enum GitHubLinkKind
{
    Empty,
    Invalid,
    DirectFile,
    ReleasePage,
    Repo,
    /// <summary>GitHub 站内但不是可下载对象的页面（issues、pull、actions 等）。</summary>
    Unsupported
}

/// <summary>GitHub 链接识别结果。DirectFile 的 Url 已是可下载直链（blob 页面自动转 raw）；
/// ReleasePage/Repo 需要经 API 解析出资产直链。IsGitHub=false 表示普通 http/https 直链，走原有下载路径。</summary>
public sealed record GitHubLink(GitHubLinkKind Kind, string Url, string Owner = "", string Repo = "",
    string Tag = "", string Branch = "", string FileName = "", bool IsGitHub = false);

/// <summary>GitHub 全类型链接识别：仓库主页 / Release 页 / Release 附件 / archive / blob / raw 直链、
/// owner/repo 简写、整句文本中的 URL 提取、第三方代理前缀剥离。</summary>
public static partial class GitHubUrlParser
{
    private static readonly HashSet<string> DirectGitHubHosts = new(StringComparer.OrdinalIgnoreCase)
    {
        "raw.githubusercontent.com",
        "codeload.github.com",
        "objects.githubusercontent.com",
        "gist.githubusercontent.com"
    };

    public static string CleanInputUrl(string raw) => CleanInputUrl(raw, out _);

    /// <summary>proxyStripped=true 表示输入套了第三方代理前缀（已剥离）：按原样下载时请求会先到该代理。</summary>
    public static string CleanInputUrl(string raw, out bool proxyStripped)
    {
        proxyStripped = false;
        var text = raw.Trim().Trim('"', '\'').Trim();
        if (text.Length == 0) return "";

        string url;
        var match = ExtractUrlRegex().Match(text);
        if (match.Success)
        {
            url = match.Value.TrimEnd('.', ',', ';');
            // 右括号落单才视为句子标点；成对括号属于文件名（如 wiki 页面 Page_(note)）
            if (url.EndsWith(')') && url.Count(c => c == ')') > url.Count(c => c == '(')) url = url[..^1];
        }
        else if (OwnerRepoShorthandRegex().IsMatch(text))
            url = $"https://github.com/{text}";
        else
            url = text;

        // 剥离已套上的第三方代理前缀，如 https://ghproxy.net/https://github.com/...
        var nested = NestedProxyRegex().Match(url);
        if (nested.Success)
        {
            url = nested.Groups[1].Value;
            proxyStripped = true;
        }
        return url;
    }

    public static GitHubLink Parse(string raw)
    {
        var url = CleanInputUrl(raw);
        if (url.Length == 0) return new GitHubLink(GitHubLinkKind.Empty, "");
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
            return new GitHubLink(GitHubLinkKind.Invalid, url);

        var host = uri.Host.ToLowerInvariant();
        var parts = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);

        // 仅 https 链接走加速：http:// 的 GitHub 链接按普通直链处理（引擎跟随 301），不在加速路径被 https 要求终态拒绝
        var acceleratable = uri.Scheme == Uri.UriSchemeHttps;

        if (acceleratable && DirectGitHubHosts.Contains(host))
        {
            var fileName = SanitizeFileName(parts.Length > 0 ? parts[^1] : "github_file");
            return new GitHubLink(GitHubLinkKind.DirectFile, url, FileName: fileName, IsGitHub: true);
        }

        if (acceleratable && host is "github.com" or "www.github.com" && parts.Length >= 2)
        {
            var owner = parts[0];
            var repoRaw = parts[1];
            var explicitGit = repoRaw.EndsWith(".git", StringComparison.OrdinalIgnoreCase);
            var repo = explicitGit ? repoRaw[..^4] : repoRaw;

            if (parts.Length >= 3 && parts[2].Equals("releases", StringComparison.OrdinalIgnoreCase))
                return ParseReleases(url, parts, owner, repo);

            // Archive 压缩包直链：/owner/repo/archive/...
            if (parts.Length >= 4 && parts[2].Equals("archive", StringComparison.OrdinalIgnoreCase))
            {
                return new GitHubLink(GitHubLinkKind.DirectFile, url, owner, repo,
                    FileName: SanitizeFileName($"{repo}-{parts[^1]}"), IsGitHub: true);
            }

            // blob 页面与 github.com 上的 raw 跳转 → raw 直链
            if (parts.Length >= 5 && (parts[2].Equals("blob", StringComparison.OrdinalIgnoreCase)
                || parts[2].Equals("raw", StringComparison.OrdinalIgnoreCase)))
            {
                var refAndPath = string.Join('/', parts[3..]);
                var rawUrl = $"https://raw.githubusercontent.com/{owner}/{repo}/{refAndPath}";
                return new GitHubLink(GitHubLinkKind.DirectFile, rawUrl, owner, repo,
                    FileName: SanitizeFileName(parts[^1]), IsGitHub: true);
            }

            // 仓库主页或分支页：/owner/repo [.git | /tree/branch]
            if (parts.Length == 2)
                return new GitHubLink(GitHubLinkKind.Repo, $"https://github.com/{owner}/{repo}", owner, repo, IsGitHub: true);
            if (parts.Length >= 4 && parts[2].Equals("tree", StringComparison.OrdinalIgnoreCase))
                return new GitHubLink(GitHubLinkKind.Repo, $"https://github.com/{owner}/{repo}",
                    owner, repo, Branch: parts[3], IsGitHub: true);

            // issues / pull / actions / wiki 等站内页面不是下载对象：不能落到"仓库主页 → 最新 Release"
            return new GitHubLink(GitHubLinkKind.Unsupported, url, owner, repo, IsGitHub: true);
        }

        if (uri.Scheme is "http" or "https")
        {
            var fileName = SanitizeFileName(parts.Length > 0 ? parts[^1] : "download.bin");
            return new GitHubLink(GitHubLinkKind.DirectFile, url, FileName: fileName, IsGitHub: false);
        }

        return new GitHubLink(GitHubLinkKind.Invalid, url);
    }

    /// <summary>/owner/repo/releases 下的各形态。只有明确的"最新"写法才允许解析成 latest：
    /// 缺段或不认识的子路径若落到 latest，会把用户指定的版本或文件静默换成别的附件。</summary>
    private static GitHubLink ParseReleases(string url, string[] parts, string owner, string repo)
    {
        var sub = parts.Length >= 4 ? parts[3].ToLowerInvariant() : "";
        switch (sub)
        {
            case "":
                return new GitHubLink(GitHubLinkKind.ReleasePage, url, owner, repo, IsGitHub: true);
            case "download" when parts.Length >= 6:   // 附件直链：releases/download/{tag}/{file}
                return new GitHubLink(GitHubLinkKind.DirectFile, url, owner, repo, Tag: parts[4],
                    FileName: SanitizeFileName(parts[^1]), IsGitHub: true);
            case "download" when parts.Length == 5:   // 少了文件名：按该 tag 解析，不回退 latest
            case "tag" when parts.Length >= 5:
                return new GitHubLink(GitHubLinkKind.ReleasePage, url, owner, repo, Tag: parts[4], IsGitHub: true);
            case "latest" when parts.Length == 4:
                return new GitHubLink(GitHubLinkKind.ReleasePage, url, owner, repo, IsGitHub: true);
            case "latest" when parts.Length >= 6 && parts[4].Equals("download", StringComparison.OrdinalIgnoreCase):
                // releases/latest/download/{file}：GitHub 跳转到最新版的同名附件，按用户指定的文件直链下载
                return new GitHubLink(GitHubLinkKind.DirectFile, url, owner, repo,
                    FileName: SanitizeFileName(parts[^1]), IsGitHub: true);
            default:
                return new GitHubLink(GitHubLinkKind.Unsupported, url, owner, repo, IsGitHub: true);
        }
    }

    private static readonly HashSet<string> WindowsReservedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
    };

    /// <summary>非法字符替换为下划线；Windows 不允许以点/空格结尾，"."/".." 与保留设备名（CON、NUL、COM1…）不能直接做文件名。
    /// 输入是 URL 路径段（已编码），先还原：否则含空格的附件落盘为 "My%20App.zip"，且按名比对校验值会失配。</summary>
    private static string SanitizeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string(Uri.UnescapeDataString(name).Select(c => invalid.Contains(c) ? '_' : c).ToArray()).Trim().TrimEnd('.', ' ');
        if (cleaned.Length == 0) return "github_file";
        if (WindowsReservedNames.Contains(cleaned.Split('.')[0])) cleaned = "_" + cleaned;
        return cleaned;
    }

    [GeneratedRegex(@"https?://[^\s'""<>]+", RegexOptions.IgnoreCase)]
    private static partial Regex ExtractUrlRegex();

    [GeneratedRegex(@"^[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+(?:\.git)?$")]
    private static partial Regex OwnerRepoShorthandRegex();

    [GeneratedRegex(
        @"https?://[^/]+/(https?://(?:[^/\s]*@)?(?:(?:www\.)?github\.com|raw\.githubusercontent\.com|codeload\.github\.com|objects\.githubusercontent\.com|gist\.githubusercontent\.com)(?::\d+)?/.+)",
        RegexOptions.IgnoreCase)]
    private static partial Regex NestedProxyRegex();
}