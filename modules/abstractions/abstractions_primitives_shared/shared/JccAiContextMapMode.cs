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
    /// <summary>AI 主动斜杠总开关是否开启。</summary>
    public static bool AiSlashEnabled => FeatureFlagCatalog.GetBool(JccFeatureFlag.AiSlashInvoke);

    /// <summary>AI 主动斜杠影子模式（总开关开且子开关开时为 true）。</summary>
    public static bool AiSlashShadow => AiSlashEnabled && FeatureFlagCatalog.GetBool(JccFeatureFlag.AiSlashInvokeShadow);

    /// <summary>是否允许 AI 通过通用入口触发 compact（总开关与白名单子开关同时开）。</summary>
    public static bool AiSlashCompactAllowed =>
        AiSlashEnabled && FeatureFlagCatalog.GetBool(JccFeatureFlag.AiSlashInvokeCompact);

    /// <summary>MapReduce 折叠总开关是否开启。</summary>
    public static bool MapFoldEnabled => FeatureFlagCatalog.GetBool(JccFeatureFlag.ContextMapFold);

    /// <summary>MapReduce 影子模式（总开关开且子开关开时为 true）。</summary>
    public static bool MapFoldShadow => MapFoldEnabled && FeatureFlagCatalog.GetBool(JccFeatureFlag.ContextMapFoldShadow);

    /// <summary>上下文地图按需检索是否启用（总开关与子开关同时开）。</summary>
    public static bool Retrieval => MapFoldEnabled && FeatureFlagCatalog.GetBool(JccFeatureFlag.ContextMapRetrieval);

    /// <summary>当前 MapReduce 模式（总开关关闭恒为 Legacy）。</summary>
    public static ContextMapFoldMode MapFoldMode {
        get {
            if (!MapFoldEnabled) return ContextMapFoldMode.Legacy;
            if (MapFoldShadow) return ContextMapFoldMode.Shadow;
            return Retrieval ? ContextMapFoldMode.MapFold : ContextMapFoldMode.MapFoldNoRetrieval;
        }
    }
}

/// <summary>
/// 上下文地图运行期指针状态（DSG084）— 只有本进程成功注入过 map 指针后才允许
/// <c>recall_map</c> 进入模型工具面；压缩前保持默认不可见。
/// </summary>
public static class JccContextMapRuntime {
    private static int _pointerInjected;

    /// <summary>当前进程是否已注入过 map 指针。</summary>
    public static bool PointerInjected => Volatile.Read(ref _pointerInjected) != 0;

    /// <summary>标记已注入 map 指针（幂等）。</summary>
    public static void MarkPointerInjected() => Volatile.Write(ref _pointerInjected, 1);

    /// <summary>复位（测试与隔离场景用）。</summary>
    public static void Reset() => Volatile.Write(ref _pointerInjected, 0);
}
