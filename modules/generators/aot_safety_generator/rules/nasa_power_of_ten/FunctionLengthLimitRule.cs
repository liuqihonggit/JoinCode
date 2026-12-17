namespace AotSafety.Generator.Rules;

/// <summary>
/// JCC9504: NASA Power of 10 规则 4 — 单个函数不应长于能打印在一页纸上的长度（≤60 行）。
/// <para>
/// 覆盖方法、构造函数、析构函数、运算符、转换运算符、访问器、本地函数；
/// 按函数体 <c>{</c> 到 <c>}</c> 的行跨度计数（含首尾花括号行）。表达式体成员（<c>=&gt; ...</c>）固定一行，不报。
/// </para>
/// <para>成本等级：纯语法，零语义查询。</para>
/// </summary>
[AnalyzerRule(
    AnalyzerId = "NasaPowerOfTen",
    Id = "JCC9504",
    Title = "NASA 规则4: 函数体不超过 60 行（一页纸可读范围）",
    Description = "NASA Power of 10 规则4：函数 '{0}' 的函数体共 {1} 行，超过 60 行上限。超过一页纸的函数难以完整理解与审查，应按职责拆分为多个小函数。",
    Category = "NasaPowerOfTen",
    Severity = DiagnosticSeverity.Warning,
    IsEnabledByDefault = true,
    HelpLinkUri = "成本等级: 纯语法。按函数体花括号起止行跨度计数（含起止行），表达式体成员不报。来源：ADR 0218。")]
public sealed class FunctionLengthLimitRule : AnalyzerRuleBase<FunctionLengthLimitRule> {
    private const int MaxBodyLines = 60;

    public override void Register(CompilationStartAnalysisContext context, ProjectContext projectContext) {
        context.RegisterSyntaxNodeAction(
            Analyze,
            SyntaxKind.MethodDeclaration,
            SyntaxKind.ConstructorDeclaration,
            SyntaxKind.DestructorDeclaration,
            SyntaxKind.OperatorDeclaration,
            SyntaxKind.ConversionOperatorDeclaration,
            SyntaxKind.LocalFunctionStatement,
            SyntaxKind.GetAccessorDeclaration,
            SyntaxKind.SetAccessorDeclaration,
            SyntaxKind.InitAccessorDeclaration,
            SyntaxKind.AddAccessorDeclaration,
            SyntaxKind.RemoveAccessorDeclaration);
    }

    private static void Analyze(SyntaxNodeAnalysisContext ctx) {
        if (ctx.CancellationToken.IsCancellationRequested) return;

        var node = ctx.Node;
        var body = GetBody(node);
        if (body is null) return;

        var span = body.GetLocation().GetLineSpan();
        var lineCount = span.EndLinePosition.Line - span.StartLinePosition.Line + 1;
        if (lineCount <= MaxBodyLines) return;

        var (anchor, name) = GetAnchor(node);
        ctx.ReportDiagnostic(Diagnostic.Create(Descriptor, anchor.GetLocation(), name, lineCount));
    }

    private static BlockSyntax? GetBody(SyntaxNode node) => node switch {
        BaseMethodDeclarationSyntax method => method.Body,
        LocalFunctionStatementSyntax localFunction => localFunction.Body,
        AccessorDeclarationSyntax accessor => accessor.Body,
        _ => null,
    };

    private static (SyntaxToken Anchor, string Name) GetAnchor(SyntaxNode node) => node switch {
        MethodDeclarationSyntax method => (method.Identifier, method.Identifier.ValueText),
        ConstructorDeclarationSyntax constructor => (constructor.Identifier, constructor.Identifier.ValueText),
        DestructorDeclarationSyntax destructor => (destructor.Identifier, "~" + destructor.Identifier.ValueText),
        OperatorDeclarationSyntax op => (op.OperatorToken, "operator " + op.OperatorToken.ValueText),
        ConversionOperatorDeclarationSyntax conversion => (
            conversion.ImplicitOrExplicitKeyword,
            "operator " + conversion.Type.ToString()),
        LocalFunctionStatementSyntax localFunction => (localFunction.Identifier, localFunction.Identifier.ValueText),
        AccessorDeclarationSyntax accessor => (accessor.Keyword, accessor.Keyword.ValueText),
        _ => (node.GetFirstToken(), node.GetFirstToken().ValueText),
    };
}
