namespace JoinCode.ChatCommands;

/// <summary>
/// /diff 命令 - 交互式 diff 浏览器 — 对齐 TS DiffDialog
/// </summary>
[ChatCommand(Name = ChatCommandNameEnumConstants.Diff, Description = "查看未提交变更与逐轮差异", Usage = "/diff [files|cached]", Category = ChatCommandCategory.Code, ArgumentHint = "[files|cached]", ExposeToMcp = true, IsAvailableWithoutLogin = true)]
[ChatCommandArg("scope", Type = "string", Description = "差异范围", Enum = [DiffModeEnumConstants.Files, DiffModeEnumConstants.Cached])]
public sealed class DiffCommand : ChatCommandBase {
    /// <summary>
    /// 异步执行 /diff 命令，浏览未提交变更或按轮次差异
    /// </summary>
    /// <param name="context">命令执行上下文</param>
    /// <returns>命令执行结果</returns>
    public override async Task<ChatCommandResult> ExecuteAsync(ChatCommandContext context) {
        Diag.WriteLifecycle("[DIAG-DIFF] ExecuteAsync entry");
        try {
            if (!TryResolveSubCommand(context, out var subCommand)) {
                return ChatCommandResult.Continue();
            }
            var gitRunner = ChatCommandBase.GetService<IGitCommandRunner>(context);
            if (gitRunner is null) {
                TerminalHelper.WriteLine("Git 命令执行器未注册，无法执行 /diff");
                Diag.WriteLifecycle("[DIAG-DIFF] gitRunner is null, returning early");
                return ChatCommandResult.Continue();
            }
            Diag.WriteLifecycle($"[DIAG-DIFF] subCommand={subCommand}");

            if (!await IsInsideGitRepoAsync(gitRunner, context).ConfigureAwait(false)) {
                return ChatCommandResult.Continue();
            }

            await DispatchSubCommandAsync(subCommand, gitRunner, context).ConfigureAwait(false);
        } catch (OperationCanceledException) {
            Diag.WriteLifecycle("[DIAG-DIFF] OperationCanceledException caught");
        } catch (Exception ex) {
            Diag.WriteLifecycle($"[DIAG-DIFF] UNEXPECTED Exception: {ex.GetType().Name}: {ex.Message}");
            throw;
        }

        Diag.WriteLifecycle("[DIAG-DIFF] ExecuteAsync returning Continue");
        return ChatCommandResult.Continue();
    }

    private bool TryResolveSubCommand(ChatCommandContext context, out string subCommand) {
        var splitArgs = string.IsNullOrWhiteSpace(context.Arguments)
            ? Array.Empty<string>()
            : ChatCommandBase.GetSplitArgs(context);
        if (splitArgs.Length == 1 && ChatCommandBase.IsHelpFlag(splitArgs[0])) {
            subCommand = string.Empty;
            TerminalHelper.WriteLine($"用法: {Usage}");
            TerminalHelper.WriteLine("  files  — 列出未提交变更文件");
            TerminalHelper.WriteLine("  cached — 查看已暂存差异");
            TerminalHelper.WriteLine("  省略   — 打开交互式差异浏览");
            return false;
        }
        subCommand = splitArgs.Length > 0 ? ChatCommandBase.Unquote(splitArgs[0]).ToLowerInvariant() : "default";
        if (splitArgs.Length > 1) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}未知参数: {string.Join(' ', splitArgs[1..])}。用法: {Usage}{AnsiStyleEnumConstants.Reset}");
            return false;
        }

        // 拼错的范围不能静默落到交互式全量差异：用户以为只看 cached，实际看到全部工作区
        if (subCommand is not (DiffModeEnumConstants.Files or DiffModeEnumConstants.Cached or DiffModeEnumConstants.Staged or "default")) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}未知差异范围: {subCommand}。用法: {Usage}{AnsiStyleEnumConstants.Reset}");
            return false;
        }

        return true;
    }

    private static async Task<bool> IsInsideGitRepoAsync(IGitCommandRunner gitRunner, ChatCommandContext context) {
        // 非 Git 目录里 `git status --porcelain` 失败后会被当成「没有变更」，
        // /diff 报「工作区干净」是假象；先明确仓库边界，再决定要不要读差异。
        var repoProbe = await gitRunner.ExecuteAsync(
            "rev-parse --is-inside-work-tree",
            DirectoryPath.From(context.GetCommandServices().FileSystem.GetCurrentDirectory()),
            context.CancellationToken).ConfigureAwait(false);
        if (!repoProbe.Success || !string.Equals(repoProbe.Output.Trim(), "true", StringComparison.OrdinalIgnoreCase)) {
            TerminalHelper.WriteLine($"{TerminalColors.Warning}当前目录不是 Git 仓库或工作区，无法查看差异。请先运行 git init，或切换到仓库目录后重试。{AnsiStyleEnumConstants.Reset}");
            return false;
        }

        return true;
    }

    private static async Task DispatchSubCommandAsync(string subCommand, IGitCommandRunner gitRunner, ChatCommandContext context) {
        switch (subCommand) {
            case DiffModeEnumConstants.Files:
            Diag.WriteLifecycle("[DIAG-DIFF] ShowChangedFilesAsync start");
            await ShowChangedFilesAsync(context.CancellationToken, context.GetCommandServices().FileSystem, gitRunner).ConfigureAwait(false);
            Diag.WriteLifecycle("[DIAG-DIFF] ShowChangedFilesAsync end");
            break;
            case DiffModeEnumConstants.Cached:
            case DiffModeEnumConstants.Staged:
            Diag.WriteLifecycle("[DIAG-DIFF] ShowStagedDiffAsync start");
            await ShowStagedDiffAsync(context.CancellationToken, context.GetCommandServices().FileSystem, gitRunner).ConfigureAwait(false);
            Diag.WriteLifecycle("[DIAG-DIFF] ShowStagedDiffAsync end");
            break;
            default:
            Diag.WriteLifecycle("[DIAG-DIFF] ShowInteractiveDiffAsync start");
            await ShowInteractiveDiffAsync(
                context.GetCommandServices().TurnDiffProvider,
                context.CancellationToken,
                context.GetCommandServices().FileSystem,
                gitRunner,
                context.GetCommandServices().WorkspaceService).ConfigureAwait(false);
            Diag.WriteLifecycle("[DIAG-DIFF] ShowInteractiveDiffAsync end");
            break;
        }
    }

    /// <summary>
    /// 交互式 diff 浏览器 — 对齐 TS DiffDialog 主流程
    /// </summary>
    private static async Task ShowInteractiveDiffAsync(ITurnDiffProvider? turnDiffProvider, CancellationToken cancellationToken, IFileSystem fs, IGitCommandRunner gitRunner, IWorkspaceService? workspaceService = null) {
        var gitDiffService = new GitDiffService(fs, gitRunner);
        var dialogRenderer = new DiffDialogRenderer { ShowRepositoryLabel = JccFeatureFlags.DiffMultiRepoLabelEnabled };
        var fileListRenderer = new DiffFileListRenderer();
        var turnDiffService = turnDiffProvider as TurnDiffService;
        var diffData = await gitDiffService.FetchDiffDataAsync(cancellationToken).ConfigureAwait(false);
        if (Core.Utils.TestEnvironmentDetector.IsNonInteractive) {
            ShowNonInteractiveDiff(dialogRenderer, diffData);
            return;
        }
        var (sources, turnDiffLookup) = DiffSourceAssembly.BuildBaseSources(turnDiffService);
        var repoDiffByRoot = new Dictionary<string, DiffData>(StringComparer.OrdinalIgnoreCase);
        if (JccFeatureFlags.DiffMultiRepoEnabled) {
            var currentDirectory = await ResolveCurrentRepoRootAsync(gitRunner, fs, cancellationToken).ConfigureAwait(false);
            var candidates = workspaceService?.GetAdditionalDirectories() ?? [];
            var repoSources = await DiffRepoSourceBuilder.BuildAsync(gitRunner, fs, currentDirectory, candidates, cancellationToken).ConfigureAwait(false);
            sources.InsertRange(1, repoSources);
        }
        var state = new DiffDialogState {
            DiffData = diffData, ViewMode = DiffViewMode.List, SelectedIndex = 0, SourceIndex = 0,
            Sources = sources, ScrollOffset = 0
        };
        var escCount = 0;
        while (!cancellationToken.IsCancellationRequested) {
            state = await EnsureRepoDiffDataAsync(state, repoDiffByRoot, gitDiffService, cancellationToken).ConfigureAwait(false);
            state = ResolveCurrentSourceDiff(state, turnDiffService, turnDiffLookup, diffData, repoDiffByRoot);
            TerminalHelper.WriteRaw($"{AnsiControlEnumConstants.ClearScreen}{AnsiControlEnumConstants.CursorHome}");
            TerminalHelper.WriteRaw(dialogRenderer.Render(state));
            var key = TerminalHelper.ReadKey(true);
            var (nextState, nextEsc, shouldExit) = HandleDiffKey(key.Key, state, fileListRenderer, escCount);
            if (shouldExit) return;
            state = nextState;
            escCount = nextEsc;
        }
    }

    private static void ShowNonInteractiveDiff(DiffDialogRenderer dialogRenderer, DiffData diffData) {
        var output = dialogRenderer.Render(new DiffDialogState {
            DiffData = diffData, ViewMode = DiffViewMode.List, SelectedIndex = 0, SourceIndex = 0,
            Sources = [new DiffSource.Current()], ScrollOffset = 0
        });
        TerminalHelper.WriteLine(output);
    }

    private static async Task<DirectoryPath> ResolveCurrentRepoRootAsync(IGitCommandRunner gitRunner, IFileSystem fs, CancellationToken cancellationToken) {
        try {
            var probe = await gitRunner.ExecuteAsync(
                "rev-parse --show-toplevel", DirectoryPath.From(fs.GetCurrentDirectory()), cancellationToken).ConfigureAwait(false);
            if (probe.Success && !string.IsNullOrWhiteSpace(probe.Output)) {
                return DirectoryPath.From(probe.Output.Trim().TrimEnd('\r', '\n'));
            }
        } catch (Exception ex) {
            // 探测失败时回退当前目录，附加目录去重以 cwd 为基准
            Diag.WriteLifecycle($"[DIAG-DIFF] rev-parse --show-toplevel fail: {ex.Message}");
        }

        return DirectoryPath.From(fs.GetCurrentDirectory());
    }

    private static async Task<DiffDialogState> EnsureRepoDiffDataAsync(
        DiffDialogState state,
        Dictionary<string, DiffData> repoDiffByRoot,
        GitDiffService gitDiffService,
        CancellationToken cancellationToken) {
        if (state.Sources.Count == 0 || state.Sources[state.SourceIndex] is not DiffSource.Repo repo) {
            return state;
        }

        var rootText = repo.RepositoryDirectory.Value;
        if (repoDiffByRoot.ContainsKey(rootText)) return state;
        var data = await gitDiffService.FetchDiffDataAsync(repo.RepositoryDirectory, cancellationToken).ConfigureAwait(false);
        repoDiffByRoot[rootText] = data;
        return state;
    }

    private static DiffDialogState ResolveCurrentSourceDiff(
        DiffDialogState state,
        TurnDiffService? turnDiffService,
        Dictionary<int, TurnDiff> turnDiffLookup,
        DiffData diffData,
        IReadOnlyDictionary<string, DiffData> repoDiffByRoot) {
        var currentSource = state.Sources.Count > 0 ? state.Sources[state.SourceIndex] : null;
        var currentTurn = currentSource as DiffSource.Turn;
        var currentRepo = currentSource as DiffSource.Repo;
        var currentDiffData = currentTurn is not null && turnDiffLookup.TryGetValue(currentTurn.TurnIndex, out var td)
            ? (turnDiffService ?? throw new InvalidOperationException("TurnDiffService required for turn diff")).TurnDiffToDiffData(td)
            : currentRepo is not null && repoDiffByRoot.TryGetValue(currentRepo.RepositoryDirectory.Value, out var repoData)
                ? repoData
                : diffData;
        return state with { DiffData = currentDiffData };
    }

    private static (DiffDialogState State, int EscCount, bool ShouldExit) HandleDiffKey(ConsoleKey key, DiffDialogState state, DiffFileListRenderer renderer, int escCount) {
        switch (key) {
            case ConsoleKey.Escape:
                if (escCount + 1 >= 2 || state.ViewMode == DiffViewMode.List) {
                    TerminalHelper.WriteRaw($"{AnsiControlEnumConstants.ClearScreen}{AnsiControlEnumConstants.CursorHome}");
                    return (state, 0, true);
                }
                return (state with { ViewMode = DiffViewMode.List }, 0, false);
            case ConsoleKey.Enter:
                return (state.ViewMode == DiffViewMode.List && state.DiffData.Files.Count > 0 ? state with { ViewMode = DiffViewMode.Detail } : state, 0, false);
            case ConsoleKey.Backspace:
                return (state.ViewMode == DiffViewMode.Detail ? state with { ViewMode = DiffViewMode.List } : state, 0, false);
            default:
                return (ApplyNavigationKey(key, state, renderer), 0, false);
        }
    }

    private static DiffDialogState ApplyNavigationKey(ConsoleKey key, DiffDialogState state, DiffFileListRenderer renderer) {
        switch (key) {
            case ConsoleKey.UpArrow when state.ViewMode == DiffViewMode.List:
                var upIdx = Math.Max(0, state.SelectedIndex - 1);
                return state with { SelectedIndex = upIdx, ScrollOffset = renderer.ComputeScrollOffset(upIdx, state.DiffData.Files.Count, state.ScrollOffset) };
            case ConsoleKey.DownArrow when state.ViewMode == DiffViewMode.List:
                var downIdx = Math.Min(state.DiffData.Files.Count - 1, state.SelectedIndex + 1);
                return state with { SelectedIndex = downIdx, ScrollOffset = renderer.ComputeScrollOffset(downIdx, state.DiffData.Files.Count, state.ScrollOffset) };
            case ConsoleKey.LeftArrow:
                if (state.ViewMode == DiffViewMode.Detail) return state with { ViewMode = DiffViewMode.List };
                return state.Sources.Count > 1 && state.SourceIndex > 0
                    ? state with { SourceIndex = state.SourceIndex - 1, SelectedIndex = 0, ScrollOffset = 0 }
                    : state;
            case ConsoleKey.RightArrow:
                return state.Sources.Count > 1 && state.SourceIndex < state.Sources.Count - 1
                    ? state with { SourceIndex = state.SourceIndex + 1, SelectedIndex = 0, ScrollOffset = 0 }
                    : state;
            default: return state;
        }
    }

    private static async Task ShowStagedDiffAsync(CancellationToken cancellationToken, IFileSystem fs, IGitCommandRunner gitRunner) {
        TerminalHelper.WriteLine("=== 已暂存变更 ===\n");

        var result = await RunGitCommandAsync($"{GitSubCommand.Diff.ToValue()} --cached", cancellationToken, fs, gitRunner).ConfigureAwait(false);

        if (string.IsNullOrWhiteSpace(result)) {
            TerminalHelper.WriteLine("无已暂存变更");
        } else {
            var diffLines = DiffParser.Parse(result);
            var renderer = new DiffViewRenderer();
            renderer.Render(diffLines);
        }
    }

    private static async Task ShowChangedFilesAsync(CancellationToken cancellationToken, IFileSystem fs, IGitCommandRunner gitRunner) {
        TerminalHelper.WriteLine("=== 变更文件 ===\n");

        Diag.WriteLifecycle("[DIAG-DIFF] git diff --name-only start");
        var modified = await RunGitCommandAsync("diff --name-only", cancellationToken, fs, gitRunner).ConfigureAwait(false);
        Diag.WriteLifecycle($"[DIAG-DIFF] git diff --name-only end, len={modified.Length}");

        if (!string.IsNullOrWhiteSpace(modified)) {
            TerminalHelper.WriteLine("[未暂存修改]");
            foreach (var file in modified.Split('\n', StringSplitOptions.RemoveEmptyEntries)) {
                TerminalHelper.WriteLine($"{TerminalColors.Error}  M {file}{AnsiStyleEnumConstants.Reset}");
            }
        }

        Diag.WriteLifecycle("[DIAG-DIFF] git diff --cached --name-only start");
        var staged = await RunGitCommandAsync($"{GitSubCommand.Diff.ToValue()} --cached --name-only", cancellationToken, fs, gitRunner).ConfigureAwait(false);
        Diag.WriteLifecycle($"[DIAG-DIFF] git diff --cached --name-only end, len={staged.Length}");

        if (!string.IsNullOrWhiteSpace(staged)) {
            TerminalHelper.WriteLine("\n[已暂存]");
            foreach (var file in staged.Split('\n', StringSplitOptions.RemoveEmptyEntries)) {
                TerminalHelper.WriteLine($"{TerminalColors.Success}  A {file}{AnsiStyleEnumConstants.Reset}");
            }
        }

        Diag.WriteLifecycle("[DIAG-DIFF] git ls-files --others --exclude-standard start");
        var untracked = await RunGitCommandAsync("ls-files --others --exclude-standard", cancellationToken, fs, gitRunner).ConfigureAwait(false);
        Diag.WriteLifecycle($"[DIAG-DIFF] git ls-files --others --exclude-standard end, len={untracked.Length}");

        if (!string.IsNullOrWhiteSpace(untracked)) {
            TerminalHelper.WriteLine("\n[未跟踪]");
            foreach (var file in untracked.Split('\n', StringSplitOptions.RemoveEmptyEntries)) {
                TerminalHelper.WriteLine($"{TerminalColors.Warning}  ? {file}{AnsiStyleEnumConstants.Reset}");
            }
        }

        if (string.IsNullOrWhiteSpace(modified) && string.IsNullOrWhiteSpace(staged) && string.IsNullOrWhiteSpace(untracked)) {
            TerminalHelper.WriteLine("工作区干净");
        }
    }

    private static async Task<string> RunGitCommandAsync(string arguments, CancellationToken cancellationToken, IFileSystem fs, IGitCommandRunner gitRunner) {
        try {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(FeatureFlagCatalog.GetTimeSpan("DiffCommand.CancelAfterMs"));
            Diag.WriteLifecycle($"[DIAG-DIFF] RunGitCommandAsync start: git {arguments}");
            var result = await gitRunner.ExecuteAsync(arguments, DirectoryPath.From(fs.GetCurrentDirectory()), cts.Token).ConfigureAwait(false);
            Diag.WriteLifecycle($"[DIAG-DIFF] RunGitCommandAsync end: git {arguments}, exitCode={result.ExitCode}, outputLen={result.Output.Length}");
            return result.Output;
        } catch (Exception ex) {
            Diag.WriteLifecycle($"[DIAG-DIFF] RunGitCommandAsync EXCEPTION: git {arguments}, {ex.GetType().Name}: {ex.Message}");
            ChatCommandBase.HandleError("执行diff命令", ex);
            return string.Empty;
        }
    }
}
