namespace AotSafety.Generator.Rules;

/// <summary>
/// JCC6801: 经典错误 — for 循环变量被延迟执行的 lambda 捕获。
/// <para>
/// C# 5 只修复了 foreach 迭代变量的闭包问题；for 循环的计数器变量在整个循环中只声明一次，
/// 所有 lambda 共享同一个变量槽。异步/延迟执行时全部回调读到终值。
/// </para>
/// <para>成本等级：纯语法。只做 SyntaxKind + 标识符名匹配，不调用语义模型。</para>
/// </summary>
[AnalyzerRule(
    AnalyzerId = "ClassicPitfalls",
    Id = "JCC6801",
    Title = "经典错误: for 循环变量 '{0}' 被 lambda 捕获，回调可能全部读到终值",
    Description = "在 for 循环内创建的 lambda 捕获了循环变量 '{0}'。for 计数器在整个循环中只有一个变量槽，Task.Run/延迟订阅等异步执行时所有回调读到的是循环结束后的终值。修复：在循环体内用局部变量复制一份（var captured = i;），或改用 foreach。",
    Category = "ClassicPitfalls",
    Severity = DiagnosticSeverity.Warning,
    IsEnabledByDefault = true,
    HelpLinkUri = "成本等级: 纯语法。C# 5 修复的是 foreach 迭代变量，不是 for 计数器。本规则为保守粗筛，同名的 lambda 内部局部变量会视为遮蔽而跳过。")]
public sealed class LoopVariableCaptureRule : AnalyzerRuleBase<LoopVariableCaptureRule> {
    public override void Register(CompilationStartAnalysisContext context, ProjectContext projectContext) {
        context.RegisterSyntaxNodeAction(
            Analyze,
            SyntaxKind.SimpleLambdaExpression,
            SyntaxKind.ParenthesizedLambdaExpression,
            SyntaxKind.AnonymousMethodExpression);
    }

    private static void Analyze(SyntaxNodeAnalysisContext ctx) {
        if (ctx.CancellationToken.IsCancellationRequested) return;

        var lambda = (AnonymousFunctionExpressionSyntax)ctx.Node;
        var forStatement = lambda.Ancestors().OfType<ForStatementSyntax>().FirstOrDefault();
        if (forStatement is null) return;

        var loopVariables = new HashSet<string>(StringComparer.Ordinal);
        if (forStatement.Declaration is not null) {
            foreach (var variable in forStatement.Declaration.Variables) {
                loopVariables.Add(variable.Identifier.ValueText);
            }
        }
        if (loopVariables.Count == 0) return;

        var shadowed = new HashSet<string>(StringComparer.Ordinal);
        foreach (var parameter in lambda.DescendantNodes().OfType<ParameterSyntax>()) {
            shadowed.Add(parameter.Identifier.ValueText);
        }
        foreach (var declarator in lambda.DescendantNodes().OfType<VariableDeclaratorSyntax>()) {
            shadowed.Add(declarator.Identifier.ValueText);
        }

        foreach (var identifier in lambda.DescendantNodes().OfType<IdentifierNameSyntax>()) {
            var name = identifier.Identifier.ValueText;
            if (!loopVariables.Contains(name)) continue;
            if (shadowed.Contains(name)) continue;

            ctx.ReportDiagnostic(Diagnostic.Create(Descriptor, identifier.GetLocation(), name));
            return;
        }
    }
}
