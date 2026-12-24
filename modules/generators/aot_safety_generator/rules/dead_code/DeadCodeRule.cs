namespace AotSafety.Generator.Rules;

/// <summary>
/// JCC7001/JCC7002/JCC7003: 死代码检测。多描述符规则 — 方法/类型/枚举未被引用。
/// 判定改为单编译符号级可达性 fixpoint（共享根语义见 <see cref="DeadCodeRootSemantics"/>），
/// 不再用名字集合判活或整类免检。
/// </summary>
[AnalyzerRule(
    AnalyzerId = "DeadCode",
    Id = "JCC7001",
    Title = "死代码: 方法 '{0}' 未被任何代码引用",
    // style-allow: pragma — 事件/资源装配层生命周期由宿主统一释放（既有 JCC9305/JCC9313 契约）
    Description = "方法 '{0}' 在当前编译中未被任何代码引用。请先分析是否为分析器盲区（如源码生成器调用、事件订阅、方法组引用等），若是则修复分析器屏蔽规则；确认非误报后再考虑移除或使用 #pragma warning disable JCC7001 抑制。",  // style-allow: pragma — 事件/资源装配层生命周期由宿主统一释放（既有 JCC9305/JCC9313 契约）
    Category = "DeadCodeAudit",
    Severity = DiagnosticSeverity.Info,
    IsEnabledByDefault = true,
    HelpLinkUri = "未被引用的 private/internal 方法可能是遗留代码或分析器盲区. 优先修复分析器屏蔽规则而非抑制警告. 接口实现、重写方法、序列化构造函数、源码生成器特性标注、事件订阅等自动排除.",
    IsCompilationEnd = true)]
[AnalyzerRule(
    AnalyzerId = "DeadCode",
    Id = "JCC7002",
    Title = "死代码: 类型 '{0}' 未被任何代码引用",
    // style-allow: pragma — 事件/资源装配层生命周期由宿主统一释放（既有 JCC9305/JCC9313 契约）
    Description = "类型 '{0}' 在当前编译中未被引用。请先分析是否为分析器盲区，若是则修复分析器屏蔽规则；确认非误报后再考虑移除或使用 #pragma warning disable JCC7002 抑制。",  // style-allow: pragma — 事件/资源装配层生命周期由宿主统一释放（既有 JCC9305/JCC9313 契约）
    Category = "DeadCodeAudit",
    Severity = DiagnosticSeverity.Info,
    IsEnabledByDefault = true,
    HelpLinkUri = "未被引用的 internal 类型可能是遗留代码或分析器盲区. 优先修复分析器屏蔽规则而非抑制警告. 含 public 成员的类型自动排除.",
    IsCompilationEnd = true)]
[AnalyzerRule(
    AnalyzerId = "DeadCode",
    Id = "JCC7003",
    Title = "死代码: 枚举 '{0}' 未被任何代码引用",
    // style-allow: pragma — 事件/资源装配层生命周期由宿主统一释放（既有 JCC9305/JCC9313 契约）
    Description = "枚举 '{0}' 在当前编译中未被引用。请先分析是否为分析器盲区，若是则修复分析器屏蔽规则；确认非误报后再考虑移除或使用 #pragma warning disable JCC7003 抑制。",  // style-allow: pragma — 事件/资源装配层生命周期由宿主统一释放（既有 JCC9305/JCC9313 契约）
    Category = "DeadCodeAudit",
    Severity = DiagnosticSeverity.Info,
    IsEnabledByDefault = true,
    HelpLinkUri = "未被引用的 internal 枚举可能是遗留代码或分析器盲区. 优先修复分析器屏蔽规则而非抑制警告. 含 [Flags] 特性的枚举自动排除.",
    IsCompilationEnd = true)]
public sealed class DeadCodeRule : IAnalyzerRule {
    private static readonly IReadOnlyDictionary<string, DiagnosticDescriptor> Map = RuleDescriptorFactory.CreateAll<DeadCodeRule>();
    public IReadOnlyList<DiagnosticDescriptor> Descriptors { get; } = Map.Values.ToList();

    // style-allow: pragma — 符号级可达性必须在编译结束拿到完整符号图，单个 CompilationEndAction 即全部工作
#pragma warning disable RS1013
    public void Register(CompilationStartAnalysisContext context, ProjectContext projectContext) {
        context.RegisterCompilationEndAction(AnalyzeCompilation);
    }
#pragma warning restore RS1013

    private void AnalyzeCompilation(CompilationAnalysisContext context) {
        if (context.CancellationToken.IsCancellationRequested) return;
        var graph = new DeadCodeCompilationGraph(context.Compilation, context.CancellationToken);
        graph.Build();
        ReportUnreachableMethods(context, graph);
        ReportUnreachableTypes(context, graph);
        ReportUnreachableEnums(context, graph);
    }

    private void ReportUnreachableMethods(CompilationAnalysisContext context, DeadCodeCompilationGraph graph) {
        foreach (var candidate in graph.MethodCandidates) {
            if (context.CancellationToken.IsCancellationRequested) return;
            if (graph.IsReachable(candidate.Symbol)) continue;
            var name = candidate.Symbol.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat);
            context.ReportDiagnostic(Diagnostic.Create(Map["JCC7001"], candidate.Syntax.Identifier.GetLocation(), name));
        }
    }

    private void ReportUnreachableTypes(CompilationAnalysisContext context, DeadCodeCompilationGraph graph) {
        foreach (var candidate in graph.TypeCandidates) {
            if (context.CancellationToken.IsCancellationRequested) return;
            if (graph.IsReachable(candidate.Symbol)) continue;
            var name = candidate.Symbol.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat);
            context.ReportDiagnostic(Diagnostic.Create(Map["JCC7002"], candidate.Syntax.Identifier.GetLocation(), name));
        }
    }

    private void ReportUnreachableEnums(CompilationAnalysisContext context, DeadCodeCompilationGraph graph) {
        foreach (var candidate in graph.EnumCandidates) {
            if (context.CancellationToken.IsCancellationRequested) return;
            if (graph.IsReachable(candidate.Symbol)) continue;
            var name = candidate.Symbol.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat);
            context.ReportDiagnostic(Diagnostic.Create(Map["JCC7003"], candidate.Syntax.Identifier.GetLocation(), name));
        }
    }
}