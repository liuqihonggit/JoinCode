namespace AotSafety.Tests;

/// <summary>
/// JCC6031 循环内读取当前时钟。
/// 注意：该规则属于 Performance 组，测试会同时启用该组其他规则，
/// 因此用例代码刻意保持极简（仅 for + Console.WriteLine），避免触发 6001/6008 等噪音。
/// </summary>
public class ClockInLoopRuleTests {
    private static CSharpAnalyzerTest<PerformanceRules, DefaultVerifier> CreateTest(string code) =>
        new() {
            ReferenceAssemblies = ReferenceAssemblies.Net.Net80,
            TestCode = code,
        };

    [Fact]
    public async Task DateTimeNowInsideLoop_ReportsJCC6031() {
        var test = CreateTest("""
            using System;
            class TestClass {
                void Method() {
                    for (var i = 0; i < 3; i++) {
                        Console.WriteLine({|#0:DateTime.Now|});
                    }
                }
            }
            """);
        test.ExpectedDiagnostics.Add(
            new DiagnosticResult("JCC6031", DiagnosticSeverity.Warning)
                .WithLocation(0)
                .WithArguments("DateTime.Now"));
        await test.RunAsync().ConfigureAwait(true);
    }

    [Fact]
    public async Task ClockSnapshotOutsideLoop_NoReport() {
        var test = CreateTest("""
            using System;
            class TestClass {
                void Method() {
                    var now = DateTime.UtcNow;
                    for (var i = 0; i < 3; i++) {
                        Console.WriteLine(now);
                    }
                }
            }
            """);
        await test.RunAsync().ConfigureAwait(true);
    }
}
