namespace AotSafety.Tests;

/// <summary>
/// JCC9401/9402/9403 所有权流的正/反例（ADR 0205 功能开关 + ADR 0194 只守关键点）。
/// <para>
/// 断言只取需求语义：Rust 会拒绝的所有权错误必须报，合规的所有权写法必须静默。
/// 其中 <see cref="UsingLocalTransferredToField_ReportsJCC9401"/> 对应的正是真机验收
/// 首次漏报的场景（裸字段名左值不是 MemberAccessExpression），属回归价值最高的用例。
/// </para>
/// </summary>
public class OwnershipFlowRulesTests {
    private static CSharpAnalyzerTest<OwnershipFlowRules, DefaultVerifier> CreateTest(string code) =>
        new() {
            ReferenceAssemblies = ReferenceAssemblies.Net.Net80,
            TestCode = code,
        };

    [Fact]
    public async Task UsingLocalTransferredToField_ReportsJCC9401() {
        var test = CreateTest("""
            using System.IO;
            class TestClass {
                private MemoryStream _owner;
                void Method() {
                    using var stream = new MemoryStream();
                    _owner = {|#0:stream|};
                }
            }
            """);
        test.ExpectedDiagnostics.Add(
            new DiagnosticResult("JCC9401", DiagnosticSeverity.Warning)
                .WithLocation(0)
                .WithArguments("stream", "field:_owner"));
        await test.RunAsync().ConfigureAwait(true);
    }

    [Fact]
    public async Task UsingLocalReturnedToCaller_ReportsJCC9401() {
        var test = CreateTest("""
            using System.IO;
            class TestClass {
                MemoryStream Method() {
                    using var stream = new MemoryStream();
                    return {|#0:stream|};
                }
            }
            """);
        test.ExpectedDiagnostics.Add(
            new DiagnosticResult("JCC9401", DiagnosticSeverity.Warning)
                .WithLocation(0)
                .WithArguments("stream", "return"));
        await test.RunAsync().ConfigureAwait(true);
    }

    [Fact]
    public async Task SameInstanceAssignedToTwoFields_ReportsJCC9402() {
        var test = CreateTest("""
            using System.IO;
            class TestClass {
                private MemoryStream _owner;
                private MemoryStream _second;
                void Method() {
                    var stream = new MemoryStream();
                    _owner = stream;
                    _second = {|#0:stream|};
                }
            }
            """);
        test.ExpectedDiagnostics.Add(
            new DiagnosticResult("JCC9402", DiagnosticSeverity.Warning)
                .WithLocation(0)
                .WithArguments("stream", "field:_owner / field:_second"));
        await test.RunAsync().ConfigureAwait(true);
    }

    [Fact]
    public async Task UseAfterOwnershipTransfer_ReportsJCC9403() {
        var test = CreateTest("""
            using System.IO;
            class TestClass {
                private MemoryStream _owner;
                void Method() {
                    var stream = new MemoryStream();
                    _owner = stream;
                    {|#0:stream|}.WriteByte(2);
                }
            }
            """);
        test.ExpectedDiagnostics.Add(
            new DiagnosticResult("JCC9403", DiagnosticSeverity.Warning)
                .WithLocation(0)
                .WithArguments("stream", "field:_owner"));
        await test.RunAsync().ConfigureAwait(true);
    }

    [Fact]
    public async Task UsingLocalOnlyBorrowed_NoReport() {
        var test = CreateTest("""
            using System.IO;
            class TestClass {
                void Method() {
                    using var stream = new MemoryStream();
                    stream.WriteByte(1);
                }
            }
            """);
        await test.RunAsync().ConfigureAwait(true);
    }

    [Fact]
    public async Task SingleOwnerTransfer_NoReport() {
        var test = CreateTest("""
            using System.IO;
            class TestClass {
                private MemoryStream _owner;
                void Method() {
                    var stream = new MemoryStream();
                    _owner = stream;
                }
            }
            """);
        await test.RunAsync().ConfigureAwait(true);
    }

    [Fact]
    public async Task TransferThenRelinquish_NoReport() {
        var test = CreateTest("""
            using System.IO;
            class TestClass {
                private MemoryStream _owner;
                void Method() {
                    var stream = new MemoryStream();
                    _owner = stream;
                    stream = null;
                }
            }
            """);
        await test.RunAsync().ConfigureAwait(true);
    }
}
