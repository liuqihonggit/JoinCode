namespace Core.DependencyInjection;

/// <summary>
/// MCP 装配的工厂零件（ADR 0182）——装配由 services/mcp.yaml 声明，这里只负责「怎么造」。
/// </summary>
public static class McpParts {
    /// <summary>
    /// 注册全部工具 handler 的委托 — 由 <see cref="Core.Services.McpService"/> 在初始化时调用。
    /// <para>
    /// 委托自身接收 <see cref="IServiceProvider"/>（不是捕获容器），因此工厂无参数：
    /// 过滤委托在调用期才从容器解析，容器与委托之间不会形成构造期依赖。
    /// </para>
    /// </summary>
    /// <returns>工具注册委托。</returns>
    public static Func<IMcpToolRegistry, IServiceProvider, CancellationToken, Task<IMcpToolRegistry>> CreateToolRegistrationFactory() {
        return async (registry, sp, ct) => {
            var toolFilter = sp.GetService<Func<string, bool>>();
            // TASK100 S4 收尾：能力声明同时治理工具表 —— 关掉 todo 不该只剩「服务为 null 但工具还在」。
            // 两个过滤条件是「与」：既有的 CLI 过滤（SkipChatServices 只留 gh_*）不能被能力门禁绕过，
            // 反过来也一样。两者都全开时返回 null，让生成代码走「不过滤」快路径（零回归）。
            var gate = sp.GetService<ToolCapabilityGate>();
            var effectiveFilter = ComposeToolFilter(toolFilter, gate);
            Diag.WriteLine($"[TOOL-GATE] {gate?.Describe() ?? "gate=absent"} filter={(effectiveFilter is null ? "none" : "active")}");
            var sw = PerfTimer.Start($"  RegisterAll (filter={effectiveFilter is not null})");
            IMcpToolRegistry result;
            if (UseEagerToolRegistration()) {
                // NativeAOT / 排障：走生成器的强类型全量注册（会一次性解析全部 handler）
                result = await GeneratedToolHandlerRegistration_JoinCode_Composition
                    .RegisterAllMcpToolDispatchAsync(registry, sp, ct, effectiveFilter).ConfigureAwait(false);
            } else {
                // 默认路径：只把工具「描述」装进表（纯数据，零 handler 加载），
                // handler 由 LazyToolHandler 在首次调用该工具时按类型名激活。
                var tools = GeneratedToolHandlerRegistration_JoinCode_Composition.BuildLazyToolHandlers(sp, ct);
                if (effectiveFilter is not null)
                    tools = tools.Where(h => effectiveFilter(h.Name)).ToList();
                PerfTimer.Mark($"  惰性工具表: {tools.Count} 个");
                await registry.RegisterToolsBatchAsync(tools, ct).ConfigureAwait(false);
                result = registry;

                if (string.Equals(Environment.GetEnvironmentVariable(JccEnvVar.ToolSelftest.ToValue()), "1", StringComparison.Ordinal)) {
                    // 惰性化把「handler 依赖缺失」推迟到调用期，排障时需要一次可见的全量探测。
                    // 先记程序集数（此时 handler 均未激活），再激活 —— 两个数字之差就是「被推迟加载」的规模。
                    Console.Error.WriteLine($"[TOOL-SELFTEST] 工具表构建后已加载程序集 {AppDomain.CurrentDomain.GetAssemblies().Length} 个");
                    var report = JoinCode.Abstractions.Tools.ToolBindingHub.VerifyAll(sp, ct);
                    Console.Error.WriteLine($"[TOOL-SELFTEST] 可激活 {report.Activated}/{report.Total} 个 handler 绑定");
                    Console.Error.WriteLine($"[TOOL-SELFTEST] 全部激活后已加载程序集 {AppDomain.CurrentDomain.GetAssemblies().Length} 个");
                    foreach (var failure in report.Failures)
                        Console.Error.WriteLine($"[TOOL-SELFTEST] ✗ {failure}");
                }
            }
            sw?.Stop();
            return result;
        };
    }

    /// <summary>
    /// 工具评分配置 — 从 <see cref="WorkflowConfig"/> 的 <c>ToolExecution.ToolScore</c> 派生（ADR 0183）。
    /// </summary>
    /// <param name="config">工作流配置。</param>
    /// <returns>评分配置。</returns>
    public static ToolScoreConfig CreateToolScoreConfig(WorkflowConfig config) =>
        config.ToolExecution.ToolScore.ToToolScoreConfig();

    /// <summary>
    /// 工具黑名单 — 从 <see cref="WorkflowConfig"/> 的 <c>ToolExecution.BlacklistedTools</c> 派生（忽略大小写）。
    /// </summary>
    /// <param name="config">工作流配置。</param>
    /// <returns>黑名单集合。</returns>
    public static HashSet<string> CreateBlacklistedTools(WorkflowConfig config) =>
        new(config.ToolExecution.BlacklistedTools, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// 工具罚分表 — 从 <see cref="WorkflowConfig"/> 的 <c>ToolExecution.ToolPenalties</c> 派生（忽略大小写）。
    /// </summary>
    /// <param name="config">工作流配置。</param>
    /// <returns>罚分表。</returns>
    public static Dictionary<string, int> CreateToolPenalties(WorkflowConfig config) =>
        new(config.ToolExecution.ToolPenalties, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// 超图自定义超边 — 启动时从 <see cref="WorkflowConfig"/> 的 <c>ToolExecution.CustomHyperedges</c> 加载。
    /// </summary>
    /// <param name="config">工作流配置。</param>
    /// <returns>自定义超边列表。</returns>
    public static List<HyperedgeSettings> CreateCustomHyperedges(WorkflowConfig config) =>
        config.ToolExecution.CustomHyperedges;

    /// <summary>
    /// 组合两个工具过滤条件（CLI 层与能力层）—— 二者是「与」关系，任一层不放行即不注册。
    /// <para>
    /// 都全开时返回 <see langword="null"/>：生成代码据此走「不过滤」快路径，
    /// 未配置能力裁剪的宿主因此与改动前逐字节等价。
    /// </para>
    /// </summary>
    /// <param name="cliFilter">既有 CLI 过滤（如 <c>SkipChatServices</c> 只留 <c>gh_*</c>）；可为 <see langword="null"/>。</param>
    /// <param name="gate">能力门禁；为 <see langword="null"/> 表示宿主未装配能力视图。</param>
    /// <returns>组合后的过滤委托；无需过滤时为 <see langword="null"/>。</returns>
    private static Func<string, bool>? ComposeToolFilter(Func<string, bool>? cliFilter, ToolCapabilityGate? gate) {
        // DSG082：recall_history 只在 ContextHandoff 正式模式且 ContextHandoffHistorySearch=1 时注册；
        // 其余模式（A 对照 / C 影子 / D 消融）不暴露该工具，工具面差异记入实验记录。
        // DSG084：slash_call 只随 AiSlashInvoke 开关注册；recall_map 只随 ContextMapRetrieval 注册（工具面默认不可见由 EffectiveTools 再按运行期指针状态控制）。
        static bool HandoffToolEnabled(string name) {
            if (string.Equals(name, "recall_history", StringComparison.Ordinal))
                return JccContextHandoffMode.Mode == ContextHandoffMode.Handoff;
            if (string.Equals(name, "slash_call", StringComparison.Ordinal))
                return JccAiContextMapMode.AiSlashEnabled;
            if (string.Equals(name, "recall_map", StringComparison.Ordinal))
                return JccAiContextMapMode.Retrieval;
            return true;
        }

        if (gate is null || !gate.HasActiveFilter)
            return cliFilter is null ? HandoffToolEnabled : name => cliFilter(name) && HandoffToolEnabled(name);

        var activeGate = gate;
        if (cliFilter is null)
            return name => activeGate.IsToolEnabled(name) && HandoffToolEnabled(name);

        return name => cliFilter(name) && activeGate.IsToolEnabled(name) && HandoffToolEnabled(name);
    }

    /// <summary>
    /// 是否需要走「强类型全量注册」路径。
    /// </summary>
    /// <remarks>
    /// 惰性路径依赖运行期的 handler 激活（<c>ActivatorUtilities</c>），
    /// NativeAOT 下反射元数据被裁剪、动态代码不可用，只能退回生成器的强类型注册。
    /// <c>JCC_EAGER_TOOL_REGISTRATION=1</c> 用于对照排障：怀疑某个工具在惰性路径下行为不同时，
    /// 打开它即可回到改动前的语义。
    /// </remarks>
    /// <returns>应走强类型注册时为 <see langword="true"/>。</returns>
    private static bool UseEagerToolRegistration() {
        if (!System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeSupported)
            return true;

        return string.Equals(
            Environment.GetEnvironmentVariable(JccEnvVar.EagerToolRegistration.ToValue()),
            "1",
            StringComparison.Ordinal);
    }
}
