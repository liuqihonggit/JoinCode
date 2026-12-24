namespace JoinCode.App.Modules;

/// <summary>
/// MCP 初始化模块 — 启动后初始化 MCP 服务和桥接：挂工具/资源/提示词变更事件（增量刷新）+
/// 接线技能桥；插件加载清单由 <c>resources/composition/plugins.yaml</c> 决定（TASK169 P4），
/// 经 <see cref="McpPluginBootstrap"/> 后台化（启动开销优化 — TASK037 后续：
/// 不阻塞启动等加载墙钟，工具就绪后自动补齐 kernel.Plugins）。
/// </summary>
[AppModule]
public sealed class McpInitModule : IAppModule {
    /// <summary>
    /// 获取模块加载顺序 — 固定为 90，确保在其他基础模块之后加载
    /// </summary>

    /// <summary>
    /// 注册模块所需的服务到 DI 容器 — 先按能力/插件清单做装配前校验（fail-closed），
    /// 再注册后台加载生命周期句柄（Host DisposeAsync 释放时等待链收尾）。
    /// </summary>
    /// <param name="services">服务集合</param>
    /// <param name="context">模块配置上下文</param>
    public void ConfigureServices(IServiceCollection services, AppModuleContext context) {
        var capabilities = CapabilityManifest.Current;
        var plugins = PluginManifest.Current;
        plugins.Validate(capabilities);

        // capabilities.yaml 是 profile 能力开关注的另一份声明 — 没有节点的能力无法被 --dump-nodes 看见，
        // 也无法按 profile 裁剪，属于「声明了但不生效」的假零件，必须启动即拒。
        var knownNodes = Composition.NodeRegistry.CapabilityNodes.AllNodeIds;
        var unknown = capabilities.Capabilities
            .Select(static capability => capability.Id)
            .Where(id => !knownNodes.Contains(id, StringComparer.Ordinal))
            .ToList();
        if (unknown.Count > 0) {
            throw new InvalidOperationException(
                $"[COMPOSE] capabilities.yaml 声明了没有对应节点的能力: {string.Join(", ", unknown)}。" +
                "处置: 在 CapabilityNodes 注册节点，或从 capabilities.yaml 删除该能力。");
        }

        // McpPluginBootstrapHandle 由 services/engine.yaml 清单注册
    }

    /// <summary>
    /// 异步配置模块 — 初始化 MCP 桥接、加载插件、刷新 kernel.Plugins
    /// </summary>
    /// <param name="services">已构建的服务提供者</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>表示异步操作的任务</returns>
    public async Task ConfigureAsync(IServiceProvider services, CancellationToken ct) {
        var logger = services.GetService<ILogger<McpInitModule>>();
        var options = services.GetService<CommandLineOptions>();

        // --json-schema 是启动期契约：非法 Schema 必须在这里终止。
        // 后台加载链（McpPluginBootstrap）按设计吞掉所有异常，放到钩子里只会留一条 stderr 后继续请求模型。
        ValidateSyntheticOutputSchema(services, options);

        var skipChat = options?.Skip.ChatServices ?? false;

        // 事件挂载后台化 — RemoteClientManager/McpToolSyncBridge/WirePluginSkillBridge 的 DI 解析
        // 深层依赖链（ISkillService → QueryService 等）首次解析 ~300ms，但事件处理器只在
        // MCP 客户端连接/插件加载后才触发（均后台异步），延迟挂载不影响功能正确性
        if (!skipChat) {
            _ = FireAndForgetTask<Unit>.Run(async ct => {
                try {
                    var remoteClientManager = services.GetRequiredService<RemoteClientManager>();
                    var syncBridge = services.GetRequiredService<McpToolSyncBridge>();
// style-allow: pragma — 事件/资源装配层生命周期由宿主统一释放（既有 JCC9305/JCC9313 契约）
// style-allow: pragma — 事件/资源装配层生命周期由宿主统一释放（既有 JCC9305/JCC9313 契约）
#pragma warning disable JCC9313 // 事件装配层：MCP 后台初始化模块与进程同生命周期，事件源随宿主释放  // style-allow: pragma — 事件/资源装配层生命周期由宿主统一释放（既有 JCC9305/JCC9313 契约）
                    remoteClientManager.ToolsListChanged += async (_, _) => {
                        try {
                            await syncBridge.OnToolsListChangedAsync().ConfigureAwait(false);
                            await RefreshKernelPluginsAsync(services, logger).ConfigureAwait(false);
                        } catch (Exception ex) { logger?.LogError(ex, "[MCP] OnToolsListChanged handler failed"); }
                    };

                    remoteClientManager.ResourcesListChanged += async (_, args) => {
                        try { await syncBridge.OnResourcesListChangedAsync(args.ClientId, args.SyncResult).ConfigureAwait(false); } catch (Exception ex) { logger?.LogError(ex, "[MCP] OnResourcesListChanged handler failed"); }
                    };

                    remoteClientManager.PromptsListChanged += async (_, args) => {
                        try { await syncBridge.OnPromptsListChangedAsync(args.ClientId, args.SyncResult).ConfigureAwait(false); } catch (Exception ex) { logger?.LogError(ex, "[MCP] OnPromptsListChanged handler failed"); }
                    };
#pragma warning restore JCC9313

                    services.WirePluginSkillBridge();
                } catch (Exception ex) {
                    logger?.LogError(ex, "[MCP] 后台事件挂载失败");
                }
            }, "mcp-init");
        }

        // 启动开销优化（TASK037 后续）— 插件加载清单由 plugins.yaml 决定（TASK169 P4）：
        // background 走后台并行（启动不阻塞等待加载墙钟），foreground 在启动关键路径等待（required 失败即启动失败）；
        // required=true 无论声明哪种 load 都强制前台 — 后台链异常只记日志，required 会被静默降级，
        // ondemand/能力关闭则不加载；工具就绪后就绪钩子自动补齐
        // （toolsBridge 同步 + kernel.Plugins 刷新 — 与 ToolsListChanged 事件增量刷新双保险）；
        // 生命周期经 Handle 单例绑定宿主 Dispose（退出竞态防护 — 先取消加速断链再无超时等待收尾）
        var disabledPlugins = await LoadDisabledPluginsAsync(services, logger, ct).ConfigureAwait(false);
        var (foreground, background) = PlanPluginLoads(services, logger, disabledPlugins);
        await Task.WhenAll(foreground.Select(load => LoadPluginSafeAsync(load, services, logger, ct))).ConfigureAwait(false);

        services.GetRequiredService<McpPluginBootstrapHandle>()
            .Run(handleCt => McpPluginBootstrap.StartAsync(
                _ => [.. background.Select(load => LoadPluginSafeAsync(load, services, logger, handleCt))],
                handleCt => OnPluginsReadyAsync(services, logger, handleCt, skipChat),
                handleCt));
    }

    /// <summary>
    /// 按 plugins.yaml 规划加载清单：能力门控 → 加载时机分流。
    /// <para>
    /// 未在 <see cref="CapabilityPluginCatalog"/> 登记的插件：required 直接抛错（fail-closed），
    /// 可选则记日志降级（保持既有「单插件失败不阻断启动」语义）。
    /// </para>
    /// </summary>
    /// <param name="services">已构建的服务提供者（取 <see cref="Composition.NodeRegistry.CapabilitySet"/>）。</param>
    /// <param name="logger">日志记录器。</param>
    /// <param name="disabledPlugins">用户禁用的插件展示名集合（plugins.disabledPlugins）。</param>
    /// <returns>前台（启动等待）与后台（并行加载）两组计划。</returns>
    private static (List<PluginLoad> Foreground, List<PluginLoad> Background) PlanPluginLoads(
        IServiceProvider services, ILogger? logger, HashSet<string> disabledPlugins) {
        var capabilities = services.GetService<Composition.NodeRegistry.CapabilitySet>()
            ?? Composition.NodeRegistry.CapabilitySet.AllEnabled;
        var manifest = PluginManifest.Current;
        Diag.WriteLine($"[CAPS-MANIFEST] plugins={manifest.Plugins.Count} source={manifest.Source}");

        var foreground = new List<PluginLoad>();
        var background = new List<PluginLoad>(manifest.Plugins.Count);
        foreach (var entry in manifest.Plugins) {
            if (disabledPlugins.Contains(entry.Name)) {
                Diag.WriteLine($"[CAPS-PLUGIN] {entry.Id}=disabled name={entry.Name}");
                continue;
            }

            if (entry.Capability is { } gate && !capabilities.IsEnabled(gate)) {
                Diag.WriteLine($"[CAPS-PLUGIN] {entry.Id}=skip gate={gate}");
                continue;
            }

            if (entry.Load == PluginLoadMode.OnDemand) {
                Diag.WriteLine($"[CAPS-PLUGIN] {entry.Id}=ondemand");
                continue;
            }

            if (!CapabilityPluginCatalog.TryGet(PluginId.From(entry.Id), out var factory)) {
                var message = $"[COMPOSE] 插件 '{entry.Id}' 未实现（plugins.yaml type: {entry.Type}，CapabilityPluginCatalog 无工厂）";
                if (entry.Required) {
                    throw new InvalidOperationException(message + "；required=true → fail-closed。处置: 登记工厂或删除该条。");
                }

                logger?.LogWarning("{Message}", message);
                Diag.WriteLine($"[CAPS-PLUGIN] {entry.Id}=missing");
                continue;
            }

            // required 一律前台：后台链的异常由 Bootstrap 兜底吞掉，required 会退化成「静默缺失」，
            // 与声明语义相反（TASK172 §8 评审结论 — 宁可启动多等百余毫秒，也不要少一个必需插件还照常启动）。
            var inForeground = entry.Load == PluginLoadMode.Foreground || entry.Required;
            var load = new PluginLoad(entry, factory, inForeground);
            if (inForeground) {
                if (entry.Required && entry.Load == PluginLoadMode.Background) {
                    Diag.WriteLine($"[CAPS-PLUGIN] {entry.Id}=required-forced-foreground");
                }
                foreground.Add(load);
            } else {
                background.Add(load);
            }
        }

        return (foreground, background);
    }

    /// <summary>
    /// 读取用户禁用的插件展示名集合（/plugin disable 持久化的 plugins.disabledPlugins）。
    /// 配置缺失/格式损坏/读取异常时返回空集合（fail-open 继续加载 — 禁用是用户偏好，不是安全边界，
    /// 不能因配置坏掉把启动链一起打断）；Diag 留痕便于排查。
    /// </summary>
    private static async Task<HashSet<string>> LoadDisabledPluginsAsync(
        IServiceProvider services, ILogger? logger, CancellationToken ct) {
        var empty = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var configService = services.GetService<IConfigurationService>();
        if (configService is null) return empty;
        try {
            var disabledJson = await configService.GetAsync("plugins.disabledPlugins", ct).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(disabledJson)) return empty;
            var names = RelaxedJsonSerializer.Deserialize(disabledJson, PluginSettingsJsonContext.Default.ListString);
            if (names is null || names.Count == 0) return empty;
            Diag.WriteLine($"[CAPS-PLUGIN] disabled={string.Join(",", names)}");
            return new HashSet<string>(names, StringComparer.OrdinalIgnoreCase);
        } catch (Exception ex) when (ex is not OperationCanceledException) {
            logger?.LogWarning(ex, "[MCP] 读取 plugins.disabledPlugins 失败，按全部启用处理");
            Diag.WriteLine($"[CAPS-PLUGIN] disabled-read-failed {ex.GetType().Name}: {ex.Message}");
            return empty;
        }
    }

    /// <summary>
    /// 安全加载工作流插件（插件公共路径）：
    /// 失败仅记日志不阻断启动（required 且非取消时抛出 — 仅 foreground 路径能 fail-closed）；
    /// 宿主关闭取消静默（Handle Dispose 触发的取消非失败 — 否则取消噪音淹没真实加载错误日志）。
    /// </summary>
    private static async Task LoadPluginSafeAsync(PluginLoad load, IServiceProvider services, ILogger? logger, CancellationToken ct) {
        var sw = PerfTimer.Start($"  插件 {load.Entry.Id}");
        try {
            await load.Factory.Load(services, ct).ConfigureAwait(false);
            sw?.Stop();
            Diag.WriteLine($"[CAPS-PLUGIN] {load.Entry.Id}=loaded mode={(load.Foreground ? "foreground" : "background")}");
        } catch (OperationCanceledException) when (ct.IsCancellationRequested) {
            // 宿主关闭取消 — 静默收尾（非失败）
        } catch (Exception ex) {
            logger?.LogError(ex, "[MCP] Load{PluginId} failed", load.Entry.Id);
            Diag.WriteLine($"[CAPS-PLUGIN] {load.Entry.Id}=failed {ex.GetType().Name}: {ex.Message}");
            if (load.Entry.Required && !ct.IsCancellationRequested) {
                throw new InvalidOperationException($"[COMPOSE] required 插件 '{load.Entry.Id}' 加载失败: {ex.Message}", ex);
            }
        }
    }

    /// <summary>一条待加载计划 — YAML 条目、静态工厂与实际入队（前台/后台，required 可能覆盖声明的 load）。</summary>
    private readonly record struct PluginLoad(PluginEntry Entry, PluginFactory Factory, bool Foreground);

    /// <summary>
    /// 插件就绪钩子 — 全部加载成功后同步工具列表 + 刷新 kernel.Plugins
    /// （原 ConfigureAsync 尾部逻辑原样迁移；异常由 Bootstrap SafeAsync 兜底吞掉）
    /// </summary>
    private static async Task OnPluginsReadyAsync(IServiceProvider services, ILogger? logger, CancellationToken ct, bool skipChat) {
        await RegisterSyntheticOutputToolAsync(services, logger, ct).ConfigureAwait(false);

        try {
            var toolsBridge = services.GetRequiredService<Core.DependencyInjection.McpToolSyncBridge>();
            await toolsBridge.OnToolsListChangedAsync(ct).ConfigureAwait(false);
        } catch (Exception ex) {
            HandleRefreshError(ex, logger);
        }

        if (!skipChat)
            await RefreshKernelPluginsAsync(services, logger).ConfigureAwait(false);
    }

    /// <summary>
    /// 启动期校验 --json-schema — 非法时直接失败，不进入请求模型阶段。
    /// </summary>
    private static void ValidateSyntheticOutputSchema(IServiceProvider services, CommandLineOptions? options) {
        if (string.IsNullOrEmpty(options?.JsonSchema))
            return;
        var validator = services.GetRequiredService<IJsonSchemaValidator>();
        var result = validator.ValidateSchema(options.JsonSchema);
        if (result.IsValid)
            return;
        var errors = string.Join("; ", result.Errors.Select(e => $"{e.Path}: {e.Message}"));
        throw ConfigurationException.Invalid("json-schema", options.JsonSchema, $"JSON Schema 无效（{errors}）");
    }

    /// <summary>
    /// 当 --json-schema 参数存在时，动态注册 StructuredOutput 合成工具到 IToolRegistry
    /// 对齐 TS: createSyntheticOutputTool(jsonSchema) → tools = [...tools, syntheticOutputTool]
    /// </summary>
    internal static async Task RegisterSyntheticOutputToolAsync(IServiceProvider services, ILogger? logger, CancellationToken ct) {
        var options = services.GetService<CommandLineOptions>();
        if (string.IsNullOrEmpty(options?.JsonSchema)) return;

        try {
            var toolRegistry = services.GetRequiredService<IToolRegistry>();
            var validator = services.GetRequiredService<IJsonSchemaValidator>();

            var schemaValidation = validator.ValidateSchema(options.JsonSchema);
            if (!schemaValidation.IsValid) {
                var errors = string.Join("; ", schemaValidation.Errors.Select(e => $"{e.Path}: {e.Message}"));
                // 非法 Schema 不能只写日志后继续：用户会以为结构化输出已生效，实际拿到自由文本。
                throw ConfigurationException.Invalid("json-schema", options.JsonSchema,
                    $"JSON Schema 无效（{errors}）");
            }

            var handler = new SyntheticOutputToolHandler(validator, options.JsonSchema);
            await toolRegistry.RegisterToolAsync(
                SystemToolNameEnumConstants.SyntheticOutput,
                "Provide structured output conforming to the registered JSON Schema",
                BuildSyntheticOutputSchema(options.JsonSchema),
                async (toolName, args, innerCt, onProgress) => await handler.ProvideStructuredOutputAsync(
                    args.TryGetValue("input", out var inputEl) ? inputEl.GetString() ?? string.Empty : string.Empty,
                    innerCt).ConfigureAwait(false),
                ct,
                ToolKind.System,
                ToolGroupNameConstants.StructuredOutput).ConfigureAwait(false);

            logger?.LogInformation("[StructuredOutput] 合成工具已注册 (--json-schema 验证通过)");
        } catch (ConfigurationException) {
            throw;
        } catch (Exception ex) {
            logger?.LogError(ex, "[StructuredOutput] 合成工具注册失败");
        }
    }

    /// <summary>
    /// 从 JSON Schema 字符串构建合成工具的 ToolSchema
    /// 合成工具接受单个 input 参数（JSON 字符串），由 handler 内部验证是否符合 Schema
    /// </summary>
    internal static ToolSchema BuildSyntheticOutputSchema(string schemaJson) =>
        new() {
            Type = "object",
            Properties = new() {
                ["input"] = new ToolSchemaProperty {
                    Type = "string",
                    Description = $"JSON output conforming to this schema: {schemaJson}"
                }
            },
            Required = ["input"]
        };

    /// <summary>
    /// 从 IToolRegistry 刷新 kernel.Plugins — 把所有注册的工具（MCP + 斜杠）挂载到 IChatClient
    /// </summary>
    private static async Task RefreshKernelPluginsAsync(IServiceProvider services, ILogger? logger, CancellationToken cancellationToken = default) {
        try {
            var chatClient = services.GetService<IChatClient>();
            var toolRegistry = services.GetService<IToolRegistry>();
            if (chatClient is null || toolRegistry is null)
                return;

            var bridge = new McpToolBridge(toolRegistry);
            var plugins = await bridge.CreatePluginAsync(cancellationToken).ConfigureAwait(false);

            chatClient.Plugins.Remove(ToolGroupNameConstants.CoreTools);
            chatClient.Plugins.Remove(ToolGroupNameConstants.McpTools);
            foreach (var p in plugins)
                chatClient.Plugins.Add(p);

            var totalCount = plugins.Sum(p => p.Functions.Count());
            logger?.LogDebug("[MCP] kernel.Plugins 已刷新，{GroupCount} 组 {Count} 个工具", plugins.Count, totalCount);
        } catch (ObjectDisposedException ex) {
            // 引擎关闭期良性竞态：Host 已 dispose（宿主资源已释放）而后台刷新任务晚到 — 非故障，
            // 降级 Debug 避免 E2E NoErrors 断言误报（CLI 每轮退出与 McpPluginBootstrap 后台加载的时序差）
            logger?.LogDebug(ex, "[MCP] 刷新 kernel.Plugins 跳过：引擎已关闭");
        } catch (Exception ex) {
            HandleRefreshError(ex, logger);
        }
    }

    /// <summary>刷新错误分类处置（internal — 退出竞态降级测试面）：ObjectDisposedException =
    /// 退出竞态良性噪音（宿主释放容器后 LocalToolRegistry 内部锁已释放，后台就绪钩子/变更事件仍
    /// 触发刷新 — 进程将亡刷新无意义）→ Debug 静默，对齐 McpPluginBootstrap"宿主关闭取消静默"先例；
    /// 其余异常保持 Error（真实故障不得静默 — CI E2E NoErrors 断言依赖 stderr 无 fail 级噪音）。</summary>
    internal static void HandleRefreshError(Exception ex, ILogger? logger) {
        if (ex is ObjectDisposedException) {
            logger?.LogDebug(ex, "[MCP] 刷新 kernel.Plugins 跳过 — 退出竞态（工具注册表已随宿主释放）");
            return;
        }

        logger?.LogError(ex, "[MCP] 刷新 kernel.Plugins 失败");
    }
}

/// <summary>引擎侧读取 plugins.disabledPlugins（字符串数组）的源码生成 JSON 上下文（AOT 安全）。</summary>
[JsonSerializable(typeof(List<string>))]
internal sealed partial class PluginSettingsJsonContext : JsonSerializerContext;
