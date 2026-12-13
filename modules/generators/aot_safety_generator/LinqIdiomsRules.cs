namespace AotSafety.Generator;

/// <summary>
/// LINQ 惯用法分析器主入口 — 从 RuleRegistry 获取 AnalyzerId="LinqIdioms" 的规则。
/// <para>
/// 本组只收录「语义等价、替换机械」的 LINQ 冗余写法：诊断消息里直接给出替换后的完整表达式，
/// 让调用方（尤其是 AI）无需推理即可改对。任何需要「看情况判断」的 LINQ 优化都不进本组。
/// </para>
/// <para>
/// 功能组开关（ADR 0205 L1）：/p:JccAnalyzerFeatures=-LinqIdioms 关闭整组；
/// 逐规则档位由 .editorconfig 控制（L2）。
/// </para>
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class LinqIdiomsRules : DiagnosticAnalyzer {
    private const string AnalyzerId = "LinqIdioms";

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
