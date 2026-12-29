namespace JoinCode.Abstractions.Configuration.FeatureFlags;

/// <summary>
/// 用户可选的上下文压缩策略（DSG084 配套）— 默认 Claude Code 方案（多轮微压缩 + 摘要）。
/// 模型主动压缩是正交触发器（<see cref="JccCompactionRuntime.ModelProactive"/>），不属于策略本身。
/// </summary>
public enum CompactionStrategy {
    /// <summary>Claude Code 方案：每轮微压缩旧工具结果 + 阈值时单次结构化摘要（默认）。</summary>
    ClaudeCode,
    /// <summary>MapReduce 分块摘要 + map 索引 + 按需 recall_map 检索（DSG084）。</summary>
    MapReduce,
    /// <summary>交接文档 + 硬切窗口 + 档案检索（DSG082）。</summary>
    Handoff
}

/// <summary>
/// 压缩模式运行期状态与解析（默认 Claude Code；环境变量实验臂仍可覆盖，供 DSG082/DSG084 探针与 AB 使用）。
/// <para>唯一用户入口：<c>/compaction</c> 斜杠命令；持久化到 settings 的 current.compactionMode /
/// current.compactionModelProactive，启动时由 EngineApplicationBuilder 写入本类。</para>
/// </summary>
public static class JccCompactionRuntime {
    private const string ClaudeCodeValue = "claude-code";
    private const string MapReduceValue = "map-reduce";
    private const string HandoffValue = "handoff";

    private static int _strategy;
    private static int _modelProactive;

    /// <summary>用户配置的压缩策略（不受环境变量实验臂影响，默认 Claude Code）。</summary>
    public static CompactionStrategy Strategy => (CompactionStrategy)Volatile.Read(ref _strategy);

    /// <summary>是否允许模型通过 slash_call 主动触发压缩（正交于策略，默认关闭）。</summary>
    public static bool ModelProactive => Volatile.Read(ref _modelProactive) != 0;

    /// <summary>用户配置策略的规范字符串。</summary>
    public static string StrategyValue => Strategy switch {
        CompactionStrategy.MapReduce => MapReduceValue,
        CompactionStrategy.Handoff => HandoffValue,
        _ => ClaudeCodeValue,
    };

    /// <summary>解析用户可写策略名；接受 claude-code/claude、map-reduce/mapreduce、handoff。</summary>
    /// <param name="value">原始值。</param>
    /// <param name="strategy">解析结果。</param>
    /// <returns>合法返回 true。</returns>
    public static bool TryParseStrategy(string? value, out CompactionStrategy strategy) {
        switch ((value ?? string.Empty).Trim().ToLowerInvariant().Replace("_", "-")) {
            case "claude-code":
            case "claude":
            case "claudecode":
                strategy = CompactionStrategy.ClaudeCode;
                return true;
            case "map-reduce":
            case "mapreduce":
            case "map":
                strategy = CompactionStrategy.MapReduce;
                return true;
            case "handoff":
                strategy = CompactionStrategy.Handoff;
                return true;
            default:
                strategy = CompactionStrategy.ClaudeCode;
                return false;
        }
    }

    /// <summary>把任意持久化值归一为规范策略名；非法/空回落默认 claude-code。</summary>
    /// <param name="value">原始值。</param>
    /// <returns>规范策略名。</returns>
    public static string NormalizeStrategyValue(string? value) =>
        TryParseStrategy(value, out var strategy)
            ? strategy switch {
                CompactionStrategy.MapReduce => MapReduceValue,
                CompactionStrategy.Handoff => HandoffValue,
                _ => ClaudeCodeValue,
            }
            : ClaudeCodeValue;

    /// <summary>设置策略（仅改用户配置态；下一轮压缩按新策略路由）。</summary>
    /// <param name="strategy">策略。</param>
    public static void SetStrategy(CompactionStrategy strategy) => Volatile.Write(ref _strategy, (int)strategy);

    /// <summary>设置模型主动压缩开关。</summary>
    /// <param name="enabled">是否开启。</param>
    public static void SetModelProactive(bool enabled) => Volatile.Write(ref _modelProactive, enabled ? 1 : 0);

    /// <summary>启动/测试重置：默认 Claude Code、模型主动压缩关闭。</summary>
    public static void Reset() {
        Volatile.Write(ref _strategy, (int)CompactionStrategy.ClaudeCode);
        Volatile.Write(ref _modelProactive, 0);
    }
}

/// <summary>
/// 压缩策略有效值解析 — 环境变量实验臂（DSG082/DSG084）优先于用户设置，保证探针/AB 可独立控臂；
/// 无环境实验覆盖时使用 <see cref="JccCompactionRuntime.Strategy"/>。
/// </summary>
public static class JccCompactionMode {
    /// <summary>实际生效策略（MapReduce &gt; Handoff &gt; 用户设置）。</summary>
    public static CompactionStrategy EffectiveStrategy {
        get {
            if (JccAiContextMapMode.MapFoldEnabled) return CompactionStrategy.MapReduce;
            if (JccContextHandoffMode.Mode != ContextHandoffMode.Legacy) return CompactionStrategy.Handoff;
            return JccCompactionRuntime.Strategy;
        }
    }

    /// <summary>当前是否走 Claude Code 渐进式微压缩 + 摘要路径。</summary>
    public static bool IsClaudeCode => EffectiveStrategy == CompactionStrategy.ClaudeCode;
}
