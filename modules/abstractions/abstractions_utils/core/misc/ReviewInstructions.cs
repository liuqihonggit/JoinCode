namespace JoinCode.Abstractions.Utils;

/// <summary>单份 REVIEW.md 审查规则文件 — 相对路径、正文与是否被截断。</summary>
/// <param name="RelativeFile">相对仓库根的路径（统一正斜杠，如 <c>REVIEW.md</c> / <c>src/REVIEW.md</c>）。</param>
/// <param name="Content">文件正文（超长时已按读取上限截断）。</param>
/// <param name="Truncated">正文是否被截断。</param>
public sealed record ReviewInstructionFile(string RelativeFile, string Content, bool Truncated);

/// <summary>REVIEW.md 收集结果 — 根规则在前，目录级规则按目录由浅到深。</summary>
/// <param name="Files">命中的规则文件列表（无命中为空列表）。</param>
public sealed record ReviewInstructionsResult(IReadOnlyList<ReviewInstructionFile> Files) {
    /// <summary>空结果。</summary>
    public static ReviewInstructionsResult Empty { get; } = new([]);

    /// <summary>是否命中任何 REVIEW.md。</summary>
    public bool HasFiles => Files.Count > 0;
}

/// <summary>
/// REVIEW.md 审查规则文件加载 — 对齐 Claude Code 2.1.333/2.1.334：
/// 本地审查遵循仓库根的 REVIEW.md，并遵循被改文件所在目录（及其祖先目录）的目录级 REVIEW.md。
/// <para>本类只做纯文件收集与拼装，开关判定由调用点（/review 命令）负责。</para>
/// </summary>
public static class ReviewInstructions {
    /// <summary>规则文件名。</summary>
    public const string ReviewRulesFileName = "REVIEW.md";

    /// <summary>单份 REVIEW.md 的读取上限（字节，来自 parameters 目录）；超过即截断并标注。</summary>
    public static int RuleCap => FeatureFlagCatalog.GetInt("ReviewInstructions.MaxFileBytes");

    /// <summary>注入提示词时的块标题。</summary>
    public const string BlockHeader = "## 审查规则（REVIEW.md）";

    /// <summary>
    /// 收集需要注入的 REVIEW.md 规则。
    /// </summary>
    /// <param name="fileSystem">文件系统抽象。</param>
    /// <param name="repoBase">仓库根目录。</param>
    /// <param name="changedFilesRelative">本次变更文件的相对路径（可空：PR 审查等拿不到文件清单时只收根规则）。</param>
    /// <param name="includeRepoRules">是否收集仓库根 REVIEW.md。</param>
    /// <param name="includeNestedRules">是否收集变更文件祖先目录的目录级 REVIEW.md。</param>
    /// <returns>收集结果（不会抛异常，IO 失败按未命中处理）。</returns>
    public static async Task<ReviewInstructionsResult> CollectAsync(
        IFileSystem fileSystem,
        string repoBase,
        IReadOnlyList<string>? changedFilesRelative,
        bool includeRepoRules,
        bool includeNestedRules) {
        if (fileSystem is null || string.IsNullOrWhiteSpace(repoBase))
            return ReviewInstructionsResult.Empty;

        var files = new List<ReviewInstructionFile>();

        if (includeRepoRules) {
            var rootFile = await TryReadAsync(fileSystem, repoBase, ReviewRulesFileName).ConfigureAwait(false);
            if (rootFile is not null)
                files.Add(rootFile);
        }

        if (includeNestedRules && changedFilesRelative is { Count: > 0 }) {
            var scopes = new SortedSet<string>(StringComparer.Ordinal);
            foreach (var changed in changedFilesRelative) {
                foreach (var scope in EnumerateAncestorScopes(changed))
                    scopes.Add(scope);
            }

            foreach (var scope in scopes.OrderBy(DepthOf).ThenBy(d => d, StringComparer.Ordinal)) {
                var relativeFile = $"{scope}/{ReviewRulesFileName}";
                var file = await TryReadAsync(fileSystem, repoBase, relativeFile).ConfigureAwait(false);
                if (file is not null)
                    files.Add(file);
            }
        }

        return files.Count == 0
            ? ReviewInstructionsResult.Empty
            : new ReviewInstructionsResult(files);
    }

    /// <summary>
    /// 把收集结果拼成可追加到 /review 提示词后的规则块；无命中返回空串（调用方拼接后提示词逐字节不变）。
    /// </summary>
    /// <param name="result">收集结果。</param>
    /// <returns>规则块文本，或空串。</returns>
    public static string BuildBlock(ReviewInstructionsResult result) {
        if (!result.HasFiles)
            return string.Empty;

        var sb = new StringBuilder();
        sb.Append(BlockHeader).Append('\n').Append('\n');
        sb.Append("以下规则来自仓库内的 REVIEW.md，审查时必须遵循；越靠近被改文件的目录级规则优先级越高。").Append('\n');
        foreach (var file in result.Files) {
            sb.Append('\n').Append("### ").Append(file.RelativeFile).Append('\n').Append('\n');
            sb.Append(file.Content.TrimEnd()).Append('\n');
            if (file.Truncated)
                sb.Append('\n').Append($"（{file.RelativeFile} 超过 {RuleCap / 1024}KB，已截断）").Append('\n');
        }
        return sb.ToString();
    }

    /// <summary>
    /// 归一化变更文件路径并枚举其祖先目录（不含仓库根、不含越界路径）。
    /// </summary>
    /// <param name="changedFile">变更文件相对路径。</param>
    /// <returns>由近及远的目录相对路径序列（如 a/b/c.cs → a/b、a）。</returns>
    private static IEnumerable<string> EnumerateAncestorScopes(string changedFile) {
        if (string.IsNullOrWhiteSpace(changedFile))
            yield break;

        var normalized = changedFile.Replace('\\', '/').Trim();
        while (normalized.StartsWith("./", StringComparison.Ordinal))
            normalized = normalized[2..];
        if (normalized.StartsWith('/') || normalized.Contains("..", StringComparison.Ordinal) || System.IO.Path.IsPathRooted(normalized))
            yield break;

        var separator = normalized.LastIndexOf('/');
        while (separator > 0) {
            var scope = normalized[..separator];
            if (scope.Length == 0 || scope == ".")
                yield break;
            yield return scope;
            separator = scope.LastIndexOf('/');
        }
    }

    private static int DepthOf(string scope) => scope.Count(c => c == '/');

    private static async Task<ReviewInstructionFile?> TryReadAsync(IFileSystem fileSystem, string repoBase, string relativeFile) {
        try {
            var fullPath = System.IO.Path.Combine(repoBase, relativeFile.Replace('/', System.IO.Path.DirectorySeparatorChar));
            if (!fileSystem.FileExists(fullPath))
                return null;

            var content = await fileSystem.ReadAllTextAsync(fullPath, CancellationToken.None).ConfigureAwait(false);
            var ruleCap = RuleCap;
            var byteCount = Encoding.UTF8.GetByteCount(content);
            if (byteCount <= ruleCap)
                return new ReviewInstructionFile(relativeFile, content, false);

            var bytes = Encoding.UTF8.GetBytes(content);
            var truncated = Encoding.UTF8.GetString(bytes, 0, ruleCap).TrimEnd('\uFFFD');
            return new ReviewInstructionFile(relativeFile, truncated, true);
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException) {
            return null;
        }
    }
}
