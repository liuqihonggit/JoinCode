namespace AotSafety.Tests;

/// <summary>ADR 0250 P6 — JCC7001/2/3 符号级可达性规则关键点测试。</summary>
public class DeadCodeRulesTests {
    private static CSharpAnalyzerTest<DeadCodeRules, DefaultVerifier> CreateTest(string code) =>
        new() { ReferenceAssemblies = ReferenceAssemblies.Net.Net80, TestCode = code };

    [Fact]
    public async Task DeadPrivateMethod_ReportsJcc7001() {
        var test = CreateTest("""
            public class C {
                public void Run() { Live(); }
                private void Live() { }
                private void {|#0:Dead|}() { }
            }
            """);
        test.ExpectedDiagnostics.Add(new DiagnosticResult("JCC7001", DiagnosticSeverity.Info)
            .WithLocation(0).WithArguments("void C.Dead()"));
        await test.RunAsync().ConfigureAwait(true);
    }

    [Fact]
    public async Task DeadCycle_ReportsBothMethodsAsDead() {
        var test = CreateTest("""
            public class C {
                private void {|#0:A|}() => B();
                private void {|#1:B|}() => A();
            }
            """);
        test.ExpectedDiagnostics.Add(new DiagnosticResult("JCC7001", DiagnosticSeverity.Info)
            .WithLocation(0).WithArguments("void C.A()"));
        test.ExpectedDiagnostics.Add(new DiagnosticResult("JCC7001", DiagnosticSeverity.Info)
            .WithLocation(1).WithArguments("void C.B()"));
        await test.RunAsync().ConfigureAwait(true);
    }

    [Fact]
    public async Task ReachableChainFromPublicMethod_NoDiagnostic() {
        var test = CreateTest("""
            public class C {
                public void Run() => A();
                private void A() => B();
                private void B() { }
            }
            """);
        await test.RunAsync().ConfigureAwait(true);
    }

    [Fact]
    public async Task InterfaceImplementationAndOverride_ProtectTransitiveHelpers() {
        var test = CreateTest("""
            public interface I { void Run(); }
            public class Base { protected virtual void Go() { } }
            class Impl : Base, I {
                public void Run() => Helper();
                protected override void Go() => Other();
                private void Helper() { }
                private void Other() { }
            }
            """);
        await test.RunAsync().ConfigureAwait(true);
    }

    [Fact]
    public async Task EventSubscriptionAndAttributeRoots_ProtectHandlers() {
        var test = CreateTest("""
            using System;
            public class MarkAttribute : Attribute { }
            public class C {
                public event EventHandler? Changed;
                public void Wire() => Changed += OnChanged;
                private void OnChanged(object? sender, EventArgs e) => Helper();
                private void Helper() { }
                [Mark] private void Attributed() { }
            }
            """);
        await test.RunAsync().ConfigureAwait(true);
    }

    [Fact]
    public async Task DeadInternalTypeWithPublicMembers_ReportsJcc7002() {
        var test = CreateTest("""
            class {|#0:Unused|} { public void M() { } }
            """);
        test.ExpectedDiagnostics.Add(new DiagnosticResult("JCC7002", DiagnosticSeverity.Info)
            .WithLocation(0).WithArguments("Unused"));
        await test.RunAsync().ConfigureAwait(true);
    }

    [Fact]
    public async Task DeadInternalEnum_ReportsJcc7003() {
        var test = CreateTest("""
            enum {|#0:Unused|} { A }
            """);
        test.ExpectedDiagnostics.Add(new DiagnosticResult("JCC7003", DiagnosticSeverity.Info)
            .WithLocation(0).WithArguments("Unused"));
        await test.RunAsync().ConfigureAwait(true);
    }

    [Fact]
    public async Task InternalsVisibleTo_DoesNotSuppressDeadPrivateMethod() {
        var test = CreateTest("""
            using System.Runtime.CompilerServices;
            [assembly: InternalsVisibleTo("Friend")]
            public class C {
                private void {|#0:Dead|}() { }
            }
            """);
        test.ExpectedDiagnostics.Add(new DiagnosticResult("JCC7001", DiagnosticSeverity.Info)
            .WithLocation(0).WithArguments("void C.Dead()"));
        await test.RunAsync().ConfigureAwait(true);
    }
}
