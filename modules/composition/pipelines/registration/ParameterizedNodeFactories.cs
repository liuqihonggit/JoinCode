namespace JoinCode.Pipelines;

/// <summary>
/// 参数化节点工厂 — 「同一个泛型实现按消费点给不同参数」的节点（ADR 0178 D4 / TASK166 S3）。
/// <para>
/// 为什么需要这一层：<c>CrashSnapshotMiddleware&lt;TContext&gt;</c>、限流/重试/超时/熔断
/// 在 DI 里没有可解析的闭包类型（泛型参数与阈值都来自 profile 声明），无法靠
/// <c>sp.GetRequiredService&lt;T&gt;()</c> 装配。把它们收敛成「一个类表达一种参数」，
/// 装配层就只需要认识类名，不再认识 lambda。
/// </para>
/// <para>
/// 无参节点不在这里：它们由 <c>resources/composition/nodes/*.yaml</c> 的 <c>type:</c> 绑定，
/// 生成器直接产出 <c>sp.GetRequiredService&lt;T&gt;()</c>。本文件只放「必须带参数」的那批。
/// </para>
/// <para>
/// 工厂参数逐字沿用迁移前手写 lambda 的值（超时秒数、阈值、异常谓词），P1 不调参。
/// </para>
/// </summary>

/// <summary>节点 <c>chat-pipeline:stream-rate-limit-mw</c> 的工厂。</summary>
internal sealed class ChatStreamRateLimitNodeFactory : global::JoinCode.Abstractions.Parts.INodeFactory {
    /// <summary>装配该节点实例。</summary>
    /// <param name="services">装配期服务提供者。</param>
    /// <returns>节点实例。</returns>
    public object Create(IServiceProvider services) => DataDrivenPipelineComposition.CreateStreamRateLimit<ChatMiddlewareContext, ChatStreamEvent>(services, "chat-pipeline", NodeId.From("stream-rate-limit-mw"), 30, 60);
}

/// <summary>节点 <c>preprocess-analyze-pipeline:crash-snapshot-mw</c> 的工厂。</summary>
internal sealed class PreprocessAnalyzeCrashSnapshotNodeFactory : global::JoinCode.Abstractions.Parts.INodeFactory {
    /// <summary>装配该节点实例。</summary>
    /// <param name="services">装配期服务提供者。</param>
    /// <returns>节点实例。</returns>
    public object Create(IServiceProvider services) => DataDrivenPipelineComposition.CreateCrashSnapshot<PreprocessContext>(services, "preprocess-analyze-pipeline");
}

/// <summary>节点 <c>preprocess-prepare-pipeline:crash-snapshot-mw</c> 的工厂。</summary>
internal sealed class PreprocessPrepareCrashSnapshotNodeFactory : global::JoinCode.Abstractions.Parts.INodeFactory {
    /// <summary>装配该节点实例。</summary>
    /// <param name="services">装配期服务提供者。</param>
    /// <returns>节点实例。</returns>
    public object Create(IServiceProvider services) => DataDrivenPipelineComposition.CreateCrashSnapshot<PreprocessContext>(services, "preprocess-prepare-pipeline");
}

/// <summary>节点 <c>chatinit-pipeline:crash-snapshot-mw</c> 的工厂。</summary>
internal sealed class ChatinitCrashSnapshotNodeFactory : global::JoinCode.Abstractions.Parts.INodeFactory {
    /// <summary>装配该节点实例。</summary>
    /// <param name="services">装配期服务提供者。</param>
    /// <returns>节点实例。</returns>
    public object Create(IServiceProvider services) => DataDrivenPipelineComposition.CreateCrashSnapshot<ChatInitContext>(services, "chatinit-pipeline");
}

/// <summary>节点 <c>chatadmin-pipeline:crash-snapshot-mw</c> 的工厂。</summary>
internal sealed class ChatadminCrashSnapshotNodeFactory : global::JoinCode.Abstractions.Parts.INodeFactory {
    /// <summary>装配该节点实例。</summary>
    /// <param name="services">装配期服务提供者。</param>
    /// <returns>节点实例。</returns>
    public object Create(IServiceProvider services) => DataDrivenPipelineComposition.CreateCrashSnapshot<ChatAdminContext>(services, "chatadmin-pipeline");
}

/// <summary>节点 <c>compact-pipeline:crash-snapshot-mw</c> 的工厂。</summary>
internal sealed class CompactCrashSnapshotNodeFactory : global::JoinCode.Abstractions.Parts.INodeFactory {
    /// <summary>装配该节点实例。</summary>
    /// <param name="services">装配期服务提供者。</param>
    /// <returns>节点实例。</returns>
    public object Create(IServiceProvider services) => DataDrivenPipelineComposition.CreateCrashSnapshot<CompactContext>(services, "compact-pipeline");
}

/// <summary>节点 <c>permission-pipeline:crash-snapshot-mw</c> 的工厂。</summary>
internal sealed class PermissionCrashSnapshotNodeFactory : global::JoinCode.Abstractions.Parts.INodeFactory {
    /// <summary>装配该节点实例。</summary>
    /// <param name="services">装配期服务提供者。</param>
    /// <returns>节点实例。</returns>
    public object Create(IServiceProvider services) => DataDrivenPipelineComposition.CreateCrashSnapshot<PermissionCheckContext>(services, "permission-pipeline");
}

/// <summary>节点 <c>settings-pipeline:crash-snapshot-mw</c> 的工厂。</summary>
internal sealed class SettingsCrashSnapshotNodeFactory : global::JoinCode.Abstractions.Parts.INodeFactory {
    /// <summary>装配该节点实例。</summary>
    /// <param name="services">装配期服务提供者。</param>
    /// <returns>节点实例。</returns>
    public object Create(IServiceProvider services) => DataDrivenPipelineComposition.CreateCrashSnapshot<SettingsContext>(services, "settings-pipeline");
}

/// <summary>节点 <c>unified-spawn-pipeline:crash-snapshot-mw</c> 的工厂。</summary>
internal sealed class UnifiedSpawnCrashSnapshotNodeFactory : global::JoinCode.Abstractions.Parts.INodeFactory {
    /// <summary>装配该节点实例。</summary>
    /// <param name="services">装配期服务提供者。</param>
    /// <returns>节点实例。</returns>
    public object Create(IServiceProvider services) => DataDrivenPipelineComposition.CreateCrashSnapshot<UnifiedSpawnContext>(services, "unified-spawn-pipeline");
}

/// <summary>节点 <c>agent-dispose-pipeline:crash-snapshot-mw</c> 的工厂。</summary>
internal sealed class AgentDisposeCrashSnapshotNodeFactory : global::JoinCode.Abstractions.Parts.INodeFactory {
    /// <summary>装配该节点实例。</summary>
    /// <param name="services">装配期服务提供者。</param>
    /// <returns>节点实例。</returns>
    public object Create(IServiceProvider services) => DataDrivenPipelineComposition.CreateCrashSnapshot<AgentDisposeContext>(services, "agent-dispose-pipeline");
}

/// <summary>节点 <c>fork-pipeline:crash-snapshot-mw</c> 的工厂。</summary>
internal sealed class ForkCrashSnapshotNodeFactory : global::JoinCode.Abstractions.Parts.INodeFactory {
    /// <summary>装配该节点实例。</summary>
    /// <param name="services">装配期服务提供者。</param>
    /// <returns>节点实例。</returns>
    public object Create(IServiceProvider services) => DataDrivenPipelineComposition.CreateCrashSnapshot<ForkContext>(services, "fork-pipeline");
}

/// <summary>节点 <c>web-pipeline:crash-snapshot-mw</c> 的工厂。</summary>
internal sealed class WebCrashSnapshotNodeFactory : global::JoinCode.Abstractions.Parts.INodeFactory {
    /// <summary>装配该节点实例。</summary>
    /// <param name="services">装配期服务提供者。</param>
    /// <returns>节点实例。</returns>
    public object Create(IServiceProvider services) => DataDrivenPipelineComposition.CreateCrashSnapshot<WebContext>(services, "web-pipeline");
}

/// <summary>节点 <c>web-pipeline:web-timeout-mw</c> 的工厂。</summary>
internal sealed class WebTimeoutNodeFactory : global::JoinCode.Abstractions.Parts.INodeFactory {
    /// <summary>装配该节点实例。</summary>
    /// <param name="services">装配期服务提供者。</param>
    /// <returns>节点实例。</returns>
    public object Create(IServiceProvider services) => DataDrivenPipelineComposition.CreateTimeout<WebContext>(services, "web-pipeline", NodeId.From("web-timeout-mw"), 30);
}

/// <summary>节点 <c>web-pipeline:web-retry-mw</c> 的工厂。</summary>
internal sealed class WebRetryNodeFactory : global::JoinCode.Abstractions.Parts.INodeFactory {
    /// <summary>装配该节点实例。</summary>
    /// <param name="services">装配期服务提供者。</param>
    /// <returns>节点实例。</returns>
    public object Create(IServiceProvider services) => DataDrivenPipelineComposition.CreateRetry<WebContext>(services, "web-pipeline", NodeId.From("web-retry-mw"), 2, ex => ex is HttpRequestException or TimeoutException);
}

/// <summary>节点 <c>web-pipeline:web-circuit-breaker-mw</c> 的工厂。</summary>
internal sealed class WebCircuitBreakerNodeFactory : global::JoinCode.Abstractions.Parts.INodeFactory {
    /// <summary>装配该节点实例。</summary>
    /// <param name="services">装配期服务提供者。</param>
    /// <returns>节点实例。</returns>
    public object Create(IServiceProvider services) => DataDrivenPipelineComposition.CreateCircuitBreaker<WebContext>(services, "web-pipeline", NodeId.From("web-circuit-breaker-mw"), 5, 30);
}

/// <summary>节点 <c>shell-pipeline:crash-snapshot-mw</c> 的工厂。</summary>
internal sealed class ShellCrashSnapshotNodeFactory : global::JoinCode.Abstractions.Parts.INodeFactory {
    /// <summary>装配该节点实例。</summary>
    /// <param name="services">装配期服务提供者。</param>
    /// <returns>节点实例。</returns>
    public object Create(IServiceProvider services) => DataDrivenPipelineComposition.CreateCrashSnapshot<ShellPipelineContext>(services, "shell-pipeline");
}

/// <summary>节点 <c>skill-pipeline:crash-snapshot-mw</c> 的工厂。</summary>
internal sealed class SkillCrashSnapshotNodeFactory : global::JoinCode.Abstractions.Parts.INodeFactory {
    /// <summary>装配该节点实例。</summary>
    /// <param name="services">装配期服务提供者。</param>
    /// <returns>节点实例。</returns>
    public object Create(IServiceProvider services) => DataDrivenPipelineComposition.CreateCrashSnapshot<SkillContext>(services, "skill-pipeline");
}

/// <summary>节点 <c>skill-pipeline:skill-timeout-mw</c> 的工厂。</summary>
internal sealed class SkillTimeoutNodeFactory : global::JoinCode.Abstractions.Parts.INodeFactory {
    /// <summary>装配该节点实例。</summary>
    /// <param name="services">装配期服务提供者。</param>
    /// <returns>节点实例。</returns>
    public object Create(IServiceProvider services) => DataDrivenPipelineComposition.CreateTimeout<SkillContext>(services, "skill-pipeline", NodeId.From("skill-timeout-mw"), 60);
}

/// <summary>节点 <c>code-pipeline:crash-snapshot-mw</c> 的工厂。</summary>
internal sealed class CodeCrashSnapshotNodeFactory : global::JoinCode.Abstractions.Parts.INodeFactory {
    /// <summary>装配该节点实例。</summary>
    /// <param name="services">装配期服务提供者。</param>
    /// <returns>节点实例。</returns>
    public object Create(IServiceProvider services) => DataDrivenPipelineComposition.CreateCrashSnapshot<CodeContext>(services, "code-pipeline");
}

/// <summary>节点 <c>code-pipeline:code-timeout-mw</c> 的工厂。</summary>
internal sealed class CodeTimeoutNodeFactory : global::JoinCode.Abstractions.Parts.INodeFactory {
    /// <summary>装配该节点实例。</summary>
    /// <param name="services">装配期服务提供者。</param>
    /// <returns>节点实例。</returns>
    public object Create(IServiceProvider services) => DataDrivenPipelineComposition.CreateTimeout<CodeContext>(services, "code-pipeline", NodeId.From("code-timeout-mw"), 120);
}

/// <summary>节点 <c>dream-pipeline:crash-snapshot-mw</c> 的工厂。</summary>
internal sealed class DreamCrashSnapshotNodeFactory : global::JoinCode.Abstractions.Parts.INodeFactory {
    /// <summary>装配该节点实例。</summary>
    /// <param name="services">装配期服务提供者。</param>
    /// <returns>节点实例。</returns>
    public object Create(IServiceProvider services) => DataDrivenPipelineComposition.CreateCrashSnapshot<JoinCode.Dream.Pipeline.DreamContext>(services, "dream-pipeline");
}

/// <summary>节点 <c>tool-execution-pipeline:crash-snapshot-mw</c> 的工厂。</summary>
internal sealed class ToolExecutionCrashSnapshotNodeFactory : global::JoinCode.Abstractions.Parts.INodeFactory {
    /// <summary>装配该节点实例。</summary>
    /// <param name="services">装配期服务提供者。</param>
    /// <returns>节点实例。</returns>
    public object Create(IServiceProvider services) => DataDrivenPipelineComposition.CreateCrashSnapshotForToolExecution(services, "tool-execution-pipeline");
}

// ═══════════════════════════════════════════════════════════
// 结构性工厂：参数不是数值，而是「分类枚举 / 步骤 id / profile 快照」。
// 这些节点无法用 type: 绑定表达，也不该塞进 YAML 变成小 DSL（ADR 0178 备选方案里已否决过），
// 因此保留为显式类 —— 一个类只表达一种结构，装配层仍然只认识类名。
// ═══════════════════════════════════════════════════════════

/// <summary>节点 <c>prompt-assembly:always-prompt</c> 的工厂（按提示词分组聚合）。</summary>
internal sealed class AlwaysPromptNodeFactory : global::JoinCode.Abstractions.Parts.INodeFactory {
    /// <summary>装配该节点实例。</summary>
    /// <param name="services">装配期服务提供者。</param>
    /// <returns>节点实例。</returns>
    public object Create(IServiceProvider services) {
        var provider = services.GetRequiredService<ISystemPromptProvider>();
        var sections = provider.GetSections().ToArray();
        return new PromptSectionCategoryNode(NodeId.From("always-prompt"), PromptSectionGroup.Always, sections);
    }
}

/// <summary>节点 <c>prompt-assembly:agent-mode-prompt</c> 的工厂。</summary>
internal sealed class AgentModePromptNodeFactory : global::JoinCode.Abstractions.Parts.INodeFactory {
    /// <summary>装配该节点实例。</summary>
    /// <param name="services">装配期服务提供者。</param>
    /// <returns>节点实例。</returns>
    public object Create(IServiceProvider services) {
        var sections = global::Core.Prompts.PromptAssemblyPlanner
            .Apply(PromptSectionRegistration.GetAgentModeSections().ToArray());
        return new PromptSectionCategoryNode(NodeId.From("agent-mode-prompt"), PromptSectionGroup.AgentMode, sections.ToArray());
    }
}

/// <summary>节点 <c>prompt-assembly:coordinator-mode-prompt</c> 的工厂。</summary>
internal sealed class CoordinatorModePromptNodeFactory : global::JoinCode.Abstractions.Parts.INodeFactory {
    /// <summary>装配该节点实例。</summary>
    /// <param name="services">装配期服务提供者。</param>
    /// <returns>节点实例。</returns>
    public object Create(IServiceProvider services) {
        var sections = global::Core.Prompts.PromptAssemblyPlanner
            .Apply(PromptSectionRegistration.GetCoordinatorModeSections().ToArray());
        return new PromptSectionCategoryNode(NodeId.From("coordinator-mode-prompt"), PromptSectionGroup.CoordinatorMode, sections.ToArray());
    }
}

/// <summary>
/// Bash 防御链步骤工厂基类 —— 步骤实现由 <c>BashDefenseService</c> 持有，
/// 工厂只负责把「步骤 id」翻成一个可装配节点（顺序与开关仍来自 profile）。
/// </summary>
internal abstract class BashDefenseStepNodeFactory : global::JoinCode.Abstractions.Parts.INodeFactory {
    private readonly NodeId _stepId;

    /// <summary>绑定一个防御步骤 id。</summary>
    /// <param name="stepId">步骤 id（与 <c>bash-defense-chain</c> 节点 id 同名）。</param>
    protected BashDefenseStepNodeFactory(NodeId stepId) => _stepId = stepId;

    /// <summary>装配该步骤节点。</summary>
    /// <param name="services">装配期服务提供者。</param>
    /// <returns>步骤节点。</returns>
    public object Create(IServiceProvider services) =>
        services.GetRequiredService<Core.Hooks.Execution.Interception.Defense.BashDefenseService>().StepOf(_stepId);
}

/// <summary>节点 <c>bash-defense-chain:dangerous-command</c> 的工厂。</summary>
internal sealed class BashDangerousCommandStepNodeFactory : BashDefenseStepNodeFactory {
    /// <summary>绑定 dangerous-command 步骤。</summary>
    public BashDangerousCommandStepNodeFactory() : base(NodeId.From("dangerous-command")) { }
}

/// <summary>节点 <c>bash-defense-chain:strict-parse</c> 的工厂。</summary>
internal sealed class BashStrictParseStepNodeFactory : BashDefenseStepNodeFactory {
    /// <summary>绑定 strict-parse 步骤。</summary>
    public BashStrictParseStepNodeFactory() : base(NodeId.From("strict-parse")) { }
}

/// <summary>节点 <c>bash-defense-chain:platform-guard</c> 的工厂。</summary>
internal sealed class BashPlatformGuardStepNodeFactory : BashDefenseStepNodeFactory {
    /// <summary>绑定 platform-guard 步骤。</summary>
    public BashPlatformGuardStepNodeFactory() : base(NodeId.From("platform-guard")) { }
}

/// <summary>节点 <c>bash-defense-chain:redirect-whitelist</c> 的工厂。</summary>
internal sealed class BashRedirectWhitelistStepNodeFactory : BashDefenseStepNodeFactory {
    /// <summary>绑定 redirect-whitelist 步骤。</summary>
    public BashRedirectWhitelistStepNodeFactory() : base(NodeId.From("redirect-whitelist")) { }
}

/// <summary>节点 <c>bash-defense-chain:git-push-ci-guard</c> 的工厂。</summary>
internal sealed class BashGitPushCiGuardStepNodeFactory : BashDefenseStepNodeFactory {
    /// <summary>绑定 git-push-ci-guard 步骤。</summary>
    public BashGitPushCiGuardStepNodeFactory() : base(NodeId.From("git-push-ci-guard")) { }
}

/// <summary>节点 <c>bash-defense-chain:deletion-confirm</c> 的工厂。</summary>
internal sealed class BashDeletionConfirmStepNodeFactory : BashDefenseStepNodeFactory {
    /// <summary>绑定 deletion-confirm 步骤。</summary>
    public BashDeletionConfirmStepNodeFactory() : base(NodeId.From("deletion-confirm")) { }
}

/// <summary>节点 <c>bash-defense-chain:argv-hash</c> 的工厂。</summary>
internal sealed class BashArgvHashStepNodeFactory : BashDefenseStepNodeFactory {
    /// <summary>绑定 argv-hash 步骤。</summary>
    public BashArgvHashStepNodeFactory() : base(NodeId.From("argv-hash")) { }
}

/// <summary>
/// 写入防御链步骤工厂基类 —— 步骤实现由 <see cref="WriteDefenseService"/> 持有，
/// 工厂只负责把步骤 id 翻成可装配节点（顺序由 profile 消费点 <c>write-defense-chain</c> 决定）。
/// </summary>
internal abstract class WriteDefenseStepNodeFactory : global::JoinCode.Abstractions.Parts.INodeFactory {
    private readonly NodeId _stepId;

    /// <summary>绑定一个写入防御步骤 id。</summary>
    /// <param name="stepId">步骤 id（与 <c>write-defense-chain</c> 节点 id 同名）。</param>
    protected WriteDefenseStepNodeFactory(NodeId stepId) => _stepId = stepId;

    /// <summary>装配该步骤节点。</summary>
    /// <param name="services">装配期服务提供者。</param>
    /// <returns>步骤节点。</returns>
    public object Create(IServiceProvider services) =>
        services.GetRequiredService<WriteDefenseService>().StepOf(_stepId);
}

/// <summary>节点 <c>write-defense-chain:reject-unc-path</c> 的工厂。</summary>
internal sealed class WriteRejectUncPathStepNodeFactory : WriteDefenseStepNodeFactory {
    /// <summary>绑定 reject-unc-path 步骤。</summary>
    public WriteRejectUncPathStepNodeFactory() : base(NodeId.From("reject-unc-path")) { }
}

/// <summary>节点 <c>write-defense-chain:reject-platform-path</c> 的工厂。</summary>
internal sealed class WriteRejectPlatformPathStepNodeFactory : WriteDefenseStepNodeFactory {
    /// <summary>绑定 reject-platform-path 步骤。</summary>
    public WriteRejectPlatformPathStepNodeFactory() : base(NodeId.From("reject-platform-path")) { }
}

/// <summary>节点 <c>write-defense-chain:reject-notebook-edit</c> 的工厂。</summary>
internal sealed class WriteRejectNotebookEditStepNodeFactory : WriteDefenseStepNodeFactory {
    /// <summary>绑定 reject-notebook-edit 步骤。</summary>
    public WriteRejectNotebookEditStepNodeFactory() : base(NodeId.From("reject-notebook-edit")) { }
}

/// <summary>节点 <c>write-defense-chain:reject-identical-strings</c> 的工厂。</summary>
internal sealed class WriteRejectIdenticalStringsStepNodeFactory : WriteDefenseStepNodeFactory {
    /// <summary>绑定 reject-identical-strings 步骤。</summary>
    public WriteRejectIdenticalStringsStepNodeFactory() : base(NodeId.From("reject-identical-strings")) { }
}

/// <summary>节点 <c>write-defense-chain:resolve-sandbox</c> 的工厂。</summary>
internal sealed class WriteResolveSandboxStepNodeFactory : WriteDefenseStepNodeFactory {
    /// <summary>绑定 resolve-sandbox 步骤。</summary>
    public WriteResolveSandboxStepNodeFactory() : base(NodeId.From("resolve-sandbox")) { }
}

/// <summary>节点 <c>write-defense-chain:swarm-boundary-guard</c> 的工厂。</summary>
internal sealed class WriteSwarmBoundaryGuardStepNodeFactory : WriteDefenseStepNodeFactory {
    /// <summary>绑定 swarm-boundary-guard 步骤。</summary>
    public WriteSwarmBoundaryGuardStepNodeFactory() : base(NodeId.From("swarm-boundary-guard")) { }
}

/// <summary>节点 <c>write-defense-chain:check-team-mem-secrets</c> 的工厂。</summary>
internal sealed class WriteCheckTeamMemSecretsStepNodeFactory : WriteDefenseStepNodeFactory {
    /// <summary>绑定 check-team-mem-secrets 步骤。</summary>
    public WriteCheckTeamMemSecretsStepNodeFactory() : base(NodeId.From("check-team-mem-secrets")) { }
}

/// <summary>节点 <c>write-defense-chain:guard-meta-memory</c> 的工厂。</summary>
internal sealed class WriteGuardMetaMemoryStepNodeFactory : WriteDefenseStepNodeFactory {
    /// <summary>绑定 guard-meta-memory 步骤。</summary>
    public WriteGuardMetaMemoryStepNodeFactory() : base(NodeId.From("guard-meta-memory")) { }
}

/// <summary>节点 <c>write-defense-chain:validate-settings-edit</c> 的工厂。</summary>
internal sealed class WriteValidateSettingsEditStepNodeFactory : WriteDefenseStepNodeFactory {
    /// <summary>绑定 validate-settings-edit 步骤。</summary>
    public WriteValidateSettingsEditStepNodeFactory() : base(NodeId.From("validate-settings-edit")) { }
}

/// <summary>节点 <c>write-defense-chain:validate-keyword-sections-edit</c> 的工厂。</summary>
internal sealed class WriteValidateKeywordSectionsEditStepNodeFactory : WriteDefenseStepNodeFactory {
    /// <summary>绑定 validate-keyword-sections-edit 步骤。</summary>
    public WriteValidateKeywordSectionsEditStepNodeFactory() : base(NodeId.From("validate-keyword-sections-edit")) { }
}

/// <summary>节点 <c>write-defense-chain:validate-doctor-agent-edit</c> 的工厂。</summary>
internal sealed class WriteValidateDoctorAgentEditStepNodeFactory : WriteDefenseStepNodeFactory {
    /// <summary>绑定 validate-doctor-agent-edit 步骤。</summary>
    public WriteValidateDoctorAgentEditStepNodeFactory() : base(NodeId.From("validate-doctor-agent-edit")) { }
}

/// <summary>节点 <c>write-defense-chain:require-read-before-write</c> 的工厂。</summary>
internal sealed class WriteRequireReadBeforeWriteStepNodeFactory : WriteDefenseStepNodeFactory {
    /// <summary>绑定 require-read-before-write 步骤。</summary>
    public WriteRequireReadBeforeWriteStepNodeFactory() : base(NodeId.From("require-read-before-write")) { }
}

/// <summary>节点 <c>write-defense-chain:guard-stale-write</c> 的工厂。</summary>
internal sealed class WriteGuardStaleWriteStepNodeFactory : WriteDefenseStepNodeFactory {
    /// <summary>绑定 guard-stale-write 步骤。</summary>
    public WriteGuardStaleWriteStepNodeFactory() : base(NodeId.From("guard-stale-write")) { }
}

/// <summary>节点 <c>write-defense-chain:backup-before-write</c> 的工厂。</summary>
internal sealed class WriteBackupBeforeWriteStepNodeFactory : WriteDefenseStepNodeFactory {
    /// <summary>绑定 backup-before-write 步骤。</summary>
    public WriteBackupBeforeWriteStepNodeFactory() : base(NodeId.From("backup-before-write")) { }
}

/// <summary>
/// 命令分发分类节点工厂基类 —— <c>command-dispatch</c> 的 15 个节点由 <see cref="ChatCommandCategory"/>
/// 派生，节点 id 是 <c>{分类显示值}-command</c>。三个元素（id/枚举/命令集合）必须同源，
/// 所以一个类只钉住一个枚举值。
/// </summary>
internal abstract class CommandDispatchNodeFactory : global::JoinCode.Abstractions.Parts.INodeFactory {
    private readonly ChatCommandCategory _category;

    /// <summary>绑定一个命令分类。</summary>
    /// <param name="category">命令分类枚举。</param>
    protected CommandDispatchNodeFactory(ChatCommandCategory category) => _category = category;

    /// <summary>装配该分类节点。</summary>
    /// <param name="services">装配期服务提供者。</param>
    /// <returns>分类节点。</returns>
    public object Create(IServiceProvider services) {
        var categoryId = $"{_category.ToValue()}-command";
        var commands = services.GetRequiredService<ChatCommandRegistry>().GetByCategory(_category);
        return new CommandCategoryNode(NodeId.From(categoryId), _category, commands);
    }
}

/// <summary>节点 <c>command-dispatch:会话-command</c> 的工厂。</summary>
internal sealed class SessionCommandDispatchNodeFactory : CommandDispatchNodeFactory {
    /// <summary>绑定「会话」分类。</summary>
    public SessionCommandDispatchNodeFactory() : base(ChatCommandCategory.Session) { }
}

/// <summary>节点 <c>command-dispatch:模型-command</c> 的工厂。</summary>
internal sealed class ModelCommandDispatchNodeFactory : CommandDispatchNodeFactory {
    /// <summary>绑定「模型」分类。</summary>
    public ModelCommandDispatchNodeFactory() : base(ChatCommandCategory.Model) { }
}

/// <summary>节点 <c>command-dispatch:代码-command</c> 的工厂。</summary>
internal sealed class CodeCommandDispatchNodeFactory : CommandDispatchNodeFactory {
    /// <summary>绑定「代码」分类。</summary>
    public CodeCommandDispatchNodeFactory() : base(ChatCommandCategory.Code) { }
}

/// <summary>节点 <c>command-dispatch:工具-command</c> 的工厂。</summary>
internal sealed class ToolsCommandDispatchNodeFactory : CommandDispatchNodeFactory {
    /// <summary>绑定「工具」分类。</summary>
    public ToolsCommandDispatchNodeFactory() : base(ChatCommandCategory.Tools) { }
}

/// <summary>节点 <c>command-dispatch:配置-command</c> 的工厂。</summary>
internal sealed class ConfigCommandDispatchNodeFactory : CommandDispatchNodeFactory {
    /// <summary>绑定「配置」分类。</summary>
    public ConfigCommandDispatchNodeFactory() : base(ChatCommandCategory.Config) { }
}

/// <summary>节点 <c>command-dispatch:信息-command</c> 的工厂。</summary>
internal sealed class InfoCommandDispatchNodeFactory : CommandDispatchNodeFactory {
    /// <summary>绑定「信息」分类。</summary>
    public InfoCommandDispatchNodeFactory() : base(ChatCommandCategory.Info) { }
}

/// <summary>节点 <c>command-dispatch:系统-command</c> 的工厂。</summary>
internal sealed class SystemCommandDispatchNodeFactory : CommandDispatchNodeFactory {
    /// <summary>绑定「系统」分类。</summary>
    public SystemCommandDispatchNodeFactory() : base(ChatCommandCategory.System) { }
}

/// <summary>节点 <c>command-dispatch:认证-command</c> 的工厂。</summary>
internal sealed class AuthCommandDispatchNodeFactory : CommandDispatchNodeFactory {
    /// <summary>绑定「认证」分类。</summary>
    public AuthCommandDispatchNodeFactory() : base(ChatCommandCategory.Auth) { }
}

/// <summary>节点 <c>command-dispatch:智能体-command</c> 的工厂。</summary>
internal sealed class AgentCommandDispatchNodeFactory : CommandDispatchNodeFactory {
    /// <summary>绑定「智能体」分类。</summary>
    public AgentCommandDispatchNodeFactory() : base(ChatCommandCategory.Agent) { }
}

/// <summary>节点 <c>command-dispatch:任务-command</c> 的工厂。</summary>
internal sealed class TaskCommandDispatchNodeFactory : CommandDispatchNodeFactory {
    /// <summary>绑定「任务」分类。</summary>
    public TaskCommandDispatchNodeFactory() : base(ChatCommandCategory.Task) { }
}

/// <summary>节点 <c>command-dispatch:连接-command</c> 的工厂。</summary>
internal sealed class BridgeCommandDispatchNodeFactory : CommandDispatchNodeFactory {
    /// <summary>绑定「连接」分类。</summary>
    public BridgeCommandDispatchNodeFactory() : base(ChatCommandCategory.Bridge) { }
}

/// <summary>节点 <c>command-dispatch:平台-command</c> 的工厂。</summary>
internal sealed class PlatformCommandDispatchNodeFactory : CommandDispatchNodeFactory {
    /// <summary>绑定「平台」分类。</summary>
    public PlatformCommandDispatchNodeFactory() : base(ChatCommandCategory.Platform) { }
}

/// <summary>节点 <c>command-dispatch:社交-command</c> 的工厂。</summary>
internal sealed class SocialCommandDispatchNodeFactory : CommandDispatchNodeFactory {
    /// <summary>绑定「社交」分类。</summary>
    public SocialCommandDispatchNodeFactory() : base(ChatCommandCategory.Social) { }
}

/// <summary>节点 <c>command-dispatch:法律-command</c> 的工厂。</summary>
internal sealed class LawCommandDispatchNodeFactory : CommandDispatchNodeFactory {
    /// <summary>绑定「法律」分类。</summary>
    public LawCommandDispatchNodeFactory() : base(ChatCommandCategory.Law) { }
}

/// <summary>节点 <c>command-dispatch:其他-command</c> 的工厂。</summary>
internal sealed class OtherCommandDispatchNodeFactory : CommandDispatchNodeFactory {
    /// <summary>绑定「其他」分类。</summary>
    public OtherCommandDispatchNodeFactory() : base(ChatCommandCategory.Other) { }
}

/// <summary>
/// 节点 <c>query-pipeline:crash-snapshot-mw</c> 的工厂。
/// <para>
/// 这条与 <see cref="DataDrivenPipelineComposition"/> 内的 <c>QueryParameterFactories</c> 并存，
/// 是**有意**的：profile 切换时 <c>ResolveChain</c> 必须按目标 profile 建链（那里直接调泛型工厂），
/// 而工厂目录只服务「当前 profile」的默认解析。两者参数相同，故行为一致。
/// </para>
/// </summary>
internal sealed class QueryCrashSnapshotNodeFactory : global::JoinCode.Abstractions.Parts.INodeFactory {
    /// <summary>装配该节点实例。</summary>
    /// <param name="services">装配期服务提供者。</param>
    /// <returns>节点实例。</returns>
    public object Create(IServiceProvider services) =>
        DataDrivenPipelineComposition.CreateCrashSnapshot<QueryMiddlewareContext>(
            services, "query-pipeline", services.GetRequiredService<IProfileManager>().Current);
}

/// <summary>节点 <c>query-pipeline:query-rate-limit-mw</c> 的工厂（默认 60 次 / 60 秒，可被 profile config 覆盖）。</summary>
internal sealed class QueryRateLimitNodeFactory : global::JoinCode.Abstractions.Parts.INodeFactory {
    /// <summary>装配该节点实例。</summary>
    /// <param name="services">装配期服务提供者。</param>
    /// <returns>节点实例。</returns>
    public object Create(IServiceProvider services) =>
        DataDrivenPipelineComposition.CreateRateLimit<QueryMiddlewareContext>(
            services, "query-pipeline", NodeId.From("query-rate-limit-mw"), 60, 60,
            services.GetRequiredService<IProfileManager>().Current);
}
