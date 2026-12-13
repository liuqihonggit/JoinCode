namespace AotSafety.Generator.Rules;

/// <summary>
/// JCC9309: Actor Handle 方法里 fire-and-forget 必须通过 RegisterInFlight 注册。
/// <para>RegisterInFlight 内部委托给 FireAndForgetTracker.RegisterExistingTask(ADR 0155)。</para>
/// <para>DisposeAsync 通过 FireAndForgetTracker 等待所有注册的 in-flight 任务完成,确保资源真正释放。</para>
/// <para>正确模式: RegisterInFlight(SomeAsync().AsTask()) 或 RegisterInFlight(Task.Run(...))。</para>
/// <para>
/// 历史: 本条曾误用 JCC9305, 与 memory_leak 组的「局部 disposable 未释放」重号,
/// 导致 .editorconfig 里一条 JCC9305 配置同时作用于两条无关规则。2026-12-13 改为 JCC9309。
/// </para>
/// </summary>
[AnalyzerRule(
    AnalyzerId = "Concurrency",
    Id = "JCC9309",
    Title = "Actor Handle fire-and-forget: 必须通过 RegisterInFlight 注册",
    Description = "Handle 方法里 fire-and-forget '{0}' 未通过 RegisterInFlight 注册。DisposeAsync 不等待未注册的 in-flight 任务,Dispose 后任务仍可能跑,访问已释放资源或结果丢失。应改为 RegisterInFlight(SomeAsync().AsTask())。",
    Category = "FireAndForgetSafety",
    Severity = DiagnosticSeverity.Warning,
    IsEnabledByDefault = true,
    HelpLinkUri = "Actor Handle 方法里 fire-and-forget 启动的任务必须通过 RegisterInFlight 注册,确保 DisposeAsync 等待 in-flight 任务完成。RegisterInFlight 内部委托给 FireAndForgetTracker.RegisterExistingTask(ADR 0155)。正确模式: RegisterInFlight(SomeAsync().AsTask())。CI #691 根因: BackgroundTaskActor.Handle 里 _ = ExecuteTaskAsync 是 fire-and-forget,DisposeAsync 不等待,导致 AnalyticsService 历史加载丢失。")]
public sealed class HandleFireAndForgetRule : AnalyzerRuleBase<HandleFireAndForgetRule> {
    public override void Register(CompilationStartAnalysisContext context, ProjectContext projectContext) {
        context.RegisterSyntaxNodeAction(Analyze, SyntaxKind.MethodDeclaration);
    }

    private static void Analyze(SyntaxNodeAnalysisContext ctx) {
        if (ctx.CancellationToken.IsCancellationRequested) return;

        var methodDecl = (MethodDeclarationSyntax)ctx.Node;

        if (methodDecl.Identifier.ValueText != "Handle") return;
        if (!methodDecl.Modifiers.Any(m => m.IsKind(SyntaxKind.OverrideKeyword))) return;

        var body = methodDecl.Body;
        if (body is null) return;

        foreach (var stmt in body.DescendantNodes().OfType<ExpressionStatementSyntax>()) {
            if (AotSafetyHelpers.IsInsideLambdaOrLocalFunction(stmt, body)) continue;

            switch (stmt.Expression) {
                case AssignmentExpressionSyntax assignment:
                    if (assignment.Left is not IdentifierNameSyntax { Identifier.ValueText: "_" }) break;
                    ReportIfTaskLike(ctx, assignment.Right);
                    break;
                case InvocationExpressionSyntax invocation:
                    if (ctx.SemanticModel.GetSymbolInfo(invocation).Symbol is not IMethodSymbol symbol) break;
                    if (symbol is { Name: "RegisterInFlight" }) break;
                    if (!AotSafetyHelpers.ReturnsTaskLike(symbol)) break;
                    var calledName = symbol.ContainingType?.Name is { } tn ? $"{tn}.{symbol.Name}" : symbol.Name;
                    ctx.ReportDiagnostic(Diagnostic.Create(Descriptor, invocation.GetLocation(), calledName));
                    break;
            }
        }
    }

    private static void ReportIfTaskLike(SyntaxNodeAnalysisContext ctx, ExpressionSyntax expr) {
        var invocation = expr as InvocationExpressionSyntax ?? FindInnermostInvocation(expr);
        if (invocation is null) return;
        if (ctx.SemanticModel.GetSymbolInfo(invocation).Symbol is not IMethodSymbol symbol) return;
        if (!AotSafetyHelpers.ReturnsTaskLike(symbol)) return;
        var calledName = symbol.ContainingType?.Name is { } tn ? $"{tn}.{symbol.Name}" : symbol.Name;
        ctx.ReportDiagnostic(Diagnostic.Create(Descriptor, invocation.GetLocation(), calledName));
    }

    private static InvocationExpressionSyntax? FindInnermostInvocation(ExpressionSyntax expr) {
        if (expr is InvocationExpressionSyntax inv) {
            if (inv.Expression is MemberAccessExpressionSyntax memberAccess) {
                if (memberAccess.Expression is InvocationExpressionSyntax innerInv) {
                    return FindInnermostInvocation(innerInv) ?? innerInv;
                }
            }
            return inv;
        }
        return null;
    }
}
