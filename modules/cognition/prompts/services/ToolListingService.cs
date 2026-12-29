namespace Core.Prompts.Services;

/// <summary>
/// 工具列表注入服务 — 对齐 TS agent_listing_delta / skill_listing 附件
/// 通过 SystemReminderManager 注入 Agent/Skill 列表到 system-reminder 标签
/// 增量机制：只发送新增/移除的列表项，避免重复注入
/// </summary>
public sealed partial class ToolListingService : ServiceEntity {

    /// <summary>
    /// 构造工具列表注入服务。
    /// </summary>
    /// <param name="reminderManager">系统提醒管理器。</param>
    /// <param name="agentProvider">Agent 定义提供者，可选。</param>
    /// <param name="roleRegistry">Agent 角色注册表，可选。</param>
    /// <param name="serviceProvider">服务提供者，用于懒解析 ISkillService，可选。</param>
    /// <param name="logger">日志记录器，可选。</param>
    public ToolListingService(ISystemReminderManager reminderManager, IAgentDefinitionProvider? agentProvider = null, JoinCode.Abstractions.Interfaces.IAgentRoleRegistry? roleRegistry = null, IServiceProvider? serviceProvider = null, ILogger<ToolListingService>? logger = null) {
        _reminderManager = reminderManager;
        _agentProvider = agentProvider;
        _roleRegistry = roleRegistry;
        _serviceProvider = serviceProvider;
        _logger = logger;
    }
    private readonly ISystemReminderManager _reminderManager;
    private readonly IAgentDefinitionProvider? _agentProvider;
    private readonly JoinCode.Abstractions.Interfaces.IAgentRoleRegistry? _roleRegistry;
    private readonly IServiceProvider? _serviceProvider;
    private readonly ILogger<ToolListingService>? _logger;

    /// <summary>
    /// 增量追踪：已宣布的 Agent 类型集合
    /// </summary>
    private HashSet<string> _announcedAgentTypes = [];

    /// <summary>
    /// 增量追踪：已发送的 Skill 名称集合
    /// </summary>
    private HashSet<string> _sentSkillNames = [];

    /// <summary>上次注入的词表签名（标签+计数）；变化时才重新附带引导，避免每轮刷屏</summary>
    private string? _lastTagVocabularySignature;

    /// <summary>
    /// 注入 Agent 列表（增量） — 对齐 TS getAgentListingDeltaAttachment
    /// 计算当前 Agent 列表与已宣布列表的差量，只发送新增/移除的项
    /// </summary>
    public async Task InjectAgentListingAsync(string? workingDirectory = null, CancellationToken ct = default) {
        var agents = await ResolveAgentDefinitionsAsync(workingDirectory, ct).ConfigureAwait(false);
        if (agents is null || agents.Count == 0) return;

        var currentTypes = new HashSet<string>(agents.Select(a => a.DisplayId));

        var added = agents.Where(a => !_announcedAgentTypes.Contains(a.DisplayId)).ToList();

        // 计算增量：移除的 Agent
        var removed = _announcedAgentTypes.Where(t => !currentTypes.Contains(t)).ToList();

        if (added.Count == 0 && removed.Count == 0) return;

        var isInitial = _announcedAgentTypes.Count == 0;
        var content = BuildAgentListingContent(added, removed, isInitial);

        // 更新追踪集合
        _announcedAgentTypes = currentTypes;

        await _reminderManager.AddReminderAsync("agent-listing", content, priority: 50, ct: ct).ConfigureAwait(false);

        _logger?.LogDebug("[ToolListing] Agent 列表已注入: {Added} 新增, {Removed} 移除, 初始={IsInitial}",
            added.Count, removed.Count, isInitial);
    }

    private async Task<List<JoinCode.Abstractions.Prompts.ToolPrompts.AgentDefinition>?> ResolveAgentDefinitionsAsync(string? workingDirectory, CancellationToken ct) {
        if (_roleRegistry is not null) {
            var profiles = _roleRegistry.GetAllProfiles();
            return profiles.Select(p => new JoinCode.Abstractions.Prompts.ToolPrompts.AgentDefinition {
                Role = p.Role,
                Variant = p.Variant,
                WhenToUse = p.WhenToUse,
                Description = p.Description,
                Tools = p.AllowedTools?.ToList() ?? [],
                DisallowedTools = p.DisallowedTools?.ToList() ?? [],
                IsBackground = p.IsBackground,
                OmitProjectRules = p.OmitProjectRules,
                OmitGitStatus = p.OmitGitStatus,
                PermissionMode = p.PermissionMode,
            }).ToList();
        }

        if (_agentProvider is not null) {
            return await _agentProvider.GetAgentDefinitionsAsync(workingDirectory, ct).ConfigureAwait(false);
        }

        return null;
    }

    private static string BuildAgentListingContent(List<JoinCode.Abstractions.Prompts.ToolPrompts.AgentDefinition> added, List<string> removed, bool isInitial) {
        var sb = new System.Text.StringBuilder();

        if (isInitial) {
            sb.AppendLine("可用代理类型及其可访问的工具：");
        } else if (added.Count > 0) {
            sb.AppendLine("新增代理类型：");
        }

        foreach (var agent in added) {
            var toolsDesc = AgentToolSection.GetToolsDescription(agent);
            sb.AppendLine($"- {agent.DisplayId}: {agent.WhenToUse} (工具: {toolsDesc})");
        }

        if (removed.Count > 0 && !isInitial) {
            sb.AppendLine();
            sb.AppendLine($"已移除代理类型：{string.Join(", ", removed)}");
        }

        return sb.ToString().TrimEnd();
    }

    /// <summary>
    /// 注入 Skill 列表（增量） — 对齐 TS getSkillListingAttachments
    /// 只发送新增的 Skill，已发送的不重复
    /// 使用 SkillDescriptionTruncator.FormatSkillsWithinBudget 进行预算内截断
    /// </summary>
    public async Task InjectSkillListingAsync(int? contextWindowTokens = null, CancellationToken ct = default) {
        var skillService = _serviceProvider?.GetService<ISkillService>();
        if (skillService is null) return;

        var skills = await skillService.GetAvailableSkillsAsync(ct).ConfigureAwait(false);
        if (skills.Count == 0) return;

        // 过滤掉禁止模型自动调用的技能
        var visibleSkills = skills.Where(s => !s.DisableModelInvocation).ToList();

        // 计算增量：只发送新增的 Skill
        var newSkills = visibleSkills.Where(s => !_sentSkillNames.Contains(s.Name)).ToList();
        if (newSkills.Count == 0) return;

        var isInitial = _sentSkillNames.Count == 0;

        // 对齐 TS formatCommandsWithinBudget: 预算内截断
        var formattedList = SkillDescriptionTruncator.FormatSkillsWithinBudget(newSkills, contextWindowTokens);

        var sb = new System.Text.StringBuilder();

        if (isInitial) {
            sb.AppendLine("可用技能列表：");
        }

        sb.Append(formattedList);
        AppendTagGuidance(sb, visibleSkills);

        // 标记已发送的技能
        foreach (var skill in newSkills) {
            _sentSkillNames.Add(skill.Name);
        }

        var content = sb.ToString().TrimEnd();
        await _reminderManager.AddReminderAsync("skill-listing", content, priority: 45, ct: ct).ConfigureAwait(false);

        _logger?.LogDebug("[ToolListing] Skill 列表已注入: {NewSkills} 新增, 初始={IsInitial}",
            newSkills.Count, isInitial);
    }

    /// <summary>
    /// 在技能清单后附带受控词表摘要与写入指令（ADR 0264 D6）—
    /// 不依赖模型主动调用 skill-creator，直接新建/修改 SKILL.md 时也能看到最小约束；
    /// 受 SkillCatalog/SkillTagDiscovery 开关控制，词表未变化时不重复注入。
    /// </summary>
    private void AppendTagGuidance(System.Text.StringBuilder sb, IReadOnlyList<SkillDefinition> skills) {
        if (!JccFeatureFlags.SkillCatalogEnabled || !JccFeatureFlags.SkillTagDiscoveryEnabled) return;

        var vocabulary = SkillTagVocabulary.Build(skills);
        if (vocabulary.Count == 0) return;

        var signature = string.Join('|', vocabulary.Select(v => $"{v.Tag}:{v.Count}"));
        if (string.Equals(signature, _lastTagVocabularySignature, StringComparison.Ordinal)) return;
        _lastTagVocabularySignature = signature;

        sb.AppendLine();
        foreach (var line in SkillTagVocabulary.BuildGuidanceLines(vocabulary)) {
            sb.AppendLine(line);
        }
    }

    /// <summary>
    /// 重置追踪状态（新会话时调用）
    /// </summary>
    public void Reset() {
        _announcedAgentTypes = [];
        _sentSkillNames = [];
        _lastTagVocabularySignature = null;
    }

}