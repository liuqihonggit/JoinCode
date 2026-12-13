namespace AotSafety.Generator.Rules;

/// <summary>
/// JCC11003: 可空性 — 禁止 null-forgiving 运算符 ! 出现在业务代码。
/// 0 容忍: 除两种语义上无可替代的模式外，对所有 x! 报错。
/// 放行模式(规则自身识别,不需要任何 SuppressMessage):
///   ① <c>null!</c> / <c>default!</c> 作为实参、赋值右值、强转操作数 — 故意违反契约以验证守卫逻辑。
///   ② 紧邻 <c>Assert.NotNull</c> / <c>Should().NotBeNull()</c> 断言之后的提取；或 <c>out var</c> 后断言返回 bool。
///   ③ 字段/属性声明的延迟初始化 <c>private Foo _fs = null!;</c> — C# 缺 lateinit 的语言缺口。
/// 其余情形一律禁止: 用 <c>?? throw</c> 或 <c>if is null</c> 前置检查替代; 若该表达式本就非空, 直接删掉 !。
/// 设计约束: 豁免由规则判定而非由人写标记, 因此全仓不存在任何 JCC11003 的 [SuppressMessage]。
/// </summary>
[AnalyzerRule(
    AnalyzerId = "NullableContainer",
    Id = "JCC11003",
    Title = "可空性: 禁止 null-forgiving 运算符 !",
    Description = "null-forgiving 运算符 '{0}!' 压制了可空警告，绕过类型系统。规则已自动放行三种模式：① 实参/赋值/强转位置的 null!/default!（测试守卫逻辑）；② 紧邻 Assert.NotNull、Should().NotBeNull() 断言之后，或 out var 后断言返回 true 的提取；③ 字段延迟初始化 = null!。其余情形这样改：若该表达式本已非空，直接删掉 '!'；否则写成 'var x = Call() ?? throw new InvalidOperationException(\"Call 返回 null\");'，或在解引用前加 'if (x is null) return/throw'。不要用 [SuppressMessage] 绕过。",
    Category = "CodeStyle",
    Severity = DiagnosticSeverity.Warning,
    IsEnabledByDefault = true,
    HelpLinkUri = "null-forgiving operator ! suppresses nullable warnings, bypassing the type system. Two patterns are auto-allowed: null!/default! as a call argument (testing guard clauses), and dereference immediately after an Assert.NotNull/NotBeNull assertion. Everything else: replace with '?? throw' or a preceding 'if (x is null)' check. Suppression is not the intended exit.")]
public sealed class NullForgivingOperatorRule : AnalyzerRuleBase<NullForgivingOperatorRule> {
    /// <summary>向回扫描断言守卫的最大语句数 — 超过即视为守卫与解引用无因果关系。</summary>
    private const int MaxGuardLookback = 5;

    public override void Register(CompilationStartAnalysisContext context, ProjectContext projectContext) {
        context.RegisterSyntaxNodeAction(AnalyzeSuppressNullableWarning, SyntaxKind.SuppressNullableWarningExpression);
    }

    private static void AnalyzeSuppressNullableWarning(SyntaxNodeAnalysisContext ctx) {
        if (ctx.CancellationToken.IsCancellationRequested) return;
        var node = (PostfixUnaryExpressionSyntax)ctx.Node;
        if (IsDeliberateViolationArgument(node)) return;
        if (IsExtractionAfterAssertionGuard(node)) return;
        var operandText = node.Operand.ToString();
        ctx.ReportDiagnostic(Diagnostic.Create(Descriptor, node.OperatorToken.GetLocation(), operandText));
    }

    /// <summary>
    /// 模式①: <c>new X(null!)</c>、<c>_sut.Validate(default!)</c> — 直接位于实参位置的 null!/default!。
    /// 以及对象初始化器成员赋值 <c>new Node { Id = null! }</c>。
    /// 语义: 调用方明知契约要求非空, 故意传入/写入空值以验证守卫分支。
    /// 注意: 局部变量声明 <c>string y = null!;</c> 不属于此列, 仍应报出。
    /// </summary>
    private static bool IsDeliberateViolationArgument(PostfixUnaryExpressionSyntax node) {
        if (!(node.Operand is LiteralExpressionSyntax literal)) return false;
        var isNullish = literal.IsKind(SyntaxKind.NullLiteralExpression)
            || literal.IsKind(SyntaxKind.DefaultLiteralExpression);
        if (!isNullish) return false;
        if (node.Parent is ArgumentSyntax || node.Parent is AssignmentExpressionSyntax) return true;
        if (node.Parent is CastExpressionSyntax) return true;
        return IsLateInitializedFieldDeclaration(node);
    }

    /// <summary>
    /// 模式③: 字段/属性声明的延迟初始化 <c>private Foo _fs = null!;</c>。
    /// 语义: C# 缺少 lateinit, 而 xunit 的 InitializeAsync 等生命周期钩子只能在构造之后赋值;
    /// 声明为非空字段 + null! 是该语言缺口下唯一保持"使用点非空"的写法。
    /// 局部变量 <c>string y = null!;</c> 不在此列 — 那是无意义的自我欺骗。
    /// </summary>
    private static bool IsLateInitializedFieldDeclaration(PostfixUnaryExpressionSyntax node) {
        if (!(node.Parent is EqualsValueClauseSyntax equals)) return false;
        if (!(equals.Parent is VariableDeclaratorSyntax declarator)) return false;
        if (!(declarator.Parent is VariableDeclarationSyntax declaration)) return false;
        return declaration.Parent is FieldDeclarationSyntax || declaration.Parent is PropertyDeclarationSyntax;
    }

    /// <summary>
    /// 模式②: 前 N 条兄弟语句中存在针对同一表达式的断言，且中间没有重新赋值。
    /// 语义: 断言库(如 FluentAssertions)的 NotBeNull() 无法向 C# 流分析提供后置条件。
    /// </summary>
    private static bool IsExtractionAfterAssertionGuard(PostfixUnaryExpressionSyntax node) {
        var operandText = node.Operand.ToString();
        if (string.IsNullOrEmpty(operandText)) return false;

        var statement = node.FirstAncestorOrSelf<StatementSyntax>();
        if (statement is null) return false;
        if (!(statement.Parent is BlockSyntax block)) return false;

        var index = block.Statements.IndexOf(statement);
        if (index <= 0) return false;

        var start = index - MaxGuardLookback;
        if (start < 0) start = 0;

        var sawOutVar = false;
        var sawBoolAssert = false;
        for (var i = index - 1; i >= start; i--) {
            var text = TrimStatement(block.Statements[i].ToString());
            if (ResetsGuard(text, operandText)) return false;
            if (IsAssertionOn(text, operandText)) return true;
            if (text.IndexOf("out var " + operandText, StringComparison.Ordinal) >= 0) sawOutVar = true;
            if (text.IndexOf(".BeTrue(", StringComparison.Ordinal) >= 0
                || text.IndexOf("Assert.True(", StringComparison.Ordinal) >= 0) sawBoolAssert = true;
            if (sawOutVar && sawBoolAssert) return true;
        }

        return false;
    }

    /// <summary>去掉语句尾部的分号与空白, 便于做后缀匹配。</summary>
    private static string TrimStatement(string text) {
        return text.TrimEnd().TrimEnd(';').TrimEnd();
    }

    /// <summary>守卫被后续赋值/重新声明打断时, 之前的断言不再有效。</summary>
    private static bool ResetsGuard(string statementText, string operandText) {
        return statementText.IndexOf(operandText + " =", StringComparison.Ordinal) >= 0
            || statementText.IndexOf(operandText + "=", StringComparison.Ordinal) >= 0;
    }

    /// <summary>断言语句必须以「含该表达式 + 非空断言调用」两个条件同时成立才算守卫。</summary>
    private static bool IsAssertionOn(string statementText, string operandText) {
        if (statementText.IndexOf(operandText, StringComparison.Ordinal) < 0) return false;
        return statementText.EndsWith(".NotBeNull()", StringComparison.Ordinal)
            || statementText.IndexOf(".NotBeNull(", StringComparison.Ordinal) >= 0
            || statementText.EndsWith(".NotBeNullOrEmpty()", StringComparison.Ordinal)
            || statementText.EndsWith(".NotBeNullOrWhiteSpace()", StringComparison.Ordinal)
            || statementText.IndexOf("Assert.NotNull(", StringComparison.Ordinal) >= 0
            || statementText.IndexOf("Assert.IsType<", StringComparison.Ordinal) >= 0
            || statementText.IndexOf("Assert.IsAssignableFrom<", StringComparison.Ordinal) >= 0
            || statementText.IndexOf("Assert.Single(", StringComparison.Ordinal) >= 0;
    }
}
