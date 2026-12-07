namespace Core.Tests.Prompts;

/// <summary>
/// 系统提示词分段快照 — DSG055 P3（sections 迁 yml）的迁移等价性守护网。
/// <para>
/// 迁移前先把全部段落按固定配置渲染一遍落成 <c>snapshots/system_prompt_sections.txt</c>；
/// 迁移后逐字节比对。文本一旦漂移（少一行、少一个空格、条目顺序变化）这里立即红灯，
/// 而不是等模型行为悄悄变化后才发现。
/// </para>
/// <para>
/// 易变段落（读真实文件系统 / 探测已装工具版本 / 加载模型配置文件）不纳入快照：
/// 它们的输出随机器变化，落成黄金文本只会变成噪声。这些段落的契约由各自的专项测试守护
/// （如 <see cref="ToolsSectionTests"/>）。
/// </para>
/// <para>
/// 重建黄金文件：<c>$env:JCC_SNAPSHOT_UPDATE='1'; dotnet test --filter SystemPromptSectionSnapshotTests</c>
/// </para>
/// </summary>
public sealed class SystemPromptSectionSnapshotTests {
    /// <summary>黄金快照文件名（位于测试项目 snapshots/ 目录）。</summary>
    private const string SnapshotFileName = "system_prompt_sections.txt";

    /// <summary>重建黄金文件的环境变量开关。</summary>
    private const string UpdateEnvVar = "JCC_SNAPSHOT_UPDATE";

    /// <summary>
    /// 输出随机器变化的段落 — 不进入快照。
    /// </summary>
    private static readonly FrozenSet<string> VolatileSections = new[] {
        "environment",      // 探测已安装工具版本（node/go/pwsh…），每台机器不同
        "tools",            // 读取 base.yaml / CLI 分组索引生成物
        "output_style",     // 从用户级/项目级 output-styles 目录加载
        "output_style_explanatory", // 同上（内建风格仍读目录判断覆盖）
        "output_style_learning",    // 同上
        "memory",           // 读记忆文件 / 注入日常日志委托
        "brief",            // 调 IBriefModeService
        "model_info",       // 加载模型配置文件
        "shell_info",       // 未注入 ShellInfos 时回退读 SHELL/COMSPEC 环境变量
    }.ToFrozenSet(StringComparer.Ordinal);

    [Fact]
    public async Task RenderedSections_MatchGoldenSnapshot() {
        var actual = CaptureAll();

        var snapshotDir = Path.Combine(AppContext.BaseDirectory, "snapshots");
        var snapshotPath = Path.Combine(snapshotDir, SnapshotFileName);

        if (Environment.GetEnvironmentVariable(UpdateEnvVar) == "1") {
            await SafeFileIO.WriteAllText(snapshotPath, actual);
            return;
        }

        BclFileIO.Instance.FileExists(snapshotPath).Should().BeTrue(
            $"缺少黄金快照 {snapshotPath}；首次建立请设置 {UpdateEnvVar}=1 重跑本测试");

        // 两侧必须用同一个行尾标准：实际值在上面的 CaptureAll 里已归一化成 LF，而黄金文件
        // 是跟着 checkout 走的 —— 本仓库 core.autocrlf=true + 全仓 * text=auto，Windows 上
        // 落到工作区就是 CRLF。只归一化一边会让比较在每行行尾就报差异（首个差异偏移 24，
        // 正好是第一行 "### default:always:intro" 之后），Linux CI 反而绿：一条常驻的假红，
        // 比没有门禁更糟——它会训练人忽略红灯。这里对期望值做同样的归一化。
        var expected = BclFileIO.Instance.ReadAllText(snapshotPath)
            .Replace("\r\n", "\n", StringComparison.Ordinal);
        var index = FirstDifference(actual, expected);
        if (index >= 0) {
            var from = Math.Max(0, index - 160);
            var actualExcerpt = actual.Substring(from, Math.Min(320, actual.Length - from));
            var expectedExcerpt = expected.Substring(from, Math.Min(320, expected.Length - from));
            Assert.Fail(
                $"段落文本与迁移前快照不一致（首个差异偏移 {index}）。\n" +
                $"--- 期望 ---\n{expectedExcerpt}\n--- 实际 ---\n{actualExcerpt}");
        }
    }

    /// <summary>返回首个不同字符的偏移；完全相同返回 -1。</summary>
    private static int FirstDifference(string actual, string expected) {
        var limit = Math.Min(actual.Length, expected.Length);
        for (var i = 0; i < limit; i++) {
            if (actual[i] != expected[i]) return i;
        }
        return actual.Length == expected.Length ? -1 : limit;
    }

    /// <summary>
    /// 按固定配置渲染全部段落：
    /// 1. 默认配置（最小 options，验证「缺信息即静默」的段落行为）；
    /// 2. 全量配置（Agent + Coordinator + 各可选信息齐全，验证正文全部段落）；
    /// 3. 关键词段落（不在任何注入组里，只能经 KeywordSectionMapper 到达）。
    /// </summary>
    private static string CaptureAll() {
        var builder = new StringBuilder();

        AppendGroup(builder, "default", MinimalOptions(), includeKeywordSections: false);
        AppendGroup(builder, "rich", RichOptions(), includeKeywordSections: true);

        return builder.ToString().Replace("\r\n", "\n", StringComparison.Ordinal);
    }

    private static void AppendGroup(
        StringBuilder builder,
        string group,
        SystemPromptProviderOptions options,
        bool includeKeywordSections) {
        using var scope = PromptConfigSnapshot.EnterScope(options);

        AppendSection(builder, group, "always", PromptSectionRegistration.GetAlwaysSections());
        AppendSection(builder, group, "agent", PromptSectionRegistration.GetAgentModeSections());
        AppendSection(builder, group, "coordinator", PromptSectionRegistration.GetCoordinatorModeSections());

        if (!includeKeywordSections) return;

        foreach (var type in Enum.GetValues<UserPromptKeywordType>()) {
            if (type == UserPromptKeywordType.None) continue;
            var content = KeywordSectionMapper.GetSectionContentForKeywordType(type);
            builder.Append("### ").Append(group).Append(":keyword:").Append(type).Append('\n');
            builder.Append(content ?? "<null>").Append('\n');
        }
    }

    private static void AppendSection(
        StringBuilder builder,
        string group,
        string bucket,
        IEnumerable<SystemPromptSection> sections) {
        foreach (var section in sections) {
            if (VolatileSections.Contains(section.Name)) continue;

            var content = section.Compute();
            builder.Append("### ").Append(group).Append(':').Append(bucket).Append(':')
                .Append(section.Name).Append('\n');
            builder.Append(content ?? "<null>").Append('\n');
        }
    }

    /// <summary>最小配置 — 所有可选信息缺失。</summary>
    private static SystemPromptProviderOptions MinimalOptions() => new();

    /// <summary>全量配置 — 固定值填满各段落依赖，保证输出与机器无关。</summary>
    private static SystemPromptProviderOptions RichOptions() => new() {
        IsAgentMode = true,
        IsCoordinatorMode = true,
        IsReplMode = true,
        LanguagePreference = "简体中文",
        ModelId = "snapshot-model",
        ModelName = "Snapshot Model",
        Version = "1.2.3",
        BuildTime = "2026-01-01",
        IsGitWorktree = true,
        AdditionalWorkdirs = ["/snapshot/extra"],
        EnabledTools = ["read", "write", "edit", "bash"],
        Tools = new ToolAvailability {
            Todo = true,
            Task = true,
            Team = true,
            SendMessage = true
        },
        EnableNumericLength = true,
        HasTokenBudget = true,
        ProjectRules = "项目规则快照",
        ExternalRules = [
            new ExternalRuleEntry { Name = "snapshot-rule", Content = "规则正文快照", SourcePath = "/snapshot/rule.md", AlwaysApply = true },
            new ExternalRuleEntry { Name = "glob-rule", Content = "glob 规则正文快照", SourcePath = "/snapshot/glob.md", Globs = "**/*.cs" },
        ],
        McpServers = ["snapshot-server"],
        IssuesExplainer = "问题解释快照",
        FeedbackChannel = "反馈渠道快照",
        ScratchpadPath = "/snapshot/scratchpad.md",
        AwaySummary = "离开期间的摘要快照",
        Companion = new CompanionInfo { Name = "同伴", Species = "猫" },
        CustomIntro = null,
        FileSystem = new global::Testing.Common.Services.InMemoryFileSystem(),
        Clock = new FakeClock(new DateTime(2026, 1, 15)),
    };

    /// <summary>固定时钟 — 让 simple_mode 等段落里的日期固定。</summary>
    private sealed class FakeClock(DateTime localNow) : IClockService {
        /// <inheritdoc />
        public TimeProvider TimeProvider => TimeProvider.System;
        /// <inheritdoc />
        public DateTime GetUtcNow() => localNow;
        /// <inheritdoc />
        public DateTime GetLocalNow() => localNow;
        /// <inheritdoc />
        public DateTimeOffset GetUtcNowOffset() => new(localNow);
    }
}
