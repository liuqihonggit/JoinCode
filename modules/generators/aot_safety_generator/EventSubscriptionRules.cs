namespace AotSafety.Generator;

/// <summary>
/// 事件订阅分析器主入口 — 从 RuleRegistry 获取 AnalyzerId="EventSubscription" 的规则。
/// 规则 A JCC9313（禁止 event += / -=）、规则 B JCC9314（订阅凭证不得丢弃）。
/// 依据 ADR 0219 与 ADR 0205 的 L0/L1/L2 三级开关。
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class EventSubscriptionRules : DiagnosticAnalyzer {
    private const string AnalyzerId = "EventSubscription";

    private static readonly IReadOnlyList<IAnalyzerRule> Rules = RuleRegistry.GetListByAnalyzer(AnalyzerId);
    private static readonly IReadOnlyList<DiagnosticDescriptor> AllDescriptors =
        Rules.SelectMany(r => r.Descriptors).ToArray();

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.CreateRange(AllDescriptors);

    public override void Initialize(AnalysisContext context) {
        context.EnableConcurrentExecution();
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);

        context.RegisterCompilationStartAction(compilationContext => {
            var projectContext = ProjectContext.From(
                compilationContext.Compilation,
                compilationContext.Options.AnalyzerConfigOptionsProvider);
            if (!projectContext.IsFeatureEnabled(AnalyzerId)) return;

            foreach (var rule in Rules) {
                rule.Register(compilationContext, projectContext);
            }
        });
    }
}