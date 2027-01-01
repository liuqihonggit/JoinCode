namespace JoinCode.Cli;

// ─── Diff 相关 ───

/// <summary>
/// Diff 视图模式
/// </summary>
public enum DiffViewMode {
    /// <summary>
    /// 列表视图
    /// </summary>
    [EnumValue("list")]
    List,

    /// <summary>
    /// 详情视图
    /// </summary>
    [EnumValue("detail")]
    Detail,

    /// <summary>
    /// 统一格式视图
    /// </summary>
    [EnumValue("unified")]
    Unified,

    /// <summary>
    /// 分屏视图
    /// </summary>
    [EnumValue("split")]
    Split,

    /// <summary>
    /// 文件列表视图
    /// </summary>
    [EnumValue("fileList")]
    FileList
}

/// <summary>
/// Diff 来源基类 — CLI 简化版
/// </summary>
public abstract class DiffSource {
    /// <summary>
    /// 来源在界面上的展示标签；为 null 时不渲染来源标签行（保持旧版输出）
    /// </summary>
    public virtual string? Label => null;

    /// <summary>
    /// 当前工作区 Diff 来源
    /// </summary>
    public sealed class Current : DiffSource { }

    /// <summary>
    /// 指定历史轮次的 Diff 来源
    /// </summary>
    public sealed class Turn : DiffSource {
        /// <summary>
        /// 轮次索引
        /// </summary>
        public int TurnIndex { get; }

        /// <summary>
        /// 该轮次的提示词预览，可选
        /// </summary>
        public string? PromptPreview { get; }

        /// <summary>
        /// 构造轮次 Diff 来源实例
        /// </summary>
        /// <param name="turnIndex">轮次索引</param>
        /// <param name="promptPreview">提示词预览，可选</param>
        public Turn(int turnIndex, string? promptPreview) {
            TurnIndex = turnIndex;
            PromptPreview = promptPreview;
        }
    }

    /// <summary>
    /// 工作区中其它 Git 仓库的 Diff 来源
    /// </summary>
    public sealed class Repo : DiffSource {
        /// <summary>
        /// 仓库目录（值对象）
        /// </summary>
        public DirectoryPath RepositoryDirectory { get; }

        /// <inheritdoc/>
        public override string? Label { get; }

        /// <summary>
        /// 构造多仓库 Diff 来源实例
        /// </summary>
        /// <param name="repositoryDirectory">仓库目录</param>
        /// <param name="label">界面展示标签，重名时附短路径区分</param>
        public Repo(DirectoryPath repositoryDirectory, string? label) {
            RepositoryDirectory = repositoryDirectory;
            Label = label;
        }
    }
}

/// <summary>
/// Diff 对话框状态 — record 支持 with 表达式
/// </summary>
public sealed record DiffDialogState {
    /// <summary>
    /// Diff 数据
    /// </summary>
    public required DiffData DiffData { get; init; }

    /// <summary>
    /// 当前 Diff 视图模式
    /// </summary>
    public required DiffViewMode ViewMode { get; init; }

    /// <summary>
    /// 当前选中项索引
    /// </summary>
    public int SelectedIndex { get; init; }

    /// <summary>
    /// 当前 Diff 来源索引
    /// </summary>
    public int SourceIndex { get; init; }

    /// <summary>
    /// 可选的 Diff 来源列表
    /// </summary>
    public IReadOnlyList<DiffSource> Sources { get; init; } = [];

    /// <summary>
    /// 滚动偏移量
    /// </summary>
    public int ScrollOffset { get; init; }
}

/// <summary>
/// 基础 Diff 来源装配结果 — Current/Turn 来源列表与轮次索引 → TurnDiff 查找表
/// </summary>
/// <param name="Sources">按展示顺序排列的来源列表</param>
/// <param name="TurnLookup">轮次索引到轮次差异的查找表</param>
public sealed record DiffBaseSourceSet(List<DiffSource> Sources, Dictionary<int, TurnDiff> TurnLookup);

/// <summary>
/// 旧版基础来源组装 — Current 在前，Turn 紧随其后（多仓库开关关闭时的来源集合）
/// </summary>
public static class DiffSourceAssembly {
    /// <summary>
    /// 组装 Current 与 Turn 来源及轮次索引查找表
    /// </summary>
    /// <param name="turnDiffService">轮次 Diff 服务，可选，为 null 时只含 Current 来源</param>
    /// <returns>来源列表与轮次索引 → TurnDiff 查找表</returns>
    public static DiffBaseSourceSet BuildBaseSources(TurnDiffService? turnDiffService) {
        var sources = new List<DiffSource> { new DiffSource.Current() };
        var turnDiffLookup = new Dictionary<int, TurnDiff>();
        if (turnDiffService is not null) {
            foreach (var turn in turnDiffService.GetFullTurnDiffs()) {
                sources.Add(new DiffSource.Turn(turn.TurnIndex, turn.UserPromptPreview));
                turnDiffLookup[turn.TurnIndex] = turn;
            }
        }

        return new DiffBaseSourceSet(sources, turnDiffLookup);
    }
}

/// <summary>
/// Git Diff 服务 — CLI 简化版
/// </summary>
public sealed class GitDiffService {
    private readonly IFileSystem _fs;
    private readonly IGitCommandRunner? _gitRunner;
    private readonly DirectoryPath? _workingDirectory;

    /// <summary>
    /// 构造 Git Diff 服务实例
    /// </summary>
    /// <param name="fs">文件系统抽象</param>
    /// <param name="gitRunner">Git 命令执行器，可选，为 null 时返回空 Diff</param>
    /// <param name="workingDirectory">固定仓库目录，可选；缺省回退到文件系统当前目录</param>
    public GitDiffService(IFileSystem fs, IGitCommandRunner? gitRunner = null, DirectoryPath? workingDirectory = null) {
        _fs = fs;
        _gitRunner = gitRunner;
        _workingDirectory = workingDirectory;
    }

    /// <summary>
    /// 异步获取当前工作区的 Git diff 数据
    /// </summary>
    /// <param name="ct">取消令牌</param>
    /// <returns>解析后的 Diff 数据，失败时返回空 Diff</returns>
    public async Task<DiffData> FetchDiffDataAsync(CancellationToken ct = default) {
        try {
            if (_gitRunner is null)
                return new DiffData(null, [], [], false);

            var workDirectory = _workingDirectory ?? DirectoryPath.From(_fs.GetCurrentDirectory());
            var result = await _gitRunner.ExecuteAsync("diff --stat", workDirectory, ct).ConfigureAwait(false);
            return ParseDiffStatOutput(result.Output);
        } catch {
            return new DiffData(null, [], [], false);
        }
    }

    /// <summary>
    /// 异步获取指定仓库目录的 Git diff 数据
    /// </summary>
    /// <param name="repositoryDirectory">仓库目录</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>解析后的 Diff 数据，失败时返回空 Diff</returns>
    public Task<DiffData> FetchDiffDataAsync(DirectoryPath repositoryDirectory, CancellationToken ct = default)
        => new GitDiffService(_fs, _gitRunner, repositoryDirectory).FetchDiffDataAsync(ct);

    private static DiffData ParseDiffStatOutput(string output) {
        var files = new List<DiffFileStats>();
        var lines = output.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        foreach (var line in lines) {
            var parts = line.Split('|', 2);
            if (parts.Length == 2) {
                var path = parts[0].Trim();
                var stats = parts[1].Trim();
                var added = 0;
                var removed = 0;
                foreach (var c in stats) {
                    if (c == '+') added++;
                    else if (c == '-') removed++;
                }
                files.Add(new DiffFileStats(path, added, removed));
            }
        }

        return new DiffData(
            new DiffStats(files.Count, files.Sum(f => f.LinesAdded), files.Sum(f => f.LinesRemoved)),
            files,
            [],
            false);
    }
}

/// <summary>
/// Diff 对话框渲染器 — CLI 简化版
/// </summary>
public sealed class DiffDialogRenderer {
    /// <summary>
    /// 是否在来源为命名仓库时渲染仓库标签行；由命令侧按 DiffMultiRepoLabel 子开关注入
    /// </summary>
    public bool ShowRepositoryLabel { get; init; } = true;

    /// <summary>
    /// 渲染 Diff 对话框状态为文本，包含统计信息和文件列表
    /// </summary>
    /// <param name="state">Diff 对话框状态</param>
    /// <returns>渲染后的文本</returns>
    public string Render(DiffDialogState state) {
        var sb = new StringBuilder();
        var viewModeText = state.ViewMode == DiffViewMode.Detail ? "详情" : "列表";
        sb.AppendLine($"{AnsiStyleEnumConstants.Bold}差异{AnsiStyleEnumConstants.Reset}（{viewModeText}）");

        var currentSource = state.Sources.Count > 0 ? state.Sources[state.SourceIndex] : null;
        if (ShowRepositoryLabel && currentSource?.Label is { } sourceLabel) {
            sb.AppendLine($"  仓库: {sourceLabel}");
        }

        if (state.DiffData.Stats is not null) {
            sb.AppendLine($"  变更文件: {state.DiffData.Stats.FilesCount}, +{state.DiffData.Stats.LinesAdded}/-{state.DiffData.Stats.LinesRemoved}");
        }

        if (state.ViewMode == DiffViewMode.List && state.DiffData.Files.Count > 0) {
            sb.AppendLine();
            for (var i = 0; i < state.DiffData.Files.Count; i++) {
                var file = state.DiffData.Files[i];
                var marker = i == state.SelectedIndex ? ">" : " ";
                sb.AppendLine($"  {marker} {TerminalColors.Success}+{file.LinesAdded}{AnsiStyleEnumConstants.Reset} {TerminalColors.Error}-{file.LinesRemoved}{AnsiStyleEnumConstants.Reset} {file.Path}");
            }
        }

        return sb.ToString();
    }
}

/// <summary>
/// Diff 文件列表渲染器 — CLI 简化版
/// </summary>
public sealed class DiffFileListRenderer {
    /// <summary>
    /// 渲染变更文件列表为带增删行数标记的文本
    /// </summary>
    /// <param name="data">Diff 数据</param>
    /// <returns>渲染后的文本</returns>
    public string Render(DiffData data) {
        var sb = new StringBuilder();
        sb.AppendLine($"{AnsiStyleEnumConstants.Bold}变更文件{AnsiStyleEnumConstants.Reset}");
        foreach (var file in data.Files) {
            sb.AppendLine($"  {TerminalColors.Success}+{file.LinesAdded}{AnsiStyleEnumConstants.Reset} {TerminalColors.Error}-{file.LinesRemoved}{AnsiStyleEnumConstants.Reset} {file.Path}");
        }
        return sb.ToString();
    }

    /// <summary>
    /// 计算滚动偏移量，CLI 简化版直接返回当前偏移
    /// </summary>
    /// <param name="selectedIndex">当前选中项索引</param>
    /// <param name="totalItems">总项数</param>
    /// <param name="currentOffset">当前滚动偏移</param>
    /// <returns>新的滚动偏移量</returns>
    public int ComputeScrollOffset(int selectedIndex, int totalItems, int currentOffset) {
        return currentOffset;
    }
}

/// <summary>
/// Diff 视图渲染器 — CLI 简化版
/// </summary>
public sealed class DiffViewRenderer {
    /// <summary>
    /// 将 Diff 行文本直接输出到终端
    /// </summary>
    /// <param name="diffLines">Diff 行文本</param>
    public void Render(string diffLines) {
        TerminalHelper.WriteLine(diffLines);
    }

    /// <summary>
    /// 根据 Diff 数据和视图模式渲染文件列表文本
    /// </summary>
    /// <param name="data">Diff 数据</param>
    /// <param name="mode">Diff 视图模式</param>
    /// <returns>渲染后的文本</returns>
    public static string Render(DiffData data, DiffViewMode mode) {
        var renderer = new DiffFileListRenderer();
        return renderer.Render(data);
    }
}