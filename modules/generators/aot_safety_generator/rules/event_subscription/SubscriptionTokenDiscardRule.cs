namespace AotSafety.Generator.Rules;

/// <summary>
/// JCC9314: 订阅凭证不得丢弃 — 调用返回 IDisposable 的 SubscribeXxx 方法时，
/// 返回值必须被字段/局部/属性持有、作为 using 资源、或作为返回值交给上层。
/// <para>
/// 裸调用、`_ =` 显式丢弃、作为普通实参传给其他方法（无法证明被持有）均报诊断。
/// 仅检查本解决方案源码声明的 Subscribe 方法，避免误报第三方 API。
/// 成本等级：语法 + 符号。
/// </para>
/// </summary>
[AnalyzerRule(
    AnalyzerId = "EventSubscription",
    Id = "JCC9314",
    Title = "事件订阅: 订阅凭证不得丢弃",
    // style-allow: pragma — 事件/资源装配层生命周期由宿主统一释放（既有 JCC9305/JCC9313 契约）
    Description = "`{0}` 返回的 IDisposable 订阅凭证被丢弃后，没有任何代码能取消订阅，发布者会永久强引用订阅者。修复：`using var subscription = publisher.{0}(Handler);` 或 `private IDisposable? _subscription = publisher.{0}(Handler);` 并在 Dispose/DisposeAsync 中释放；需要返回给上层持有时直接 `return publisher.{0}(Handler);`。外部 BCL/框架事件只在 FrameworkEventAdapter 适配器层订阅并 `#pragma warning disable JCC9314` 注释说明。",
    Category = "ResourceSafety",
    Severity = DiagnosticSeverity.Info,
    IsEnabledByDefault = true,
    HelpLinkUri =
        "SubscribeXxx 返回的 IDisposable 是取消订阅的唯一凭证，丢弃即泄漏。" +
        "正确做法: " +
        "1) 局部生命周期: using var subscription = publisher.SubscribeXxx(Handler); " +
        "2) 与宿主同生命周期: private IDisposable? _subscription = publisher.SubscribeXxx(Handler); 在 Dispose/DisposeAsync 中 _subscription?.Dispose(); " +
        "3) 交给上层: return publisher.SubscribeXxx(Handler); " +
        "4) 禁止 _ = publisher.SubscribeXxx(...) 或裸语句调用。",
    IsCompilationEnd = false)]
public sealed class SubscriptionTokenDiscardRule : AnalyzerRuleBase<SubscriptionTokenDiscardRule> {

    public override void Register(CompilationStartAnalysisContext context, ProjectContext projectContext) {
        var idisposable = context.Compilation.GetTypeByMetadataName("System.IDisposable");
        if (idisposable is null) return;

        context.RegisterSyntaxNodeAction(
            ctx => AnalyzeInvocation(ctx, idisposable),
            SyntaxKind.InvocationExpression);
    }

    private static void AnalyzeInvocation(SyntaxNodeAnalysisContext ctx, INamedTypeSymbol idisposable) {
        if (GuardChain.Create().RequireNotCancellationRequested(ctx.CancellationToken).Failed) return;

        var invocation = (InvocationExpressionSyntax)ctx.Node;
        if (!HasSubscribeName(invocation.Expression)) return;

        var method = ctx.SemanticModel.GetSymbolInfo(invocation, ctx.CancellationToken).Symbol as IMethodSymbol;
        if (method is null) return;
        if (!method.Name.StartsWith("Subscribe", StringComparison.Ordinal)) return;

        // 仅检查本解决方案源码声明的 Subscribe 方法，避免把第三方 API 的返回值约定当成项目约束。
        if (method.DeclaringSyntaxReferences.Length == 0) return;
        if (!IsDisposable(method.ReturnType, idisposable)) return;
        if (IsResultHeld(invocation)) return;

        ctx.ReportDiagnostic(Diagnostic.Create(Descriptor, invocation.GetLocation(), method.Name));
    }

    private static bool HasSubscribeName(ExpressionSyntax expression) {
        return expression switch {
            IdentifierNameSyntax id => id.Identifier.ValueText.StartsWith("Subscribe", StringComparison.Ordinal),
            GenericNameSyntax generic => generic.Identifier.ValueText.StartsWith("Subscribe", StringComparison.Ordinal),
            MemberAccessExpressionSyntax memberAccess => memberAccess.Name.Identifier.ValueText.StartsWith("Subscribe", StringComparison.Ordinal),
            _ => false,
        };
    }

    private static bool IsDisposable(ITypeSymbol type, INamedTypeSymbol idisposable) {
        if (SymbolEqualityComparer.Default.Equals(type, idisposable)) return true;
        return type is INamedTypeSymbol named
            && named.AllInterfaces.Contains(idisposable, SymbolEqualityComparer.Default);
    }

    /// <summary>
    /// 判断调用结果是否被合法持有：字段/局部/属性赋值、using 资源、return 返回。
    /// 裸语句、`_ =` 丢弃、普通实参传递返回 false。
    /// </summary>
    private static bool IsResultHeld(InvocationExpressionSyntax invocation) {
        SyntaxNode node = invocation;
        while (node.Parent is not null) {
            switch (node.Parent) {
                case ParenthesizedExpressionSyntax paren when ReferenceEquals(paren.Expression, node):
                case CastExpressionSyntax cast when ReferenceEquals(cast.Expression, node):
                case AwaitExpressionSyntax awaitExpr when ReferenceEquals(awaitExpr.Expression, node):
                    node = node.Parent;
                    break;

                case AssignmentExpressionSyntax assign when ReferenceEquals(assign.Right, node):
                    return !IsDiscardTarget(assign.Left);

                case EqualsValueClauseSyntax:
                    return true;

                case UsingStatementSyntax usingStatement when ReferenceEquals(usingStatement.Expression, node):
                    return true;

                case ReturnStatementSyntax returnStatement when ReferenceEquals(returnStatement.Expression, node):
                case ArrowExpressionClauseSyntax arrow when ReferenceEquals(arrow.Expression, node):
                case YieldStatementSyntax yieldStatement when ReferenceEquals(yieldStatement.Expression, node):
                    return true;

                default:
                    return false;
            }
        }
        return false;
    }

    private static bool IsDiscardTarget(ExpressionSyntax left) {
        return left is IdentifierNameSyntax id && id.Identifier.ValueText.Equals("_", StringComparison.Ordinal);
    }
}
