


namespace Tools.Handlers;

/// <summary>
/// Git 工具处理器 — 提供 git status/add/commit/push/pull/log/diff/branch 等子命令
/// </summary>
[McpToolDispatch(ToolCategory.Git)]
public partial class GitToolHandlers {
    private readonly ILogger<GitToolHandlers>? _logger;
    private readonly IGitCommandRunner _gitRunner;
    private readonly IGitSecurityInterceptor? _securityInterceptor;
    private readonly ITelemetryService? _telemetryService;
    private readonly IFileSystem _fs;
    private string? _currentWorkingDirectory;

    /// <summary>
    /// IO 密集型 Git 操作的默认并行度 — CPU 逻辑核心数 × 2（IO 等待时重叠其他任务）。
    /// 用于 git clone --recursive --jobs 和 git submodule update --jobs。
    /// </summary>
    internal static readonly int ParallelJobs = Environment.ProcessorCount * 2;

    /// <summary>
    /// 构造 Git 工具处理器（无安全拦截器）
    /// </summary>
    /// <param name="fs">文件系统抽象</param>
    /// <param name="gitRunner">Git 命令执行器</param>
    /// <param name="logger">可选日志记录器</param>
    /// <param name="telemetryService">可选遥测服务</param>
    public GitToolHandlers(IFileSystem fs, IGitCommandRunner gitRunner, ILogger<GitToolHandlers>? logger = null, ITelemetryService? telemetryService = null) {
        _fs = fs ?? throw new ArgumentNullException(nameof(fs));
        _gitRunner = gitRunner ?? throw new ArgumentNullException(nameof(gitRunner));
        _logger = logger;
        _telemetryService = telemetryService;
    }

    /// <summary>
    /// 构造 Git 工具处理器 — 带安全拦截器，用于提交前密钥扫描
    /// </summary>
    /// <param name="fs">文件系统抽象</param>
    /// <param name="gitRunner">Git 命令执行器</param>
    /// <param name="securityInterceptor">Git 安全拦截器，提交前扫描密钥</param>
    /// <param name="logger">可选日志记录器</param>
    /// <param name="telemetryService">可选遥测服务</param>
    public GitToolHandlers(IFileSystem fs, IGitCommandRunner gitRunner, IGitSecurityInterceptor securityInterceptor, ILogger<GitToolHandlers>? logger = null, ITelemetryService? telemetryService = null) {
        _fs = fs ?? throw new ArgumentNullException(nameof(fs));
        _gitRunner = gitRunner ?? throw new ArgumentNullException(nameof(gitRunner));
        _securityInterceptor = securityInterceptor;
        _logger = logger;
        _telemetryService = telemetryService;
    }

    /// <summary>
    /// 设置当前工作目录 — 后续 Git 命令在此目录下执行
    /// </summary>
    /// <param name="directory">工作目录路径</param>
    public void SetWorkingDirectory(string directory) {
        _currentWorkingDirectory = directory;
    }

    /// <summary>查看 Git 仓库状态（git status --porcelain -b）</summary>
    [McpTool(GitToolNameEnumConstants.GitStatus, "Check Git repository status", "git", ConcurrencySafe = true)]
    public async Task<ToolResult> GitStatusAsync(
        [McpToolParameter("Working directory path (optional, defaults to current directory)", Required = false)] string? working_dir = null,
        CancellationToken cancellationToken = default) {
        try {
            var parts = new List<string> { GitSubCommand.Status.ToValue(), "--porcelain", "-b" };
            var result = await ExecuteGitCommandAsync(GitSubCommand.Status, string.Join(' ', parts), working_dir, cancellationToken).ConfigureAwait(false);

            if (!result.Success) {
                var diag = BuildGitStatusFailedDiagnostic(result.Error);
                return ToolResultBuilder.Error()
                    .WithText(diag.FormattedMessage)
                    .WithDiagnostic(diag)
                    .Build();
            }

            var response = new StringBuilder();
            response.AppendLine("Git status:");
            response.AppendLine();

            if (string.IsNullOrWhiteSpace(result.Output)) {
                response.AppendLine("Working tree clean, no changes");
            } else {
                response.AppendLine(result.Output);
            }

            return ToolResultBuilder.Success()
                .WithText(response.ToString())
                .Build();
        } catch (Exception ex) when (ex is not OperationCanceledException) {
            return ToolExceptionDiagnosticHelper.BuildErrorResult("git_status", ex, _logger, "working_dir", working_dir ?? "(default)");
        }
    }

    /// <summary>添加文件到暂存区（git add）</summary>
    [McpTool(GitToolNameEnumConstants.GitAdd, "Add files to staging area", "git")]
    public async Task<ToolResult> GitAddAsync(
        [McpToolParameter("File path (supports wildcards *, use . for all files)")] string path,
        [McpToolParameter("Working directory path (optional)", Required = false)] string? working_dir = null,
        CancellationToken cancellationToken = default) {
        try {
            if (string.IsNullOrWhiteSpace(path)) {
                var pathDiag = BuildPathEmptyDiagnostic();
                return ToolResultBuilder.Error()
                    .WithText(pathDiag.FormattedMessage)
                    .WithDiagnostic(pathDiag)
                    .Build();
            }

            var parts = new List<string> { GitSubCommand.Add.ToValue(), $"\"{path}\"" };
            var result = await ExecuteGitCommandAsync(GitSubCommand.Add, string.Join(' ', parts), working_dir, cancellationToken).ConfigureAwait(false);

            if (!result.Success) {
                var diag = BuildGitAddFailedDiagnostic(result.Error);
                return ToolResultBuilder.Error()
                    .WithText(diag.FormattedMessage)
                    .WithDiagnostic(diag)
                    .Build();
            }

            var securityResult = await ScanBeforeCommitAsync(working_dir, cancellationToken).ConfigureAwait(false);
            if (securityResult != null)
                return securityResult;

            return ToolResultBuilder.Success()
                .WithText($"Added: {path}")
                .Build();
        } catch (Exception ex) when (ex is not OperationCanceledException) {
            return ToolExceptionDiagnosticHelper.BuildErrorResult("git_add", ex, _logger, "path", path ?? "(null)");
        }
    }

    /// <summary>提交暂存区变更（git commit -m）</summary>
    [McpTool(GitToolNameEnumConstants.GitCommit, "Commit staged changes", "git")]
    public async Task<ToolResult> GitCommitAsync(
        [McpToolParameter("Commit message")] string message,
        [McpToolParameter("Working directory path (optional)", Required = false)] string? working_dir = null,
        [McpToolParameter("Allow empty commit", Required = false)] bool? allow_empty = false,
        CancellationToken cancellationToken = default) {
        try {
            if (string.IsNullOrWhiteSpace(message)) {
                var msgDiag = BuildMessageEmptyDiagnostic();
                return ToolResultBuilder.Error()
                    .WithText(msgDiag.FormattedMessage)
                    .WithDiagnostic(msgDiag)
                    .Build();
            }

            var securityResult = await ScanBeforeCommitAsync(working_dir, cancellationToken).ConfigureAwait(false);
            if (securityResult != null)
                return securityResult;

            var arguments = new List<string> { GitSubCommand.Commit.ToValue(), "-m", message };
            if (allow_empty == true) {
                arguments.Add("--allow-empty");
            }

            var result = await ExecuteGitArgvAsync(GitSubCommand.Commit, arguments, working_dir, cancellationToken).ConfigureAwait(false);

            if (!result.Success) {
                var diag = BuildGitCommitFailedDiagnostic(result.Error);
                return ToolResultBuilder.Error()
                    .WithText(diag.FormattedMessage)
                    .WithDiagnostic(diag)
                    .Build();
            }

            return ToolResultBuilder.Success()
                .WithText($"Commit successful:\n{result.Output}")
                .Build();
        } catch (Exception ex) when (ex is not OperationCanceledException) {
            return ToolExceptionDiagnosticHelper.BuildErrorResult("git_commit", ex, _logger, "working_dir", working_dir ?? "(default)");
        }
    }

    /// <summary>推送到远程仓库（git push）</summary>
    [McpTool(GitToolNameEnumConstants.GitPush, "Push to remote repository", "git")]
    public async Task<ToolResult> GitPushAsync(
        [McpToolParameter("Remote name (optional, defaults to origin)", Required = false)] string? remote = "origin",
        [McpToolParameter("Branch name (optional, defaults to current branch)", Required = false)] string? branch = null,
        [McpToolParameter("Working directory path (optional)", Required = false)] string? working_dir = null,
        [McpToolParameter("Force push", Required = false)] bool? force = false,
        CancellationToken cancellationToken = default) {
        try {
            var parts = new List<string> { GitSubCommand.Push.ToValue(), remote ?? "origin" };
            if (!string.IsNullOrEmpty(branch)) {
                parts.Add(branch);
            }
            if (force == true) {
                parts.Add("--force");
            }

            var result = await ExecuteGitCommandAsync(GitSubCommand.Push, string.Join(' ', parts), working_dir, cancellationToken).ConfigureAwait(false);

            if (!result.Success) {
                var diag = BuildGitPushFailedDiagnostic(result.Error);
                return ToolResultBuilder.Error()
                    .WithText(diag.FormattedMessage)
                    .WithDiagnostic(diag)
                    .Build();
            }

            return ToolResultBuilder.Success()
                .WithText($"Push successful:\n{result.Output}")
                .Build();
        } catch (Exception ex) when (ex is not OperationCanceledException) {
            return ToolExceptionDiagnosticHelper.BuildErrorResult("git_push", ex, _logger, "remote", remote ?? "origin");
        }
    }

    /// <summary>从远程仓库拉取（git pull）</summary>
    [McpTool(GitToolNameEnumConstants.GitPull, "Pull from remote repository", "git")]
    public async Task<ToolResult> GitPullAsync(
        [McpToolParameter("Remote name (optional, defaults to origin)", Required = false)] string? remote = "origin",
        [McpToolParameter("Branch name (optional, defaults to current branch)", Required = false)] string? branch = null,
        [McpToolParameter("Working directory path (optional)", Required = false)] string? working_dir = null,
        CancellationToken cancellationToken = default) {
        try {
            var parts = new List<string> { GitSubCommand.Pull.ToValue(), remote ?? "origin" };
            if (!string.IsNullOrEmpty(branch)) {
                parts.Add(branch);
            }
            var args = string.Join(' ', parts);

            var result = await ExecuteGitCommandAsync(GitSubCommand.Pull, args, working_dir, cancellationToken).ConfigureAwait(false);

            if (!result.Success) {
                var diag = BuildGitPullFailedDiagnostic(result.Error);
                return ToolResultBuilder.Error()
                    .WithText(diag.FormattedMessage)
                    .WithDiagnostic(diag)
                    .Build();
            }

            return ToolResultBuilder.Success()
                .WithText($"Pull successful:\n{result.Output}")
                .Build();
        } catch (Exception ex) when (ex is not OperationCanceledException) {
            return ToolExceptionDiagnosticHelper.BuildErrorResult("git_pull", ex, _logger, "remote", remote ?? "origin");
        }
    }

    /// <summary>查看提交历史（git log）</summary>
    [McpTool(GitToolNameEnumConstants.GitLog, "View commit history", "git", ConcurrencySafe = true)]
    public async Task<ToolResult> GitLogAsync(
        [McpToolParameter("Number of entries (optional, defaults to 10)", Required = false)] int? count = 10,
        [McpToolParameter("Working directory path (optional)", Required = false)] string? working_dir = null,
        [McpToolParameter("Format: oneline/short/full (optional)", Required = false)] string? format = "oneline",
        CancellationToken cancellationToken = default) {
        try {
            var validationError = ValidationHelper.ValidateRange(count, 1, 1000, "count");
            if (validationError != null) {
                var validationDiag = BuildGitLogValidationDiagnostic(validationError);
                return ToolResultBuilder.Error()
                    .WithText(validationDiag.FormattedMessage)
                    .WithDiagnostic(validationDiag)
                    .Build();
            }

            var formatArg = format?.ToLowerInvariant() switch {
                "oneline" => "--oneline",
                "short" => "--pretty=format:%h - %s (%ar) <%an>",
                "full" => "--pretty=format:%H%nAuthor: %an <%ae>%nDate: %ad%n%n%s%n%b",
                _ => "--oneline"
            };

            var parts = new List<string> { GitSubCommand.Log.ToValue(), formatArg, "-n", $"{count ?? 10}" };
            var result = await ExecuteGitCommandAsync(GitSubCommand.Log, string.Join(' ', parts), working_dir, cancellationToken).ConfigureAwait(false);

            if (!result.Success) {
                var diag = BuildGitLogFailedDiagnostic(result.Error);
                return ToolResultBuilder.Error()
                    .WithText(diag.FormattedMessage)
                    .WithDiagnostic(diag)
                    .Build();
            }

            var response = new StringBuilder();
            response.AppendLine("Commit history:");
            response.AppendLine();
            response.AppendLine(result.Output);

            return ToolResultBuilder.Success()
                .WithText(response.ToString())
                .Build();
        } catch (Exception ex) when (ex is not OperationCanceledException) {
            return ToolExceptionDiagnosticHelper.BuildErrorResult("git_log", ex, _logger, "working_dir", working_dir ?? "(default)");
        }
    }

    /// <summary>查看文件差异（git diff）</summary>
    [McpTool(GitToolNameEnumConstants.GitDiff, "View file differences", "git", ConcurrencySafe = true)]
    public async Task<ToolResult> GitDiffAsync(
        [McpToolParameter("File path (optional, defaults to all files)", Required = false)] string? path = null,
        [McpToolParameter("Working directory path (optional)", Required = false)] string? working_dir = null,
        [McpToolParameter("Compare mode: staged/cached/worktree (optional)", Required = false)] string? mode = "worktree",
        CancellationToken cancellationToken = default) {
        try {
            var parts = new List<string> { GitSubCommand.Diff.ToValue() };
            if (mode?.ToLowerInvariant() is "staged" or "cached") {
                parts.Add("--cached");
            }
            if (!string.IsNullOrEmpty(path)) {
                parts.Add($"\"{path}\"");
            }

            var result = await ExecuteGitCommandAsync(GitSubCommand.Diff, string.Join(' ', parts), working_dir, cancellationToken).ConfigureAwait(false);

            if (!result.Success) {
                var diag = BuildGitDiffFailedDiagnostic(result.Error);
                return ToolResultBuilder.Error()
                    .WithText(diag.FormattedMessage)
                    .WithDiagnostic(diag)
                    .Build();
            }

            if (string.IsNullOrWhiteSpace(result.Output)) {
                var diffMsg = $"No differences\n[诊断] mode: {mode}, path: {path ?? "(all files)"}";
                return ToolResultBuilder.Success()
                    .WithText(diffMsg)
                    .WithDiagnostic(ToolDiagnostic.Create("NoDifferences", diffMsg,
                        [new DiagnosticDetail("mode", mode ?? "worktree"), new DiagnosticDetail("path", path ?? "(all files)")],
                        ["工作区与比较基准无差异，可能已经是最新状态。"]))
                    .Build();
            }

            return ToolResultBuilder.Success()
                .WithText(result.Output)
                .Build();
        } catch (Exception ex) when (ex is not OperationCanceledException) {
            return ToolExceptionDiagnosticHelper.BuildErrorResult("git_diff", ex, _logger, "working_dir", working_dir ?? "(default)");
        }
    }

    /// <summary>创建或切换分支（git branch/checkout）</summary>
    [McpTool(GitToolNameEnumConstants.GitBranch, "Create or switch branch", "git")]
    public async Task<ToolResult> GitBranchAsync(
        [McpToolParameter("Branch name")] string branch_name,
        [McpToolParameter("Operation: create/switch/delete (optional, defaults to switch)", Required = false)] string? operation = "switch",
        [McpToolParameter("Working directory path (optional)", Required = false)] string? working_dir = null,
        [McpToolParameter("Base branch (optional, for create)", Required = false)] string? base_branch = null,
        CancellationToken cancellationToken = default) {
        try {
            if (string.IsNullOrWhiteSpace(branch_name)) {
                var nameDiag = BuildBranchNameEmptyDiagnostic();
                return ToolResultBuilder.Error()
                    .WithText(nameDiag.FormattedMessage)
                    .WithDiagnostic(nameDiag)
                    .Build();
            }

            var opStr = operation?.ToLowerInvariant() ?? GitBranchOperationEnumConstants.Switch;
            var op = GitBranchOperationExtensions.FromValue(opStr) ?? GitBranchOperation.Switch;

            string args;
            switch (op) {
                case GitBranchOperation.Create: {
                    var parts = new List<string> { GitSubCommand.Branch.ToValue(), $"\"{branch_name}\"" };
                    if (!string.IsNullOrEmpty(base_branch)) {
                        parts.Add($"\"{base_branch}\"");
                    }
                    args = string.Join(' ', parts);
                    break;
                }
                case GitBranchOperation.Switch:
                args = $"{GitSubCommand.Switch.ToValue()} \"{branch_name}\"";
                break;
                case GitBranchOperation.Delete:
                args = $"{GitSubCommand.Branch.ToValue()} -d \"{branch_name}\"";
                break;
                default: {
                    var opDiag = BuildUnsupportedBranchOperationDiagnostic(operation);
                    return ToolResultBuilder.Error()
                        .WithText(opDiag.FormattedMessage)
                        .WithDiagnostic(opDiag)
                        .Build();
                }
            }

            var result = await ExecuteGitCommandAsync(op == GitBranchOperation.Switch ? GitSubCommand.Switch : GitSubCommand.Branch, args, working_dir, cancellationToken).ConfigureAwait(false);

            if (!result.Success) {
                var diag = BuildGitBranchFailedDiagnostic(op.ToValue(), result.Error);
                return ToolResultBuilder.Error()
                    .WithText(diag.FormattedMessage)
                    .WithDiagnostic(diag)
                    .Build();
            }

            return ToolResultBuilder.Success()
                .WithText($"Branch '{op.ToValue()}' successful: {branch_name}")
                .Build();
        } catch (Exception ex) when (ex is not OperationCanceledException) {
            return ToolExceptionDiagnosticHelper.BuildErrorResult("git_branch", ex, _logger, "branch_name", branch_name ?? "(null)");
        }
    }

    /// <summary>克隆远程仓库（git clone）— recursive=true 时并行拉取子模块（--recursive --jobs=CPU×2）</summary>
    [McpTool(GitToolNameEnumConstants.GitClone, "Clone remote repository", "git")]
    public async Task<ToolResult> GitCloneAsync(
        [McpToolParameter("Repository URL")] string url,
        [McpToolParameter("Local directory name (optional)", Required = false)] string? directory = null,
        [McpToolParameter("Parent directory path (optional, defaults to current directory)", Required = false)] string? parent_dir = null,
        [McpToolParameter("Branch (optional)", Required = false)] string? branch = null,
        [McpToolParameter("Recursively clone submodules in parallel (optional, defaults to false)", Required = false)] bool recursive = false,
        CancellationToken cancellationToken = default) {
        try {
            if (string.IsNullOrWhiteSpace(url)) {
                var urlDiag = BuildUrlEmptyDiagnostic();
                return ToolResultBuilder.Error()
                    .WithText(urlDiag.FormattedMessage)
                    .WithDiagnostic(urlDiag)
                    .Build();
            }

            var parts = new List<string> { GitSubCommand.Clone.ToValue(), $"\"{url}\"" };
            if (!string.IsNullOrEmpty(directory)) {
                parts.Add($"\"{directory}\"");
            }
            if (!string.IsNullOrEmpty(branch)) {
                parts.Add($"-b \"{branch}\"");
            }
            if (recursive) {
                parts.Add($"--recursive --jobs={ParallelJobs}");
            }
            var args = string.Join(' ', parts);

            var result = await ExecuteGitCommandAsync(GitSubCommand.Clone, args, parent_dir, cancellationToken).ConfigureAwait(false);

            if (!result.Success) {
                var diag = BuildGitCloneFailedDiagnostic(result.Error);
                return ToolResultBuilder.Error()
                    .WithText(diag.FormattedMessage)
                    .WithDiagnostic(diag)
                    .Build();
            }

            return ToolResultBuilder.Success()
                .WithText($"Clone successful:\n{result.Output}")
                .Build();
        } catch (Exception ex) when (ex is not OperationCanceledException) {
            return ToolExceptionDiagnosticHelper.BuildErrorResult("git_clone", ex, _logger, "url", url ?? "(null)");
        }
    }

    /// <summary>并行初始化/更新子模块 — adaptive=true 时自动探测延迟,高延迟走 tarball API 并行下载</summary>
    [McpTool(GitToolNameEnumConstants.GitSubmoduleUpdate, "Init and update submodules in parallel", "git")]
    public async Task<ToolResult> GitSubmoduleUpdateAsync(
        [McpToolParameter("Working directory path (optional, defaults to current directory)", Required = false)] string? working_dir = null,
        [McpToolParameter("Shallow clone depth (optional, defaults to 1 for latest commit only)", Required = false)] int? depth = 1,
        [McpToolParameter("Parallel job count (optional, defaults to CPU×2)", Required = false)] int? jobs = null,
        [McpToolParameter("Adaptive: auto-detect latency, use tarball API for high-latency (optional, defaults to false)", Required = false)] bool adaptive = false,
        CancellationToken cancellationToken = default) {
        try {
            var effectiveJobs = jobs is > 0 ? jobs.Value : ParallelJobs;

            if (adaptive) {
                return await UpdateAdaptiveAsync(working_dir, effectiveJobs, cancellationToken).ConfigureAwait(false);
            }

            var parts = new List<string> {
                GitSubCommand.Submodule.ToValue(),
                "update",
                "--init",
                $"--jobs={effectiveJobs}",
            };
            if (depth is > 0) {
                parts.Add($"--depth={depth.Value}");
            }
            var args = string.Join(' ', parts);

            var result = await ExecuteGitCommandAsync(GitSubCommand.Submodule, args, working_dir, cancellationToken).ConfigureAwait(false);

            if (!result.Success) {
                var diag = BuildGitSubmoduleUpdateFailedDiagnostic(result.Error);
                return ToolResultBuilder.Error()
                    .WithText(diag.FormattedMessage)
                    .WithDiagnostic(diag)
                    .Build();
            }

            return ToolResultBuilder.Success()
                .WithText($"Submodule update successful (jobs={effectiveJobs}):\n{result.Output}")
                .Build();
        } catch (Exception ex) when (ex is not OperationCanceledException) {
            return ToolExceptionDiagnosticHelper.BuildErrorResult("git_submodule_update", ex, _logger, "working_dir", working_dir ?? "(null)");
        }
    }

    /// <summary>
    /// 自适应子模块更新 — 探测延迟,自动选择 git --jobs 或 tarball API 方案。
    /// </summary>
    private async Task<ToolResult> UpdateAdaptiveAsync(string? workingDir, int jobs, CancellationToken ct) {
        var cwd = !string.IsNullOrWhiteSpace(workingDir) ? workingDir : (_currentWorkingDirectory ?? _fs.GetCurrentDirectory());
        using var http = new HttpClient { BaseAddress = new Uri("https://api.github.com/") };
        var token = Environment.GetEnvironmentVariable(JccEnvVar.GithubToken.ToValue()) ?? Environment.GetEnvironmentVariable("GITHUB_TOKEN") ?? string.Empty;
        var downloader = new SubmoduleParallelDownloader(http, token, _fs, _gitRunner, logger: null);
        var result = await downloader.UpdateAsync(cwd, jobs, ct).ConfigureAwait(false);

        if (result.Success) {
            return ToolResultBuilder.Success()
                .WithText($"Submodule update ({result.Strategy}): {result.Message}")
                .Build();
        }
        return ToolResultBuilder.Error()
            .WithText($"Submodule update failed ({result.Strategy}): {result.Message}")
            .Build();
    }

    private void RecordGitMetrics(string command, bool isSuccess)
        => ToolTelemetryHelper.RecordToolCount(_telemetryService, "git.operation.count", command, isSuccess);

    private async Task<ToolResult?> ScanBeforeCommitAsync(string? workingDir, CancellationToken ct) {
        if (_securityInterceptor == null)
            return null;

        var cwd = !string.IsNullOrWhiteSpace(workingDir) ? workingDir : (_currentWorkingDirectory ?? _fs.GetCurrentDirectory());
        var scanResult = await _securityInterceptor.ScanBeforeCommitAsync(cwd, ct).ConfigureAwait(false);

        if (!scanResult.IsBlocked)
            return null;

        var scanDiag = BuildSecurityScanBlockedDiagnostic(scanResult.FormatReport());
        return ToolResultBuilder.Error()
            .WithText(scanDiag.FormattedMessage)
            .WithDiagnostic(scanDiag)
            .Build();
    }

    private async Task<GitCommandResult> ExecuteGitCommandAsync(GitSubCommand subCommand, string arguments, string? workingDirectory, CancellationToken cancellationToken) {
        var cwd = !string.IsNullOrWhiteSpace(workingDirectory) ? workingDirectory : (_currentWorkingDirectory ?? _fs.GetCurrentDirectory());

        var result = await _gitRunner.ExecuteAsync(arguments, DirectoryPath.From(cwd), cancellationToken).ConfigureAwait(false);
        RecordGitMetrics(subCommand.ToValue(), result.Success);

        if (!result.Success) {
            _logger?.LogError("执行 Git 命令失败: git {Arguments}, Error: {Error}", arguments, result.Error);
        }

        return new GitCommandResult {
            Success = result.Success,
            Output = result.Output.Trim(),
            Error = result.Error.Trim(),
            ExitCode = result.ExitCode
        };
    }

    private async Task<GitCommandResult> ExecuteGitArgvAsync(GitSubCommand subCommand, IReadOnlyList<string> arguments, string? workingDirectory, CancellationToken cancellationToken) {
        var cwd = !string.IsNullOrWhiteSpace(workingDirectory) ? workingDirectory : (_currentWorkingDirectory ?? _fs.GetCurrentDirectory());
        var display = string.Join(' ', arguments);

        var result = await _gitRunner.ExecuteArgvAsync(arguments, DirectoryPath.From(cwd), cancellationToken).ConfigureAwait(false);
        RecordGitMetrics(subCommand.ToValue(), result.Success);

        if (!result.Success) {
            _logger?.LogError("执行 Git 命令失败: git {Arguments}, Error: {Error}", display, result.Error);
        }

        return new GitCommandResult {
            Success = result.Success,
            Output = result.Output.Trim(),
            Error = result.Error.Trim(),
            ExitCode = result.ExitCode
        };
    }

    #region Diagnostic Builders
    #endregion
}
