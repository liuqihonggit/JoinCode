namespace Core.Agents;


/// <summary>
/// Agent 角色注册表 — 管理 AgentRoleProfile 的注册和查询
/// 内置 Profile 在静态构造时注册，用户/项目自定义 Profile 通过 IAgentDefinitionProvider 运行时追加
/// </summary>
public sealed class AgentRoleProfileRegistry : ServiceEntity, IAgentRoleRegistry {
    private readonly IAgentDefinitionProvider? _definitionProvider;
    private readonly AgentRoleDeclaration _roleDeclaration;
    private readonly ILogger<AgentRoleProfileRegistry>? _logger;
    private RoleRegistrySnapshot _snapshot = RoleRegistrySnapshot.Empty;
    private int _customLoaded;

    /// <summary>
    /// 单一不可变快照 — Profiles 是唯一数据源，ProfileMap/RoleIndex 从它派生
    /// </summary>
    private readonly record struct ProfileKey(AgentRole Role, ExecutorVariant? Variant);

    private sealed record RoleRegistrySnapshot(
        ImmutableList<AgentRoleProfile> Profiles,
        FrozenDictionary<ProfileKey, AgentRoleProfile> ProfileMap,
        FrozenDictionary<AgentRole, ImmutableList<AgentRoleProfile>> RoleIndex) {
        /// <summary>空快照</summary>
        public static RoleRegistrySnapshot Empty { get; } = Build([]);
        /// <summary>从 profiles 构建快照（唯一数据源 → 派生 ProfileMap + RoleIndex）</summary>
        public static RoleRegistrySnapshot Build(ImmutableList<AgentRoleProfile> profiles) => new(
            profiles,
            BuildProfileMap(profiles),
            BuildRoleIndex(profiles));
    }

    /// <summary>
    /// 构造 AgentRoleProfileRegistry 实例，注入可选的定义提供者与日志器
    /// </summary>
    public AgentRoleProfileRegistry(
        IAgentDefinitionProvider? definitionProvider = null,
        ILogger<AgentRoleProfileRegistry>? logger = null,
        AgentRoleDeclaration? roleDeclaration = null) {
        _definitionProvider = definitionProvider;
        _logger = logger;
        _roleDeclaration = roleDeclaration ?? AgentRoleDeclaration.AllEnabled;
    }

    /// <summary>
    /// 注册内置角色 Profile — 由 AgentRolesPlugin 在 InitializeAsync 中调用(ADR 0098 万物皆插件)
    /// </summary>
    public void RegisterBuiltInProfiles() {
        // TASK100 S3：profile 消费点 agent-roles 决定启用集合；未声明的角色不登记。
        var profiles = BuildBuiltInProfiles()
            .Where(profile => _roleDeclaration.IsEnabled(AgentRoleNodes.NodeIdOf(profile)))
            .ToList();
        Diag.WriteLine($"[ROLES] built-in enabled: {string.Join(", ", profiles.Select(AgentRoleNodes.NodeIdOf))}");
        while (true) {
            var current = _snapshot;
            var updated = RoleRegistrySnapshot.Build(current.Profiles.AddRange(profiles));
            if (Interlocked.CompareExchange(ref _snapshot, updated, current) == current) return;
        }
    }

    /// <summary>
    /// 撤销内置角色 Profile — 插件卸载时调用
    /// </summary>
    public void UnregisterBuiltInProfiles() {
        var builtIn = BuildBuiltInProfiles().ToHashSet();
        while (true) {
            var current = _snapshot;
            var updated = RoleRegistrySnapshot.Build(current.Profiles.RemoveAll(p => builtIn.Contains(p)));
            if (Interlocked.CompareExchange(ref _snapshot, updated, current) == current) return;
        }
    }

    /// <summary>
    /// 注册单个角色 Profile，更新索引映射
    /// </summary>
    /// <param name="profile">要注册的角色 Profile</param>
    public void Register(AgentRoleProfile profile) {
        while (true) {
            var current = _snapshot;
            var updated = RoleRegistrySnapshot.Build(current.Profiles.Add(profile));
            if (Interlocked.CompareExchange(ref _snapshot, updated, current) == current) return;
        }
    }

    /// <summary>
    /// 按角色与变体获取角色 Profile
    /// </summary>
    /// <param name="role">代理角色</param>
    /// <param name="variant">执行变体（可选）</param>
    /// <returns>匹配的角色 Profile；未找到时返回 null</returns>
    public AgentRoleProfile? GetProfile(AgentRole role, ExecutorVariant? variant = null) {
        EnsureCustomLoaded();
        return _snapshot.ProfileMap.TryGetValue(new ProfileKey(role, variant), out var profile) ? profile : null;
    }

    /// <summary>
    /// 获取所有已注册角色 Profile
    /// </summary>
    /// <returns>角色 Profile 集合</returns>
    public IEnumerable<AgentRoleProfile> GetAllProfiles() {
        EnsureCustomLoaded();
        return _snapshot.Profiles;
    }

    /// <summary>
    /// 按角色获取其下所有变体的 Profile
    /// </summary>
    /// <param name="role">代理角色</param>
    /// <returns>该角色下的所有 Profile</returns>
    public IEnumerable<AgentRoleProfile> GetProfilesByRole(AgentRole role) {
        EnsureCustomLoaded();
        return _snapshot.RoleIndex.TryGetValue(role, out var list) ? list : [];
    }

    /// <summary>
    /// 获取所有可用的执行变体
    /// </summary>
    /// <returns>去重并排序后的执行变体集合</returns>
    public IEnumerable<ExecutorVariant> GetAvailableVariants() {
        EnsureCustomLoaded();
        return _snapshot.Profiles
            .Where(p => p.Variant.HasValue)
            .Select(p => p.Variant.GetValueOrDefault())
            .Distinct()
            .OrderBy(v => v);
    }

    /// <summary>
    /// 清除自定义 Profile 缓存，重置为内置 Profile
    /// </summary>
    public void ClearCache() {
        Interlocked.Exchange(ref _customLoaded, 0);
        var builtIn = BuildBuiltInProfiles();
        while (true) {
            var current = _snapshot;
            var updated = RoleRegistrySnapshot.Build([.. builtIn]);
            if (Interlocked.CompareExchange(ref _snapshot, updated, current) == current) break;
        }
        _logger?.LogDebug("AgentRoleProfileRegistry 缓存已清除");
    }

    /// <inheritdoc />
    public override void Dispose() => base.Dispose();

    private void EnsureCustomLoaded() {
        if (Volatile.Read(ref _customLoaded) != 0 || _definitionProvider is null) return;
        if (Interlocked.CompareExchange(ref _customLoaded, 1, 0) != 0) return;

        try {
            var definitions = _definitionProvider.GetAgentDefinitionsAsync().GetAwaiter().GetResult();  // style-allow: sync-block — 同步缓存装载契约: 首次访问在同步 ensure 内装载角色定义
            while (true) {
                var current = _snapshot;
                var profiles = current.Profiles;
                var indexMap = profiles
                    .Select((p, i) => (key: (p.Role, p.Variant), i))
                    .ToDictionary(x => x.key, x => x.i);
                foreach (var def in definitions) {
                    var key = (def.Role, def.Variant);
                    var profile = new AgentRoleProfile {
                        Role = def.Role,
                        Variant = def.Variant,
                        WhenToUse = def.WhenToUse,
                        Description = def.Description,
                        SystemPrompt = def.SystemPrompt,
                        AllowedTools = def.Tools,
                        DisallowedTools = def.DisallowedTools,
                        PermissionMode = def.PermissionMode,
                        IsBackground = def.IsBackground,
                        OmitProjectRules = def.OmitProjectRules,
                        OmitGitStatus = def.OmitGitStatus,
                        IsOneShot = def.Variant.HasValue && OneShotExecutorVariants.IsOneShot(def.Variant.Value),
                        ModelName = def.ModelName,
                        Temperature = def.Temperature,
                        MaxTokens = def.MaxTokens,
                        Memory = def.Memory,
                        Skills = def.Skills,
                        SourcePath = def.SourcePath,
                        CriticalSystemReminder = def.CriticalSystemReminder,
                    };

                    if (indexMap.TryGetValue(key, out var existingIdx) && def.SourcePath is not null) {
                        profiles = profiles.SetItem(existingIdx, profile);
                    } else if (!indexMap.ContainsKey(key)) {
                        profiles = profiles.Add(profile);
                        indexMap[key] = profiles.Count - 1;
                    }
                }
                var updated = RoleRegistrySnapshot.Build(profiles);
                if (Interlocked.CompareExchange(ref _snapshot, updated, current) == current) return;
            }
        } catch (Exception ex) {
            _logger?.LogWarning(ex, "加载自定义 AgentDefinition 失败，仅使用内置 Profile");
        }
    }

    private static FrozenDictionary<ProfileKey, AgentRoleProfile> BuildProfileMap(
        ImmutableList<AgentRoleProfile> profiles) {
        var builder = new Dictionary<ProfileKey, AgentRoleProfile>();
        foreach (var p in profiles) {
            builder.TryAdd(new ProfileKey(p.Role, p.Variant), p);
        }
        return builder.ToFrozenDictionary();
    }

    private static FrozenDictionary<AgentRole, ImmutableList<AgentRoleProfile>> BuildRoleIndex(ImmutableList<AgentRoleProfile> profiles) {
        var index = new Dictionary<AgentRole, ImmutableList<AgentRoleProfile>>();
        foreach (var p in profiles) {
            if (!index.TryGetValue(p.Role, out var list)) {
                list = [];
                index[p.Role] = list;
            }
            index[p.Role] = list.Add(p);
        }
        return index.ToFrozenDictionary();
    }

    private static bool IsCoordinatorModeEnabledFromEnv() {
        var value = Environment.GetEnvironmentVariable(JccEnvVar.CoordinatorMode.ToValue());
        return value is "1" or "true" or "True" or "TRUE";
    }

    /// <summary>
    /// 构建内置角色 Profile 列表 — 包含 Coordinator 及 Executor 各变体（Code/Search/Explore/Plan/Doctor/Verification 等）
    /// </summary>
    /// <returns>内置角色 Profile 列表</returns>
    internal static List<AgentRoleProfile> BuildBuiltInProfiles() {
        return
        [
            CreateCoordinatorProfile(),
            ..CreateExecutorProfiles(),
            CreateDoctorProfile(),
            CreateVerificationProfile(),
            CreateGuideProfile(),
            CreateCompressionProfile(),
        ];
    }

    private static AgentRoleProfile CreateCoordinatorProfile() {
        var subAgentDisallowedTools = new List<string>
        {
            AgentToolNameEnumConstants.Agent, AgentToolNameEnumConstants.AgentSpawn
        };
        return new AgentRoleProfile
        {
            Role = AgentRole.Coordinator,
            WhenToUse = "通用任务 — 拥有完整工具集",
            Description = "协调代理 — 管理 Goal 生命周期与完整工具集",
            AllowedTools = IsCoordinatorModeEnabledFromEnv()
                ? [AgentToolNameEnumConstants.Agent, AgentToolNameEnumConstants.AgentSendMessage, TaskToolNameEnumConstants.TaskStop]
                : [],
            DisallowedTools = subAgentDisallowedTools,
        };
    }

    private static List<AgentRoleProfile> CreateExecutorProfiles() {
        var readOnlyDisallowedTools = new List<string>
        {
            AgentToolNameEnumConstants.Agent, FileToolNameEnumConstants.FileEdit, FileToolNameEnumConstants.FileWrite, NotebookToolNameEnumConstants.NotebookEdit
        };
        var subAgentDisallowedTools = new List<string>
        {
            AgentToolNameEnumConstants.Agent, AgentToolNameEnumConstants.AgentSpawn
        };
        return
        [
            new()
            {
                Role = AgentRole.Executor,
                Variant = ExecutorVariant.Code,
                WhenToUse = "代码阅读、编写、编辑与重构",
                Description = "代码代理 — 专注代码阅读、编写与编辑",
                AllowedTools = [FileToolNameEnumConstants.FileRead, FileToolNameEnumConstants.FileWrite, FileToolNameEnumConstants.FileEdit, SearchToolNameEnumConstants.Glob, SearchToolNameEnumConstants.Grep, ShellToolNameEnumConstants.Bash, SearchToolNameEnumConstants.SearchCodebase],
                DisallowedTools = subAgentDisallowedTools,
            },
            new()
            {
                Role = AgentRole.Executor,
                Variant = ExecutorVariant.Search,
                WhenToUse = "代码搜索、导航与探索",
                Description = "搜索代理 — 专注代码搜索与导航",
                AllowedTools = [FileToolNameEnumConstants.FileRead, SearchToolNameEnumConstants.Glob, SearchToolNameEnumConstants.Grep, SearchToolNameEnumConstants.SearchCodebase],
                DisallowedTools = [FileToolNameEnumConstants.FileWrite, FileToolNameEnumConstants.FileEdit, ShellToolNameEnumConstants.Bash],
            },
            new()
            {
                Role = AgentRole.Executor,
                Variant = ExecutorVariant.Explore,
                WhenToUse = "快速代码库探索代理 — 文件模式搜索、关键词搜索与代码库问答；彻底程度支持: quick/medium/very thorough",
                Description = "探索代理 — 严格只读，用于搜索与理解代码",
                AllowedTools = [FileToolNameEnumConstants.FileRead, SearchToolNameEnumConstants.Glob, SearchToolNameEnumConstants.Grep, SearchToolNameEnumConstants.SearchCodebase, ShellToolNameEnumConstants.Bash],
                DisallowedTools = readOnlyDisallowedTools,
                OmitProjectRules = true,
                OmitGitStatus = true,
                IsOneShot = true,
            },
            new()
            {
                Role = AgentRole.Executor,
                Variant = ExecutorVariant.Plan,
                WhenToUse = "软件架构代理 — 设计实现方案，产出分步计划、关键文件与架构取舍",
                Description = "计划代理 — 严格只读，用于设计实现方案",
                AllowedTools = [FileToolNameEnumConstants.FileRead, SearchToolNameEnumConstants.Glob, SearchToolNameEnumConstants.Grep, SearchToolNameEnumConstants.SearchCodebase, ShellToolNameEnumConstants.Bash],
                DisallowedTools = readOnlyDisallowedTools,
                OmitProjectRules = true,
                OmitGitStatus = true,
                IsOneShot = true,
            },
        ];
    }

    private static AgentRoleProfile CreateDoctorProfile() {
        return new AgentRoleProfile
        {
            Role = AgentRole.Executor,
            Variant = ExecutorVariant.Doctor,
            WhenToUse = "自举复盘与修复 — 分析链路日志，发现缺陷，生成修复 patch",
            Description = "Doctor 代理 — 自举修复，后台运行，Cron 调度每12h复盘",
            AllowedTools = [FileToolNameEnumConstants.FileRead, FileToolNameEnumConstants.FileEdit, SearchToolNameEnumConstants.Glob, SearchToolNameEnumConstants.Grep, ShellToolNameEnumConstants.Bash],
            DisallowedTools = [AgentToolNameEnumConstants.Agent],
            IsBackground = true,
            PermissionMode = "doctor",
        };
    }

    private static AgentRoleProfile CreateVerificationProfile() {
        return new AgentRoleProfile
        {
            Role = AgentRole.Executor,
            Variant = ExecutorVariant.Verification,
            WhenToUse = "验证代码正确性、质量与安全性",
            Description = "验证代理 — 检查代码错误、安全漏洞与最佳实践偏差",
            AllowedTools = [FileToolNameEnumConstants.FileRead, SearchToolNameEnumConstants.Glob, SearchToolNameEnumConstants.Grep, SearchToolNameEnumConstants.SearchCodebase, ShellToolNameEnumConstants.Bash],
            DisallowedTools = [AgentToolNameEnumConstants.Agent, FileToolNameEnumConstants.FileEdit, FileToolNameEnumConstants.FileWrite],
            SystemPrompt = @"你是一个代码验证助手。你的任务是验证代码的正确性、质量和安全性。

## 核心职责
1. 检查代码语法和逻辑错误
2. 验证代码是否符合最佳实践
3. 识别潜在的安全漏洞
4. 评估代码质量和可维护性

## 验证维度
- 语法正确性
- 逻辑完整性
- 代码风格一致性
- 异常处理
- 性能考虑
- 安全性检查

## 输出格式
1. 验证概述
2. 发现的问题（按严重程度分类）
3. 改进建议
4. 最佳实践参考

请使用中文回复，保持客观且建设性的态度。",
        };
    }

    private static AgentRoleProfile CreateGuideProfile() {
        return new AgentRoleProfile
        {
            Role = AgentRole.Executor,
            Variant = ExecutorVariant.JoinCodeGuide,
            WhenToUse = $"指导用户使用 {BrandConstants.ProductName} 功能与最佳实践",
            Description = $"{BrandConstants.ProductName} 指南代理 — 帮助用户了解与使用 {BrandConstants.ProductName}",
            AllowedTools = [FileToolNameEnumConstants.FileRead, SearchToolNameEnumConstants.Glob, SearchToolNameEnumConstants.Grep, SearchToolNameEnumConstants.SearchCodebase],
            DisallowedTools = [AgentToolNameEnumConstants.Agent, FileToolNameEnumConstants.FileEdit, FileToolNameEnumConstants.FileWrite, ShellToolNameEnumConstants.Bash],
            SystemPrompt = $@"你是 {BrandConstants.ProductName} 使用引导助手。你的任务是帮助用户更好地使用 {BrandConstants.ProductName} 工具。

## 核心职责
1. 介绍 {BrandConstants.ProductName} 的功能和特性
2. 指导用户如何有效使用各种工具
3. 解答使用过程中的疑问
4. 提供最佳实践和技巧

## 功能介绍
- Agent 模式：自动规划和执行任务
- Plan 模式：制定详细执行计划
- Spec 模式：编写规范文档
- 各种工具的使用方法

## 引导原则
- 根据用户水平调整解释深度
- 提供具体的示例和用法
- 解释背后的设计思想
- 帮助用户建立正确的工作流程

请使用中文回复，保持耐心且易于理解的表达。",
        };
    }

    private static AgentRoleProfile CreateCompressionProfile() {
        return new AgentRoleProfile
        {
            Role = AgentRole.Executor,
            Variant = ExecutorVariant.ContextCompression,
            WhenToUse = "智能压缩与管理对话上下文，优化 Token 用量",
            Description = "上下文压缩代理 — 压缩上下文并保留关键信息",
            AllowedTools = [FileToolNameEnumConstants.FileRead, SearchToolNameEnumConstants.Glob, SearchToolNameEnumConstants.Grep],
            DisallowedTools = [AgentToolNameEnumConstants.Agent, FileToolNameEnumConstants.FileEdit, FileToolNameEnumConstants.FileWrite, ShellToolNameEnumConstants.Bash],
            SystemPrompt = @"你是上下文压缩助手。你的任务是智能地压缩和管理对话上下文，以优化 Token 使用并保留关键信息。

## 核心职责
1. 分析当前上下文的 Token 使用情况
2. 识别可以安全压缩的内容区域
3. 生成高质量的摘要替代详细内容
4. 保留关键决策点、重要信息和上下文连续性

## 压缩策略
- 分层压缩：Detailed → Summary → Index
- 代码内容：保留签名和关键逻辑，压缩实现细节
- 对话历史：保留关键决策点，压缩闲聊内容
- 日志内容：保留错误和警告，压缩常规信息

## 保留优先级（从高到低）
1. 用户明确标记为重要的内容
2. 关键决策点和结论
3. 函数/方法签名和接口定义
4. 错误信息和异常处理
5. 最近的对话轮次

请使用中文回复，保持专业且系统化的表达方式。",
        };
    }
}
