namespace Core.Prompts.Testing;

/// <summary>
/// 提示词触发测试器
/// </summary>
public sealed class PromptTriggerTester {
    private readonly TriggerConditionMapper _conditionMapper = new();
    private readonly IFileSystem _fs;

    /// <summary>
    /// 初始化 <see cref="PromptTriggerTester"/> 的新实例。
    /// </summary>
    /// <param name="fs">文件系统抽象。</param>
    public PromptTriggerTester(IFileSystem fs) {
        _fs = fs;
    }

    /// <summary>
    /// 测试所有Section的触发情况
    /// </summary>
    public async Task<PromptTriggerReport> TestTriggers(PromptTestContext context) {
        var report = new PromptTriggerReport();

        // 创建不同配置的Provider实例进行测试
        var scenarios = CreateTestScenarios(context);

        foreach (var scenario in scenarios) {
            var scenarioResults = await TestScenario(scenario, context).ConfigureAwait(false);
            report.AddResults(scenarioResults);
        }

        return report;
    }

    /// <summary>
    /// 测试单个场景
    /// </summary>
    private async Task<List<PromptTriggerResult>> TestScenario(TestScenario scenario, PromptTestContext baseContext) {
        var results = new List<PromptTriggerResult>();
        var scenarioContext = new PromptTestContext(scenario.Config);
        await using var provider = CreateProvider(scenario.Config);

        // 获取所有Section
        var sections = provider.GetSections().ToList();

        foreach (var section in sections) {
            var stopwatch = Stopwatch.StartNew();

            // 执行计算
            var output = section.Compute();
            var isTriggered = !string.IsNullOrEmpty(output);

            stopwatch.Stop();

            // 从Section名称推导预期触发条件
            var condition = _conditionMapper.DeriveFromSectionName(section.Name);
            var expectedTriggered = condition?.Test(scenarioContext) ?? true;

            results.Add(new PromptTriggerResult(
                sectionName: section.Name,
                scenarioName: scenario.Name,
                isTriggered: isTriggered,
                expectedTriggered: expectedTriggered,
                isCorrect: isTriggered == expectedTriggered,
                conditionDescription: condition?.Description,
                output: output,
                duration: stopwatch.Elapsed
            ));
        }

        return results;
    }

    /// <summary>
    /// 创建测试场景
    /// </summary>
    private List<TestScenario> CreateTestScenarios(PromptTestContext ctx) {
        var baseConfig = ctx.Config;

        return new List<TestScenario>
        {
            new("默认配置", baseConfig with { }),
            new("Agent模式", CloneConfig(baseConfig, c => c.IsAgentMode = true)),
            new("简洁模式", CloneConfig(baseConfig, c => c.IsBriefEnabled = true)),
            new("Agent+简洁", CloneConfig(baseConfig, c => { c.IsAgentMode = true; c.IsBriefEnabled = true; })),
            new("REPL模式", CloneConfig(baseConfig, c => c.IsReplMode = true)),
            new("有MCP服务器", CloneConfig(baseConfig, c => c.McpServers = new[] { "test-server" })),
            new("有Token预算", CloneConfig(baseConfig, c => c.HasTokenBudget = true)),
            new("Git工作区", CloneConfig(baseConfig, c => c.IsGitWorktree = true)),
            new("有项目规则", CloneConfig(baseConfig, c => c.ProjectRules = "测试规则")),
            new("有外部规则", CloneConfig(baseConfig, c => c.ExternalRules = [
                new ExternalRuleEntry { Name = "test-rule", Content = "测试外部规则", AlwaysApply = true }
            ])),
            new("有草稿板", CloneConfig(baseConfig, c => c.ScratchpadPath = "/tmp/scratchpad")),
            new("有额外工作目录", CloneConfig(baseConfig, c => c.AdditionalWorkdirs = new[] { "/tmp/workdir" })),
        };
    }

    /// <summary>
    /// 克隆配置并应用修改
    /// </summary>
    private static PromptTestConfig CloneConfig(PromptTestConfig source, Action<PromptTestConfig> modifier) {
        var clone = source with { };
        modifier(clone);
        return clone;
    }

    /// <summary>
    /// 根据测试配置创建Provider
    /// </summary>
    private DefaultSystemPromptProvider CreateProvider(PromptTestConfig config) {
        IBriefModeService? briefModeService = config.IsBriefEnabled ? new TestBriefModeService(true) : null;

        return new DefaultSystemPromptProvider(_fs, new SystemPromptProviderOptions {
            CustomIntro = config.CustomIntro,
            EnabledTools = config.EnabledTools ?? [],
            AdditionalEnvInfo = config.AdditionalEnvInfo,
            ProjectRules = config.ProjectRules,
            ExternalRules = config.ExternalRules ?? [],
            McpServers = config.McpServers ?? [],
            ScratchpadPath = config.ScratchpadPath,
            IsAgentMode = config.IsAgentMode,
            LanguagePreference = config.LanguagePreference,
            ModelId = config.ModelId,
            ModelName = config.ModelName,
            Version = config.Version,
            BuildTime = config.BuildTime,
            IssuesExplainer = config.IssuesExplainer,
            FeedbackChannel = config.FeedbackChannel,
            IsReplMode = config.IsReplMode,
            Tools = new ToolAvailability { Todo = config.HasTodoTool, Task = config.HasTaskTool },
            EnableNumericLength = config.EnableNumericLength,
            HasTokenBudget = config.HasTokenBudget,
            IsGitWorktree = config.IsGitWorktree,
            AdditionalWorkdirs = config.AdditionalWorkdirs ?? []
        }, briefModeService);
    }

    private sealed class TestBriefModeService : IBriefModeService {
        private readonly bool _enabled;

        /// <summary>构造测试简洁模式服务。</summary>
        /// <param name="enabled">是否启用。</param>
        public TestBriefModeService(bool enabled) => _enabled = enabled;

        /// <summary>获取是否启用。</summary>
        public bool IsEnabled => _enabled;
        /// <summary>获取启用时间。</summary>
        public DateTime? EnabledAt => _enabled ? DateTime.Now : null;
        /// <summary>获取或设置用户消息选择启用。</summary>
        public bool UserMsgOptIn { get => _enabled; set { } }
        /// <summary>启用简洁模式。</summary>
        public void Enable() { }
        /// <summary>禁用简洁模式。</summary>
        public void Disable() { }
        /// <summary>切换简洁模式。</summary>
        /// <returns>当前是否启用。</returns>
        public bool Toggle() => _enabled;
        /// <summary>获取简洁模式状态。</summary>
        /// <returns>简洁模式状态。</returns>
        public BriefModeStatus GetStatus() => _enabled ? BriefModeStatus.Enabled(DateTime.Now) : BriefModeStatus.Disabled();
    }
}