namespace AotSafety.Generator.Rules;

/// <summary>
/// JCC6802: 经典错误 — 在循环内反复 new Random()。
/// <para>
/// Random 的无参构造以当前时钟为种子，同一循环内高频创建会得到相同/相近种子，
/// 产出完全相同的序列。应在循环外创建一次并复用。
/// </para>
/// <para>成本等级：纯语法。类型名文本匹配 + 复用现有 IsInsideLoop，不调用语义模型。</para>
/// </summary>
[AnalyzerRule(
    AnalyzerId = "ClassicPitfalls",
    Id = "JCC6802",
    Title = "经典错误: 循环内 new Random() 会得到相同种子，随机数不随机",
    Description = "循环内创建 Random 实例。无参构造以时钟为种子，快速连续创建时种子相同，所有序列重复。修复：把 Random 实例移到循环外，声明一次后复用（.NET 6+ 可用 Random.Shared）。",
    Category = "ClassicPitfalls",
    Severity = DiagnosticSeverity.Warning,
    IsEnabledByDefault = true,
    HelpLinkUri = "成本等级: 纯语法。匹配 Random / System.Random 类型文本；别名用法可能漏报，属可接受粗筛。")]
public sealed class RandomInLoopRule : AnalyzerRuleBase<RandomInLoopRule> {
    public override void Register(CompilationStartAnalysisContext context, ProjectContext projectContext) {
        context.RegisterSyntaxNodeAction(Analyze, SyntaxKind.ObjectCreationExpression);
    }

    private static void Analyze(SyntaxNodeAnalysisContext ctx) {
        if (ctx.CancellationToken.IsCancellationRequested) return;

        var creation = (ObjectCreationExpressionSyntax)ctx.Node;
        if (!IsRandomType(creation.Type)) return;
        if (!AotSafetyHelpers.IsInsideLoop(creation)) return;

        ctx.ReportDiagnostic(Diagnostic.Create(Descriptor, creation.GetLocation()));
    }

    private static bool IsRandomType(TypeSyntax? type) {
        if (type is null) return false;
        var text = type.ToString().Replace(" ", string.Empty);
        return text == "Random"
            || text.EndsWith(".Random", StringComparison.Ordinal);
    }
}
