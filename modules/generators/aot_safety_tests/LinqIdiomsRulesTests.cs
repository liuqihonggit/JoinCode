namespace AotSafety.Tests;

/// <summary>
/// JCC6020~6023 LINQ 冗余链与 JCC6031 循环内时钟（ADR 0194 只守关键点）。
/// <para>
/// 断言同时校验「诊断位置」与「替换文本」—— 这类规则对 AI 的价值全在替换文本上，
/// 只验报没报等于没验。
/// </para>
/// </summary>
public class LinqIdiomsRulesTests {
    private static CSharpAnalyzerTest<LinqIdiomsRules, DefaultVerifier> CreateTest(string code) =>
        new() {
            ReferenceAssemblies = ReferenceAssemblies.Net.Net80,
            TestCode = code,
        };

    [Fact]
    public async Task WhereFollowedByAny_ReportsJCC6020WithReplacement() {
        var test = CreateTest("""
            using System.Collections.Generic;
            using System.Linq;
            class TestClass {
                bool Method(List<int> items) {
                    return {|#0:items.Where(x => x > 0).Any()|};
                }
            }
            """);
        test.ExpectedDiagnostics.Add(
            new DiagnosticResult("JCC6020", DiagnosticSeverity.Warning)
                .WithLocation(0)
                .WithArguments("Any", "items.Any(x => x > 0)"));
        await test.RunAsync().ConfigureAwait(true);
    }

    [Fact]
    public async Task WhereFollowedByCount_ReportsJCC6020() {
        var test = CreateTest("""
            using System.Collections.Generic;
            using System.Linq;
            class TestClass {
                int Method(List<int> items) {
                    return {|#0:items.Where(x => x > 0).Count()|};
                }
            }
            """);
        test.ExpectedDiagnostics.Add(
            new DiagnosticResult("JCC6020", DiagnosticSeverity.Warning)
                .WithLocation(0)
                .WithArguments("Count", "items.Count(x => x > 0)"));
        await test.RunAsync().ConfigureAwait(true);
    }

    [Fact]
    public async Task CountGreaterThanZero_ReportsJCC6021() {
        var test = CreateTest("""
            using System.Collections.Generic;
            using System.Linq;
            class TestClass {
                bool Method(List<int> items) {
                    return {|#0:items.Count() > 0|};
                }
            }
            """);
        test.ExpectedDiagnostics.Add(
            new DiagnosticResult("JCC6021", DiagnosticSeverity.Warning)
                .WithLocation(0)
                .WithArguments("items.Count() > 0", "items.Any()"));
        await test.RunAsync().ConfigureAwait(true);
    }

    [Fact]
    public async Task CountEqualsZero_ReportsJCC6021WithNegation() {
        var test = CreateTest("""
            using System.Collections.Generic;
            using System.Linq;
            class TestClass {
                bool Method(List<int> items) {
                    return {|#0:items.Count() == 0|};
                }
            }
            """);
        test.ExpectedDiagnostics.Add(
            new DiagnosticResult("JCC6021", DiagnosticSeverity.Warning)
                .WithLocation(0)
                .WithArguments("items.Count() == 0", "!items.Any()"));
        await test.RunAsync().ConfigureAwait(true);
    }

    [Fact]
    public async Task IdentitySelect_ReportsJCC6022() {
        var test = CreateTest("""
            using System.Collections.Generic;
            using System.Linq;
            class TestClass {
                IEnumerable<int> Method(List<int> items) {
                    return {|#0:items.Select(x => x)|};
                }
            }
            """);
        test.ExpectedDiagnostics.Add(
            new DiagnosticResult("JCC6022", DiagnosticSeverity.Warning)
                .WithLocation(0)
                .WithArguments("x", "items"));
        await test.RunAsync().ConfigureAwait(true);
    }

    [Fact]
    public async Task ToListOnlyForCount_ReportsJCC6023() {
        var test = CreateTest("""
            using System.Collections.Generic;
            using System.Linq;
            class TestClass {
                int Method(List<int> items) {
                    return {|#0:items.ToList()|}.Count;
                }
            }
            """);
        test.ExpectedDiagnostics.Add(
            new DiagnosticResult("JCC6023", DiagnosticSeverity.Warning)
                .WithLocation(0)
                .WithArguments("items.ToList()", "Count", "items.Count()"));
        await test.RunAsync().ConfigureAwait(true);
    }

    [Fact]
    public async Task AlreadyIdiomaticCode_NoReport() {
        var test = CreateTest("""
            using System.Collections.Generic;
            using System.Linq;
            class TestClass {
                bool A(List<int> items) => items.Any(x => x > 0);
                bool B(List<int> items) => items.Any();
                IEnumerable<int> C(List<int> items) => items.Select(x => x * 2);
                List<int> D(List<int> items) => items.ToList();
            }
            """);
        await test.RunAsync().ConfigureAwait(true);
    }
}
