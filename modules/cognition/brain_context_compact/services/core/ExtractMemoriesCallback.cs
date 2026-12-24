namespace Core.Context.Compact;

/// <summary>
/// 后台记忆提取回调 — 在每轮 LLM 采样后判断是否需要提取持久记忆
/// 对齐 TS extractMemories.ts
/// 核心消费链路：ExtractMemoriesSection 构建提示词 → IForkSubAgentManager.ForkAsync()。
/// MemoryWiringExtractMeta 启用时合并写入规范固定预算元记忆 .jcc/MEMORY.md（仅 memory_meta_write 工具）。
/// </summary>
public sealed partial class ExtractMemoriesCallback : ServiceEntity, IPostSamplingCallback {

    private readonly IFileSystem _fileSystem;
    private readonly IForkSubAgentManager? _forkManager;
    private readonly ILogger<ExtractMemoriesCallback>? _logger;

    private int _turnsSinceLastExtraction;
    private bool _inProgress;

    /// <summary>
    /// 初始化 <see cref="ExtractMemoriesCallback"/> 实例
    /// </summary>
    /// <param name="fileSystem">文件系统抽象</param>
    /// <param name="forkManager">可选的子代理派生管理器，为 null 时跳过 fork 执行</param>
    /// <param name="logger">可选日志记录器</param>
    public ExtractMemoriesCallback(
        IFileSystem fileSystem,
        IForkSubAgentManager? forkManager = null,
        ILogger<ExtractMemoriesCallback>? logger = null) {
        _fileSystem = fileSystem ?? throw new ArgumentNullException(nameof(fileSystem));
        _forkManager = forkManager;
        _logger = logger;
    }

    /// <summary>
    /// 采样后回调：按轮次触发后台记忆提取，派生子代理更新元记忆或历史主题文件
    /// </summary>
    /// <param name="context">采样后上下文，包含 token 估算、会话 ID 等</param>
    public async Task OnPostSamplingAsync(PostSamplingContext context) {
        if (context.QuerySource != "repl_main_thread") return;
        if (_inProgress) return;

        _turnsSinceLastExtraction++;
        if (_turnsSinceLastExtraction < 1) return;

        _turnsSinceLastExtraction = 0;
        _inProgress = true;

        try {
            var newMessageCount = context.EstimatedTokenCount > 0 ? Math.Max(1, context.EstimatedTokenCount / 100) : 5;
            var forkOptions = await BuildForkOptionsAsync(newMessageCount, context).ConfigureAwait(false);
            await ForkIfAvailableAsync(forkOptions, context).ConfigureAwait(false);
        } catch (Exception ex) {
            _logger?.LogWarning(ex, "ExtractMemories 提取回调执行失败");
        } finally {
            _inProgress = false;
        }
    }

    private async Task<ForkOptions> BuildForkOptionsAsync(int newMessageCount, PostSamplingContext context) {
        var useMetaMemory = JccFeatureFlags.MetaMemoryEnabled && JccFeatureFlags.MemoryWiringEnabled && JccFeatureFlags.MemoryWiringExtractMetaEnabled;
        if (!useMetaMemory)
            return BuildLegacyForkOptions(newMessageCount, context);
        return JccFeatureFlags.MetaMemoryTopicLayersEnabled
            ? await BuildTopicMemoryForkOptionsAsync(newMessageCount, context).ConfigureAwait(false)
            : await BuildMetaMemoryForkOptionsAsync(newMessageCount, context).ConfigureAwait(false);
    }

    private async Task<ForkOptions> BuildTopicMemoryForkOptionsAsync(int newMessageCount, PostSamplingContext context) {
        var cwd = _fileSystem.GetCurrentDirectory();
        var indexRead = await MemoryTopicFiles.ReadIndexAsync(_fileSystem, cwd, context.CancellationToken).ConfigureAwait(false);
        var manifest = await MemoryTopicFiles.BuildTopicManifestAsync(_fileSystem, cwd, context.CancellationToken).ConfigureAwait(false);
        var maxChars = MetaMemoryContract.GetMaxChars();
        var userPrompt = ExtractMemoriesSection.BuildTopicMemoryUpdatePrompt(newMessageCount, indexRead.Content, maxChars, manifest);

        _logger?.LogDebug("ExtractMemories 主题记忆提示词已构建，索引={Index} 字符={Chars}/{Max} 长度={Length}",
            MetaMemoryContract.GetIndexDisplayPath(), MetaMemoryContract.CountChars(indexRead.Content), maxChars, userPrompt.Length);

        return new ForkOptions {
            ParentSessionId = context.SessionId ?? JoinCode.Abstractions.Ids.SessionId.From(string.Empty),
            TaskDescription = userPrompt,
            AllowedTools = [MemoryToolNameEnumConstants.MemoryTopicWrite, MemoryToolNameEnumConstants.MemoryTopicArchive],
            UseExactTools = true,
            RunInBackground = true,
            ShareCache = false,
            ShareContext = false,
            MaxIterations = 5,
            SystemPrompt = "你是项目记忆索引+主题提取子代理。只能调用 memory_topic_write / memory_topic_archive 维护 .jcc/memory/ 下的主题文件，索引由工具自动重建；不要直接写文件，完成后停止。"
        };
    }

    private async Task<ForkOptions> BuildMetaMemoryForkOptionsAsync(int newMessageCount, PostSamplingContext context) {
        var metaPath = MetaMemoryContract.ResolvePath(_fileSystem.GetCurrentDirectory());
        var currentContent = _fileSystem.FileExists(metaPath)
            ? await _fileSystem.ReadAllTextAsync(metaPath, context.CancellationToken).ConfigureAwait(false)
            : string.Empty;
        var maxChars = MetaMemoryContract.GetMaxChars();
        var userPrompt = ExtractMemoriesSection.BuildMetaMemoryUpdatePrompt(newMessageCount, currentContent, maxChars);

        _logger?.LogDebug("ExtractMemories 元记忆提示词已构建，路径={Path} 当前字符={Chars}/{Max} 长度={Length}",
            metaPath, MetaMemoryContract.CountChars(currentContent), maxChars, userPrompt.Length);

        return new ForkOptions {
            ParentSessionId = context.SessionId ?? JoinCode.Abstractions.Ids.SessionId.From(string.Empty),
            TaskDescription = userPrompt,
            AllowedTools = [MemoryToolNameEnumConstants.MemoryMetaWrite],
            UseExactTools = true,
            RunInBackground = true,
            ShareCache = false,
            ShareContext = false,
            MaxIterations = 3,
            SystemPrompt = "你是固定预算元记忆提取子代理。唯一可用工具是 memory_meta_write；合并现有元记忆与最近对话后整篇覆盖写入 .jcc/MEMORY.md，不得超过字符预算，完成后停止。不要调用任何其他工具。"
        };
    }

    private ForkOptions BuildLegacyForkOptions(int newMessageCount, PostSamplingContext context) {
        var memoryDir = GetMemoryDirectory();
        var existingMemories = FormatMemoryManifest(memoryDir);
        var skipIndex = !_fileSystem.FileExists(Path.Combine(memoryDir, "MEMORY.md"));
        var userPrompt = ExtractMemoriesSection.BuildExtractAutoOnlyPrompt(newMessageCount, existingMemories, skipIndex);

        _logger?.LogDebug("ExtractMemories 提取提示词已构建，长度={Length}", userPrompt.Length);

        return new ForkOptions {
            ParentSessionId = context.SessionId ?? JoinCode.Abstractions.Ids.SessionId.From(string.Empty),
            TaskDescription = "extract_memories",
            AllowedTools = [FileToolNameEnumConstants.FileRead, SearchToolNameEnumConstants.Grep, SearchToolNameEnumConstants.Glob, FileToolNameEnumConstants.FileEdit],
            UseExactTools = true,
            RunInBackground = true,
            ShareCache = false,
            ShareContext = false,
            MaxIterations = 5,
            SystemPrompt = "你是记忆提取子代理。你的唯一任务是读取和更新记忆文件，然后停止。不要调用任何其他工具。"
        };
    }

    private async Task ForkIfAvailableAsync(ForkOptions forkOptions, PostSamplingContext context) {
        if (_forkManager is null || context.SessionId is null) {
            _logger?.LogDebug("ExtractMemories forked agent 不可用（IForkSubAgentManager 或 SessionId 缺失），跳过执行");
            return;
        }

        var result = await _forkManager.ForkAsync(forkOptions, context.CancellationToken).ConfigureAwait(false);
        _logger?.LogDebug("ExtractMemories forked agent 完成: ForkId={ForkId}, State={State}", result.ForkId, result.State);
    }

    private string GetMemoryDirectory() {
        var cwd = _fileSystem.GetCurrentDirectory();
        return Path.Combine(cwd, AppDataConstants.AppDataFolder, "memory");
    }

    private string FormatMemoryManifest(string memoryDir) {
        if (!_fileSystem.DirectoryExists(memoryDir))
            return string.Empty;

        try {
            var files = _fileSystem.GetFiles(memoryDir, "*.md", SearchOption.TopDirectoryOnly);
            if (files.Length == 0)
                return string.Empty;

            var sb = new StringBuilder();
            sb.AppendLine("## 现有记忆文件");
            sb.AppendLine();

            foreach (var file in files) {
                var name = Path.GetFileNameWithoutExtension(file);
                sb.AppendLine($"- {name}.md");
            }

            return sb.ToString();
        } catch (Exception ex) {
            _logger?.LogDebug(ex, "扫描记忆目录失败: {Dir}", memoryDir);
            return string.Empty;
        }
    }
}