namespace AotSafety.Generator.Rules;

/// <summary>
/// JCC6031: 性能 / 可测试性 —— 循环体内反复读取当前时钟。
/// <para>
/// <b>为什么是坏味道</b>：<c>DateTime.Now</c> 每次调用都要走系统时区换算（比 UtcNow 慢一个量级），
/// 且循环内重复读取会得到**不同**的时间点，让「同一批次用同一时刻打时间戳」的意图失效；
/// 在测试里它又是不可控的全局状态，无法断言。
/// </para>
/// <para><b>成本等级：纯语法</b>。只注册成员访问节点，名字命中后才判循环，不调用语义模型。</para>
/// </summary>
[AnalyzerRule(
    AnalyzerId = "Performance",
    Id = "JCC6031",
    Title = "性能/可测试性: 循环内反复读取当前时间，应提到循环外取一次快照",
    Description = "循环体内调用 `{0}`，每次迭代都会重新读取系统时钟：一方面 `DateTime.Now` 每次都要做时区换算（比 UtcNow 慢一个量级），另一方面同一批数据会得到不同时间戳，且测试无法控制。修复：在循环外取一次 —— `var now = DateTime.UtcNow;` 循环内用 `now`；若确实需要每轮取时间，改用注入的 `TimeProvider`（`timeProvider.GetUtcNow()`）以便测试推进时间。",
    Category = "Performance",
    Severity = DiagnosticSeverity.Warning,
    IsEnabledByDefault = true,
    HelpLinkUri = "性能: DateTime.Now 含时区换算, 比 UtcNow 慢约一个数量级; 能用 UtcNow 就别用 Now。语义: 循环内重复取时钟通常不是原意 —— 批量打时间戳应在循环外取一次快照。可测试性: 直接读静态时钟无法在测试中固定时间, 应注入 TimeProvider。")]
public sealed class ClockInLoopRule : AnalyzerRuleBase<ClockInLoopRule> {
    public override void Register(CompilationStartAnalysisContext context, ProjectContext projectContext) {
        context.RegisterSyntaxNodeAction(Analyze, SyntaxKind.SimpleMemberAccessExpression);
    }

    private static void Analyze(SyntaxNodeAnalysisContext ctx) {
        if (ctx.CancellationToken.IsCancellationRequested) return;

        var member = (MemberAccessExpressionSyntax)ctx.Node;
        var name = member.Name.Identifier.ValueText;
        if (name != "Now" && name != "UtcNow" && name != "Today") return;

        if (!IsClockType(member.Expression)) return;
        if (!AotSafetyHelpers.IsInsideLoop(member)) return;

        ctx.ReportDiagnostic(Diagnostic.Create(
            Descriptor,
            member.GetLocation(),
            member.ToString().Trim()));
    }

    private static bool IsClockType(ExpressionSyntax expression) {
        var text = expression.ToString().Replace(" ", string.Empty);
        return text == "DateTime" || text == "System.DateTime"
            || text == "DateTimeOffset" || text == "System.DateTimeOffset";
    }
}
