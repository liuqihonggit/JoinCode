namespace AotSafety.Generator.Rules;

/// <summary>
/// JCC6012: 性能 — 对字典的 .Values / .Keys 做点查式扫描（FirstOrDefault/SingleOrDefault 谓词）是 O(n)，
/// 通常意味着缺二级索引或该用 TryGetValue/ContainsKey。试运行档位：Info。
/// </summary>
[AnalyzerRule(
    AnalyzerId = "Performance",
    Id = "JCC6012",
    Title = "性能: 对 '{0}.{1}' 做点查式扫描，建议改用 TryGetValue/ContainsKey 或建二级索引",
    Description = "对 '{0}.{1}' 调用 {2}(谓词) 会遍历全部键或值（O(n)）。按 key 点查请用 TryGetValue/ContainsKey；按值/字段查找说明缺二级索引，建议在数据源构造时建映射。若确为全量查询/极小字典，可忽略。",
    Category = "PerformanceAudit",
    Severity = DiagnosticSeverity.Info,
    IsEnabledByDefault = true,
    HelpLinkUri = "字典 .Values/.Keys 上的 FirstOrDefault/SingleOrDefault 谓词查找是线性扫描. 按 key 查找: TryGetValue/ContainsKey 是 O(1); 按值找: 建二级索引 Dictionary<值键, 条目>. 噪声控制: 只报点查语义的 FirstOrDefault/SingleOrDefault, 不报 Where.")]
public sealed class DictionaryValuesLinearScanRule : AnalyzerRuleBase<DictionaryValuesLinearScanRule> {
    private static readonly HashSet<string> PointLookupMethods = new(StringComparer.Ordinal) {
        "FirstOrDefault", "SingleOrDefault",
    };

    public override void Register(CompilationStartAnalysisContext context, ProjectContext projectContext) {
        context.RegisterSyntaxNodeAction(AnalyzeInvocation, SyntaxKind.InvocationExpression);
    }

    private static void AnalyzeInvocation(SyntaxNodeAnalysisContext ctx) {
        if (ctx.CancellationToken.IsCancellationRequested) return;

        var invocation = (InvocationExpressionSyntax)ctx.Node;
        if (invocation.Expression is not MemberAccessExpressionSyntax member) return;

        var methodName = member.Name.Identifier.ValueText;
        if (!PointLookupMethods.Contains(methodName)) return;
        if (invocation.ArgumentList.Arguments.Count != 1) return;

        var predicateArg = invocation.ArgumentList.Arguments[0].Expression;
        if (predicateArg is not (SimpleLambdaExpressionSyntax or ParenthesizedLambdaExpressionSyntax or AnonymousMethodExpressionSyntax)) return;

        if (member.Expression is not MemberAccessExpressionSyntax collectionAccess) return;
        var collectionName = collectionAccess.Name.Identifier.ValueText;
        if (collectionName is not ("Values" or "Keys")) return;

        var receiverType = ctx.SemanticModel.GetTypeInfo(collectionAccess.Expression, ctx.CancellationToken).Type;
        if (!IsDictionaryLike(receiverType)) return;

        var symbol = ctx.SemanticModel.GetSymbolInfo(invocation, ctx.CancellationToken).Symbol as IMethodSymbol;
        if (symbol is null || symbol.ReducedFrom is null) return;
        if (symbol.ContainingType?.ToDisplayString() != "System.Linq.Enumerable") return;

        ctx.ReportDiagnostic(Diagnostic.Create(
            Descriptor,
            invocation.GetLocation(),
            collectionAccess.Expression.ToString().Trim(),
            collectionName,
            methodName));
    }

    private static bool IsDictionaryLike(ITypeSymbol? type) {
        if (type is not INamedTypeSymbol named) return false;
        if (IsDictionaryInterface(named.OriginalDefinition)) return true;
        foreach (var iface in named.AllInterfaces) {
            if (IsDictionaryInterface(iface.OriginalDefinition)) return true;
        }
        return false;
    }

    private static bool IsDictionaryInterface(INamedTypeSymbol named) {
        var fullName = $"{named.ContainingNamespace?.ToDisplayString()}.{named.Name}";
        return fullName is "System.Collections.Generic.IDictionary"
            or "System.Collections.Generic.IReadOnlyDictionary";
    }
}
