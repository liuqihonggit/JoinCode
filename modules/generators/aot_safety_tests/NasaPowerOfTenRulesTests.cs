namespace AotSafety.Tests;

/// <summary>
/// JCC9501 / JCC9504 — NASA Power of 10 规则 1（禁 goto 与递归）与规则 4（函数体 ≤60 行）。
/// 适配判定见 ADR 0218；正/反例只守关键点：违例必报、合法惯用写法（goto case/default、非递归调用、恰好 60 行）不报。
/// </summary>
public sealed class NasaPowerOfTenRulesTests {
    private static CSharpAnalyzerTest<NasaPowerOfTenRules, DefaultVerifier> CreateTest(string code) =>
        new() {
            ReferenceAssemblies = ReferenceAssemblies.Net.Net80,
            TestCode = code,
        };

    [Fact]
    public async Task GotoLabel_ReportsJCC9501() {
        var test = CreateTest("""
            class C {
                void M() {
                    {|#0:goto|} End;
                    End:
                    return;
                }
            }
            """);
        test.ExpectedDiagnostics.Add(
            new DiagnosticResult("JCC9501", DiagnosticSeverity.Warning).WithLocation(0).WithArguments("goto 语句"));
        await test.RunAsync().ConfigureAwait(true);
    }

    [Fact]
    public async Task GotoCaseAndDefault_NoReport() {
        var test = CreateTest("""
            class C {
                void M(int x) {
                    switch (x) {
                        case 0: goto case 1;
                        case 1: goto default;
                        default: break;
                    }
                }
            }
            """);
        await test.RunAsync().ConfigureAwait(true);
    }

    [Fact]
    public async Task DirectRecursion_ReportsJCC9501() {
        var test = CreateTest("""
            class C {
                int Fact(int n) {
                    return n <= 1 ? 1 : n * {|#0:Fact(n - 1)|};
                }
            }
            """);
        test.ExpectedDiagnostics.Add(
            new DiagnosticResult("JCC9501", DiagnosticSeverity.Warning).WithLocation(0).WithArguments("方法 'Fact' 的直接递归调用"));
        await test.RunAsync().ConfigureAwait(true);
    }

    [Fact]
    public async Task CallingAnotherMethod_NoReport() {
        var test = CreateTest("""
            class C {
                void A() { B(); }
                void B() { }
            }
            """);
        await test.RunAsync().ConfigureAwait(true);
    }

    [Fact]
    public async Task FunctionBodyOver60Lines_ReportsJCC9504() {
        var test = CreateTest(BuildMethodSource("{|#0:Long|}", contentLineCount: 59));
        test.ExpectedDiagnostics.Add(
            new DiagnosticResult("JCC9504", DiagnosticSeverity.Warning).WithLocation(0).WithArguments("Long", 61));
        await test.RunAsync().ConfigureAwait(true);
    }

    [Fact]
    public async Task FunctionBodyExactly60Lines_NoReport() {
        var test = CreateTest(BuildMethodSource("Long", contentLineCount: 58));
        await test.RunAsync().ConfigureAwait(true);
    }

    /// <summary>生成方法体内容恰好 <paramref name="contentLineCount"/> 行的方法；花括号起止共再加 2 行。</summary>
    private static string BuildMethodSource(string identifierMarkup, int contentLineCount) {
        var content = string.Join("\n", Enumerable.Repeat("            _ = 1;", contentLineCount));
        return "class C\n{\n    void " + identifierMarkup + "()\n    {\n" + content + "\n    }\n}\n";
    }
}
