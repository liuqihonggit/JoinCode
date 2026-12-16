namespace AotSafety.Generator.Rules;

/// <summary>
/// JCC9501: NASA Power of 10 规则 1 — 只用简单控制流：禁止 goto 与递归。
/// <para>
/// NASA 规则原文：限制所有代码为非常简单的控制流结构——不使用 goto、setjmp/longjmp、递归。
/// C# 适配：goto 标签跳转（<c>goto label;</c>）用纯语法判定；递归按方法/本地函数体内调用自身符号判定。
/// <c>goto case</c> / <c>goto default</c> 是 switch 的结构化惯用写法，不在本规则范围。
/// 仅覆盖直接自递归；互递归需要全编译调用图，留给后续版本。
/// </para>
/// <para>成本等级：goto 纯语法；递归 语法+符号（只在方法节点内查询调用符号）。</para>
/// </summary>
[AnalyzerRule(
    AnalyzerId = "NasaPowerOfTen",
    Id = "JCC9501",
    Title = "NASA 规则1: 控制流保持简单，禁止 goto 与递归",
    Description = "NASA Power of 10 规则1（限制简单控制流）：检测到 {0}。结构化控制流只用顺序、条件、循环表达；goto 跳转与递归会让控制流图无法静态展开。修复：改用循环/条件语句或迭代写法（栈 + while）替代。",
    Category = "NasaPowerOfTen",
    Severity = DiagnosticSeverity.Warning,
    IsEnabledByDefault = true,
    HelpLinkUri = "成本等级: goto 纯语法；递归 语法+符号（仅直接自递归，互递归不在 v1 范围）。来源：ADR 0217。")]
public sealed class SimpleControlFlowRule : AnalyzerRuleBase<SimpleControlFlowRule> {
    public override void Register(CompilationStartAnalysisContext context, ProjectContext projectContext) {
        context.RegisterSyntaxNodeAction(AnalyzeGoto, SyntaxKind.GotoStatement);
        context.RegisterSyntaxNodeAction(AnalyzeMethod, SyntaxKind.MethodDeclaration);
        context.RegisterSyntaxNodeAction(AnalyzeLocalFunction, SyntaxKind.LocalFunctionStatement);
    }

    private static void AnalyzeGoto(SyntaxNodeAnalysisContext ctx) {
        if (ctx.CancellationToken.IsCancellationRequested) return;

        var statement = (GotoStatementSyntax)ctx.Node;
        ctx.ReportDiagnostic(Diagnostic.Create(
            Descriptor,
            statement.GotoKeyword.GetLocation(),
            "goto 语句"));
    }

    private static void AnalyzeMethod(SyntaxNodeAnalysisContext ctx) {
        if (ctx.CancellationToken.IsCancellationRequested) return;

        var declaration = (MethodDeclarationSyntax)ctx.Node;
        var body = (SyntaxNode?)declaration.Body ?? declaration.ExpressionBody;
        if (body is null) return;

        var symbol = ctx.SemanticModel.GetDeclaredSymbol(declaration, ctx.CancellationToken);
        if (symbol is null) return;

        ReportDirectRecursion(ctx, body, symbol, symbol.Name);
    }

    private static void AnalyzeLocalFunction(SyntaxNodeAnalysisContext ctx) {
        if (ctx.CancellationToken.IsCancellationRequested) return;

        var declaration = (LocalFunctionStatementSyntax)ctx.Node;
        var body = (SyntaxNode?)declaration.Body ?? declaration.ExpressionBody;
        if (body is null) return;

        var symbol = ctx.SemanticModel.GetDeclaredSymbol(declaration, ctx.CancellationToken);
        if (symbol is null) return;

        ReportDirectRecursion(ctx, body, symbol, declaration.Identifier.ValueText);
    }

    private static void ReportDirectRecursion(
        SyntaxNodeAnalysisContext ctx,
        SyntaxNode body,
        IMethodSymbol method,
        string name) {
        foreach (var invocation in body.DescendantNodes().OfType<InvocationExpressionSyntax>()) {
            if (ctx.CancellationToken.IsCancellationRequested) return;

            var invoked = ctx.SemanticModel.GetSymbolInfo(invocation, ctx.CancellationToken).Symbol as IMethodSymbol;
            if (invoked is null || !IsSameMethod(invoked, method)) continue;

            ctx.ReportDiagnostic(Diagnostic.Create(
                Descriptor,
                invocation.GetLocation(),
                $"方法 '{name}' 的直接递归调用"));
            return;
        }
    }

    private static bool IsSameMethod(IMethodSymbol invoked, IMethodSymbol method) {
        var comparer = SymbolEqualityComparer.Default;
        if (comparer.Equals(invoked, method)) return true;

        return comparer.Equals(invoked.OriginalDefinition, method.OriginalDefinition)
            && comparer.Equals(invoked.ContainingType?.OriginalDefinition, method.ContainingType?.OriginalDefinition);
    }
}
