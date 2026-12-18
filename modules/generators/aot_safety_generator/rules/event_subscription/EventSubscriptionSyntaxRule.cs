namespace AotSafety.Generator.Rules;

/// <summary>
/// JCC9313: 禁止事件订阅语法 — 本解决方案源码中的 event += / -= 一律禁止。
/// <para>
/// 语义判定：赋值左值符号为 <see cref="IEventSymbol"/>。不再按“是否跨类型”豁免——
/// 同类型内部、事件访问器内部同样禁止；事件声明应改为私有委托字段 + Set/Subscribe API。
/// 外部 BCL / 第三方框架事件没有源码声明（<see cref="IEventSymbol.DeclaringSyntaxReferences"/>
/// 为空），只能在 FrameworkEventAdapter 适配器层集中订阅并由 #pragma 标注。
/// </para>
/// <para>成本等级：语法 + 符号。</para>
/// </summary>
[AnalyzerRule(
    AnalyzerId = "EventSubscription",
    Id = "JCC9313",
    Title = "事件订阅: 禁止 event += / -=",
    // style-allow: pragma — 事件/资源装配层生命周期由宿主统一释放（既有 JCC9305/JCC9313 契约）
    Description = "`{0}` 订阅事件 '{1}' 会把订阅者委托强引用在发布者上，匿名 lambda 每次生成新委托导致 `-=` 匹配不到；插件卸载后程序集无法回收。修复：多播改用 `using var token = publisher.SubscribeXxx(Handler);`，单消费者改用 `publisher.SetXxxHandler(Handler);`；事件声明改为私有委托字段并在触发处 `_xxx?.Invoke(...)`。外部 BCL/框架事件只能在 FrameworkEventAdapter 适配器层订阅并 `#pragma warning disable JCC9313` 注释说明。",
    Category = "ResourceSafety",
    Severity = DiagnosticSeverity.Info,
    IsEnabledByDefault = true,
    HelpLinkUri =
        "事件订阅必须由订阅凭证管理生命周期，禁止直接使用 += / -=。" +
        "正确做法: " +
        "1) 多播: public IDisposable SubscribeXxx(EventHandler handler) 返回 new Unsubscriber(() => _xxx -= handler)，调用方 using var token = publisher.SubscribeXxx(Handler); " +
        "2) 单消费者覆盖: public void SetXxxHandler(EventHandler? handler) => _xxx = handler; " +
        "3) 事件声明改为私有委托字段 + 触发处 _xxx?.Invoke(...); " +
        // style-allow: pragma — 事件/资源装配层生命周期由宿主统一释放（既有 JCC9305/JCC9313 契约）
        "4) 外部 BCL/框架事件在 FrameworkEventAdapter 内订阅并 #pragma warning disable JCC9313 注释原因。",
    IsCompilationEnd = false)]
public sealed class EventSubscriptionSyntaxRule : AnalyzerRuleBase<EventSubscriptionSyntaxRule> {

    public override void Register(CompilationStartAnalysisContext context, ProjectContext projectContext) {
        context.RegisterSyntaxNodeAction(
            AnalyzeAssignment,
            SyntaxKind.AddAssignmentExpression,
            SyntaxKind.SubtractAssignmentExpression);
    }

    private static void AnalyzeAssignment(SyntaxNodeAnalysisContext ctx) {
        if (GuardChain.Create().RequireNotCancellationRequested(ctx.CancellationToken).Failed) return;

        var assign = (AssignmentExpressionSyntax)ctx.Node;
        var symbol = ctx.SemanticModel.GetSymbolInfo(assign.Left, ctx.CancellationToken).Symbol;
        if (symbol is not IEventSymbol eventSymbol) return;

        // 外部 BCL / 第三方框架事件无源码声明，无法提供 Set/Subscribe，统一在适配器层豁免。
        if (eventSymbol.DeclaringSyntaxReferences.Length == 0) return;

        var operatorText = assign.IsKind(SyntaxKind.AddAssignmentExpression) ? "+=" : "-=";
        ctx.ReportDiagnostic(Diagnostic.Create(
            Descriptor,
            assign.OperatorToken.GetLocation(),
            operatorText,
            eventSymbol.Name));
    }
}
