namespace AotSafety.Generator.Rules;

/// <summary>
/// JCC9401: 所有权流 —— using 声明的变量被外泄给字段/返回值，造成双重释放。
/// <para>
/// <b>Rust 对偶</b>：<c>cannot move out of value which is borrowed</c> / 同一值被 drop 两次。
/// Rust 里 <c>let x = File::open(..)</c> 的所有权是唯一的，move 出去后原绑定立即失效，编译器拒绝后续使用；
/// C# 的 <c>using var x = ...</c> 等价于「本作用域负责 drop」，此时把引用写进字段，就有两个所有者都会释放它。
/// </para>
/// <para>
/// <b>为什么现有 JCC9305 抓不到</b>：9305 把「存字段 / return / 传参」视为合法的所有权转移而放过，
/// 但它无法区分「转移」与「转移后仍由本作用域 drop」这两种截然不同的语义。本条规则补的正是这个缺口。
/// </para>
/// <para>
/// <b>成本等级：纯语法 + 极稀疏触发</b>。只注册在 using 声明节点上（项目中占比极低），
/// 且先做标识符文本比对，命中后才调用一次 GetSymbolInfo 确认符号。
/// </para>
/// </summary>
[AnalyzerRule(
    AnalyzerId = "OwnershipFlow",
    Id = "JCC9401",
    Title = "所有权流: using 变量被外泄给字段/返回值，将导致双重释放",
    Description = "using 声明已把释放责任绑定在当前作用域，变量 '{0}' 的引用又被交给 '{1}'，此时两个所有者都会尝试释放。Rust 编译器会直接拒绝这种 move；C# 编译期不报错，运行时表现为 ObjectDisposedException 或 double-free。修复：资源只归一个所有者 —— 保持 using var 且只传借用（不写字段、不 return），或去掉 using 改由 '{1}' 唯一持有并负责释放。",
    Category = "OwnershipFlow",
    Severity = DiagnosticSeverity.Warning,
    IsEnabledByDefault = true,
    HelpLinkUri = "对应 Rust 语义: cannot move out of value which is borrowed / double drop。C# 无所有权类型系统，只能在 using 作用域内做逃逸检查。豁免: 注释含 not-owning / borrowed / escapes 时人工确认为借用；只做参数传递（非字段/return/集合捕获）不在本条范围。")]
public sealed class UsingOwnershipEscapeRule : AnalyzerRuleBase<UsingOwnershipEscapeRule> {
    public override void Register(CompilationStartAnalysisContext context, ProjectContext projectContext) {
        var idisposable = context.Compilation.GetTypeByMetadataName("System.IDisposable");
        var asyncDisposable = context.Compilation.GetTypeByMetadataName("System.IAsyncDisposable");

        context.RegisterSyntaxNodeAction(
            ctx => AnalyzeUsingLocal(ctx, idisposable, asyncDisposable),
            SyntaxKind.LocalDeclarationStatement);
        context.RegisterSyntaxNodeAction(
            ctx => AnalyzeUsingStatement(ctx, idisposable, asyncDisposable),
            SyntaxKind.UsingStatement);
    }

    /// <summary>`using var x = ...;` —— 作用域是声明所在的整个 block。</summary>
    private static void AnalyzeUsingLocal(
        SyntaxNodeAnalysisContext ctx,
        INamedTypeSymbol? idisposable,
        INamedTypeSymbol? asyncDisposable) {
        if (ctx.CancellationToken.IsCancellationRequested) return;

        var local = (LocalDeclarationStatementSyntax)ctx.Node;
        if (!local.UsingKeyword.IsKind(SyntaxKind.UsingKeyword)) return;

        var scope = local.Parent;
        if (scope == null) return;

        foreach (var declarator in local.Declaration.Variables) {
            AnalyzeSingle(ctx, declarator, scope, idisposable, asyncDisposable);
        }
    }

    /// <summary>`using (var x = ...) { ... }` —— 作用域是 using 的语句体。</summary>
    private static void AnalyzeUsingStatement(
        SyntaxNodeAnalysisContext ctx,
        INamedTypeSymbol? idisposable,
        INamedTypeSymbol? asyncDisposable) {
        if (ctx.CancellationToken.IsCancellationRequested) return;

        var usingStatement = (UsingStatementSyntax)ctx.Node;
        var declaration = usingStatement.Declaration;
        if (declaration == null) return;

        SyntaxNode scope = usingStatement.Statement ?? usingStatement;
        foreach (var declarator in declaration.Variables) {
            AnalyzeSingle(ctx, declarator, scope, idisposable, asyncDisposable);
        }
    }

    private static void AnalyzeSingle(
        SyntaxNodeAnalysisContext ctx,
        VariableDeclaratorSyntax declarator,
        SyntaxNode scope,
        INamedTypeSymbol? idisposable,
        INamedTypeSymbol? asyncDisposable) {
        var name = declarator.Identifier.ValueText;
        if (name.Length == 0) return;

        if (ctx.SemanticModel.GetDeclaredSymbol(declarator, ctx.CancellationToken) is not ILocalSymbol localSymbol) return;
        if (!OwnershipFacts.CarriesDropResponsibility(localSymbol.Type, idisposable, asyncDisposable)) return;

        foreach (var identifier in scope.DescendantNodes().OfType<IdentifierNameSyntax>()) {
            // L0: 文本粗筛，绝大多数节点在此被淘汰，不产生语义查询
            if (identifier.Identifier.ValueText != name) continue;
            if (identifier.SpanStart <= declarator.SpanStart) continue;

            // L1: 文本命中后才确认是否真为同一局部变量（同名的外层变量 / 参数 / 字段都要排除）
            if (ctx.SemanticModel.GetSymbolInfo(identifier, ctx.CancellationToken).Symbol is not ILocalSymbol reference) continue;
            if (!SymbolEqualityComparer.Default.Equals(reference, localSymbol)) continue;

            if (!OwnershipFacts.TryGetTransferOwner(identifier, ctx.SemanticModel, ctx.CancellationToken, out var ownerKey)) continue;

            // 同一变量只报一次 —— 首个外泄点即可定位问题，后续外泄属于同一根因
            ctx.ReportDiagnostic(Diagnostic.Create(Descriptor, identifier.GetLocation(), name, ownerKey));
            return;
        }
    }
}
