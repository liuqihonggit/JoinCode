
namespace Core.Configuration;

/// <summary>
/// 将 SettingsJson + 环境变量覆盖映射到 WorkflowConfig
/// 优先级: 环境变量 > SettingsJson 字段 > Provider 定义默认值 > 内置默认值
/// </summary>
public sealed partial class SettingsMapper : ServiceEntity {
    private readonly IProviderDefinitionRegistry _registry;

    /// <summary>
    /// 跳过 Provider 存在性验证 — 元命令模式（mcp_list/slash_call 等）不需要 LLM 服务，允许未知 Provider 降级运行
    /// </summary>
    public bool SkipProviderValidation { get; set; }

    /// <summary>构造函数 — 注入 Provider 定义注册表</summary>
    public SettingsMapper(IProviderDefinitionRegistry registry) {
        _registry = registry;
    }

    /// <summary>
    /// 将 SettingsJson 映射到 WorkflowConfig，并应用环境变量覆盖
    /// </summary>
    public WorkflowConfig ToWorkflowConfig(SettingsJson? settings) {
        var config = new WorkflowConfig();

        config = ApplyProviderSettings(config, settings);
        config = ApplySandboxSettings(config, settings);
        config = ApplyWorktreeSettings(config, settings);
        config = config with { FastMode = settings?.Current?.FastMode ?? false };
        config = config with { Language = settings?.Current?.Language };
        config = config with { OutputStyle = settings?.Current?.OutputStyle };
        config = config with { AutoMemoryEnabled = settings?.Current?.AutoMemoryEnabled ?? true };
        config = config with { AutoDreamEnabled = settings?.Current?.AutoDreamEnabled ?? true };
        config = config with { CleanupPeriodDays = settings?.Current?.CleanupPeriodDays ?? 30 };
        config = config with { AvailableModels = settings?.Current?.AvailableModels?.Count > 0 ? settings.Current.AvailableModels : null };
        config = config with { ShowTurnDuration = settings?.Current?.ShowTurnDuration ?? true };
        config = config with { PermissionExplainerEnabled = settings?.Current?.PermissionExplainerEnabled ?? true };
        config = config with { AutoCompactEnabled = settings?.Current?.AutoCompactEnabled ?? true };
        config = config with {
            CompactionMode = JoinCode.Abstractions.Configuration.FeatureFlags.JccCompactionRuntime.NormalizeStrategyValue(settings?.Current?.CompactionMode),
            CompactionModelProactive = settings?.Current?.CompactionModelProactive ?? false,
        };
        config = config with { FileCheckpointingEnabled = settings?.Current?.FileCheckpointingEnabled ?? true };
        config = config with { ShellExecution = config.ShellExecution with { IsAntiCharLossConfirm = settings?.Current?.IsAntiCharLossConfirm ?? false } };
        config = ApplyToolScoreSettings(config, settings);
        config = ApplySubAgentConcurrencySettings(config, settings);
        config = ApplySubAgentLivenessSettings(config, settings);
        config = ApplySubAgentSettings(config, settings);

        return config;
    }

    /// <summary>
    /// 应用环境变量覆盖到已映射的 WorkflowConfig
    /// 环境变量优先级最高，覆盖所有文件配置
    /// 注意: API Key 不在此处理，由 ConfigLoader.ResolveApiKeyAsync 统一解析
    /// </summary>
    public async Task<WorkflowConfig> ApplyEnvOverridesAsync(WorkflowConfig config, SettingsJson? settings = null) {
        var envProvider = Environment.GetEnvironmentVariable(JccEnvVar.Vendor.ToValue())?.Trim();
        if (!string.IsNullOrEmpty(envProvider) && config.Provider.Vendor != envProvider) {
            config = config with { Provider = config.Provider with { Vendor = envProvider } };

            config = await ApplyProfileFromVendorAsync(envProvider, config, settings).ConfigureAwait(false);

            var newDefinition = _registry.TryGet(envProvider);
            if (newDefinition is null && !SkipProviderValidation) {
                throw new ConfigurationException(
                    $"未知的 Provider '{envProvider}'，可用值: {string.Join(", ", _registry.GetRegisteredProviders())}。");
            }

            if (newDefinition is not null) {
                config = await ApplyProviderDefinitionDefaultsAsync(config, newDefinition, envProvider, settings).ConfigureAwait(false);
            } else {
                Diag.WriteNotice($"[WARN] 跳过 Provider 验证 — 未知 Provider '{envProvider}'，可用值: {string.Join(", ", _registry.GetRegisteredProviders())}。元命令模式降级运行。");
            }
        }

        var envProtocol = Environment.GetEnvironmentVariable(JccEnvVar.Protocol.ToValue());
        if (!string.IsNullOrEmpty(envProtocol))
            config = config with { Provider = config.Provider with { Protocol = envProtocol } };

        var envOrgId = Environment.GetEnvironmentVariable(JccEnvVar.OrganizationId.ToValue());
        if (!string.IsNullOrEmpty(envOrgId))
            config = config with { Provider = config.Provider with { OrganizationId = envOrgId } };

        var envApiVersion = Environment.GetEnvironmentVariable(JccEnvVar.ApiVersion.ToValue());
        if (!string.IsNullOrEmpty(envApiVersion))
            config = config with { Provider = config.Provider with { ApiVersion = envApiVersion } };

        var envOAuth = Environment.GetEnvironmentVariable(JccEnvVar.EnableOAuth.ToValue());
        if (bool.TryParse(envOAuth, out var enableOAuth))
            config = config with { Provider = config.Provider with { EnableOAuthTokenSupport = enableOAuth } };

        var envTimeout = Environment.GetEnvironmentVariable(JccEnvVar.CodeExecutionTimeout.ToValue());
        if (int.TryParse(envTimeout, out var timeout))
            config = config with { CodeExecution = config.CodeExecution with { ExecutionTimeoutSeconds = timeout } };

        var envMaxMemory = Environment.GetEnvironmentVariable(JccEnvVar.CodeExecutionMaxMemory.ToValue());
        if (int.TryParse(envMaxMemory, out var maxMemory))
            config = config with { CodeExecution = config.CodeExecution with { MaxMemoryMB = maxMemory } };

        config = ApplyProviderDefinitionEndpointEnvOverrides(config);

        var envStateFilePath = Environment.GetEnvironmentVariable(JccEnvVar.StateFilePath.ToValue());
        if (!string.IsNullOrEmpty(envStateFilePath))
            config = config with { StateFilePath = envStateFilePath };

        return config;
    }

    /// <summary>
    /// 应用新 Provider 定义的默认值到 WorkflowConfig — Endpoint/Definition/Protocol/ModelId 回退
    /// </summary>
    private async Task<WorkflowConfig> ApplyProviderDefinitionDefaultsAsync(WorkflowConfig config, IProviderDefinition newDefinition, string envProvider, SettingsJson? settings) {
        var provider = config.Provider;
        provider = provider with { Endpoint = provider.Endpoint ?? newDefinition.DefaultEndpoint, Definition = newDefinition };
        var profileProtocol = await GetProfileProtocolAsync(envProvider, settings).ConfigureAwait(false);
        if (string.IsNullOrEmpty(profileProtocol))
            provider = provider with { Protocol = newDefinition.Protocol.ToValue() };

        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable(JccEnvVar.ModelId.ToValue()))) {
            provider = provider with { ModelId = provider.ModelId ?? newDefinition.DefaultModelId };
            if (provider.ModelId is null && !SkipProviderValidation) {
                throw new ConfigurationException(
                    $"Provider '{newDefinition.ProviderName}' 没有定义默认模型，请通过 {JccEnvVar.ModelId.ToValue()} 环境变量指定模型。");
            }
        }
        return config with { Provider = provider };
    }

    /// <summary>
    /// 从 SettingsJson 的 env 字段注入环境变量到当前进程 — 危险键经 <see cref="SettingsEnvGuard"/> 黑名单拒绝
    /// </summary>
    public static void InjectEnvFromSettings(SettingsJson? settings, ILogger? logger = null) {
        if (settings?.Current?.Env is null) return;

        foreach (var (key, value) in settings.Current.Env) {
            if (SettingsEnvGuard.IsDangerous(key)) {
                logger?.LogWarning(
                    "[SettingsEnvGuard] 拒绝注入危险环境变量 {Key}（来自 settings.json current.env）：该键属于进程基础设施/代码注入/TLS信任/流量劫持类别，被安全黑名单拦截。正确做法：供应商连接配置用 vendor profile 的 endpoint/apiKeyEnvVar，代理设置请配置系统级环境变量后重启进程",
                    key);
                continue;
            }

            if (Environment.GetEnvironmentVariable(key) is null) {
                Environment.SetEnvironmentVariable(key, value);
            }
        }
    }

    /// <summary>
    /// 合并两个 SettingsJson（低优先级 + 高优先级）— 委托给 SettingsJson.Merge
    /// </summary>
    public static SettingsJson Merge(SettingsJson? baseSettings, SettingsJson? overrideSettings)
        => SettingsJson.Merge(baseSettings, overrideSettings);

    #region 内部方法

    private WorkflowConfig ApplyProviderSettings(WorkflowConfig config, SettingsJson? settings) {
        var current = settings?.Current;
        var profile = settings is not null && settings.TryGetActiveProfile(out var activeProfile) ? activeProfile : null;
        var provider = config.Provider;

        if (profile is not null) {
            if (!string.IsNullOrEmpty(profile.Provider))
                provider = provider with { Vendor = profile.Provider };
            else if (!string.IsNullOrEmpty(current?.Profile))
                provider = provider with { Vendor = current.Profile };
        } else if (!string.IsNullOrEmpty(current?.Profile)) {
            provider = provider with { Vendor = current.Profile };
        }

        if (!string.IsNullOrEmpty(profile?.Endpoint))
            provider = provider with { Endpoint = profile.Endpoint };

        var definition = _registry.TryGet(provider.Vendor);
        if (definition is not null) {
            provider = provider with { Endpoint = provider.Endpoint ?? definition.DefaultEndpoint, Definition = definition };
            if (!string.IsNullOrEmpty(profile?.Protocol))
                provider = provider with { Protocol = profile.Protocol };
            else
                provider = provider with { Protocol = definition.Protocol.ToValue() };
        } else if (string.IsNullOrEmpty(provider.Vendor)) {
            Diag.WriteLine("[WARN] Provider Vendor 为空 — Hub 模式下配置尚未从 Hub 加载，跳过 Provider 验证");
        } else if (SkipProviderValidation) {
            Diag.WriteNotice($"[WARN] 跳过 Provider 验证 — 未知 Provider '{provider.Vendor}'，可用值: {string.Join(", ", _registry.GetRegisteredProviders())}。元命令模式降级运行。");
        } else if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable(JccEnvVar.Endpoint.ToValue()))) {
            Diag.WriteNotice($"[WARN] 未知 Provider '{provider.Vendor}' 但 JCC_ENDPOINT 已显式设置，使用自定义端点降级运行。");
        } else {
            throw new ConfigurationException(
                $"未知的 Provider '{provider.Vendor}'，可用值: {string.Join(", ", _registry.GetRegisteredProviders())}。" +
                $"请通过 {JccEnvVar.Vendor.ToValue()} 环境变量指定正确的 Provider。" +
                $"如需使用自定义端点，请指定已知 Provider（如 openai）并设置 JCC_ENDPOINT。");
        }

        if (!string.IsNullOrEmpty(profile?.Model)) {
            provider = provider with { ModelId = profile.Model };
        } else if (definition is not null) {
            provider = provider with { ModelId = definition.DefaultModelId };
            if (provider.ModelId is null && !SkipProviderValidation) {
                throw new ConfigurationException(
                    $"Provider '{definition.ProviderName}' 没有定义默认模型，请通过 vendor[current.profile].model 或 {JccEnvVar.ModelId.ToValue()} 环境变量指定模型。");
            }
        }

        config = config with { Provider = provider };

        if (!string.IsNullOrEmpty(current?.Profile))
            config = config with { CurrentProfile = current.Profile };

        config = config with { Provider = config.Provider with { ApiVersion = config.Provider.ApiVersion ?? definition?.DefaultApiVersion ?? "2024-02-01" } };

        return config;
    }

    /// <summary>
    /// 沙箱配置映射 — settings.json 的 <c>current.sandbox</c> → <see cref="SandboxConfig"/>。
    /// <para>字段名与基准 SandboxSettingsSchema 一一对应；可空布尔只在显式出现时覆盖默认值，
    /// 缺省（null）保留 <see cref="SandboxConfig"/> 的基准默认（enabled=false / autoAllow=true /
    /// allowUnsandboxed=true），不能用 <c>?? false</c> 把「未配置」误判成「关闭」。</para>
    /// </summary>
    /// <summary>
    /// 仅应用沙箱相关配置到 <see cref="WorkflowConfig"/> — Hub 模式等不构造 Provider 的路径复用。
    /// </summary>
    public static WorkflowConfig ApplySandboxSettings(WorkflowConfig config, SettingsJson? settings) {
        var sandbox = settings?.Current?.Sandbox;
        if (sandbox is null) return config;

        var defaults = config.Sandbox;
        var mapped = defaults with {
            Enabled = sandbox.Enabled ?? defaults.Enabled,
            FailIfUnavailable = sandbox.FailIfUnavailable ?? defaults.FailIfUnavailable,
            AutoAllowBashIfSandboxed = sandbox.AutoAllowBashIfSandboxed ?? defaults.AutoAllowBashIfSandboxed,
            AllowUnsandboxedCommands = sandbox.AllowUnsandboxedCommands ?? defaults.AllowUnsandboxedCommands,
            ExcludedCommands = sandbox.ExcludedCommands is { Count: > 0 } excluded ? [.. excluded] : defaults.ExcludedCommands,
            EnabledPlatforms = sandbox.EnabledPlatforms is { Count: > 0 } platforms ? [.. platforms] : defaults.EnabledPlatforms,
            IgnoreViolations = sandbox.IgnoreViolations is { Count: > 0 } violations
                ? violations.ToDictionary(static kv => kv.Key, static kv => new List<string>(kv.Value), StringComparer.Ordinal)
                : defaults.IgnoreViolations,
            EnableWeakerNestedSandbox = sandbox.EnableWeakerNestedSandbox ?? defaults.EnableWeakerNestedSandbox,
            EnableWeakerNetworkIsolation = sandbox.EnableWeakerNetworkIsolation ?? defaults.EnableWeakerNetworkIsolation,
            AllowNewRepositories = sandbox.AllowNewRepositories ?? defaults.AllowNewRepositories,
            Network = MapSandboxNetwork(sandbox.Network, defaults.Network),
            Filesystem = MapSandboxFilesystem(sandbox.Filesystem, defaults.Filesystem),
            Ripgrep = MapSandboxRipgrep(sandbox.Ripgrep, defaults.Ripgrep),
        };

        return config with { Sandbox = mapped };
    }

    /// <summary>网络子配置映射 — null 子节点保留默认（不是「全部禁止」）。</summary>
    private static SandboxNetworkConfig MapSandboxNetwork(SandboxNetworkSettings? settings, SandboxNetworkConfig defaults) {
        if (settings is null) return defaults;

        return defaults with {
            AllowedDomains = settings.AllowedDomains is { Count: > 0 } domains ? [.. domains] : defaults.AllowedDomains,
            AllowManagedDomainsOnly = settings.AllowManagedDomainsOnly ?? defaults.AllowManagedDomainsOnly,
            AllowUnixSockets = settings.AllowUnixSockets is { Count: > 0 } sockets ? [.. sockets] : defaults.AllowUnixSockets,
            AllowAllUnixSockets = settings.AllowAllUnixSockets ?? defaults.AllowAllUnixSockets,
            AllowLocalBinding = settings.AllowLocalBinding ?? defaults.AllowLocalBinding,
            AllowLocalPorts = settings.AllowLocalPorts is { Count: > 0 } localPorts ? MapLocalPorts(localPorts) : defaults.AllowLocalPorts,
            HttpProxyPort = MapProxyPort(settings.HttpProxyPort, defaults.HttpProxyPort),
            SocksProxyPort = MapProxyPort(settings.SocksProxyPort, defaults.SocksProxyPort),
        };
    }

    /// <summary>
    /// 代理端口映射 — DTO 的裸 <c>int?</c> 转为 <c>PortNumber?</c>。
    /// <para>DTO 未给值（null）保留默认；显式给出的值必须落在 1–65535，
    /// 0/负值/越界不静默回退默认，由 <see cref="PortNumber.From"/> fail-fast 抛
    /// <see cref="ArgumentOutOfRangeException"/>（属 <see cref="ArgumentException"/>）。</para>
    /// </summary>
    private static PortNumber? MapProxyPort(int? raw, PortNumber? defaults) =>
        raw is { } value ? PortNumber.From(value) : defaults;

    /// <summary>本地端口清单映射 — 逐项经 <see cref="PortNumber.From"/> 校验，越界值 fail-fast 不静默丢弃。</summary>
    private static List<PortNumber> MapLocalPorts(List<int> raw) =>
        [.. raw.Select(static value => PortNumber.From(value))];

    /// <summary>ripgrep 子配置映射 — command 为空视为未配置，保留默认。</summary>
    private static SandboxRipgrepConfig? MapSandboxRipgrep(SandboxRipgrepSettings? settings, SandboxRipgrepConfig? defaults) {
        if (settings is null || string.IsNullOrWhiteSpace(settings.Command)) return defaults;

        return new SandboxRipgrepConfig {
            Command = settings.Command,
            Args = settings.Args is { Count: > 0 } args ? [.. args] : [],
        };
    }

    /// <summary>文件系统子配置映射 — null 子节点保留默认（空清单 = 不增不减，由 provider 决定基线）。</summary>
    private static SandboxFilesystemConfig MapSandboxFilesystem(SandboxFilesystemSettings? settings, SandboxFilesystemConfig defaults) {
        if (settings is null) return defaults;

        return defaults with {
            AllowWrite = settings.AllowWrite is { Count: > 0 } allowWrite ? [.. allowWrite] : defaults.AllowWrite,
            DenyWrite = settings.DenyWrite is { Count: > 0 } denyWrite ? [.. denyWrite] : defaults.DenyWrite,
            DenyRead = settings.DenyRead is { Count: > 0 } denyRead ? [.. denyRead] : defaults.DenyRead,
            AllowRead = settings.AllowRead is { Count: > 0 } allowRead ? [.. allowRead] : defaults.AllowRead,
            Ask = settings.Ask is { Count: > 0 } ask ? [.. ask] : defaults.Ask,
            AllowManagedReadPathsOnly = settings.AllowManagedReadPathsOnly ?? defaults.AllowManagedReadPathsOnly,
        };
    }

    private static WorkflowConfig ApplyWorktreeSettings(WorkflowConfig config, SettingsJson? settings) {
        var worktree = settings?.Current?.Worktree;
        if (worktree is null) return config;

        var wt = config.Worktree;
        if (worktree.SparsePaths is not null)
            wt = wt with { SparsePaths = worktree.SparsePaths };
        if (worktree.SymlinkDirectories is not null)
            wt = wt with { SymlinkDirectories = worktree.SymlinkDirectories };

        return config with { Worktree = wt };
    }

    private static WorkflowConfig ApplyProviderDefinitionEndpointEnvOverrides(WorkflowConfig config) {
        if (config.Provider.Definition is not { } definition) return config;

        var envEndpoint = definition.ResolveEndpointFromEnv();
        if (!string.IsNullOrEmpty(envEndpoint))
            return config with { Provider = config.Provider with { Endpoint = envEndpoint } };
        return config;
    }

    /// <summary>
    /// --vendor 自动匹配 vendor 字典中的同名预设
    /// </summary>
    private static async Task<WorkflowConfig> ApplyProfileFromVendorAsync(string vendor, WorkflowConfig config, SettingsJson? settings) {
        settings ??= await ReadSettingsFromDiskAsync().ConfigureAwait(false);

        if (settings?.Vendor is null || !settings.Vendor.TryGetValue(vendor, out var profile))
            return config;

        var provider = config.Provider;
        if (!string.IsNullOrEmpty(profile.Model) && string.IsNullOrEmpty(Environment.GetEnvironmentVariable(JccEnvVar.ModelId.ToValue())))
            provider = provider with { ModelId = profile.Model };
        if (!string.IsNullOrEmpty(profile.Endpoint))
            provider = provider with { Endpoint = profile.Endpoint };
        if (!string.IsNullOrEmpty(profile.Protocol))
            provider = provider with { Protocol = profile.Protocol };

        return config with { Provider = provider, CurrentProfile = vendor };
    }

    /// <summary>从 settings.yml 的 vendor 节点读取指定供应商的 protocol 配置（缺失时回退旧 settings.json）</summary>
    private static async Task<string?> GetProfileProtocolAsync(string vendor, SettingsJson? settings) {
        settings ??= await ReadSettingsFromDiskAsync().ConfigureAwait(false);

        if (settings?.Vendor is null || !settings.Vendor.TryGetValue(vendor, out var profile))
            return null;
        return profile.Protocol;
    }

    /// <summary>直接读盘加载 settings（yml 优先，缺失时回退旧 json）。</summary>
    private static Task<SettingsJson?> ReadSettingsFromDiskAsync() {
        var settingsPath = Path.Combine(AppDataConstants.Paths.JccDirectory, AppDataConstants.SettingsFileName);
        return ConfigFileFormat.ReadAsync(
            new IO.FileSystem.PhysicalFileSystem(),
            settingsPath,
            json => RelaxedJsonSerializer.Deserialize(json, ConfigJsonContext.Default.SettingsJson));
    }

    private static WorkflowConfig ApplyToolScoreSettings(WorkflowConfig config, SettingsJson? settings) {
        var current = settings?.Current;
        if (current is null) return config;

        var te = config.ToolExecution;
        var ts = current.ToolScore;
        var oldScore = te.ToolScore;

        var newTe = te with {
            ToolScore = oldScore with {
                SuccessDelta = ts?.SuccessDelta ?? oldScore.SuccessDelta,
                FailDelta = ts?.FailDelta ?? oldScore.FailDelta,
                WarningThreshold = ts?.WarningThreshold ?? oldScore.WarningThreshold,
                ScoreMin = ts?.ScoreMin ?? oldScore.ScoreMin,
                ScoreMax = ts?.ScoreMax ?? oldScore.ScoreMax,
                DecayRatePerHour = ts?.DecayRatePerHour ?? oldScore.DecayRatePerHour,
                DecayRecoveryScore = ts?.DecayRecoveryScore ?? oldScore.DecayRecoveryScore,
            },
            BlacklistedTools = current.BlacklistedTools ?? te.BlacklistedTools,
            ToolPenalties = current.ToolPenalties is not null
                ? new Dictionary<string, int>(current.ToolPenalties, StringComparer.OrdinalIgnoreCase)
                : te.ToolPenalties,
        };
        return config with { ToolExecution = newTe };
    }

    /// <summary>
    /// 映射子代理并发控制配置 — spawn/execute/fork 三阶段上限（ADR 0048）
    /// </summary>
    private static WorkflowConfig ApplySubAgentConcurrencySettings(WorkflowConfig config, SettingsJson? settings) {
        var sub = settings?.Current?.SubAgentConcurrency;
        if (sub is null) return config;

        return config with {
            SubAgentConcurrency = config.SubAgentConcurrency with {
                MaxConcurrentSpawns = sub.MaxConcurrentSpawns,
                MaxConcurrentExecutions = sub.MaxConcurrentExecutions,
                MaxConcurrentForks = sub.MaxConcurrentForks
            }
        };
    }

    /// <summary>
    /// 映射子代理卡死防护配置 — 纵深防御四层参数（ADR 0106）
    /// </summary>
    private static WorkflowConfig ApplySubAgentLivenessSettings(WorkflowConfig config, SettingsJson? settings) {
        var sub = settings?.Current?.SubAgentLiveness;
        if (sub is null) return config;

        return config with {
            SubAgentLiveness = config.SubAgentLiveness with {
                AgentTimeoutSeconds = sub.AgentTimeoutSeconds,
                IdleThresholdSeconds = sub.IdleThresholdSeconds,
                CompletionCheckThreshold = sub.CompletionCheckThreshold,
                ConfirmationWindowSeconds = sub.ConfirmationWindowSeconds,
                ScanIntervalSeconds = sub.ScanIntervalSeconds,
                ChainStallThreshold = sub.ChainStallThreshold,
                PoolMaxSize = sub.PoolMaxSize,
                PoolIdleTimeoutSeconds = sub.PoolIdleTimeoutSeconds,
                PreemptMinWindowRatio = sub.PreemptMinWindowRatio,
                ActivationRecoverySeconds = sub.ActivationRecoverySeconds
            }
        };
    }

    /// <summary>
    /// 映射子代理输出防护配置（L0-L3，AGT007）— 输出预算 / 自摘要 / 落盘归档。
    /// 逐字段回落：settings 里没写的字段保留 <see cref="SubAgentConfig"/> 默认值。
    /// <para>不能整体替换 —— 源生成的 JSON 反序列化对 record 走参数化构造，缺失字段会填 null/0，
    /// 只写 <c>archive.retentionDays</c> 就会把 <c>summary</c> 和预算一起打成 null。</para>
    /// </summary>
    private static WorkflowConfig ApplySubAgentSettings(WorkflowConfig config, SettingsJson? settings) {
        var sub = settings?.Current?.SubAgent;
        if (sub is null) return config;

        var current = config.SubAgent;
        return config with {
            SubAgent = current with {
                Summary = sub.Summary is null ? current.Summary : current.Summary with {
                    Auto = sub.Summary.Auto ?? current.Summary.Auto,
                    MaxRetries = sub.Summary.MaxRetries ?? current.Summary.MaxRetries,
                },
                Archive = sub.Archive is null ? current.Archive : current.Archive with {
                    RetentionDays = sub.Archive.RetentionDays ?? current.Archive.RetentionDays,
                },
                ReserveTokens = sub.ReserveTokens ?? current.ReserveTokens,
                FallbackOutputTokenBudget = sub.FallbackOutputTokenBudget ?? current.FallbackOutputTokenBudget,
            }
        };
    }

    #endregion
}