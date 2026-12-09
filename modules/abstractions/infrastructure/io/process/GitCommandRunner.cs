namespace IO.ProcessService;

/// <summary>
/// Git 命令统一执行器 — 委托给 IProcessService，消除各处重复代码
/// </summary>
public sealed partial class GitCommandRunner : ServiceEntity, IGitCommandRunner {

    /// <summary>
    /// 构造 Git 命令执行器
    /// </summary>
    /// <param name="processService">进程服务抽象</param>
    /// <param name="logger">可选日志记录器</param>
    public GitCommandRunner(IProcessService processService, ILogger<GitCommandRunner>? logger = null) {
        _processService = processService;
        _logger = logger;
    }
    private readonly IProcessService _processService;
    private readonly ILogger<GitCommandRunner>? _logger;

    /// <summary>
    /// 执行 git 命令并返回结果
    /// </summary>
    /// <param name="arguments">git 命令参数</param>
    /// <param name="workingDirectory">可选工作目录</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>git 命令执行结果</returns>
    public async Task<GitCommandResult> ExecuteAsync(
        string arguments,
        string? workingDirectory = null,
        CancellationToken ct = default) {
        try {
            _logger?.LogDebug("ExecuteAsync start: git {Arguments}, cwd={WorkingDir}, ct.CanCancel={CanCancel}", arguments, workingDirectory, ct.CanBeCanceled);
            var options = new ProcessOptions {
                FileName = "git",
                Arguments = arguments,
                WorkingDirectory = workingDirectory,
                EnvironmentVariables = CreateGitEnvironment(),
                // 一次性 git 命令禁止继承父 stdin：bridge/TUI 模式下父 stdin 是永不 EOF 的输入管道，
                // git 拿到可读 stdin 句柄后会阻塞等数据（实测首个子进程卡 31~60s，直到父进程收到下一条用户输入），
                // 空字符串 = RedirectStandardInput + 立即关闭 → 子进程 stdin 得到 EOF。见 FIX005。
                StandardInput = string.Empty,
                TimeoutMs = arguments.StartsWith("clone", StringComparison.OrdinalIgnoreCase) ? 600_000 : 300_000
            };

            var result = await _processService.ExecuteAsync(options, ct).ConfigureAwait(false);

            _logger?.LogDebug("ExecuteAsync end: git {Arguments}, exitCode={ExitCode}, stdoutLen={StdoutLen}, time={TimeMs}ms", arguments, result.ExitCode, result.StandardOutput.Length, result.ExecutionTime.TotalMilliseconds);

            return new GitCommandResult {
                Success = result.Success,
                Output = result.StandardOutput,
                Error = result.StandardError,
                ExitCode = result.ExitCode,
                ExecutionTime = result.ExecutionTime
            };
        } catch (OperationCanceledException ex) {
            _logger?.LogDebug("ExecuteAsync CANCELED: git {Arguments}, {ExceptionType}", arguments, ex.GetType().Name);
            throw;
        } catch (Exception ex) {
            _logger?.LogError(ex, "执行 Git 命令失败: git {Arguments}", arguments);
            return new GitCommandResult {
                Success = false,
                Error = ex.Message,
                ExitCode = -1
            };
        }
    }

    /// <summary>
    /// 检测两个分支合并是否会产生冲突
    /// </summary>
    /// <param name="branch1">第一个分支名</param>
    /// <param name="branch2">第二个分支名</param>
    /// <param name="workingDirectory">可选工作目录</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>合并冲突检测结果</returns>
    public async Task<MergeConflictResult> DetectMergeConflictAsync(
        string branch1,
        string branch2,
        string? workingDirectory = null,
        CancellationToken ct = default) {
        var result = await ExecuteAsync($"merge-tree --write-tree --name-only {branch1} {branch2}", workingDirectory, ct).ConfigureAwait(false);

        if (result.ExitCode == 0) {
            return new MergeConflictResult { HasConflict = false, MergedTreeOid = result.Output.Trim() };
        }

        if (result.ExitCode == 1) {
            var lines = result.Output.Split('\n');
            var treeOid = lines.Length > 0 ? lines[0].Trim() : string.Empty;
            var conflictFiles = new List<string>();
            for (var i = 1; i < lines.Length; i++) {
                var line = lines[i].Trim();
                if (line.Length == 0) break;
                conflictFiles.Add(line);
            }
            return new MergeConflictResult { HasConflict = true, MergedTreeOid = treeOid, ConflictFiles = conflictFiles };
        }

        return new MergeConflictResult { HasConflict = false, Error = result.Error };
    }

    /// <summary>
    /// 检测工作区中残留的过期冲突标记(&lt;&lt;&lt;&lt;&lt;&lt;&lt; / ======= / &gt;&gt;&gt;&gt;&gt;&gt;&gt;)
    /// </summary>
    /// <param name="workingDirectory">可选工作目录</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>过期冲突标记检测结果</returns>
    public async Task<StaleConflictMarkerResult> DetectStaleConflictMarkersAsync(
        string? workingDirectory = null,
        CancellationToken ct = default) {
        var options = new ProcessOptions {
            FileName = "git",
            ArgumentList = ["grep", "-l", "-E", "^<<<<<<< |^=======$|^>>>>>>> "],
            WorkingDirectory = workingDirectory,
            SkipArgumentValidation = true,
            EnvironmentVariables = CreateGitEnvironment(),
            StandardInput = string.Empty
        };

        var result = await _processService.ExecuteAsync(options, ct).ConfigureAwait(false);

        if (result.ExitCode == 0) {
            var files = result.StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries)
                .Select(static f => f.Trim())
                .Where(static f => f.Length > 0)
                .ToList();
            return new StaleConflictMarkerResult { HasStaleMarkers = true, Files = files };
        }

        if (result.ExitCode == 1) {
            return new StaleConflictMarkerResult { HasStaleMarkers = false };
        }

        return new StaleConflictMarkerResult { HasStaleMarkers = false, Error = result.StandardError };
    }

    /// <summary>
    /// 创建 Git 命令专用环境变量 — 避免交互式提示卡死
    /// </summary>
    private static Dictionary<string, string> CreateGitEnvironment() => new() {
        ["GIT_TERMINAL_PROMPT"] = "0",
        ["GIT_ASKPASS"] = "",
        ["GIT_PAGER"] = "cat",
        ["PAGER"] = "cat",
        ["GIT_EDITOR"] = "true",
        ["EDITOR"] = "true",
        ["VISUAL"] = "true"
    };
}