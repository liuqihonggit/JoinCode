namespace AotSafety.Generator.Rules;

/// <summary>
/// JCC12014: 标记 NullAndEmptyEquivalent 的属性不得用 is null / == null 守卫（ADR 0236）。
/// 通用规则会误伤 null 与空串不同义的场景（2889 处存量），故只检查显式标记的属性。
/// </summary>
[AnalyzerRule(
    AnalyzerId = "GuardClause",
    Id = "JCC12014",
    Title = "null/空串同义属性必须用 string.IsNullOrEmpty 守卫",
    Description = "生产代码中，属性 '{0}' 标记了 NullAndEmptyEquivalent（null 与 \"\" 同义），用 is null/== null 守卫会漏掉空串。根因: 空串穿过守卫后被当作有内容处理或触发解析异常。修复: 改用 string.IsNullOrEmpty(x)，反向判断用 !string.IsNullOrEmpty(x)。豁免: 测试项目的精确 null 断言不受约束（ProjectType=test）；若字段 null 与空串语义不同则不要打标记，禁止 #pragma 静默。",
    Category = "GuardClause",
    Severity = DiagnosticSeverity.Warning,
    HelpLinkUri = "ADR 0236 — null/空串同义字段的编译期守卫契约。语义由类型作者用 NullAndEmptyEquivalentAttribute 声明，不由分析器猜测; 未标记属性（如 YAML 标量、语法树 Body）上的 is null 不受约束。")]
public sealed class NullEmptyEquivalenceRule : AnalyzerRuleBase<NullEmptyEquivalenceRule> {
    private const string MarkerName = "NullAndEmptyEquivalentAttribute";

    public override void Register(CompilationStartAnalysisContext context, ProjectContext projectContext) {
        // 测试项目用 is null 做精确断言（验证字段确实是 null），改成 IsNullOrEmpty 会弱化断言。
        // 语义守卫只约束生产代码——这是项目既有的 ProjectType 分层，不是本规则开的例外。
        if (projectContext.IsTest) return;

        context.RegisterSyntaxNodeAction(Analyze, SyntaxKind.IsPatternExpression);
        context.RegisterSyntaxNodeAction(AnalyzeBinary, SyntaxKind.EqualsExpression, SyntaxKind.NotEqualsExpression);
    }

    private static void Analyze(SyntaxNodeAnalysisContext ctx) {
        if (GuardChain.Create().RequireNotCancellationRequested(ctx.CancellationToken).Failed) return;
        var isPattern = (IsPatternExpressionSyntax)ctx.Node;
        // 只关心 "is null" / "is not null"，其余模式（is int、is { } 等）放行
        if (!IsNullPattern(isPattern.Pattern)) return;
        CheckExpression(ctx, isPattern.Expression);
    }

    private static void AnalyzeBinary(SyntaxNodeAnalysisContext ctx) {
        if (GuardChain.Create().RequireNotCancellationRequested(ctx.CancellationToken).Failed) return;
        var binary = (BinaryExpressionSyntax)ctx.Node;
        // x == null / x != null，以及 null == x / null != x 两种写法都要覆盖
        if (IsNullLiteral(binary.Right)) {
            CheckExpression(ctx, binary.Left);
        } else if (IsNullLiteral(binary.Left)) {
            CheckExpression(ctx, binary.Right);
        }
    }

    private static bool IsNullPattern(PatternSyntax pattern) => pattern switch {
        ConstantPatternSyntax cp => IsNullLiteral(cp.Expression),
        UnaryPatternSyntax up when up.IsKind(SyntaxKind.NotKeyword) => IsNullPattern(up.Pattern),
        _ => false,
    };

    private static bool IsNullLiteral(ExpressionSyntax expr) =>
        expr.IsKind(SyntaxKind.NullLiteralExpression)
        || (expr is ParenthesizedExpressionSyntax paren && IsNullLiteral(paren.Expression));

    private static void CheckExpression(SyntaxNodeAnalysisContext ctx, ExpressionSyntax expr) {
        // 语义匹配而非名字匹配：拿属性符号，检查其是否带标记。
        // 局部变量、方法返回值、未标记属性一律放行——这是本规则不误伤 2889 处存量的关键。
        var symbol = ctx.SemanticModel.GetSymbolInfo(expr, ctx.CancellationToken).Symbol;
        if (symbol is not IPropertySymbol property) return;
        if (!property.GetAttributes().Any(a => IsMarker(a.AttributeClass))) return;

        ctx.ReportDiagnostic(Diagnostic.Create(Descriptor, expr.GetLocation(), property.Name));
    }

    private static bool IsMarker(INamedTypeSymbol? type) {
        if (type is null) return false;
        // 跨程序集按简单名匹配（分析器不引用抽象层程序集，避免循环依赖）
        return type.Name == MarkerName;
    }
}
