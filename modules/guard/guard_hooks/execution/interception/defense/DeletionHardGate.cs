namespace Core.Hooks.Execution.Interception.Defense;

/// <summary>删除闸门判定结果。</summary>
public enum DeletionGateVerdict {
    /// <summary>L0：无嫌疑，放行。</summary>
    Allow,

    /// <summary>L1：需要二阶段确认（AI 原样重发 + 确认码）。</summary>
    RequireConfirm,

    /// <summary>L2/L3：直接阻断，必须由用户手动执行或改用结构化删除工具。</summary>
    Block,
}

/// <summary>删除闸门决策 — 带人类可读原因。</summary>
/// <param name="Verdict">判定结果。</param>
/// <param name="Reason">原因（用于拒绝消息）。</param>
public sealed record DeletionGateDecision(DeletionGateVerdict Verdict, string Reason);

/// <summary>
/// 删除硬闸 — 兼容入口，实际评估委托给 <see cref="DeletionGateChain"/> 策略链（ADR 0228）。
/// <para>
/// 顺序即优先级：ReparsePoint → 受保护路径 → 不完整 → 不可核验 → 编译产物豁免 →
/// 容量硬阈 → 文件数硬阈 → 容量软阈 → 非空 → 截断/祖先 → 空目标放行。
/// 0.5GB 与 1000 文件为硬截断线：达到即阻断，不做「看起来还好」的例外判断。
/// </para>
/// </summary>
public static class DeletionHardGate {
    /// <summary>评估删除事实（静态兼容入口，委托默认策略链）。</summary>
    /// <param name="facts">删除事实。</param>
    /// <param name="warnBytes">容量硬阈（默认 512MiB）。</param>
    /// <param name="maxFiles">文件数硬阈（默认 1000）。</param>
    /// <param name="cautionBytes">容量软阈（默认 1MiB）。</param>
    /// <returns>闸门决策。</returns>
    public static DeletionGateDecision Evaluate(
        DeletionFacts facts,
        long warnBytes = 536870912,
        int maxFiles = 1000,
        long cautionBytes = 1048576) {
        ArgumentNullException.ThrowIfNull(facts);
        return DeletionGateChain.Default.Evaluate(CreateContext(facts, warnBytes, maxFiles, cautionBytes));
    }

    /// <summary>通过指定策略链评估删除事实（DI 装配路径）。</summary>
    /// <param name="chain">策略链。</param>
    /// <param name="facts">删除事实。</param>
    /// <param name="warnBytes">容量硬阈。</param>
    /// <param name="maxFiles">文件数硬阈。</param>
    /// <param name="cautionBytes">容量软阈。</param>
    /// <returns>闸门决策。</returns>
    public static DeletionGateDecision Evaluate(
        DeletionGateChain chain,
        DeletionFacts facts,
        long warnBytes = 536870912,
        int maxFiles = 1000,
        long cautionBytes = 1048576) {
        ArgumentNullException.ThrowIfNull(chain);
        ArgumentNullException.ThrowIfNull(facts);
        return chain.Evaluate(CreateContext(facts, warnBytes, maxFiles, cautionBytes));
    }

    /// <summary>构造标准闸门上下文（读取系统路径防护开关）。</summary>
    /// <param name="facts">删除事实。</param>
    /// <param name="warnBytes">容量硬阈。</param>
    /// <param name="maxFiles">文件数硬阈。</param>
    /// <param name="cautionBytes">容量软阈。</param>
    /// <returns>上下文。</returns>
    public static DeletionGateContext CreateContext(
        DeletionFacts facts,
        long warnBytes = 536870912,
        int maxFiles = 1000,
        long cautionBytes = 1048576) => new() {
            Facts = facts,
            WarnBytes = warnBytes,
            MaxFiles = maxFiles,
            CautionBytes = cautionBytes,
            ProtectSystemPaths = FeatureFlagCatalog.GetBool(JccFeatureFlag.DeletionProtectSystemPaths),
            Rules = DeletionGuardRules.Default,
        };
}