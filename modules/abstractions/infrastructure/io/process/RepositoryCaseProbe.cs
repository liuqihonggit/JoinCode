namespace IO.ProcessService;

/// <summary>
/// 仓库大小写探测器 — 只读读取 core.ignorecase、git ls-files 与文件系统敏感性，不修改任何配置
/// </summary>
public sealed class RepositoryCaseProbe {
    private readonly IGitCommandRunner _git;
    private readonly IFileSystem _fileSystem;
    private readonly ILogger<RepositoryCaseProbe>? _logger;

    /// <summary>
    /// 创建仓库大小写探测器
    /// </summary>
    /// <param name="git">Git 命令执行器</param>
    /// <param name="fileSystem">文件系统抽象（用于只读探测目录大小写敏感性）</param>
    /// <param name="logger">可选日志记录器</param>
    public RepositoryCaseProbe(IGitCommandRunner git, IFileSystem fileSystem, ILogger<RepositoryCaseProbe>? logger = null) {
        _git = git ?? throw new ArgumentNullException(nameof(git));
        _fileSystem = fileSystem ?? throw new ArgumentNullException(nameof(fileSystem));
        _logger = logger;
    }

    /// <summary>
    /// 探测指定仓库根目录的大小写风险
    /// </summary>
    /// <param name="repoRoot">仓库根目录（应为工作目录）</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>体检结果；不是 Git 仓库或 git 不可用时返回 null</returns>
    public async Task<RepoCaseAuditResult?> ProbeAsync(string repoRoot, CancellationToken ct = default) {
        var ignoreCaseResult = await _git
            .ExecuteAsync("config --get core.ignorecase", DirectoryPath.From(repoRoot), ct)
            .ConfigureAwait(false);
        var coreIgnoreCase = ignoreCaseResult.Success && bool.TryParse(ignoreCaseResult.Output.Trim(), out var parsed)
            ? parsed
            : (bool?)null;

        // -z 以 NUL 分隔，避免文件名含换行/空格时被拆错
        var filesResult = await _git.ExecuteAsync("ls-files -z", DirectoryPath.From(repoRoot), ct).ConfigureAwait(false);
        if (!filesResult.Success)
            return null;

        var paths = filesResult.Output.Split('\0', StringSplitOptions.RemoveEmptyEntries);
        return new RepoCaseAuditResult {
            FileSystemCaseInsensitive = DetectCaseInsensitiveFileSystem(repoRoot),
            CoreIgnoreCase = coreIgnoreCase,
            Conflicts = CaseSensitivityAudit.FindCaseOnlyConflicts(paths),
        };
    }

    /// <summary>
    /// 通过翻转仓库目录名中的一个字母大小写并检测目录是否存在，判断文件系统是否大小写不敏感（只读）
    /// <para>不依赖 OperatingSystem 判断：Windows 支持按目录开启大小写敏感，WSL 挂载盘也可能不敏感</para>
    /// </summary>
    /// <param name="repoRoot">仓库根目录</param>
    /// <returns>不敏感返回 true；无法探测时回退平台默认值</returns>
    public bool DetectCaseInsensitiveFileSystem(string repoRoot) {
        var probed = false;
        try {
            var fullPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(repoRoot));
            var parent = Path.GetDirectoryName(fullPath);
            var leaf = Path.GetFileName(fullPath);
            if (parent is not null && leaf.Length > 0) {
                for (var i = 0; i < leaf.Length; i++) {
                    if (!char.IsLetter(leaf[i]))
                        continue;

                    probed = true;
                    var variant = char.IsLower(leaf[i])
                        ? char.ToUpperInvariant(leaf[i])
                        : char.ToLowerInvariant(leaf[i]);
                    var candidate = Path.Combine(parent, $"{leaf[..i]}{variant}{leaf[(i + 1)..]}");
                    if (!string.Equals(candidate, fullPath, StringComparison.Ordinal) && _fileSystem.DirectoryExists(candidate))
                        return true;
                }
            }
        } catch (Exception ex) when (
            ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) {
            // 探测失败按平台默认假设处理，体检不阻塞主流程
            _logger?.LogDebug(ex, "仓库大小写文件系统探测失败: {Root}", repoRoot);
        }

        return probed ? false : OperatingSystem.IsWindows() || OperatingSystem.IsMacOS();
    }
}