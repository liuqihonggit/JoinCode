namespace JoinCode.Pipelines;

/// <summary>DataDrivenPipelineComposition — Registration。</summary>
public static partial class DataDrivenPipelineComposition {
    /// <summary>
    /// 注册基础中间件服务 — 包含 CLI 独有聊天中间件、通用泛型中间件
    /// </summary>
    public static IServiceCollection RegisterBaseMiddlewareServices(this IServiceCollection services) {
        // 基础聊天中间件由 services/pipelines.yaml 声明（场景 pipelines，ADR 0182），
        // 装配入口只取场景子集，不再逐行 AddSingleton。
        services.AddJoinCodePipelinesScenarioServices("pipelines");
        return services;
    }
    /// <summary>
    /// 注册节点工厂解析器 —— 生产（<see cref="AddDataDrivenPipelines"/>）与测试宿主
    /// （<c>AddTestPipelines</c>）共用这一份组装口径。
    /// <para>
    /// TASK100 S8（§24.2）：过去只吃手写清单，新增 [NodeFactory] 节点若忘了改手写清单，
    /// 门禁与 --dump-nodes 都绿、运行期却静默跳过该中间件。现在以编译期 catalog 为底、
    /// 手写清单为覆盖层（手写优先，保住 22 条参数化工厂的限流/重试参数）。
    /// </para>
    /// <para>
    /// TASK100 S9（§25）：preprocess 两条链改为按 profile 经 <see cref="NodeServiceResolver"/>
    /// 解析后，凡是要装配 <c>IChatPreprocessor</c> 的宿主都必须注册本解析器 —— 否则
    /// profile 声明的节点全部解析不到，链装配直接 fail-fast（测试宿主只注册 NodeRegistry
    /// 就属于这一类缺口，实证见 sync.integration ChatServiceTests）。
    /// </para>
    /// </summary>
    /// <param name="services">DI 容器</param>
    /// <returns>已注册解析器的 <see cref="IServiceCollection"/> 实例。</returns>
    public static IServiceCollection AddNodeServiceResolver(this IServiceCollection services) =>
        services.AddSingleton<NodeServiceResolver>(_ => NodeServiceResolver.BuildWithFallback(
            BuildNodeFactories(),
            Core.DependencyInjection.NodeFactoryContribution.Create()));
    /// <summary>
    /// 数据驱动的管道组装 — 从 YAML Profile 配置组装所有16条管道
    /// </summary>
    /// <param name="services">DI 容器</param>
    /// <param name="profileName">Profile 名称（如 base/headless/sdk/ci）</param>
    public static IServiceCollection AddDataDrivenPipelines(this IServiceCollection services, string profileName) {
        ArgumentException.ThrowIfNullOrEmpty(profileName);

        // 注册基础中间件服务（新旧路径共享）
        services.RegisterBaseMiddlewareServices();

        // 注册 NodeServiceResolver（与测试宿主共用同一口径，见 AddNodeServiceResolver）
        services.AddNodeServiceResolver();

        // 注册 IProfileManager + ResolvedProfile（DSG049: 运行期 Profile 动态切换）
        services.AddSingleton<IProfileManager>(sp => {
            var resolver = sp.GetRequiredService<NodeProfileResolver>();
            var profiles = NodeProfileLoader.LoadFromResources(fileSystem: sp.GetService<IFileSystem>());

            // G6 经验继承：每轮从 profileName 基底重新解析（H₀ 重置红线），
            // 仅当显式设置 JCC_EXPERIENCE_ADOPT 时才叠加匹配经验的 patch。
            // patch 进入 IProfileManager.Current → 被限流等中间件真实消费（非死数据）。
            var fs = sp.GetService<IFileSystem>();
            var adopted = fs is null
                ? []
                : Composition.Improvement.ImprovementStore.LoadAdoptedPatches(fs);

            // TASK098：默认仍走 HarnessComposer（内部已收敛到统一 DeltaComposer 入口），保持 TASK097 零回归。
            ResolvedProfile initial;
            if (Environment.GetEnvironmentVariable(JccEnvVar.Probe.ToValue()) == "1" && adopted.Count > 0) {
                // Probe 门禁显式开启：把经验 patch 包装成 Round delta，用生产限流器跑真实行为对比。
                // FAIL → fail-closed 回 H₀（经验不进生产消费端），绝不因为"检索命中"就信任经验。
                var resolver0 = new NodeProfileResolver(profiles);
                var skeleton = resolver0.Resolve(profileName);
                var deltas = adopted.Select(p => Composition.Improvement.CompositionDelta.FromExperience(p, null, null)).ToArray();
                var handle = Composition.Improvement.DeltaComposer.ComposeSafe(skeleton, deltas);
                var verdict = Composition.Improvement.BehaviorProbe.Compare(skeleton, handle.Current);
                if (verdict.Passed) {
                    initial = handle.Current;
                } else {
                    Console.Error.WriteLine(
                        $"[PROBE-GATE] 启动期行为门禁拒绝经验（JCC_PROBE=1）：{verdict.Reason}" +
                        " 拦截层: DataDrivenPipelineComposition 启动装配。" +
                        " 正确写法: 修正经验 patch 或关闭 JCC_PROBE 回到纯 cue 采纳。");
                    initial = skeleton;
                }
                handle.Dispose(); // 只取 Current 的值对象，不留句柄（组合在本进程长期存活由 IProfileManager 承载）。
            } else {
                // ComposeSafe: patch 与所选 profile 不兼容时 fail-closed 回退干净态，绝不因经验阻断启动。
                initial = Composition.Improvement.HarnessComposer.ComposeSafe(profiles, profileName, adopted);
            }

            var logger = sp.GetService<ILoggerFactory>()?.CreateLogger<ProfileManager>();
            return new ProfileManager(resolver, initial, logger);
        });

        // 管道组装由 services/pipelines-flows.yaml 声明（ADR 0182）——装配入口不再逐条写
        // services.AddSingleton<MiddlewarePipeline<...>>(sp => ...)，看 YAML 即可知道装了哪些管道。
        // 注意：与 RegisterBaseMiddlewareServices 的 "pipelines" 场景不重叠，重复调用会让
        // profile 切换订阅两次。
        services.AddJoinCodePipelinesScenarioServices("pipelines-flows");

        return services;
    }
}
