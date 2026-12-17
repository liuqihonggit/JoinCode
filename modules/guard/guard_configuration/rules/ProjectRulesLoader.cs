
namespace Core.Configuration;

/// <summary>
/// 项目规则加载器 — 从工作目录向上递归扫描 AGENTS.md 等规则文件，并合并用户级规则
/// </summary>
public sealed partial class ProjectRulesLoader : ServiceEntity {
    private readonly IFileSystem _fs;
    private readonly ILogger<ProjectRulesLoader>? _logger;
    private readonly ITelemetryService? _telemetryService;

    private static string[] GetRulesFilePaths() => [
        // 项目级目录固定 ".jcc"（ProjectConfigFolderName）：AppDataFolder 可被 JCC_APP_DATA_FOLDER 设成绝对路径，
        // 拼进来会让「项目规则」只从用户数据目录找，/init 写进项目 .jcc/rules 的规则永远加载不到
        Path.Combine(AppDataConstants.Paths.ProjectConfigFolderName, AppDataConstants.RulesFolderName, AppDataConstants.ProjectRulesFileName),
        "AGENTS.md",
        "agents.md",
        ClaudeCompatConstants.ProjectRulesFileName,
        ClaudeCompatConstants.ProjectRulesFileNameLower,
        ClaudeCompatConstants.ProjectRulesLocalFileName,
        ClaudeCompatConstants.ProjectRulesLocalFileNameLower,
        "codex.md",
        Path.Combine(".codex", "AGENTS.md")
    ];

    private static string[] GetRulesDirectoryPaths() => [
        Path.Combine(".trae", "rules"),
        Path.Combine(ClaudeCompatConstants.ConfigDirectory, "rules"),
        Path.Combine(".codex", "rules"),
        Path.Combine(AppDataConstants.Paths.ProjectConfigFolderName, AppDataConstants.RulesFolderName)
    ];

    private static readonly string[] UserRulesFilePaths = new[] {
        Path.Combine(".codex", "instructions.md"),
        Path.Combine(".codex", "AGENTS.md")
     };

    /// <summary>
    /// 用户级规则目录（绝对路径）— 除 .codex 兼容目录外，必须包含 ~/.jcc/rules：
    /// /memory 明确把它当作「用户记忆」入口，不加载的话用户写进去的规则永远不生效
    /// </summary>
    private static string[] GetUserRulesDirectoryPaths() => [
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex", "rules"),
        Path.Combine(AppDataConstants.Paths.JccDirectory, AppDataConstants.RulesFolderName)
    ];

    /// <summary>
    /// 构造项目规则加载器
    /// </summary>
    public ProjectRulesLoader(
        IFileSystem fs,
        ILogger<ProjectRulesLoader>? logger = null,
        ITelemetryService? telemetryService = null) {
        _fs = fs;
        _logger = logger;
        _telemetryService = telemetryService;
    }

    /// <summary>
    /// 异步加载项目规则 — 从工作目录向上递归扫描规则文件并合并内容
    /// </summary>
    public async Task<string?> LoadRulesAsync(string? workingDirectory = null, CancellationToken cancellationToken = default) {
        var basePath = workingDirectory ?? _fs.GetCurrentDirectory();
        var result = await LoadRulesFromDirectoryAsync(basePath, cancellationToken).ConfigureAwait(false);
        _telemetryService?.RecordCount("rules.loader.count", new() { ["operation"] = "load", ["found"] = (result != null).ToString() }, description: "Project rules loader count");
        return result;
    }

    private async Task<string?> LoadRulesFromDirectoryAsync(string startDirectory, CancellationToken cancellationToken) {
        var foundFiles = new Dictionary<string, (string Path, string Content)>(StringComparer.OrdinalIgnoreCase);
        var currentDirPath = _fs.GetFullPath(startDirectory);
        while (currentDirPath != null) {
            await CollectDirectoryRulesAsync(currentDirPath, foundFiles, cancellationToken).ConfigureAwait(false);
            currentDirPath = _fs.GetParentPath(currentDirPath);
        }
        await CollectUserRulesAsync(foundFiles, cancellationToken).ConfigureAwait(false);
        if (foundFiles.Count == 0) {
            _logger?.LogDebug("未找到项目规则文件");
            return null;
        }
        if (foundFiles.Count == 1) return foundFiles.Values.First().Content;
        return MergeRuleFileContents(foundFiles);
    }

    private async Task CollectDirectoryRulesAsync(
        string currentDirPath, Dictionary<string, (string Path, string Content)> foundFiles, CancellationToken cancellationToken) {
        // 并行读取所有规则文件
        var readTasks = new List<Task<(string Path, string? Content)?>>();
        foreach (var relativePath in GetRulesFilePaths()) {
            var fullPath = Path.Combine(currentDirPath, relativePath);
            if (_fs.FileExists(fullPath)) readTasks.Add(TryReadFileAsync(fullPath, cancellationToken));
        }
        var readResults = await Task.WhenAll(readTasks).ConfigureAwait(false);
        foreach (var result in readResults) {
            if (result is not null && result.Value.Content != null && !foundFiles.ContainsKey(result.Value.Path)) {
                foundFiles[result.Value.Path] = (result.Value.Path, result.Value.Content);
            }
        }

        // 并行扫描所有规则目录
        var dirTasks = new List<Task<List<(string Path, string Content)>>>();
        foreach (var rulesDir in GetRulesDirectoryPaths()) {
            var fullDirPath = Path.Combine(currentDirPath, rulesDir);
            if (_fs.DirectoryExists(fullDirPath))
                dirTasks.Add(LoadRulesFromDirectoryRecursiveAsync(fullDirPath, fullDirPath, cancellationToken));
        }
        await AddDirectoryResultsAsync(dirTasks, foundFiles).ConfigureAwait(false);
    }

    private async Task CollectUserRulesAsync(
        Dictionary<string, (string Path, string Content)> foundFiles, CancellationToken cancellationToken) {
        var appDataRoot = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var userReadTasks = new List<Task<(string Path, string? Content)?>>();
        foreach (var relativePath in UserRulesFilePaths) {
            var fullPath = Path.Combine(appDataRoot, relativePath);
            if (_fs.FileExists(fullPath)) userReadTasks.Add(TryReadFileAsync(fullPath, cancellationToken));
        }
        var userReadResults = await Task.WhenAll(userReadTasks).ConfigureAwait(false);
        foreach (var result in userReadResults) {
            if (result is not null && result.Value.Content != null && !foundFiles.ContainsKey(result.Value.Path)) {
                foundFiles[result.Value.Path] = (result.Value.Path, result.Value.Content);
                _logger?.LogInformation("已加载用户规则文件: {Path}", result.Value.Path);
            }
        }
        var userDirTasks = new List<Task<List<(string Path, string Content)>>>();
        foreach (var fullDirPath in GetUserRulesDirectoryPaths()) {
            if (_fs.DirectoryExists(fullDirPath))
                userDirTasks.Add(LoadRulesFromDirectoryRecursiveAsync(fullDirPath, fullDirPath, cancellationToken));
        }
        await AddDirectoryResultsAsync(userDirTasks, foundFiles).ConfigureAwait(false);
    }

    private static async Task AddDirectoryResultsAsync(
        List<Task<List<(string Path, string Content)>>> dirTasks,
        Dictionary<string, (string Path, string Content)> foundFiles) {
        var dirResults = await Task.WhenAll(dirTasks).ConfigureAwait(false);
        foreach (var dirFiles in dirResults) {
            foreach (var file in dirFiles) {
                if (!foundFiles.ContainsKey(file.Path)) foundFiles[file.Path] = file;
            }
        }
    }

    private static string MergeRuleFileContents(Dictionary<string, (string Path, string Content)> foundFiles) {
        var sb = new System.Text.StringBuilder();
        foreach (var (path, content) in foundFiles.Values) {
            var fileName = Path.GetFileName(path);
            sb.AppendLine($"<!-- 来源: {fileName} -->");
            sb.AppendLine(content);
            sb.AppendLine();
        }
        return sb.ToString().TrimEnd();
    }

    private async Task<(string Path, string? Content)?> TryReadFileAsync(string fullPath, CancellationToken cancellationToken) {
        if (!_fs.FileExists(fullPath)) return null;
        return await DirtyReadRetry.ReadWithRetryAsync(
            () => _fs.ReadAllTextAsync(fullPath, cancellationToken),
            content => (fullPath, (string?)content),
            fullPath,
            logger: _logger,
            cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    private async Task<List<(string Path, string Content)>> LoadRulesFromDirectoryRecursiveAsync(string baseDirPath, string currentDirPath, CancellationToken cancellationToken) {
        var foundFiles = new List<(string Path, string Content)>();
        var pending = new Stack<string>();
        pending.Push(currentDirPath);
        while (pending.Count > 0) {
            var currentDir = pending.Pop();
            try {
                var mdFiles = _fs.GetFiles(currentDir, "*.md", SearchOption.TopDirectoryOnly);

                // 并行读取所有 md 文件
                var readTasks = new List<Task<(string Path, string? Content)?>>();
                foreach (var filePath in mdFiles) {
                    readTasks.Add(TryReadRuleFileAsync(filePath, cancellationToken));
                }
                var readResults = await Task.WhenAll(readTasks).ConfigureAwait(false);
                foreach (var result in readResults) {
                    if (result is not null && result.Value.Content != null && !string.IsNullOrWhiteSpace(result.Value.Content)) {
                        foundFiles.Add((result.Value.Path, result.Value.Content));
                        _logger?.LogInformation("已加载规则文件: {Path}", result.Value.Path);
                    }
                }

                // 按目录顺序压栈（逆序），保持与递归一致的先序遍历
                var subDirs = _fs.GetDirectories(currentDir, "*", SearchOption.TopDirectoryOnly);
                for (var i = subDirs.Length - 1; i >= 0; i--) {
                    pending.Push(subDirs[i]);
                }
            } catch (Exception ex) {
                _logger?.LogWarning(ex, "扫描规则目录失败: {Path}", currentDir);
            }
        }

        return foundFiles;
    }

    private async Task<(string Path, string? Content)?> TryReadRuleFileAsync(string filePath, CancellationToken cancellationToken) {
        if (!_fs.FileExists(filePath)) return null;
        return await DirtyReadRetry.ReadWithRetryAsync(
            () => _fs.ReadAllTextAsync(filePath, cancellationToken),
            content => (filePath, (string?)content),
            filePath,
            logger: _logger,
            cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 判断指定工作目录（或当前目录）是否存在项目规则文件
    /// </summary>
    public bool HasRulesFile(string? workingDirectory = null) {
        var basePath = workingDirectory ?? _fs.GetCurrentDirectory();
        var currentDirPath = _fs.GetFullPath(basePath);

        while (currentDirPath != null) {
            foreach (var relativePath in GetRulesFilePaths()) {
                var fullPath = Path.Combine(currentDirPath, relativePath);
                if (_fs.FileExists(fullPath)) {
                    return true;
                }
            }

            foreach (var rulesDir in GetRulesDirectoryPaths()) {
                var fullDirPath = Path.Combine(currentDirPath, rulesDir);
                if (_fs.DirectoryExists(fullDirPath) && _fs.GetFiles(fullDirPath, "*.md", SearchOption.AllDirectories).Length > 0) {
                    return true;
                }
            }

            currentDirPath = _fs.GetParentPath(currentDirPath);
        }

        var appDataRoot = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        foreach (var relativePath in UserRulesFilePaths) {
            var fullPath = Path.Combine(appDataRoot, relativePath);
            if (_fs.FileExists(fullPath)) {
                return true;
            }
        }

        foreach (var fullDirPath in GetUserRulesDirectoryPaths()) {
            if (_fs.DirectoryExists(fullDirPath) && _fs.GetFiles(fullDirPath, "*.md", SearchOption.AllDirectories).Length > 0) {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 尝试获取首个命中的规则文件完整路径
    /// </summary>
    /// <param name="workingDirectory">起始工作目录（默认当前目录）</param>
    /// <param name="filePath">命中的规则文件完整路径</param>
    /// <returns>找到返回 true；未找到返回 false</returns>
    public bool TryGetRulesFilePath(string? workingDirectory, out string? filePath) {
        var basePath = workingDirectory ?? _fs.GetCurrentDirectory();
        var currentDirPath = _fs.GetFullPath(basePath);

        while (currentDirPath != null) {
            foreach (var relativePath in GetRulesFilePaths()) {
                var fullPath = Path.Combine(currentDirPath, relativePath);
                if (_fs.FileExists(fullPath)) {
                    filePath = fullPath;
                    return true;
                }
            }

            foreach (var rulesDir in GetRulesDirectoryPaths()) {
                var fullDirPath = Path.Combine(currentDirPath, rulesDir);
                if (_fs.DirectoryExists(fullDirPath)) {
                    var mdFiles = _fs.GetFiles(fullDirPath, "*.md", SearchOption.AllDirectories);
                    if (mdFiles.Length > 0) {
                        filePath = mdFiles[0];
                        return true;
                    }
                }
            }

            currentDirPath = _fs.GetParentPath(currentDirPath);
        }

        var appDataRoot = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        foreach (var relativePath in UserRulesFilePaths) {
            var fullPath = Path.Combine(appDataRoot, relativePath);
            if (_fs.FileExists(fullPath)) {
                filePath = fullPath;
                return true;
            }
        }

        foreach (var fullDirPath in GetUserRulesDirectoryPaths()) {
            if (_fs.DirectoryExists(fullDirPath)) {
                var mdFiles = _fs.GetFiles(fullDirPath, "*.md", SearchOption.AllDirectories);
                if (mdFiles.Length > 0) {
                    filePath = mdFiles[0];
                    return true;
                }
            }
        }

        filePath = null;
        return false;
    }

}