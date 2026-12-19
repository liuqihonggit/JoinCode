namespace Core.Hooks.Execution.Interception.Defense;

/// <summary>删除闸门策略上下文 — 事实 + 阈值 + 规则集（ADR 0228）。</summary>
public sealed record DeletionGateContext {
    /// <summary>删除事实（单一真相源）。</summary>
    public required DeletionFacts Facts { get; init; }

    /// <summary>容量硬阈（默认 512MiB）。</summary>
    public long WarnBytes { get; init; } = 536870912;

    /// <summary>文件数硬阈（默认 1000）。</summary>
    public int MaxFiles { get; init; } = 1000;

    /// <summary>容量软阈（默认 1MiB）。</summary>
    public long CautionBytes { get; init; } = 1048576;

    /// <summary>是否启用受保护路径规则（DeletionProtectSystemPaths 开关）。</summary>
    public bool ProtectSystemPaths { get; init; } = true;

    /// <summary>规则集（默认内嵌 YAML）。</summary>
    public DeletionGuardRules Rules { get; init; } = DeletionGuardRules.Default;
}

/// <summary>
/// 删除闸门策略零件 — 按 <see cref="Order"/> 升序串联，TryEvaluate 返回 false 表示继续下一个策略，
/// 返回 true 即短路（ADR 0228：链式编程 + 显式顺序）。
/// </summary>
public interface IDeletionGatePolicy {
    /// <summary>策略稳定名称（缺失检测/诊断用）。</summary>
    string Name { get; }

    /// <summary>显式执行顺序（越小越先）。</summary>
    int Order { get; }

    /// <summary>评估策略；返回 true 表示给出决策并短路。</summary>
    /// <param name="context">删除闸门上下文。</param>
    /// <param name="decision">策略决策（返回 true 时非 null）。</param>
    /// <returns>给出决策返回 true；继续下一个策略返回 false。</returns>
    bool TryEvaluate(DeletionGateContext context, [NotNullWhen(true)] out DeletionGateDecision? decision);
}

/// <summary>ReparsePoint 目标本身规则（Order 10）。</summary>
public sealed class DeletionReparsePointTargetPolicy : IDeletionGatePolicy {
    /// <inheritdoc />
    public string Name => "reparse-point-target";

    /// <inheritdoc />
    public int Order => 10;

    /// <inheritdoc />
    public bool TryEvaluate(DeletionGateContext context, [NotNullWhen(true)] out DeletionGateDecision? decision) {
        decision = context.Facts.IsTargetReparsePoint
            ? new DeletionGateDecision(DeletionGateVerdict.Block,
                "删除目标本身是符号链接/junction（ReparsePoint），拒绝跟随删除")
            : null;
        return decision is not null;
    }
}

/// <summary>ReparsePoint 子树规则（Order 20）。</summary>
public sealed class DeletionReparsePointSubtreePolicy : IDeletionGatePolicy {
    /// <inheritdoc />
    public string Name => "reparse-point-subtree";

    /// <inheritdoc />
    public int Order => 20;

    /// <inheritdoc />
    public bool TryEvaluate(DeletionGateContext context, [NotNullWhen(true)] out DeletionGateDecision? decision) {
        decision = context.Facts.ReparsePointCount > 0
            ? new DeletionGateDecision(DeletionGateVerdict.Block,
                $"目标子树命中 {context.Facts.ReparsePointCount} 个符号链接/junction，递归删除可能越过目标目录（参考 PowerShell issue #26913）")
            : null;
        return decision is not null;
    }
}

/// <summary>受保护路径规则（Order 30，统一调用 <see cref="DeletionProtectedPathEvaluator"/>）。</summary>
public sealed class DeletionProtectedPathPolicy : IDeletionGatePolicy {
    /// <inheritdoc />
    public string Name => "protected-path";

    /// <inheritdoc />
    public int Order => 30;

    /// <inheritdoc />
    public bool TryEvaluate(DeletionGateContext context, [NotNullWhen(true)] out DeletionGateDecision? decision) {
        decision = null;
        if (!context.ProtectSystemPaths || string.IsNullOrWhiteSpace(context.Facts.TargetPath)) return false;
        foreach (var raw in context.Facts.TargetPath.Split(" | ", StringSplitOptions.RemoveEmptyEntries)) {
            var rejection = DeletionProtectedPathEvaluator.Evaluate(raw.Trim(), context.Rules, protectSystemPaths: true);
            if (rejection is not null) {
                decision = new DeletionGateDecision(DeletionGateVerdict.Block, "目标命中受保护路径：" + rejection);
                return true;
            }
        }
        return false;
    }
}

/// <summary>枚举不完整规则（Order 40）。</summary>
public sealed class DeletionIncompleteScanPolicy : IDeletionGatePolicy {
    /// <inheritdoc />
    public string Name => "incomplete-scan";

    /// <inheritdoc />
    public int Order => 40;

    /// <inheritdoc />
    public bool TryEvaluate(DeletionGateContext context, [NotNullWhen(true)] out DeletionGateDecision? decision) {
        decision = context.Facts.IsIncomplete
            ? new DeletionGateDecision(DeletionGateVerdict.Block,
                "枚举不完整（扫描预算耗尽/权限/IO 异常/路径过长），无法确认实际删除范围")
            : null;
        return decision is not null;
    }
}

/// <summary>容量不可核验规则（Order 50）。</summary>
public sealed class DeletionUnverifiableScanPolicy : IDeletionGatePolicy {
    /// <inheritdoc />
    public string Name => "unverifiable-scan";

    /// <inheritdoc />
    public int Order => 50;

    /// <inheritdoc />
    public bool TryEvaluate(DeletionGateContext context, [NotNullWhen(true)] out DeletionGateDecision? decision) {
        decision = context.Facts.IsUnverifiable
            ? new DeletionGateDecision(DeletionGateVerdict.Block,
                $"容量不可核验（{context.Facts.Status}），按超大删除处理")
            : null;
        return decision is not null;
    }
}

/// <summary>编译产物放行规则（Order 60；晚于安全阻断规则）。</summary>
public sealed class DeletionBuildArtifactAllowPolicy : IDeletionGatePolicy {
    /// <inheritdoc />
    public string Name => "build-artifact-allow";

    /// <inheritdoc />
    public int Order => 60;

    /// <inheritdoc />
    public bool TryEvaluate(DeletionGateContext context, [NotNullWhen(true)] out DeletionGateDecision? decision) {
        decision = context.Facts.IsBuildArtifact
            ? new DeletionGateDecision(DeletionGateVerdict.Allow, "编译产物目录，允许删除（优先软删除）")
            : null;
        return decision is not null;
    }
}

/// <summary>容量硬阈规则（Order 70）。</summary>
public sealed class DeletionHardSizePolicy : IDeletionGatePolicy {
    /// <inheritdoc />
    public string Name => "hard-size";

    /// <inheritdoc />
    public int Order => 70;

    /// <inheritdoc />
    public bool TryEvaluate(DeletionGateContext context, [NotNullWhen(true)] out DeletionGateDecision? decision) {
        decision = context.Facts.TotalBytes >= context.WarnBytes
            ? new DeletionGateDecision(DeletionGateVerdict.Block,
                $"删除容量 {DeletionFacts.FormatBytes(context.Facts.TotalBytes)} ≥ 硬阈 {DeletionFacts.FormatBytes(context.WarnBytes)}，必须由用户手动执行")
            : null;
        return decision is not null;
    }
}

/// <summary>文件数硬阈规则（Order 80）。</summary>
public sealed class DeletionHardFileCountPolicy : IDeletionGatePolicy {
    /// <inheritdoc />
    public string Name => "hard-file-count";

    /// <inheritdoc />
    public int Order => 80;

    /// <inheritdoc />
    public bool TryEvaluate(DeletionGateContext context, [NotNullWhen(true)] out DeletionGateDecision? decision) {
        decision = context.Facts.FileCount > context.MaxFiles
            ? new DeletionGateDecision(DeletionGateVerdict.Block,
                $"删除文件数 {context.Facts.FileCount} > 硬阈 {context.MaxFiles}，必须由用户手动执行或分拆明确的小范围操作")
            : null;
        return decision is not null;
    }
}

/// <summary>容量软阈/下界规则（Order 90）。</summary>
public sealed class DeletionCautionSizePolicy : IDeletionGatePolicy {
    /// <inheritdoc />
    public string Name => "caution-size";

    /// <inheritdoc />
    public int Order => 90;

    /// <inheritdoc />
    public bool TryEvaluate(DeletionGateContext context, [NotNullWhen(true)] out DeletionGateDecision? decision) {
        var facts = context.Facts;
        if (facts.TotalBytes <= context.CautionBytes && !facts.IsLowerBound) {
            decision = null;
            return false;
        }
        var reason = facts.IsLowerBound
            ? "扫描预算耗尽，容量仅为下界"
            : $"删除容量 {DeletionFacts.FormatBytes(facts.TotalBytes)} 超过软阈 {DeletionFacts.FormatBytes(context.CautionBytes)}";
        decision = new DeletionGateDecision(DeletionGateVerdict.RequireConfirm, reason);
        return true;
    }
}

/// <summary>非空目标规则（Order 100）。</summary>
public sealed class DeletionNonEmptyPolicy : IDeletionGatePolicy {
    /// <inheritdoc />
    public string Name => "non-empty";

    /// <inheritdoc />
    public int Order => 100;

    /// <inheritdoc />
    public bool TryEvaluate(DeletionGateContext context, [NotNullWhen(true)] out DeletionGateDecision? decision) {
        decision = context.Facts.IsNonEmpty
            ? new DeletionGateDecision(DeletionGateVerdict.RequireConfirm, "删除目标非空，需二次确认")
            : null;
        return decision is not null;
    }
}

/// <summary>截断/会话祖先规则（Order 110）。</summary>
public sealed class DeletionTruncationOrAncestorPolicy : IDeletionGatePolicy {
    /// <inheritdoc />
    public string Name => "truncation-or-ancestor";

    /// <inheritdoc />
    public int Order => 110;

    /// <inheritdoc />
    public bool TryEvaluate(DeletionGateContext context, [NotNullWhen(true)] out DeletionGateDecision? decision) {
        var facts = context.Facts;
        if (facts.Truncation == DeletionTruncationVerdict.NotSuspected && !facts.IsAncestorOfSessionCreatedPath) {
            decision = null;
            return false;
        }
        var reason = facts.Truncation != DeletionTruncationVerdict.NotSuspected
            ? "路径截断嫌疑，需二次确认"
            : "目标可能是本次会话已写入路径的祖先，需二次确认";
        decision = new DeletionGateDecision(DeletionGateVerdict.RequireConfirm, reason);
        return true;
    }
}

/// <summary>空目标放行规则（Order 120，终止规则）。</summary>
public sealed class DeletionEmptyTargetAllowPolicy : IDeletionGatePolicy {
    /// <inheritdoc />
    public string Name => "empty-target-allow";

    /// <inheritdoc />
    public int Order => 120;

    /// <inheritdoc />
    public bool TryEvaluate(DeletionGateContext context, [NotNullWhen(true)] out DeletionGateDecision? decision) {
        decision = new DeletionGateDecision(DeletionGateVerdict.Allow, "空目标，无删除风险");
        return true;
    }
}