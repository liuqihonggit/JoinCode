using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using JccAuditCli;

namespace JccAuditCli.Tests;

/// <summary>
/// P2 单编译符号级死代码分析器测试。
/// </summary>
public sealed class DeadCodeSingleCompilationAnalyzerTests {
    private const string FixtureSource = """
        using System;

        namespace FixtureApp;

        public interface IUnused { void Run(); }
        public sealed class UnusedImpl : IUnused { public void Run() { } }

        public interface IExplicit { void Do(); }
        public sealed class ExplicitImpl : IExplicit { void IExplicit.Do() { } }

        public static class PublicApiType {
            public static void OnlyExternalCaller() { }
        }

        public static class DynamicHidden {
            public static void Hidden() { }
        }

        public static class DynamicHost {
            [System.Diagnostics.CodeAnalysis.DynamicDependency(nameof(DynamicHidden.Hidden), typeof(DynamicHidden))]
            public static void Touch() { }
        }

        public static class GenericTarget {
            public static void Consume<T>(T value) { }
        }

        public static class GenericCaller<T> {
            public static void Use(T value) { GenericTarget.Consume(value); }
        }

        public sealed class EventSource {
            public event EventHandler? Changed;
            public void Raise() { Changed?.Invoke(this, EventArgs.Empty); }
        }

        public static class Program {
            private static readonly int Seed = ComputeSeed();

            public static void Main() {
                IExplicit explicitImpl = new ExplicitImpl();
                explicitImpl.Do();
                GenericCaller<int>.Use(42);
                var source = new EventSource();
                source.Changed += OnChanged;
                source.Raise();
                PublicApiType.OnlyExternalCaller();
                DynamicHost.Touch();
                UseSeed();
            }

            private static int ComputeSeed() => 1;
            private static int UseSeed() => Seed;
            private static void OnChanged(object? sender, EventArgs e) { }
            private static void DeadPrivate() { }
            private static void DeadCycleA() { DeadCycleB(); }
            private static void DeadCycleB() { DeadCycleA(); }
        }
        """;

    private static Compilation CreateCompilation() {
        var tree = CSharpSyntaxTree.ParseText(FixtureSource);
        var references = Basic.Reference.Assemblies.Net80.References.All
            .Cast<PortableExecutableReference>()
            .ToImmutableArray();
        return CSharpCompilation.Create(
            "FixtureApp",
            [tree],
            references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
    }

    [Fact]
    public void Analyze_Fixture_ReportsOnlyUnreachablePrivateMethods() {
        var compilation = CreateCompilation();
        compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).Should().BeEmpty();
        var result = new DeadCodeSingleCompilationAnalyzer(compilation, "FixtureApp").Analyze();
        var names = result.Findings.Select(f => f.DisplayName).ToList();

        names.Should().Contain(n => n.Contains("DeadPrivate"));
        names.Should().Contain(n => n.Contains("DeadCycleA"));
        names.Should().Contain(n => n.Contains("DeadCycleB"));
        names.Should().NotContain(n => n.Contains("OnChanged"), "事件 += 方法组订阅应产生可达边");
        names.Should().NotContain(n => n.Contains("ComputeSeed"), "字段初始化器应是根");
        names.Should().NotContain(n => n.Contains("UseSeed"), "字段读取应使使用它的方法可达");
        names.Should().NotContain(n => n.Contains("ExplicitImpl"));
        names.Should().NotContain(n => n.Contains("UnusedImpl"), "public 接口实现按外部可见性保护");
        names.Should().NotContain(n => n.Contains("OnlyExternalCaller"));
        names.Should().NotContain(n => n.Contains("DynamicHidden"));
        names.Should().NotContain(n => n.Contains("Consume"));
    }
}