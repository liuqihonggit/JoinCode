namespace AotSafety.Generator.Rules;

/// <summary>
/// JCC6803: 经典错误 — foreach 体内修改正在被枚举的集合。
/// <para>
/// List&lt;T&gt; 等集合在枚举期间结构变更会使枚举器失效，下一次 MoveNext 抛
/// InvalidOperationException。这是只在运行时炸、编译期静默的经典坑。
/// </para>
/// <para>成本等级：纯语法。只对比 foreach 集合表达式与调用接收者的标识符文本。</para>
/// </summary>
[AnalyzerRule(
    AnalyzerId = "ClassicPitfalls",
    Id = "JCC6803",
    Title = "经典错误: foreach 内调用 '{0}' 修改正在枚举的集合 '{1}'",
    Description = "在 foreach 内对正在枚举的集合调用 '{0}' 会在下一次 MoveNext 时抛 InvalidOperationException。修复：先收集到待处理列表，循环结束后再批量修改；或改用倒序 for 循环。",
    Category = "ClassicPitfalls",
    Severity = DiagnosticSeverity.Warning,
    IsEnabledByDefault = true,
    HelpLinkUri = "成本等级: 纯语法。仅识别简单标识符接收者；通过别名/字段间接引用同一集合可能漏报。枚举副本（ToArray/ToList）不触发。")]
public sealed class CollectionModifiedInForEachRule : AnalyzerRuleBase<CollectionModifiedInForEachRule> {
    private static readonly HashSet<string> MutatingMethods = new(StringComparer.Ordinal) {
        "Add", "AddRange", "Remove", "RemoveAt", "RemoveRange", "Clear", "Insert", "TryAdd",
    };

    public override void Register(CompilationStartAnalysisContext context, ProjectContext projectContext) {
        context.RegisterSyntaxNodeAction(Analyze, SyntaxKind.InvocationExpression);
    }

    private static void Analyze(SyntaxNodeAnalysisContext ctx) {
        if (ctx.CancellationToken.IsCancellationRequested) return;

        var invocation = (InvocationExpressionSyntax)ctx.Node;
        if (invocation.Expression is not MemberAccessExpressionSyntax memberAccess) return;

        var methodName = memberAccess.Name.Identifier.ValueText;
        if (!MutatingMethods.Contains(methodName)) return;

        var forEachStatement = invocation.Ancestors().OfType<ForEachStatementSyntax>().FirstOrDefault();
        if (forEachStatement is null) return;

        if (forEachStatement.Expression is not IdentifierNameSyntax enumerated) return;
        if (memberAccess.Expression is not IdentifierNameSyntax receiver) return;
        if (!string.Equals(receiver.Identifier.ValueText, enumerated.Identifier.ValueText, StringComparison.Ordinal)) return;

        ctx.ReportDiagnostic(Diagnostic.Create(
            Descriptor,
            invocation.GetLocation(),
            methodName,
            enumerated.Identifier.ValueText));
    }
}
