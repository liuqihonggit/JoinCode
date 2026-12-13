namespace AotSafety.Generator;

/// <summary>
/// 所有权流分析器主入口 — 从 RuleRegistry 获取 AnalyzerId="OwnershipFlow" 的规则。
/// <para>
/// 本组把 Rust 所有权语义中「编译期可判定」的那一半映射到 C#：
/// 资源实例的所有者基数（唯一）与转移点之后的失效性（use-after-move）。
/// 不做生命周期推演 —— C# 没有生命周期标注，任何声称能做借用检查的实现都只能靠启发式猜测。
/// </para>
/// <para>
/// 功能组开关（ADR 0205 L1）：/p:JccAnalyzerFeatures=-OwnershipFlow 关闭整组，
/// 关闭时不注册任何 SyntaxNodeAction；逐规则档位由 .editorconfig 控制（L2）。
/// </para>
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class OwnershipFlowRules : DiagnosticAnalyzer {
    private const string AnalyzerId = "OwnershipFlow";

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
