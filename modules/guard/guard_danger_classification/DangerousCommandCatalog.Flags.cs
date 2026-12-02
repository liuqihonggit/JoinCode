namespace Core.Security.DangerClassification;

/// <summary>
/// 参数、组合、路径映射表构建 — 数据全部来自内嵌 <c>resources/guard/danger_rules.yml</c>（加载器 <see cref="DangerRuleData"/>）
/// 5级分级: 黄灯=未知, 绿灯=可撤回, 红灯=不可撤回, 黑灯=直接拒绝
/// </summary>
public static partial class DangerousCommandCatalog {
    /// <summary>
    /// 危险参数 — <c>applies_to: destructive</c> 的条目在 yml 里只写一次，
    /// 这里展开成「删除 / 写类命令」集合，避免新增删除命令时两处维护。
    /// </summary>
    private static FrozenDictionary<string, FlagEntry> BuildFlags() {
        var destructive = BuildDestructiveFlagCommands();
        var entries = new Dictionary<string, FlagEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var spec in DangerRuleData.Default.Flags) {
            entries[spec.Flag] = new FlagEntry(
                spec.Flag,
                spec.RiskType,
                spec.Level,
                spec.Description,
                spec.AppliesToDestructive ? destructive : null);
        }
        return entries.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
    }

    private static IReadOnlyList<CombinationEntry> BuildCombinations() => DangerRuleData.Default.Combinations;

    /// <summary>
    /// 危险命令字符串模式 — 供 AutoModeClassifier/PermissionConfig 正则模糊匹配共用 — P0-② 单数据源
    /// </summary>
    private static DangerousPatternEntry[] BuildDangerousCommandPatterns() => DangerRuleData.Default.DangerousPatterns;

    private static FrozenDictionary<string, CommandDangerLevel> BuildDangerousPaths() => DangerRuleData.Default.DangerousPaths;

    private static FrozenDictionary<CommandRisk, CommandDangerLevel> BuildRiskToLevelMap() => DangerRuleData.Default.RiskToLevel;

    /// <summary>
    /// 根据 CommandRisk 推断默认 CommandDangerLevel（用于无显式等级时的降级推断）
    /// </summary>
    public static CommandDangerLevel InferLevel(CommandRisk risk) => RiskToLevelMap.GetValueOrDefault(risk, CommandDangerLevel.Execution);

    /// <summary>
    /// 合并多个 CommandDangerLevel，取最高危险等级
    /// </summary>
    public static CommandDangerLevel MergeLevels(params CommandDangerLevel[] levels) {
        var max = CommandDangerLevel.Safe;
        foreach (var level in levels) {
            if (level > max)
                max = level;
        }
        return max;
    }
}
