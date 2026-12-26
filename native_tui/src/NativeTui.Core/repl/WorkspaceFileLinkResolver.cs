namespace NativeTui.Core.Repl;

/// <summary>
/// AI 回复行内代码文件路径解析器 — 将行内代码片段（如 <c>README.md</c>、<c>src/Foo.cs:42</c>）
/// 安全解析为工作区内已存在文件的绝对路径；拒绝 <c>..</c> 越界、URL 协议、空白与不存在路径。
/// </summary>
internal static class WorkspaceFileLinkResolver
{
    public static bool TryResolve(string? workspaceRoot, string? token, out string fullPath, out int? line)
    {
        fullPath = string.Empty;
        line = null;
        if (string.IsNullOrWhiteSpace(workspaceRoot) || string.IsNullOrWhiteSpace(token))
        {
            return false;
        }

        var trimmed = token.Trim();
        if (trimmed.Length < 3 || trimmed.Length > 260 || trimmed.Contains(' ') || trimmed.Contains('\t'))
        {
            return false;
        }

        if (trimmed.Contains("://", StringComparison.Ordinal))
        {
            return false;
        }

        var candidate = trimmed;
        if (TryStripLineSuffix(ref candidate, out var parsedLine))
        {
            line = parsedLine;
        }

        if (candidate.Length == 0)
        {
            return false;
        }

        try
        {
            var root = Path.GetFullPath(workspaceRoot);
            if (!root.EndsWith(Path.DirectorySeparatorChar))
            {
                root += Path.DirectorySeparatorChar;
            }

            var combined = Path.IsPathRooted(candidate) ? candidate : Path.Combine(root, candidate);
            var resolved = Path.GetFullPath(combined);
            var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            if (!resolved.StartsWith(root, comparison) || !File.Exists(resolved))
            {
                return false;
            }

            fullPath = resolved;
            return true;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    private static bool TryStripLineSuffix(ref string path, out int? line)
    {
        line = null;
        var lastColon = path.LastIndexOf(':');
        if (lastColon <= 0 || lastColon == 1 && Path.IsPathRooted(path))
        {
            return false;
        }

        var suffix = path.AsSpan((lastColon + 1)..);
        if (suffix.IsEmpty || !int.TryParse(suffix, out var parsed) || parsed <= 0)
        {
            return false;
        }

        path = path[..lastColon];
        line = parsed;
        return true;
    }
}
