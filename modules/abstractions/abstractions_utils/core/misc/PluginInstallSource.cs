namespace JoinCode.Abstractions.Utils;

/// <summary>
/// /plugin install 的安装来源解析 — 对齐 Claude Code 2.1.337：
/// 识别 git 地址（<c>git@host:owner/repo</c> / <c>https://…</c> / <c>ssh://…</c> / <c>git://…</c>）与 <c>owner/repo</c> 简写，
/// 归一化成可 clone 的目标与仓库名（去 <c>.git</c> 后缀，用作插件目录名）；本地路径形态返回 false，走原有 exe 安装。
/// </summary>
public static class PluginInstallSource {
    private const string ShorthandPrefix = "https://github.com/";

    /// <summary>
    /// 尝试把安装参数解析为 git 来源。
    /// </summary>
    /// <param name="target">用户给出的安装参数（已去引号）。</param>
    /// <param name="cloneTarget">可直接交给 git clone 的目标地址。</param>
    /// <param name="repoName">地址末段的仓库名（已去 .git 后缀）。</param>
    /// <returns>属于 git 来源返回 true。</returns>
    public static bool TryParseGit(string target, out string cloneTarget, out string repoName) {
        cloneTarget = string.Empty;
        repoName = string.Empty;
        if (string.IsNullOrWhiteSpace(target))
            return false;

        var trimmed = target.Trim();
        if (trimmed.Contains('\\') || trimmed.StartsWith('-'))
            return false;

        if (trimmed.StartsWith("git@", StringComparison.Ordinal))
            return TryParseScp(trimmed, out cloneTarget, out repoName);
        if (HasScheme(trimmed))
            return TryParseWithScheme(trimmed, out cloneTarget, out repoName);
        return TryParseShorthand(trimmed, out cloneTarget, out repoName);
    }

    private static bool TryParseScp(string trimmed, out string cloneTarget, out string repoName) {
        cloneTarget = string.Empty;
        repoName = string.Empty;
        var colon = trimmed.IndexOf(':');
        if (colon <= 4 || colon == trimmed.Length - 1)
            return false;
        var name = ExtractRepoName(trimmed[(colon + 1)..]);
        if (name.Length == 0)
            return false;
        cloneTarget = trimmed;
        repoName = name;
        return true;
    }

    private static bool TryParseWithScheme(string trimmed, out string cloneTarget, out string repoName) {
        cloneTarget = string.Empty;
        repoName = string.Empty;
        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var parsed))
            return false;
        var name = ExtractRepoName(parsed.AbsolutePath);
        if (name.Length == 0)
            return false;
        cloneTarget = trimmed;
        repoName = name;
        return true;
    }

    private static bool TryParseShorthand(string trimmed, out string cloneTarget, out string repoName) {
        cloneTarget = string.Empty;
        repoName = string.Empty;
        var parts = trimmed.Split('/');
        if (parts.Length != 2 || !IsSafePart(parts[0]))
            return false;
        var name = ExtractRepoName(parts[1]);
        if (name.Length == 0)
            return false;
        cloneTarget = ShorthandPrefix + parts[0] + "/" + parts[1];
        repoName = name;
        return true;
    }

    private static bool HasScheme(string trimmed) =>
        trimmed.StartsWith("https://", StringComparison.Ordinal)
        || trimmed.StartsWith("http://", StringComparison.Ordinal)
        || trimmed.StartsWith("ssh://", StringComparison.Ordinal)
        || trimmed.StartsWith("git://", StringComparison.Ordinal);

    private static string ExtractRepoName(string tail) {
        var trimmed = tail.TrimEnd('/');
        var slash = trimmed.LastIndexOf('/');
        var last = slash >= 0 ? trimmed[(slash + 1)..] : trimmed;
        var name = last.EndsWith(".git", StringComparison.Ordinal) ? last[..^4] : last;
        return IsSafePart(name) ? name : string.Empty;
    }

    private static bool IsSafePart(string part) {
        if (part.Length == 0 || part.StartsWith('.'))
            return false;
        foreach (var ch in part) {
            if (!char.IsLetterOrDigit(ch) && ch is not ('-' or '_' or '.'))
                return false;
        }
        return true;
    }
}
