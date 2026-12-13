namespace AotSafety.Generator.Rules;

/// <summary>
/// JCC9402 / JCC9403: 所有权流 —— 所有者基数检查与 use-after-move。
/// <para>
/// <b>Rust 对偶</b>：Rust 的绑定在被 move 之后立即失效（<c>use of moved value</c>），
/// 且一个值永远只有一个所有者（非 Copy 类型无法被移动两次）。C# 的引用赋值是**拷贝引用**，
/// 于是同一个实例可以被任意多个字段持有 —— 每个持有者都以为自己该 dispose，这就是双释放的唯一根因。
/// </para>
/// <para>
/// <b>两条诊断共用一次遍历</b>：方法体只扫一遍，同时收集「不同拥有者键的个数」（→ JCC9402）
/// 和「首个转移点之后是否仍有引用」（→ JCC9403）。拆成两个规则会让同一遍扫描跑两趟，
/// 在这里刻意合并以摊薄成本 —— 本组唯一的一条「中成本」规则。
/// </para>
/// <para>
/// <b>成本等级：语法为主 + 轻符号</b>。入口先筛出「new 出来的可释放局部变量」，
/// 候选为空立即返回（绝大多数方法走这条路，零 SemanticModel 调用）；
/// 有候选时才逐个引用做文本比对 + 符号确认。
/// </para>
/// <para>
/// <b>刻意不做</b>：不追踪工厂方法返回值（可能共享/缓存）、不跨方法追踪字段的所有者集合、
/// 不处理属性访问器内的局部变量。这三项都需要过程间或全类型数据流，成本与收益不成比例。
/// </para>
/// </summary>
[AnalyzerRule(
    AnalyzerId = "OwnershipFlow",
    Id = "JCC9402",
    Title = "所有权流: 同一资源实例被多个所有者持有，将重复释放",
    Description = "资源实例 '{0}' 被交给多个所有者（{1}）。每个所有者都会认为自己负责释放同一实例，Rust 的类型系统会直接拒绝第二次 move；C# 编译期不报错，运行时第二次 Dispose 触发 ObjectDisposedException 或清理逻辑重复执行。修复：只保留一个所有者（通常写进字段的那个），其余位置改为传引用/借用，或让持有者负责传递而不是各自持有。",
    Category = "OwnershipFlow",
    Severity = DiagnosticSeverity.Warning,
    IsEnabledByDefault = true,
    HelpLinkUri = "对应 Rust 语义: use of moved value / 非 Copy 类型不可移动两次。C# 引用赋值即复制引用，分析器只能靠「拥有者键去重」近似所有权唯一性。豁免: x = null 主动放弃所有权；仅做读取/借用不构成新拥有者。")]
[AnalyzerRule(
    AnalyzerId = "OwnershipFlow",
    Id = "JCC9403",
    Title = "所有权流: 所有权转移后继续使用原变量（use-after-move）",
    Description = "资源 '{0}' 的所有权已转移给 '{1}'，此处又继续使用它。转移后原变量在语义上已失效（Rust 会在编译期拒绝 use of moved value）：若 '{1}' 已释放该实例，这里拿到的是已释放对象；若这里也释放，则是双重释放。修复：转移后立即停止使用原变量（必要时置 null），或改为传借用而不是转移所有权。",
    Category = "OwnershipFlow",
    Severity = DiagnosticSeverity.Warning,
    IsEnabledByDefault = true,
    HelpLinkUri = "对应 Rust 语义: use of moved value。豁免: 转移后 x = null 主动放弃所有权。注意: 本条是作用域内顺序近似，不做分支敏感分析，因此 if/else 分支内的转移与使用可能被保守判定。")]
public sealed class MultipleOwnerRule : IAnalyzerRule {
    private static readonly IReadOnlyDictionary<string, DiagnosticDescriptor> Map =
        RuleDescriptorFactory.CreateAll<MultipleOwnerRule>();

    public IReadOnlyList<DiagnosticDescriptor> Descriptors { get; } = Map.Values.ToList();

    public void Register(CompilationStartAnalysisContext context, ProjectContext projectContext) {
        var idisposable = context.Compilation.GetTypeByMetadataName("System.IDisposable");
        var asyncDisposable = context.Compilation.GetTypeByMetadataName("System.IAsyncDisposable");

        // 只注册方法/构造函数：局部函数体由外层方法体的 DescendantNodes 覆盖，
        // 若同时注册 LocalFunctionStatement 会对同一局部变量重复报告。
        context.RegisterSyntaxNodeAction(
            ctx => Analyze(ctx, idisposable, asyncDisposable),
            SyntaxKind.MethodDeclaration);
        context.RegisterSyntaxNodeAction(
            ctx => Analyze(ctx, idisposable, asyncDisposable),
            SyntaxKind.ConstructorDeclaration);
    }

    private static void Analyze(
        SyntaxNodeAnalysisContext ctx,
        INamedTypeSymbol? idisposable,
        INamedTypeSymbol? asyncDisposable) {
        if (ctx.CancellationToken.IsCancellationRequested) return;

        var body = GetBody(ctx.Node);
        if (body == null) return;

        var candidates = CollectCandidates(ctx, body, idisposable, asyncDisposable);
        if (candidates.Count == 0) return;

        foreach (var candidate in candidates) {
            AnalyzeOwnership(ctx, body, candidate);
        }
    }

    private static SyntaxNode? GetBody(SyntaxNode node) {
        return node switch {
            MethodDeclarationSyntax method => method.Body,
            ConstructorDeclarationSyntax constructor => constructor.Body,
            _ => null,
        };
    }

    /// <summary>L0/L1：只收录「new 出来的可释放局部变量」。using 变量归 JCC9401 管，此处排除避免重复。</summary>
    private static List<ILocalSymbol> CollectCandidates(
        SyntaxNodeAnalysisContext ctx,
        SyntaxNode body,
        INamedTypeSymbol? idisposable,
        INamedTypeSymbol? asyncDisposable) {
        var result = new List<ILocalSymbol>();

        foreach (var local in body.DescendantNodes().OfType<LocalDeclarationStatementSyntax>()) {
            if (local.UsingKeyword.IsKind(SyntaxKind.UsingKeyword)) continue;
            if (local.Declaration.Variables.Count != 1) continue;

            var declarator = local.Declaration.Variables[0];
            if (!OwnershipFacts.IsOwnershipAcquiringInit(declarator.Initializer?.Value)) continue;

            if (ctx.SemanticModel.GetDeclaredSymbol(declarator, ctx.CancellationToken) is not ILocalSymbol symbol) continue;
            if (!OwnershipFacts.CarriesDropResponsibility(symbol.Type, idisposable, asyncDisposable)) continue;

            result.Add(symbol);
        }
        return result;
    }

    private static void AnalyzeOwnership(
        SyntaxNodeAnalysisContext ctx,
        SyntaxNode body,
        ILocalSymbol symbol) {
        var owners = new List<string>(2);
        var secondOwnerPosition = -1;
        string? firstOwnerKey = null;
        var firstTransferPosition = -1;

        IdentifierNameSyntax? useAfterMove = null;
        var useAfterMovePosition = int.MaxValue;

        foreach (var identifier in body.DescendantNodes().OfType<IdentifierNameSyntax>()) {
            // L0: 文本粗筛
            if (identifier.Identifier.ValueText != symbol.Name) continue;

            // L1: 确认是同一局部变量
            if (ctx.SemanticModel.GetSymbolInfo(identifier, ctx.CancellationToken).Symbol is not ILocalSymbol reference) continue;
            if (!SymbolEqualityComparer.Default.Equals(reference, symbol)) continue;

            if (OwnershipFacts.TryGetTransferOwner(identifier, ctx.SemanticModel, ctx.CancellationToken, out var ownerKey)) {
                if (!owners.Contains(ownerKey)) {
                    owners.Add(ownerKey);
                    // 第二个不同拥有者出现的位置就是「所有权被复制」的确切位置，诊断打在这里最精准
                    if (owners.Count == 2) secondOwnerPosition = identifier.SpanStart;
                }
                if (firstOwnerKey == null) {
                    firstOwnerKey = ownerKey;
                    firstTransferPosition = identifier.SpanStart;
                }
                continue;
            }

            if (OwnershipFacts.IsOwnershipRelinquish(identifier)) continue;

            // 只关心「转移点之后」的引用；转移前的使用属于正常持有
            if (firstTransferPosition >= 0
                && identifier.SpanStart > firstTransferPosition
                && identifier.SpanStart < useAfterMovePosition) {
                useAfterMove = identifier;
                useAfterMovePosition = identifier.SpanStart;
            }
        }

        if (owners.Count > 1) {
            var location = secondOwnerPosition >= 0
                ? Location.Create(body.SyntaxTree, new TextSpan(secondOwnerPosition, symbol.Name.Length))
                : ctx.Node.GetLocation();
            ctx.ReportDiagnostic(Diagnostic.Create(
                Map["JCC9402"],
                location,
                symbol.Name,
                string.Join(" / ", owners)));
        }

        if (useAfterMove != null && firstOwnerKey != null) {
            ctx.ReportDiagnostic(Diagnostic.Create(
                Map["JCC9403"],
                useAfterMove.GetLocation(),
                symbol.Name,
                firstOwnerKey));
        }
    }
}
