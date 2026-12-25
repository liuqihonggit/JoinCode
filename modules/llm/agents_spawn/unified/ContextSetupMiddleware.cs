namespace Core.Agents;

/// <summary>
/// 上下文构建中间件 — 构建 SubAgentOptions（不含 Spawn 调用，Spawn 移到 LifecycleSpawnMiddleware）
/// 统一管道版本：主代理 no-op，路径 B（SubOptions 已存在）no-op
/// </summary>
public sealed partial class ContextSetupMiddleware : ServiceEntity, IUnifiedSpawnMiddleware {

    /// <summary>
    /// 构造 ContextSetupMiddleware 实例，注入子代理上下文访问器及可选依赖
    /// </summary>
    public ContextSetupMiddleware(ISubAgentContextAccessor subAgentContextAccessor, IFileStateCache? fileStateCache = null, IServiceProvider? serviceProvider = null, IModelConfigLoader? modelConfigLoader = null, ILogger<ContextSetupMiddleware>? logger = null) {
        _subAgentContextAccessor = subAgentContextAccessor;
        _serviceProvider = serviceProvider;
        _modelConfigLoader = modelConfigLoader;
        _logger = logger;
    }
    private readonly ISubAgentContextAccessor _subAgentContextAccessor;
    private readonly IServiceProvider? _serviceProvider;
    private readonly IModelConfigLoader? _modelConfigLoader;
    private readonly ILogger<ContextSetupMiddleware>? _logger;

    /// <summary>中间件错误处理策略：向上传播</summary>
    public ErrorBehavior OnError => ErrorBehavior.Propagate;

    /// <summary>
    /// 执行上下文构建：主代理或路径 B 跳过；路径 A 组装 SubAgentOptions 并设置到上下文
    /// </summary>
    /// <param name="context">统一 Spawn 上下文</param>
    /// <param name="next">下一个中间件委托</param>
    /// <param name="ct">取消令牌</param>
    public async Task InvokeAsync(UnifiedSpawnContext context, MiddlewareDelegate<UnifiedSpawnContext> next, CancellationToken ct) {
        if (context.IsMainAgent || context.SpawnOptions is null || context.SubOptions is not null) {
            await next(context, ct).ConfigureAwait(false);
            return;
        }

        var cacheSafeParams = BuildFilteredCacheSafeParams(context.Definition);
        context.CacheSafeParams = cacheSafeParams;

        var skills = context.Definition?.Skills;
        MessageList? initialMessageList = null;
        if (skills is not null && skills.Count > 0 && _serviceProvider is not null) {
            initialMessageList = await BuildSkillPreloadMessageListAsync(skills, ct).ConfigureAwait(false);
        }
        initialMessageList = MergeConversationSnapshot(initialMessageList, context.SpawnOptions.ConversationSnapshot);

        var isBackground = context.SpawnOptions.RunInBackground;

        var subOptions = new SubAgentOptions {
            Role = context.SpawnOptions.Role,
            Variant = context.SpawnOptions.Variant,
            AdditionalInstructions = context.SpawnOptions.Prompt,
            ModelName = ResolveSubagentModel(context),
            Temperature = context.Definition?.Temperature ?? 0.7f,
            DisplayName = context.SpawnOptions.Name ?? context.SpawnOptions.Description ?? BotNameGenerator.Generate(),
            SystemPrompt = context.SystemPrompt,
            // 后台 spawn 保留调用方已有工具集，只剔除交互工具；未指定工具集时使用后台默认白名单。
            // 不能无条件收敛默认白名单：会丢掉调用方显式授权的 Git 等工具。
            Tools = BuildToolFilter(context, isBackground),
            PreloadSkills = context.Definition?.Skills ?? [],
            PermissionMode = isBackground
                ? BackgroundExecutionPolicy.ModeValue
                : context.SpawnOptions.PermissionMode ?? context.Definition?.PermissionMode,
            InitialPrompt = context.Definition?.InitialPrompt,
            CriticalSystemReminder = context.Definition?.CriticalSystemReminder,
            InitialMessageList = initialMessageList,
            WorktreePath = context.SpawnOptions.Cwd ?? _subAgentContextAccessor.Current?.WorktreePath,
            SubagentName = context.SpawnOptions.Name ?? context.Definition?.DisplayId,
            IsBuiltIn = !string.IsNullOrEmpty(context.Definition?.SourcePath),
            ProgressTracker = context.ProgressTracker,
            CacheSafeParams = cacheSafeParams,
            Effort = context.SpawnOptions.Effort,
            GoalId = context.SpawnOptions.GoalId,
            GraphNodeId = context.SpawnOptions.GraphNodeId,
            TokenBudget = context.SpawnOptions.TokenBudget,
            FreshContext = context.SpawnOptions.FreshContext,
            SwarmContext = context.SpawnOptions.SwarmContext,
        };

        context.ResolvedSubOptions = subOptions;

        await next(context, ct).ConfigureAwait(false);
    }

    /// <summary>计算子代理工具过滤集 — 后台模式保留调用方工具并剔除交互工具，未指定时用后台默认白名单。</summary>
    private ToolFilter BuildToolFilter(UnifiedSpawnContext context, bool isBackground) {
        if (context.SpawnOptions is not { } spawnOptions)
            throw new InvalidOperationException("SpawnOptions 未设置时不应构建 ToolFilter");

        var mergedAllowedTools = MergeAllowedTools(spawnOptions.AllowedTools, context.Definition?.Tools);
        // DSG068：子代理工具域一律扣除 46 个 ctl 控制面工具（主代理专属），调用方无法扩大。
        var mergedDeniedTools = JoinCode.Abstractions.Tools.ToolPermissionsManifest.LoadDefault()
            .MergeSubAgentDenied(MergeDeniedTools(spawnOptions.DeniedTools, context.Definition?.DisallowedTools));
        var backgroundAllowedTools = BackgroundExecutionPolicy.PreserveToolsExceptDenied(mergedAllowedTools);

        return new ToolFilter {
            Allowed = isBackground
                ? backgroundAllowedTools.Count > 0 ? backgroundAllowedTools : [.. BackgroundExecutionPolicy.AllowedTools]
                : mergedAllowedTools ?? [],
            Denied = isBackground
                ? BackgroundExecutionPolicy.MergeDeniedTools(mergedDeniedTools)
                : mergedDeniedTools
        };
    }

    /// <summary>
    /// 解析子代理最终生效模型 — 对齐 TS 原版 getAgentModel
    /// <para>优先级链: JCC_SUBAGENT_MODEL 环境变量 > SpawnOptions.Model > Definition.ModelName > inherit/父级模型</para>
    /// <para>"inherit" 关键字(不区分大小写)显式继承父线程模型,对齐 TS 原版 getDefaultSubagentModel</para>
    /// <para>null/空 也视为继承父级(隐式 inherit,与 JoinCode 默认 'inherit' 语义一致)</para>
    /// <para>Bedrock 跨区域前缀继承: 若父模型有区域前缀且 provider 是 Bedrock,子代理模型继承相同前缀</para>
    /// </summary>
    private string? ResolveSubagentModel(UnifiedSpawnContext context) =>
        ResolveSubagentModel(context, _subAgentContextAccessor, _modelConfigLoader);

    /// <summary>
    /// 解析子代理最终生效模型（DSG069 共享给 PromptBuildingMiddleware，确保提示词选择与实际生效模型一致）。
    /// </summary>
    internal static string? ResolveSubagentModel(
        UnifiedSpawnContext context, ISubAgentContextAccessor? subAgentContextAccessor, IModelConfigLoader? modelConfigLoader) {
        var envModel = Environment.GetEnvironmentVariable(JccEnvVar.SubagentModel.ToValue());
        if (!string.IsNullOrEmpty(envModel))
            return envModel;

        var parentModel = subAgentContextAccessor?.Current?.CacheSafeParams?.ModelId;
        var (parentRegionPrefix, isBedrockProvider) = AnalyzeParentProvider(parentModel, modelConfigLoader);

        return SubAgentModelResolver.ResolveModelWithBedrock(
            context.SpawnOptions?.Model,
            context.Definition?.ModelName,
            parentModel,
            parentRegionPrefix,
            isBedrockProvider);
    }

    /// <summary>
    /// 分析父模型对应的 provider — 提取 Bedrock 区域前缀并判断是否是 Bedrock
    /// <para>对齐 TS 原版 getBedrockRegionPrefix(parentModel) + getAPIProvider() === 'bedrock'</para>
    /// <para>无 IModelConfigLoader 或父模型未识别 provider 时,isBedrockProvider=false(不应用前缀)</para>
    /// </summary>
    private static (string? parentRegionPrefix, bool isBedrockProvider) AnalyzeParentProvider(
        string? parentModel, IModelConfigLoader? modelConfigLoader) {
        if (string.IsNullOrEmpty(parentModel))
            return (null, false);

        var parentRegionPrefix = BedrockModelHelper.GetBedrockRegionPrefix(parentModel);
        if (parentRegionPrefix is null)
            return (null, false);

        if (modelConfigLoader is null)
            return (parentRegionPrefix, false);

        var providerName = modelConfigLoader.FindProviderByModelId(parentModel);
        if (string.IsNullOrEmpty(providerName))
            return (parentRegionPrefix, false);

        var vendor = VendorKindExtensions.FromValue(providerName);
        return (parentRegionPrefix, vendor == VendorKind.Bedrock);
    }

    /// <summary>
    /// 构建 skill 预加载消息列表 — 对齐 TS 原版 skills 字段: spawn 时预加载 skill 内容到 initialMessages
    /// </summary>
    private async Task<MessageList> BuildSkillPreloadMessageListAsync(List<string> skills, CancellationToken ct) {
        var messageList = new MessageList();
        var skillService = _serviceProvider?.GetService<ISkillService>();
        if (skillService is null)
            return messageList;
        foreach (var skillName in skills) {
            if (string.IsNullOrWhiteSpace(skillName))
                continue;

            try {
                var skill = await skillService.GetSkillAsync(skillName, ct).ConfigureAwait(false);
                if (skill is null)
                    continue;

                var content = skill.Steps is not null && skill.Steps.Count > 0
                    ? skill.Steps[0].Prompt
                    : skill.ContentTemplate;
                if (!string.IsNullOrWhiteSpace(content)) {
                    messageList.AddUserMessage($"[Skill: {skillName}]\n{content}");
                }
            } catch (Exception ex) {
                _logger?.LogWarning(ex, "[ContextSetupMiddleware] 预加载 skill {SkillName} 失败", skillName);
            }
        }
        return messageList;
    }

    /// <summary>合并 skill 预加载与子代理历史快照 — 快照消息按原顺序追加，保证停止/重启可续接思考记录。</summary>
    private static MessageList? MergeConversationSnapshot(
        MessageList? skillPreload,
        IReadOnlyList<ApiMessageDocument>? snapshot) {
        if (snapshot is null || snapshot.Count == 0)
            return skillPreload;

        var merged = skillPreload ?? new MessageList();
        foreach (var doc in snapshot) {
            var role = Enum.TryParse<MessageRole>(doc.Role, ignoreCase: true, out var parsed)
                ? parsed
                : MessageRole.User;
            merged.Add(new ApiMessage(role, doc.Content));
        }
        return merged;
    }

    private CacheSafeParams? BuildFilteredCacheSafeParams(
        JoinCode.Abstractions.Prompts.ToolPrompts.AgentDefinition? definition) {
        var parentParams = _subAgentContextAccessor.Current?.CacheSafeParams;
        if (parentParams is null) return null;

        var cloned = parentParams.Clone();

        var userContext = cloned.UserContext;
        if (definition?.OmitProjectRules == true) {
            userContext = FilterKey(userContext, ClaudeCompatConstants.ContextKeyProjectRules);
        }

        var systemContext = cloned.SystemContext;
        if (definition?.OmitGitStatus == true) {
            systemContext = FilterKey(systemContext, "gitStatus");
        }

        return new CacheSafeParams {
            RenderedSystemPrompt = cloned.RenderedSystemPrompt,
            ModelId = cloned.ModelId,
            ToolNames = cloned.ToolNames,
            UserContext = userContext,
            SystemContext = systemContext,
            ContentReplacementState = cloned.ContentReplacementState
        };
    }

    private static Dictionary<string, string> FilterKey(Dictionary<string, string> dict, string key) {
        var filtered = new Dictionary<string, string>(dict);
        filtered.Remove(key);
        return filtered;
    }

    /// <summary>
    /// 合并调用方与 AgentDefinition 的工具域 — 两处都指定时必须取交集，调用方不能扩大定义域。
    /// <para>空集合表示"未指定"（沿用对方）；交集为空时写入 <see cref="ToolDomainConstants.NoToolsPermitted"/>，
    /// 不能返回空列表 —— 空列表在过滤层表示"不限制"，会反向放大权限。</para>
    /// </summary>
    private static List<string>? MergeAllowedTools(IEnumerable<string>? callerTools, List<string>? definitionTools) {
        var caller = NormalizeToolNames(callerTools);
        var definition = NormalizeToolNames(definitionTools);

        if (caller.Count == 0) return definition.Count == 0 ? null : definition;
        if (definition.Count == 0) return caller;

        var definitionSet = new HashSet<string>(definition, StringComparer.OrdinalIgnoreCase);
        var intersection = caller.Where(definitionSet.Contains).ToList();
        return intersection.Count > 0 ? intersection : [ToolDomainConstants.NoToolsPermitted];
    }

    private static List<string> NormalizeToolNames(IEnumerable<string>? tools) =>
        tools is null ? [] : [.. tools.Where(static name => !string.IsNullOrWhiteSpace(name))];

    /// <summary>合并调用方拒绝工具与 AgentDefinition 拒绝工具 — 调用方（后台策略）优先但两者都保留。</summary>
    private static List<string> MergeDeniedTools(IEnumerable<string>? callerTools, List<string>? definitionTools) {
        var merged = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (definitionTools is not null)
            merged.UnionWith(definitionTools);
        if (callerTools is not null)
            merged.UnionWith(callerTools);
        return [.. merged];
    }
}