namespace JoinCode.Abstractions.Configuration.FeatureFlags;

/// <summary>
/// 上下文地图实验臂（DSG084）— Legacy / 影子 / MapFold 正式 / 无检索消融。
/// </summary>
public enum ContextMapFoldMode {
    /// <summary>现有压缩路径（A 对照臂）。</summary>
    Legacy,
    /// <summary>影子模式：只写 map 索引与台账，不切窗口不改历史（B 臂）。</summary>
    Shadow,
    /// <summary>MapReduce 折叠 + 指针 + 按需检索（C 正式臂）。</summary>
    MapFold,
    /// <summary>MapReduce 折叠但无指针/检索（D 消融臂）。</summary>
    MapFoldNoRetrieval
}

/// <summary>
/// AI 主动斜杠命令与 MapReduce 上下文折叠的唯一判定入口（DSG084）。
/// <para>总开关关闭时子属性恒为 false、模式恒为 <see cref="ContextMapFoldMode.Legacy"/>；
/// 消费点只问本类，不各自组合环境变量。</para>
/// </summary>
public static class JccAiContextMapMode {
    /// <summary>环境变量 AI 主动斜杠实验开关（DSG084 探针使用；不读用户配置）。</summary>
    public static bool EnvAiSlashEnabled => FeatureFlagCatalog.GetBool(JccFeatureFlag.AiSlashInvoke);

    /// <summary>AI 主动斜杠总开关是否开启（环境实验开关或用户 /compaction model on）。</summary>
    public static bool AiSlashEnabled => EnvAiSlashEnabled || JccCompactionRuntime.ModelProactive;

    /// <summary>AI 主动斜杠影子模式（仅环境实验臂生效；用户开启模型主动压缩时直接正式执行）。</summary>
    public static bool AiSlashShadow =>
        EnvAiSlashEnabled && FeatureFlagCatalog.GetBool(JccFeatureFlag.AiSlashInvokeShadow);

    /// <summary>是否允许 AI 通过通用入口触发 compact（总开关开且白名单允许）。</summary>
    public static bool AiSlashCompactAllowed =>
        AiSlashEnabled
        && (JccCompactionRuntime.ModelProactive || FeatureFlagCatalog.GetBool(JccFeatureFlag.AiSlashInvokeCompact));

    /// <summary>环境变量 MapReduce 折叠实验开关（DSG084 探针使用；不读用户配置）。</summary>
    public static bool EnvMapFoldEnabled => FeatureFlagCatalog.GetBool(JccFeatureFlag.ContextMapFold);

    /// <summary>MapReduce 折叠总开关是否开启（环境实验开关或用户 /compaction mode map-reduce）。</summary>
    public static bool MapFoldEnabled => EnvMapFoldEnabled || JccCompactionRuntime.Strategy == CompactionStrategy.MapReduce;

    /// <summary>MapReduce 影子模式（仅环境实验臂；用户选择 map-reduce 时正式切窗）。</summary>
    public static bool MapFoldShadow =>
        EnvMapFoldEnabled && FeatureFlagCatalog.GetBool(JccFeatureFlag.ContextMapFoldShadow);

    /// <summary>上下文地图按需检索是否启用（环境实验臂按子开关；用户 map-reduce 模式默认开启）。</summary>
    public static bool Retrieval => EnvMapFoldEnabled
        ? FeatureFlagCatalog.GetBool(JccFeatureFlag.ContextMapRetrieval)
        : JccCompactionRuntime.Strategy == CompactionStrategy.MapReduce;

    /// <summary>当前 MapReduce 模式（环境实验臂优先；用户 map-reduce 为正式 C 臂；否则 Legacy）。</summary>
    public static ContextMapFoldMode MapFoldMode {
        get {
            if (EnvMapFoldEnabled) {
                if (MapFoldShadow) return ContextMapFoldMode.Shadow;
                return Retrieval ? ContextMapFoldMode.MapFold : ContextMapFoldMode.MapFoldNoRetrieval;
            }
            return JccCompactionRuntime.Strategy == CompactionStrategy.MapReduce
                ? ContextMapFoldMode.MapFold
                : ContextMapFoldMode.Legacy;
        }
    }
}

/// <summary>
/// 上下文地图运行期指针状态（DSG084）— 只有本进程成功注入过 map 指针后才允许
/// <c>recall_map</c> 进入模型工具面；压缩前保持默认不可见。
/// </summary>
public static class JccContextMapRuntime {
    private static int _pointerInjected;
    private static long _pointerInjectedAtTicks;

    /// <summary>当前进程是否已注入过 map 指针。</summary>
    public static bool PointerInjected => Volatile.Read(ref _pointerInjected) != 0;

    /// <summary>首次注入 map 指针的时刻（UTC）；未注入为 null。供暴露门控的 within_time_window 作窗口锚点（ADR 0266）。</summary>
    public static DateTimeOffset? PointerInjectedAt {
        get {
            var ticks = Volatile.Read(ref _pointerInjectedAtTicks);
            return ticks == 0 ? null : new DateTimeOffset(ticks, TimeSpan.Zero);
        }
    }

    /// <summary>标记已注入 map 指针（幂等；首次注入记录时刻，供门控时间窗口作锚点）。</summary>
    public static void MarkPointerInjected() {
        Volatile.Write(ref _pointerInjected, 1);
        _ = Interlocked.CompareExchange(ref _pointerInjectedAtTicks, DateTimeOffset.UtcNow.UtcTicks, 0);
    }

    /// <summary>复位（测试与隔离场景用）。</summary>
    public static void Reset() {
        Volatile.Write(ref _pointerInjected, 0);
        Volatile.Write(ref _pointerInjectedAtTicks, 0);
    }
}
