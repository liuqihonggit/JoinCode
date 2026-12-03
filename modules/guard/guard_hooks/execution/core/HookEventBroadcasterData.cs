namespace Core.Hooks;

/// <summary>
/// 钩子事件广播配置数据 — 从内嵌 <c>resources/guard/hook_events.yml</c> 读取。
/// <para>配置改动只改 yml，此处只做解析与冻结；解析失败即抛错（fail-closed），不静默降级。</para>
/// </summary>
internal sealed class HookEventBroadcasterData {
    /// <summary>内嵌资源名。</summary>
    internal const string ResourceName = "JoinCode.Guard.hook_events.yml";

    private static readonly Lazy<HookEventBroadcasterData> SharedLazy = new(Load, LazyThreadSafetyMode.ExecutionAndPublication);

    private HookEventBroadcasterData(FrozenSet<HookEvent> alwaysEmittedEvents) {
        AlwaysEmittedEvents = alwaysEmittedEvents;
    }

    /// <summary>内嵌默认数据。</summary>
    internal static HookEventBroadcasterData Default => SharedLazy.Value;

    /// <summary>始终广播的事件集合。</summary>
    internal FrozenSet<HookEvent> AlwaysEmittedEvents { get; }

    /// <summary>解析 yml（纯内存，便于单测）。</summary>
    /// <param name="yaml">YAML 文本。</param>
    /// <param name="source">来源标识（资源名或文件路径），出现在错误信息里。</param>
    /// <returns>解析结果。</returns>
    internal static HookEventBroadcasterData Parse(string yaml, string source) {
        var root = SimpleYaml.ParseRoot(yaml, source);
        var values = SimpleYaml.GetScalarList(root, "always_emitted_events", source);
        if (values.Count == 0) {
            throw SimpleYaml.Fail(source, root, "缺少必填字段 'always_emitted_events'（不允许为空）");
        }

        var events = new HashSet<HookEvent>();
        foreach (var value in values) {
            var hookEvent = HookEventExtensions.FromValue(value)
                ?? throw SimpleYaml.Fail(source, root,
                    $"'always_emitted_events' 元素 '{value}' 不是合法的 HookEvent 枚举值");
            if (!events.Add(hookEvent)) {
                throw SimpleYaml.Fail(source, root, $"'always_emitted_events' 元素 '{value}' 重复");
            }
        }
        return new HookEventBroadcasterData(events.ToFrozenSet());
    }

    private static HookEventBroadcasterData Load() {
        var assembly = typeof(HookEventBroadcasterData).Assembly;
        using var stream = assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException(
                $"[GUARD-RESOURCE-MISSING] 未找到内嵌资源 '{ResourceName}'；检查 Guard.Hooks.csproj 的 EmbeddedResource 声明");
        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd(), "embedded:" + ResourceName);
    }
}
