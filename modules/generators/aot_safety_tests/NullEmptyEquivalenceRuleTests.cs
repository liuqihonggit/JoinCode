namespace AotSafety.Tests;

/// <summary>
/// JCC12014 规则测试（ADR 0236）：只拦带 NullAndEmptyEquivalent 标记的属性上的 null 守卫。
/// 三组：违规拦截 / 未标记放行 / 测试项目放行。
/// </summary>
public sealed class NullEmptyEquivalenceRuleTests {
    private const string Attr = """
        using System;
        [AttributeUsage(AttributeTargets.Property)]
        public sealed class NullAndEmptyEquivalentAttribute : Attribute { }
        """;

    [DiagnosticAnalyzer(LanguageNames.CSharp)]
    private sealed class RuleAnalyzer : DiagnosticAnalyzer {
        public static ProjectContext Context { get; set; } = new() { ProjectType = ProjectType.Library };

        private static readonly IAnalyzerRule Rule =
            RuleRegistry.Get("GuardClause", "JCC12014")
            ?? throw new InvalidOperationException("JCC12014 未在 GuardClause 分析器下注册");

        public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
            ImmutableArray.CreateRange(Rule.Descriptors);

        public override void Initialize(AnalysisContext context) {
            context.EnableConcurrentExecution();
            context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
            context.RegisterCompilationStartAction(c => Rule.Register(c, Context));
        }
    }

    private static CSharpAnalyzerTest<RuleAnalyzer, DefaultVerifier> CreateTest(string source) => new() {
        ReferenceAssemblies = ReferenceAssemblies.Net.Net80,
        TestCode = source,
    };

    private static string Src(string body) => Attr + "\n" + """
        public sealed class M {
            [NullAndEmptyEquivalent] public string? Marked { get; init; }
            public string? Plain { get; init; }
            public void Check(M m) {
        """ + "\n" + body + "\n    }\n}";

    [Fact]
    public async Task MarkedProperty_IsNull_Reports() {
        RuleAnalyzer.Context = new() { ProjectType = ProjectType.Library };
        var test = CreateTest(Src("if ({|#0:m.Marked|} is null) { }"));
        test.ExpectedDiagnostics.Add(new DiagnosticResult("JCC12014", DiagnosticSeverity.Warning).WithLocation(0));
        await test.RunAsync().ConfigureAwait(true);
    }

    [Fact]
    public async Task MarkedProperty_EqualsNull_Reports() {
        RuleAnalyzer.Context = new() { ProjectType = ProjectType.Library };
        var test = CreateTest(Src("if ({|#0:m.Marked|} == null) { }"));
        test.ExpectedDiagnostics.Add(new DiagnosticResult("JCC12014", DiagnosticSeverity.Warning).WithLocation(0));
        await test.RunAsync().ConfigureAwait(true);
    }

    [Fact]
    public async Task MarkedProperty_IsNullOrEmpty_NoDiagnostic() {
        RuleAnalyzer.Context = new() { ProjectType = ProjectType.Library };
        var test = CreateTest(Src("if (string.IsNullOrEmpty(m.Marked)) { }"));
        await test.RunAsync().ConfigureAwait(true);
    }

    [Fact]
    public async Task UnmarkedProperty_IsNull_NoDiagnostic() {
        RuleAnalyzer.Context = new() { ProjectType = ProjectType.Library };
        var test = CreateTest(Src("if (m.Plain is null) { }"));
        await test.RunAsync().ConfigureAwait(true);
    }

    [Fact]
    public async Task TestProject_MarkedPropertyIsNull_NoDiagnostic() {
        // 测试项目用 is null 做精确断言，规则不注册（ADR 0236 §3 豁免出口）
        RuleAnalyzer.Context = new() { ProjectType = ProjectType.Test };
        var test = CreateTest(Src("if (m.Marked is null) { }"));
        await test.RunAsync().ConfigureAwait(true);
    }
}
