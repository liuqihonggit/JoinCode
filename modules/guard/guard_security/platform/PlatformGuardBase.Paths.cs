namespace Core.Security.Platform;

/// <summary>
/// 平台护栏基类 — 路径提取、归一化、关键文件与受保护目录判定（共享部分）。
/// </summary>
public abstract partial class PlatformGuardBase {
    private static readonly FrozenDictionary<string, string> WindowsEnvFallbacks = BuildWindowsEnvFallbacks();

    /// <summary>归一化路径（Windows 盘符/设备前缀/尾部点空格；Unix 词法折叠）。</summary>
    /// <param name="path">原始路径。</param>
    /// <param name="workingDirectory">工作目录（相对路径拼接用）。</param>
    /// <returns>归一化路径。</returns>
    protected abstract string NormalizePath(string path, string workingDirectory);

    /// <summary>判断归一化路径是否为文件系统根或根通配符（/、/*、C:\、C:\*）。</summary>
    /// <param name="normalizedPath">归一化路径。</param>
    /// <returns>是根或根通配符返回 true。</returns>
    protected abstract bool IsRootOrWildcardRoot(string normalizedPath);

    /// <summary>本平台路径分隔符。</summary>
    protected abstract char PathSeparator { get; }

    /// <summary>运行期追加的受保护根（如 Windows 的 SpecialFolder 实际安装盘）。</summary>
    /// <returns>受保护根列表。</returns>
    protected virtual IEnumerable<string> EnumerateRuntimeProtectedRoots() => [];

    /// <summary>运行期追加的受保护目录例外。</summary>
    /// <returns>例外根列表。</returns>
    protected virtual IEnumerable<string> EnumerateRuntimeProtectedExceptions() => [];

    /// <summary>检查关键系统文件 — 任何访问（读/写/删除）都拒绝。</summary>
    private PlatformGuardFinding? CheckCriticalPaths(GuardProbe probe) {
        var criticalPaths = NormalizeRulePaths(Section.CriticalPaths);
        if (criticalPaths.Count == 0 && Section.CriticalPathPatterns.Count == 0) return null;

        foreach (var candidate in EnumeratePathCandidates(probe, includeRedirects: true)) {
            if (candidate.Length == 0) continue;
            var normalized = NormalizePath(candidate, probe.WorkingDirectory);
            if (criticalPaths.Any(root => IsPathEqualOrUnder(normalized, root)) ||
                TryMatchAny(Section.CriticalPathPatterns, normalized, out _)) {
                return CreateCriticalPathFinding(candidate);
            }
        }
        return null;
    }

    /// <summary>检查受保护系统目录/盘符根/主目录根 — 重定向写入恒拦截，变更类命令命中拦截。</summary>
    private PlatformGuardFinding? CheckProtectedPaths(GuardProbe probe) {
        var roots = NormalizeRulePaths(Section.ProtectedPaths.Concat(EnumerateRuntimeProtectedRoots()));
        var exceptions = NormalizeRulePaths(Section.ProtectedPathExceptions.Concat(EnumerateRuntimeProtectedExceptions()));

        if (!probe.IsSinglePathEvaluation) {
            foreach (var target in probe.RedirectTargets) {
                if (target.Operator.StartsWith('<')) continue; // 输入重定向是读，不是写入
                var finding = CheckProtectedCandidate(
                    target.Target, probe.WorkingDirectory, roots, exceptions, isRedirect: true, isPathEvaluation: false);
                if (finding is not null) return finding;
            }
        }
        if (!probe.HasMutatingCommand && !probe.IsSinglePathEvaluation) return null;

        foreach (var candidate in EnumeratePathCandidates(probe, includeRedirects: false)) {
            var finding = CheckProtectedCandidate(
                candidate, probe.WorkingDirectory, roots, exceptions, isRedirect: false, probe.IsSinglePathEvaluation);
            if (finding is not null) return finding;
        }
        return null;
    }

    private PlatformGuardFinding? CheckProtectedCandidate(
        string rawCandidate,
        string workingDirectory,
        IReadOnlyList<string> roots,
        IReadOnlyList<string> exceptions,
        bool isRedirect,
        bool isPathEvaluation) {
        if (rawCandidate.Length == 0) return null;
        if (IsHomeRootToken(rawCandidate)) return CreateProtectedHomeFinding(rawCandidate, isRedirect, isPathEvaluation);

        var normalized = NormalizePath(rawCandidate, workingDirectory);
        if (normalized.Length == 0) return null;
        if (IsRootOrWildcardRoot(normalized)) {
            return CreateProtectedRootFinding(rawCandidate, normalized, isRedirect, isPathEvaluation);
        }
        if (IsExactHomePath(normalized)) return CreateProtectedHomeFinding(rawCandidate, isRedirect, isPathEvaluation);
        if (IsProtectedNormalized(normalized, roots, exceptions, out var root)) {
            return CreateProtectedPathFinding(rawCandidate, root, isRedirect, isPathEvaluation);
        }
        return null;
    }

    private bool IsExactHomePath(string normalizedCandidate) {
        var home = TryGetHomeDirectory();
        if (string.IsNullOrEmpty(home)) return false;
        var normalizedHome = NormalizePath(home, string.Empty);
        return normalizedHome.Length > 0 && string.Equals(normalizedCandidate, normalizedHome, PathComparison);
    }

    private bool IsProtectedNormalized(
        string normalized, IReadOnlyList<string> roots, IReadOnlyList<string> exceptions, out string? matchedRoot) {
        matchedRoot = null;
        if (normalized.Length == 0) return false;
        foreach (var exception in exceptions) {
            if (IsPathEqualOrUnder(normalized, exception)) return false;
        }
        foreach (var root in roots) {
            if (IsPathEqualOrUnder(normalized, root)) {
                matchedRoot = root;
                return true;
            }
        }
        return false;
    }

    private bool IsPathEqualOrUnder(string maybeChild, string maybeRoot) =>
        IsPathEqualOrUnderCore(maybeChild, maybeRoot, PathComparison);

    private static bool IsPathEqualOrUnderCore(string candidate, string root, StringComparison comparison) {
        if (candidate.Length == 0 || root.Length == 0) return false;
        if (string.Equals(candidate, root, comparison)) return true;
        var trimmedRoot = root.TrimEnd('/', '\\');
        if (trimmedRoot.Length == 0) {
            return candidate[0] is '/' or '\\';
        }
        if (!string.Equals(candidate, trimmedRoot, comparison) &&
            !candidate.StartsWith(trimmedRoot, comparison)) {
            return false;
        }
        return candidate.Length > trimmedRoot.Length &&
               candidate[trimmedRoot.Length] is '/' or '\\';
    }

    private List<string> NormalizeRulePaths(IEnumerable<string> paths) {
        var result = new List<string>();
        foreach (var path in paths) {
            if (string.IsNullOrWhiteSpace(path)) continue;
            var normalized = NormalizePath(path, string.Empty);
            if (normalized.Length > 0) result.Add(normalized);
        }
        return result;
    }

    private static IEnumerable<string> EnumeratePathTokens(GuardProbe probe) {
        foreach (var word in probe.Words) {
            if (word.Length > 0) yield return word;
        }
        foreach (var redirect in probe.RedirectTargets) {
            if (redirect.Target.Length > 0) yield return redirect.Target;
        }
    }

    private static IEnumerable<string> EnumeratePathCandidates(GuardProbe probe, bool includeRedirects) {
        foreach (var word in probe.Words) {
            var candidate = StripOperandPrefix(word);
            if (candidate.Length > 0) yield return candidate;
        }
        if (!includeRedirects) yield break;
        foreach (var redirect in probe.RedirectTargets) {
            var candidate = StripOperandPrefix(redirect.Target);
            if (candidate.Length > 0) yield return candidate;
        }
    }

    /// <summary>剥离 <c>of=</c>/<c>if=</c>/<c>-Path=</c> 等操作数前缀，返回真实路径候选。</summary>
    /// <param name="word">词。</param>
    /// <returns>路径候选。</returns>
    protected static string StripOperandPrefix(string word) {
        if (string.IsNullOrEmpty(word)) return string.Empty;
        var prefixes = new[] {
            "of=", "if=", "--output=", "--target=", "--path=", "--file=",
            "-path=", "-filepath=", "-literalpath=", "-destination=", "-outfile=",
        };
        foreach (var prefix in prefixes) {
            if (word.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) {
                return word[prefix.Length..].Trim('"', '\'');
            }
        }
        return word;
    }

    /// <summary>判断文本是否在边界处包含前缀（避免 <c>foo\\.\x</c> 之类误匹配）。</summary>
    /// <param name="text">已归一的文本。</param>
    /// <param name="prefix">前缀。</param>
    /// <returns>命中返回 true。</returns>
    protected static bool ContainsPrefixAtBoundary(string text, string prefix) {
        if (text.Length == 0 || prefix.Length == 0) return false;
        var start = 0;
        while (start < text.Length) {
            var index = text.IndexOf(prefix, start, StringComparison.OrdinalIgnoreCase);
            if (index < 0) return false;
            if (index == 0 || IsBoundaryChar(text[index - 1])) return true;
            start = index + 1;
        }
        return false;
    }

    private static bool IsBoundaryChar(char c) =>
        char.IsWhiteSpace(c) || c is '"' or '\'' or '=' or ':' or '>' or '<' or '|' or '&' or ';' or '(' or '[';

    /// <summary>判断候选是否为主目录根记号（~、$HOME、%USERPROFILE%）。</summary>
    /// <param name="candidate">候选路径。</param>
    /// <returns>是主目录根返回 true。</returns>
    protected static bool IsHomeRootToken(string candidate) {
        var trimmed = candidate.Trim().TrimEnd('/', '\\');
        return trimmed.Equals("~", StringComparison.Ordinal)
            || trimmed.Equals("$HOME", StringComparison.Ordinal)
            || trimmed.Equals("${HOME}", StringComparison.Ordinal)
            || trimmed.Equals("%USERPROFILE%", StringComparison.OrdinalIgnoreCase)
            || trimmed.Equals("%HOME%", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>取用户主目录（HOME 优先，回退 UserProfile）。</summary>
    /// <returns>主目录路径；不可用返回 null。</returns>
    protected static string? TryGetHomeDirectory() {
        var home = Environment.GetEnvironmentVariable("HOME");
        if (!string.IsNullOrWhiteSpace(home)) return home;
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return string.IsNullOrWhiteSpace(profile) ? null : profile;
    }

    /// <summary>Unix 路径归一 — 展开 ~/$HOME，相对路径按工作目录拼接，词法折叠 . 与 ..。</summary>
    /// <param name="path">原始路径。</param>
    /// <param name="workingDirectory">工作目录。</param>
    /// <returns>归一化路径。</returns>
    protected static string NormalizeUnixPath(string path, string workingDirectory) {
        var trimmed = path.Trim();
        if (trimmed.Length == 0) return string.Empty;
        var expanded = ExpandUnixHome(trimmed);
        string combined;
        if (expanded.StartsWith('/')) {
            combined = expanded;
        } else if (!string.IsNullOrEmpty(workingDirectory) && workingDirectory.Trim().StartsWith('/')) {
            combined = workingDirectory.Trim().TrimEnd('/') + "/" + expanded;
        } else {
            combined = expanded;
        }
        return CollapseUnixPath(combined);
    }

    private static string ExpandUnixHome(string path) {
        var home = TryGetHomeDirectory();
        if (string.IsNullOrEmpty(home)) return path;
        if (path == "~") return home;
        if (path.StartsWith("~/", StringComparison.Ordinal)) return home.TrimEnd('/') + path[1..];
        if (path == "$HOME") return home;
        if (path.StartsWith("$HOME/", StringComparison.Ordinal)) return home.TrimEnd('/') + path[5..];
        if (path == "${HOME}") return home;
        if (path.StartsWith("${HOME}/", StringComparison.Ordinal)) return home.TrimEnd('/') + path[7..];
        return path;
    }

    private static string CollapseUnixPath(string combined) {
        var isAbsolute = combined.StartsWith('/');
        var stack = new List<string>();
        foreach (var part in combined.Split('/')) {
            if (part.Length == 0 || part == ".") continue;
            if (part == "..") {
                if (stack.Count > 0 && stack[^1] != "..") stack.RemoveAt(stack.Count - 1);
                else if (!isAbsolute) stack.Add("..");
                continue;
            }
            stack.Add(part);
        }
        if (isAbsolute) return stack.Count == 0 ? "/" : "/" + string.Join('/', stack);
        return stack.Count == 0 ? "." : string.Join('/', stack);
    }

    /// <summary>Windows 路径归一 — 展开 %VAR%、去 \\?\ 前缀、统一反斜杠、去段尾点空格并折叠 . 与 ..。</summary>
    /// <param name="path">原始路径。</param>
    /// <param name="workingDirectory">工作目录。</param>
    /// <returns>归一化路径。</returns>
    protected static string NormalizeWindowsPath(string path, string workingDirectory) {
        var expanded = ExpandWindowsEnv(path.Trim());
        if (expanded.Length == 0) return string.Empty;
        expanded = expanded.Replace('/', '\\');
        if (expanded.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase)) {
            expanded = "\\\\" + expanded[8..];
        } else if (expanded.StartsWith(@"\\?\", StringComparison.Ordinal)) {
            expanded = expanded[4..];
        }

        var (anchor, body, isAbsolute) = SplitWindowsAnchor(expanded, workingDirectory);
        if (!isAbsolute && !string.IsNullOrWhiteSpace(workingDirectory)) {
            (anchor, body, isAbsolute) = CombineWindowsWorkingDirectory(workingDirectory, body);
        }
        var stack = CollapseWindowsSegments(body);
        return BuildWindowsPath(anchor, stack, isAbsolute);
    }

    private static (string Anchor, string Body, bool IsAbsolute) CombineWindowsWorkingDirectory(
        string workingDirectory, string relativeBody) {
        var wd = ExpandWindowsEnv(workingDirectory.Trim()).Replace('/', '\\');
        var (wdAnchor, wdBody, wdAbsolute) = SplitWindowsAnchor(wd, string.Empty);
        if (!wdAbsolute || wdAnchor.Length == 0) {
            return (string.Empty, wdBody.TrimEnd('\\') + "\\" + relativeBody, false);
        }
        var joinedBody = wdBody.Length == 0 ? relativeBody : wdBody.TrimEnd('\\') + "\\" + relativeBody;
        return (wdAnchor, joinedBody, true);
    }

    private static (string Anchor, string Body, bool IsAbsolute) SplitWindowsAnchor(string path, string workingDirectory) {
        if (path.StartsWith(@"\\", StringComparison.Ordinal)) return (@"\\", path[2..], true);
        if (path.Length >= 2 && char.IsLetter(path[0]) && path[1] == ':') {
            var anchor = char.ToUpperInvariant(path[0]) + ":";
            var rest = path[2..];
            if (rest.StartsWith('\\')) rest = rest[1..];
            return (anchor, rest, true);
        }
        if (path.StartsWith('\\')) {
            var drive = TryGetDriveAnchor(workingDirectory);
            return drive is not null ? (drive, path[1..], true) : (string.Empty, path[1..], false);
        }
        return (string.Empty, path, false);
    }

    private static string? TryGetDriveAnchor(string path) {
        var trimmed = path.Trim().Replace('/', '\\');
        if (trimmed.Length >= 2 && char.IsLetter(trimmed[0]) && trimmed[1] == ':') {
            return char.ToUpperInvariant(trimmed[0]) + ":";
        }
        return null;
    }

    private static List<string> CollapseWindowsSegments(string rest) {
        var stack = new List<string>();
        foreach (var part in rest.Split('\\')) {
            if (part.Length == 0 || part == ".") continue;
            if (part == "..") {
                if (stack.Count > 0) stack.RemoveAt(stack.Count - 1);
                continue;
            }
            var segment = part.TrimEnd(' ', '.');
            if (segment.Length > 0) stack.Add(segment);
        }
        return stack;
    }

    private static string BuildWindowsPath(string anchor, List<string> stack, bool isAbsolute) {
        var joined = string.Join('\\', stack);
        if (anchor == @"\\") return joined.Length == 0 ? @"\\" : @"\\" + joined;
        if (anchor.Length == 2 && anchor[1] == ':') return joined.Length == 0 ? anchor + "\\" : anchor + "\\" + joined;
        if (isAbsolute) return "\\" + joined;
        return joined.Length == 0 ? "." : joined;
    }

    /// <summary>展开 Windows %VAR%（环境变量缺失时使用默认系统盘兜底，保证跨平台单测可复现）。</summary>
    /// <param name="path">原始路径。</param>
    /// <returns>展开后的路径。</returns>
    protected static string ExpandWindowsEnv(string path) {
        if (path.IndexOf('%') < 0) return path;
        var builder = new StringBuilder(path.Length);
        for (var i = 0; i < path.Length;) {
            if (path[i] != '%') {
                builder.Append(path[i++]);
                continue;
            }
            var end = path.IndexOf('%', i + 1);
            if (end < 0) {
                builder.Append(path.AsSpan(i));
                break;
            }
            var name = path[(i + 1)..end];
            var value = ResolveEnvValue(name);
            if (value is null) builder.Append(path.AsSpan(i, end - i + 1));
            else builder.Append(value);
            i = end + 1;
        }
        return builder.ToString();
    }

    private static string? ResolveEnvValue(string name) {
        if (name.Length == 0) return null;
        var value = Environment.GetEnvironmentVariable(name);
        if (!string.IsNullOrEmpty(value)) return value;
        return WindowsEnvFallbacks.TryGetValue(name, out var fallback) ? fallback : null;
    }

    private static FrozenDictionary<string, string> BuildWindowsEnvFallbacks() {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) {
            ["SystemRoot"] = "C:\\Windows",
            ["WINDIR"] = "C:\\Windows",
            ["SystemDrive"] = "C:",
            ["ProgramFiles"] = "C:\\Program Files",
            ["ProgramFiles(x86)"] = "C:\\Program Files (x86)",
            ["ProgramData"] = "C:\\ProgramData",
            ["USERPROFILE"] = "C:\\Users\\Default",
        };
        return map.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
    }

    private PlatformGuardFinding CreateCriticalPathFinding(string matched)
        => CreateFinding(
            PlatformGuardCategory.CriticalPath,
            "critical-system-file",
            matched,
            $"检测到访问 {DisplayName} 关键系统文件 '{matched}' — 关键系统文件/内核接口被访问或改写会导致凭据泄露、系统不可启动或内核崩溃。\n\n" +
            "✅ 推荐做法：不要访问该路径；确需系统诊断请由用户手动执行并确认。\n" +
            "⚠️ 疑似 MTP 扰动：建议丢弃当前命令，完整重新生成，不要在错误字符串上局部修补。",
            ["不要访问关键系统文件", "系统诊断交由用户手动执行"]);

    private PlatformGuardFinding CreateProtectedRootFinding(
        string matched, string normalized, bool isRedirect, bool isPathEvaluation) {
        var action = ActionLabel(isRedirect, isPathEvaluation);
        var ruleId = isPathEvaluation ? "protected-root-path"
            : isRedirect ? "protected-root-write" : "protected-root-mutation";
        return CreateFinding(
            PlatformGuardCategory.ProtectedPath,
            ruleId,
            matched,
            $"检测到对 {DisplayName} 文件系统根/盘根/根通配符 '{normalized}' 的{action}（原文 '{matched}'） — " +
            "整盘/全文件系统操作不可撤回，会直接摧毁系统与全部数据。\n\n" +
            "✅ 推荐做法：只操作工作区内的具体子目录；确需整盘清理请由用户手动执行并先备份。\n" +
            "❌ 禁止尝试：改用 /*、盘符通配符或相对路径绕过 —— 全部会被拦截。",
            ["只操作工作区内的具体子目录", "整盘清理交由用户手动执行"]);
    }

    private PlatformGuardFinding CreateProtectedHomeFinding(string matched, bool isRedirect, bool isPathEvaluation) {
        var action = ActionLabel(isRedirect, isPathEvaluation);
        return CreateFinding(
            PlatformGuardCategory.ProtectedPath,
            "protected-home-root",
            matched,
            $"检测到对 {DisplayName} 用户主目录根的{action}（'{matched}'） — 删除或覆盖主目录根会丢失全部个人文件与配置。\n\n" +
            "✅ 推荐做法：只操作工作区或主目录下的具体子目录；确需清理请先列出明细并由用户确认。",
            ["只操作工作区或具体子目录", "主目录清理交由用户确认"]);
    }

    private PlatformGuardFinding CreateProtectedPathFinding(
        string matched, string? root, bool isRedirect, bool isPathEvaluation) {
        var action = ActionLabel(isRedirect, isPathEvaluation);
        var ruleId = isPathEvaluation ? "protected-path"
            : isRedirect ? "protected-path-write" : "protected-path-mutation";
        var rootLabel = root ?? matched;
        return CreateFinding(
            PlatformGuardCategory.ProtectedPath,
            ruleId,
            matched,
            $"检测到对 {DisplayName} 受保护系统目录 '{rootLabel}' 的{action}（'{matched}'） — 系统目录/安装目录被改动会导致系统损坏或不可撤回的数据丢失。\n\n" +
            "✅ 推荐做法：只操作工作区内的普通文件；确需清理系统目录请由用户手动执行并备份。\n" +
            "⚠️ 疑似 MTP 扰动：建议丢弃当前命令，完整重新生成，不要在错误字符串上局部修补。",
            ["只操作工作区内的普通文件", "系统目录清理交由用户手动执行"]);
    }

    private static string ActionLabel(bool isRedirect, bool isPathEvaluation) =>
        isPathEvaluation ? "写入/删除操作" : isRedirect ? "重定向写入" : "变更/删除操作";
}
