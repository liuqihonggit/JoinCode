namespace AotSafety.Generator.Rules;

/// <summary>
/// JCC6011: 性能 — 对 List/array/IReadOnlyList 做 LINQ 谓词查找（FirstOrDefault/Any/All 等）是 O(n) 线性扫描。
/// <para>试运行档位：Info（先收集存量，再评估是否升 Warning）。</para>
/// </summary>
[AnalyzerRule(
    AnalyzerId = "Performance",
    Id = "JCC6011",
    Title = "性能: LINQ 谓词查找 '{0}' 在 '{1}' 上是线性扫描，建议建字典/哈希索引",
    Description = "对 '{1}' 调用 {0}(谓词) 会逐元素扫描（O(n)）。若在循环内反复调用或每次处理事件都调用，建议把数据源建成 Dictionary/HashSet 索引，按 key 直接查；一次性或极小集合可忽略。",
    Category = "PerformanceAudit",
    Severity = DiagnosticSeverity.Info,
    IsEnabledByDefault = true,
    HelpLinkUri = "列表上的 LINQ 谓词查找本质是 O(n) 遍历. 循环内调用 → O(n²); 反复触发的查询 → 每次线性扫描. 修复: 数据源封装成 Dictionary/HashSet, 或先 ToDictionary/ToHashSet 一次后按 key 查. 排除 IQueryable/字符串/IReadOnlyDictionary.")]
public sealed class LinqPredicateLinearSearchRule : AnalyzerRuleBase<LinqPredicateLinearSearchRule> {
    private static readonly HashSet<string> PredicateMethods = new(StringComparer.Ordinal) {
        "First", "FirstOrDefault", "Last", "LastOrDefault",
        "Single", "SingleOrDefault", "Any", "All",
    };

    private const int SameReceiverThreshold = 3;

    public override void Register(CompilationStartAnalysisContext context, ProjectContext projectContext) {
        context.RegisterSyntaxNodeAction(AnalyzeMethod, SyntaxKind.MethodDeclaration);
    }

    private static void AnalyzeMethod(SyntaxNodeAnalysisContext ctx) {
        if (ctx.CancellationToken.IsCancellationRequested) return;

        var method = (MethodDeclarationSyntax)ctx.Node;
        var pendingByReceiver = new Dictionary<string, List<InvocationExpressionSyntax>>(StringComparer.Ordinal);

        foreach (var descendant in method.DescendantNodes()) {
            if (ctx.CancellationToken.IsCancellationRequested) return;
            if (descendant is not InvocationExpressionSyntax invocation) continue;
            if (invocation.Expression is not MemberAccessExpressionSyntax member) continue;

            var methodName = member.Name.Identifier.ValueText;
            if (!PredicateMethods.Contains(methodName)) continue;
            if (invocation.ArgumentList.Arguments.Count == 0) continue;

            var firstArg = invocation.ArgumentList.Arguments[0].Expression;
            if (firstArg is not (SimpleLambdaExpressionSyntax or ParenthesizedLambdaExpressionSyntax or AnonymousMethodExpressionSyntax)) continue;

            var symbol = ctx.SemanticModel.GetSymbolInfo(invocation, ctx.CancellationToken).Symbol as IMethodSymbol;
            if (symbol is null || symbol.ReducedFrom is null) continue;
            if (symbol.ContainingType?.ToDisplayString() != "System.Linq.Enumerable") continue;

            var receiverExpr = member.Expression;
            var receiverType = ctx.SemanticModel.GetTypeInfo(receiverExpr, ctx.CancellationToken).Type;
            if (!IsLinearCollection(receiverType)) continue;

            var receiverText = receiverExpr.ToString().Trim();
            if (AotSafetyHelpers.IsInsideLoop(invocation) || IsStaticReadOnlyField(receiverExpr, ctx)) {
                Report(ctx, invocation, methodName, receiverText);
                continue;
            }

            if (!pendingByReceiver.TryGetValue(receiverText, out var hits)) {
                hits = [];
                pendingByReceiver[receiverText] = hits;
            }
            hits.Add(invocation);
        }

        foreach (var pair in pendingByReceiver) {
            var hits = pair.Value;
            if (hits.Count < SameReceiverThreshold) continue;
            var first = hits[0];
            var methodName = ((MemberAccessExpressionSyntax)first.Expression).Name.Identifier.ValueText;
            Report(ctx, first, methodName, pair.Key);
        }
    }
    private static void Report(SyntaxNodeAnalysisContext ctx, InvocationExpressionSyntax invocation, string methodName, string receiverText) {
        ctx.ReportDiagnostic(Diagnostic.Create(
            Descriptor,
            invocation.GetLocation(),
            methodName,
            receiverText));
    }

    private static bool IsStaticReadOnlyField(ExpressionSyntax receiverExpr, SyntaxNodeAnalysisContext ctx) {
        var symbol = ctx.SemanticModel.GetSymbolInfo(receiverExpr, ctx.CancellationToken).Symbol;
        return symbol is IFieldSymbol { IsStatic: true, IsReadOnly: true };
    }

    private static bool IsLinearCollection(ITypeSymbol? type) {
        if (type is null) return false;
        if (type.TypeKind == TypeKind.Array) return true;
        if (type is not INamedTypeSymbol named || !named.IsGenericType) return false;
        var def = named.ConstructedFrom;
        if (def is null) return false;
        var fullName = $"{def.ContainingNamespace?.ToDisplayString()}.{def.Name}";
        return fullName is "System.Collections.Generic.List"
            or "System.Collections.Generic.IReadOnlyList"
            or "System.Collections.Generic.IList";
    }
}
