namespace AotSafety.Tests;

/// <summary>
/// JCC6801/6802/6803 与功能开关的正/反例（ADR 0205）。
/// 断言只取需求语义：经典错误出现必须报，安全写法必须静默，开关必须精确生效。
/// </summary>
public class ClassicPitfallsRulesTests {
    private static CSharpAnalyzerTest<ClassicPitfallsRules, DefaultVerifier> CreateTest(string code) =>
        new() {
            ReferenceAssemblies = ReferenceAssemblies.Net.Net80,
            TestCode = code,
        };

    [Fact]
    public async Task ForLoopVariableCapturedByLambda_ReportsJCC6801() {
        var test = CreateTest("""
            using System;
            using System.Threading.Tasks;
            class TestClass {
                void Method() {
                    for (var i = 0; i < 3; i++) {
                        _ = Task.Run(() => Console.WriteLine({|#0:i|}));
                    }
                }
            }
            """);
        test.ExpectedDiagnostics.Add(new DiagnosticResult("JCC6801", DiagnosticSeverity.Warning).WithLocation(0).WithArguments("i"));
        await test.RunAsync().ConfigureAwait(true);
    }

    [Fact]
    public async Task ForLoopWithCapturedLocalCopy_NoReport() {
        var test = CreateTest("""
            using System;
            using System.Threading.Tasks;
            class TestClass {
                void Method() {
                    for (var i = 0; i < 3; i++) {
                        var captured = i;
                        _ = Task.Run(() => Console.WriteLine(captured));
                    }
                }
            }
            """);
        await test.RunAsync().ConfigureAwait(true);
    }

    [Fact]
    public async Task ForEachLoopWithLambda_NoReport() {
        var test = CreateTest("""
            using System;
            using System.Threading.Tasks;
            class TestClass {
                void Method(int[] values) {
                    foreach (var value in values) {
                        _ = Task.Run(() => Console.WriteLine(value));
                    }
                }
            }
            """);
        await test.RunAsync().ConfigureAwait(true);
    }

    [Fact]
    public async Task RandomCreatedInLoop_ReportsJCC6802() {
        var test = CreateTest("""
            using System;
            class TestClass {
                void Method() {
                    for (var i = 0; i < 3; i++) {
                        var random = {|#0:new Random()|};
                        _ = random.Next();
                    }
                }
            }
            """);
        test.ExpectedDiagnostics.Add(new DiagnosticResult("JCC6802", DiagnosticSeverity.Warning).WithLocation(0));
        await test.RunAsync().ConfigureAwait(true);
    }

    [Fact]
    public async Task RandomCreatedOutsideLoop_NoReport() {
        var test = CreateTest("""
            using System;
            class TestClass {
                void Method() {
                    var random = new Random();
                    for (var i = 0; i < 3; i++) {
                        _ = random.Next();
                    }
                }
            }
            """);
        await test.RunAsync().ConfigureAwait(true);
    }

    [Fact]
    public async Task MutateEnumeratedCollectionInForEach_ReportsJCC6803() {
        var test = CreateTest("""
            using System.Collections.Generic;
            class TestClass {
                void Method(List<int> items) {
                    foreach (var item in items) {
                        {|#0:items.Remove(item)|};
                    }
                }
            }
            """);
        test.ExpectedDiagnostics.Add(new DiagnosticResult("JCC6803", DiagnosticSeverity.Warning).WithLocation(0).WithArguments("Remove", "items"));
        await test.RunAsync().ConfigureAwait(true);
    }

    [Fact]
    public async Task MutateDifferentCollectionInForEach_NoReport() {
        var test = CreateTest("""
            using System.Collections.Generic;
            class TestClass {
                void Method(List<int> items, List<int> other) {
                    foreach (var item in items) {
                        other.Remove(item);
                    }
                }
            }
            """);
        await test.RunAsync().ConfigureAwait(true);
    }

    [Fact]
    public void FeatureSwitch_UnsetOrWildcard_EnablesAll() {
        Assert.True(AnalyzerFeatureSwitch.Parse(null).IsEnabled("ClassicPitfalls"));
        Assert.True(AnalyzerFeatureSwitch.Parse("").IsEnabled("Performance"));
        Assert.True(AnalyzerFeatureSwitch.Parse("*").IsEnabled("AsyncSafety"));
    }

    [Fact]
    public void FeatureSwitch_Whitelist_EnablesOnlyListed() {
        var switches = AnalyzerFeatureSwitch.Parse("Performance; ClassicPitfalls");
        Assert.True(switches.IsEnabled("Performance"));
        Assert.True(switches.IsEnabled("ClassicPitfalls"));
        Assert.False(switches.IsEnabled("AsyncSafety"));
        Assert.True(switches.IsEnabled("performance"));
    }

    [Fact]
    public void FeatureSwitch_Exclusion_DisablesOnlyListed() {
        var switches = AnalyzerFeatureSwitch.Parse("-ClassicPitfalls");
        Assert.False(switches.IsEnabled("ClassicPitfalls"));
        Assert.True(switches.IsEnabled("Performance"));
    }

    [Fact]
    public void FeatureSwitch_WhitelistWithExclusion_AppliesBoth() {
        var switches = AnalyzerFeatureSwitch.Parse("Performance; AsyncSafety; -AsyncSafety");
        Assert.True(switches.IsEnabled("Performance"));
        Assert.False(switches.IsEnabled("AsyncSafety"));
        Assert.False(switches.IsEnabled("ClassicPitfalls"));
    }
}
