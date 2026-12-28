namespace Core.Prompts;

/// <summary>
/// 默认系统提示词提供者 - 组合所有标准提示词部分
/// </summary>
public sealed partial class DefaultSystemPromptProvider : ServiceEntity, ISystemPromptProvider {
    private readonly SystemPromptProviderOptions _options;

    /// <summary>
    /// 初始化 <see cref="DefaultSystemPromptProvider"/> 实例。
    /// </summary>
    /// <param name="fs">文件系统抽象。</param>
    /// <param name="options">系统提示词提供者配置选项。</param>
    /// <param name="briefModeService">简短模式服务（可选，已被 options.BriefModeService 覆盖）。</param>
    /// <param name="clock">时钟服务（可选，已被 options.Clock 覆盖）。</param>
    /// <param name="logger">日志器。</param>
    public DefaultSystemPromptProvider(IFileSystem fs, SystemPromptProviderOptions options, IBriefModeService? briefModeService = null, IClockService? clock = null, ILogger<DefaultSystemPromptProvider>? logger = null) {
        ArgumentNullException.ThrowIfNull(fs);
        ArgumentNullException.ThrowIfNull(options);

        _options = new SystemPromptProviderOptions {
            CustomIntro = options.CustomIntro,
            EnabledTools = options.EnabledTools,
            AdditionalEnvInfo = options.AdditionalEnvInfo,
            ProjectRules = options.ProjectRules,
            ExternalRules = options.ExternalRules,
            FileContext = options.FileContext,
            McpServers = options.McpServers,
            ScratchpadPath = options.ScratchpadPath,
            IsAgentMode = options.IsAgentMode,
            IsCoordinatorMode = options.IsCoordinatorMode,
            LanguagePreference = options.LanguagePreference,
            OutputStyleOptions = options.OutputStyleOptions,
            ModelId = options.ModelId,
            ModelName = options.ModelName,
            Version = options.Version,
            BuildTime = options.BuildTime,
            IssuesExplainer = options.IssuesExplainer,
            FeedbackChannel = options.FeedbackChannel,
            IsReplMode = options.IsReplMode,
            Tools = options.Tools,
            EnableNumericLength = options.EnableNumericLength,
            HasTokenBudget = options.HasTokenBudget,
            IsGitWorktree = options.IsGitWorktree,
            AdditionalWorkdirs = options.AdditionalWorkdirs,
            AwaySummary = options.AwaySummary,
            DailyLogPromptBuilder = options.DailyLogPromptBuilder,
            SearchHistoryPromptBuilder = options.SearchHistoryPromptBuilder,
            AgentDefinitions = options.AgentDefinitions,
            BriefModeService = options.BriefModeService ?? briefModeService,
            FileSystem = options.FileSystem ?? fs,
            Clock = options.Clock ?? clock ?? SystemClockService.Instance,
            Logger = logger,
        };
        Diag.WriteLine($"[PROMPT-PLAN] plan={PromptAssemblyPlanner.CurrentPlanId}"
            + $" master={(JccPromptWorkflowMode.Inverted ? "on" : "off")}"
            + $" order={(JccPromptWorkflowMode.InvertedOrder ? "on" : "off")}"
            + $" content={(JccPromptWorkflowMode.InvertedContent ? "on" : "off")}");
    }

    /// <summary>
    /// 获取所有系统提示词部分，按运行模式与当前装配清单组合返回。
    /// </summary>
    /// <returns>系统提示词部分的可枚举序列。</returns>
    public IEnumerable<SystemPromptSection> GetSections() {
        var sections = new List<SystemPromptSection>();
        foreach (var section in PromptSectionRegistration.GetAlwaysSections())
            sections.Add(BindSnapshot(section));

        if (_options.IsAgentMode) {
            foreach (var section in PromptSectionRegistration.GetAgentModeSections())
                sections.Add(BindSnapshot(section));
        }

        if (_options.IsCoordinatorMode) {
            foreach (var section in PromptSectionRegistration.GetCoordinatorModeSections())
                sections.Add(BindSnapshot(section));
        }

        foreach (var section in PromptAssemblyPlanner.Apply(sections))
            yield return section;
    }

    /// <summary>
    /// 将段落计算绑定到本提供者的配置快照 — 调方会在枚举结束后才计算段落内容，
    /// 迭代器内的 EnterScope 此时已释放，内存/环境等依赖 Current 的段落会返回 null。
    /// </summary>
    private SystemPromptSection BindSnapshot(SystemPromptSection section) {
        if (section.ComputeAsync is not null) {
            async Task<string?> ComputeAsync() {
                using var scope = PromptConfigSnapshot.EnterScope(_options);
                return await section.ComputeValueTaskAsync().ConfigureAwait(false);
            }

            return section.CacheBreak
                ? SystemPromptSection.Dynamic(section.Name, ComputeAsync)
                : SystemPromptSection.Cached(section.Name, ComputeAsync);
        }

        string? Compute() {
            using var scope = PromptConfigSnapshot.EnterScope(_options);
            return section.Compute();
        }

        return section.CacheBreak
            ? SystemPromptSection.Dynamic(section.Name, Compute)
            : SystemPromptSection.Cached(section.Name, Compute);
    }
}