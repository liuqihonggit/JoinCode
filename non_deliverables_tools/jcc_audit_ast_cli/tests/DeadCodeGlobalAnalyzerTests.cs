using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using JccAuditCli;

namespace JccAuditCli.Tests;

/// <summary>
/// P3 全局图 / 根清单 / RTA / 三态测试。
/// </summary>
public sealed class DeadCodeGlobalAnalyzerTests {
    private static CSharpCompilation CreateCompilation(
        string assemblyName, string source, IReadOnlyList<MetadataReference>? extraReferences = null) {
        var tree = CSharpSyntaxTree.ParseText(source);
        var references = Basic.Reference.Assemblies.Net80.References.All
            .Cast<PortableExecutableReference>()
            .Cast<MetadataReference>()
            .ToList();
        if (extraReferences is not null) references.AddRange(extraReferences);
        return CSharpCompilation.Create(
            assemblyName,
            [tree],
            references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
    }

    private static MetadataReference EmitToReference(CSharpCompilation compilation) {
        using var stream = new MemoryStream();
        var result = compilation.Emit(stream);
        result.Success.Should().BeTrue();
        return MetadataReference.CreateFromImage(stream.ToArray());
    }

    private static DeadCodeProjectFacts ExtractFacts(
        CSharpCompilation compilation, DeadCodeRootsConfig? roots = null, string projectType = "", string jccApiVisibility = "") {
        var loaded = new LoadedProjectCompilation(
            compilation.AssemblyName ?? "Test", "Test.csproj", compilation, jccApiVisibility, projectType);
        return DeadCodeFactExtractor.Extract(loaded, roots ?? new DeadCodeRootsConfig());
    }

    [Fact]
    public void Extract_DynamicDependencyArgument_RootsReferencedMethod() {
        var source = """
            namespace FixtureApp;

            public static class DynamicHidden {
                public static void Hidden() { }
            }

            public static class DynamicHost {
                [System.Diagnostics.CodeAnalysis.DynamicDependency(nameof(DynamicHidden.Hidden), typeof(DynamicHidden))]
                public static void Touch() { }
            }
            """;
        var compilation = CreateCompilation("FixtureApp", source);
        compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).Should().BeEmpty();
        var facts = ExtractFacts(compilation);
        var rootText = string.Join(" | ", facts.Roots.Select(r => r.MethodId + ":" + r.Kind));
        facts.Roots.Should().Contain(r => r.MethodId == "M:FixtureApp.DynamicHidden.Hidden", rootText);
    }

    [Fact]
    public void Rta_InstantiatedImplementationOnly_ProtectsUsedAndMarksUnusedUncertain() {
        var source = """
            namespace FixtureApp;

            public interface IFoo { void Run(); }
            public sealed class Used : IFoo { public void Run() { } }
            public sealed class Unused : IFoo { public void Run() { } }

            public static class Program {
                public static void Main() {
                    IFoo foo = new Used();
                    foo.Run();
                }
            }
            """;
        var facts = ExtractFacts(CreateCompilation("FixtureApp", source));
        var graph = DeadCodeGlobalAnalyzer.BuildGraph([facts]);
        var reach = DeadCodeGlobalAnalyzer.ComputeReachability(graph);
        var report = DeadCodeGlobalAnalyzer.BuildReport(graph, reach, "test", 1, new DeadCodeTimings());
        var used = report.Findings.FirstOrDefault(f => f.Symbol == "M:FixtureApp.Used.Run");
        var unused = report.Findings.FirstOrDefault(f => f.Symbol == "M:FixtureApp.Unused.Run");
        used.Should().BeNull("new Used() 提供实例化点，IFoo.Run 调用应经 RTA 到达 Used.Run");
        var unusedValue = unused ?? throw new InvalidOperationException("Unused.Run 应进入候选报告");
        unusedValue.Verdict.Should().Be(DeadCodeVerdicts.Uncertain);
    }

    [Fact]
    public void ContractProject_ExplicitInterfaceImplementation_ProtectsImplementationAndCallee() {
        var source = """
            namespace FixtureApp;

            public interface IDict {
                void Add(object key);
            }

            public sealed class Dict : IDict {
                void IDict.Add(object key) { Helper(); }
                private static void Helper() { }
            }
            """;
        var compilation = CreateCompilation("FixtureApp", source);
        compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).Should().BeEmpty();
        var facts = ExtractFacts(compilation, jccApiVisibility: "public");
        facts.Roots.Should().Contain(r => r.Kind == "contract" && r.MethodId.Contains("Add(", StringComparison.Ordinal));
        var graph = DeadCodeGlobalAnalyzer.BuildGraph([facts]);
        var reach = DeadCodeGlobalAnalyzer.ComputeReachability(graph);
        var report = DeadCodeGlobalAnalyzer.BuildReport(graph, reach, "test", 1, new DeadCodeTimings());
        report.Findings.Should().NotContain(f => f.DisplayName.Contains("Helper", StringComparison.Ordinal));
        report.Findings.Should().NotContain(f => f.DisplayName.Contains("IDict.Add", StringComparison.Ordinal));
    }

    [Fact]
    public void GenericStaticAbstractInterface_InstantiatedButUninvokedImpl_IsUncertain() {
        var source = """
            namespace FixtureApp;

            internal interface IGroup<TSelf> where TSelf : struct, IGroup<TSelf> {
                static abstract TSelf Create(byte b);
                void Match(byte b);
            }

            internal struct GroupImpl : IGroup<GroupImpl> {
                public static GroupImpl Create(byte b) => new GroupImpl();
                public void Match(byte b) { }
            }

            public static class Program {
                public static void Main() { _ = new GroupImpl(); }
            }
            """;
        var compilation = CreateCompilation("FixtureApp", source);
        compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).Should().BeEmpty();
        var facts = ExtractFacts(compilation);
        var graph = DeadCodeGlobalAnalyzer.BuildGraph([facts]);
        var reach = DeadCodeGlobalAnalyzer.ComputeReachability(graph);
        var report = DeadCodeGlobalAnalyzer.BuildReport(graph, reach, "test", 1, new DeadCodeTimings());
        var create = report.Findings.FirstOrDefault(f => f.DisplayName.Contains("GroupImpl.Create", StringComparison.Ordinal));
        var match = report.Findings.FirstOrDefault(f => f.DisplayName.Contains("GroupImpl.Match", StringComparison.Ordinal));
        var createValue = create ?? throw new InvalidOperationException("GroupImpl.Create 应进入候选报告");
        var matchValue = match ?? throw new InvalidOperationException("GroupImpl.Match 应进入候选报告");
        createValue.Verdict.Should().Be(DeadCodeVerdicts.Uncertain);
        matchValue.Verdict.Should().Be(DeadCodeVerdicts.Uncertain);
    }

    [Fact]
    public void LambdaInvocation_RecordsEdgeAndProtectsCallee() {
        var source = """
            namespace FixtureApp;

            using System.Collections.Concurrent;
            using System.Linq;

            internal sealed class Session {
                public int ToStatus() => 1;
            }

            public sealed class Executor {
                private readonly ConcurrentDictionary<string, Session> _sessions = new();
                public System.Collections.Generic.IReadOnlyList<int> GetAll() => _sessions.Values.Select(s => s.ToStatus()).ToList();
            }
            """;
        var compilation = CreateCompilation("FixtureApp", source);
        compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).Should().BeEmpty();
        var roots = new DeadCodeRootsConfig();
        roots.ContractTypes.Add("FixtureApp.Executor");
        var facts = ExtractFacts(compilation, roots);
        var graph = DeadCodeGlobalAnalyzer.BuildGraph([facts]);
        var reach = DeadCodeGlobalAnalyzer.ComputeReachability(graph);
        var report = DeadCodeGlobalAnalyzer.BuildReport(graph, reach, "test", 1, new DeadCodeTimings());
        report.Findings.Should().NotContain(f => f.DisplayName.Contains("Session.ToStatus", StringComparison.Ordinal));
    }

    [Fact]
    public void CrossProject_TestProjectCall_ClassifiesMethodAsTestOnly() {
        var appSource = """
            namespace FixtureApp;
            public static class TestOnlyHost {
                public static void Entry() { Helper(); }
                private static void Helper() { }
            }
            """;
        var testsSource = """
            namespace FixtureTests;
            public static class CallTests {
                public static void Smoke() { FixtureApp.TestOnlyHost.Entry(); }
            }
            """;
        var appCompilation = CreateCompilation("FixtureApp", appSource);
        var appReference = EmitToReference(appCompilation);
        var testsCompilation = CreateCompilation("FixtureTests", testsSource, [appReference]);
        var roots = new DeadCodeRootsConfig();
        roots.TestProjects.Add("FixtureTests");
        var facts = new List<DeadCodeProjectFacts> {
            ExtractFacts(appCompilation, roots),
            ExtractFacts(testsCompilation, roots, "test"),
        };
        var graph = DeadCodeGlobalAnalyzer.BuildGraph(facts);
        var reach = DeadCodeGlobalAnalyzer.ComputeReachability(graph);
        var report = DeadCodeGlobalAnalyzer.BuildReport(graph, reach, "test", 2, new DeadCodeTimings());
        var entry = report.Findings.FirstOrDefault(f => f.Symbol == "M:FixtureApp.TestOnlyHost.Entry");
        var helper = report.Findings.FirstOrDefault(f => f.Symbol == "M:FixtureApp.TestOnlyHost.Helper");
        var entryValue = entry ?? throw new InvalidOperationException("TestOnlyHost.Entry 应进入候选报告");
        var helperValue = helper ?? throw new InvalidOperationException("TestOnlyHost.Helper 应进入候选报告");
        entryValue.Verdict.Should().Be(DeadCodeVerdicts.TestOnly);
        var path = entryValue.Path ?? throw new InvalidOperationException("test-only 发现应携带到测试根的路径");
        path[0].Should().Contain("FixtureTests");
        helperValue.Verdict.Should().Be(DeadCodeVerdicts.TestOnly);
    }

    [Fact]
    public void ModuleInitializer_Method_IsRootAndProtectsCallee() {
        var source = """
            using System.Runtime.CompilerServices;

            namespace FixtureApp;

            internal static class Boot {
                [ModuleInitializer]
                internal static void Init() => Helper();
                private static void Helper() { }
            }
            """;
        var compilation = CreateCompilation("FixtureApp", source);
        compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).Should().BeEmpty();
        var facts = ExtractFacts(compilation);
        var graph = DeadCodeGlobalAnalyzer.BuildGraph([facts]);
        var reach = DeadCodeGlobalAnalyzer.ComputeReachability(graph);
        var report = DeadCodeGlobalAnalyzer.BuildReport(graph, reach, "test", 1, new DeadCodeTimings());
        report.Findings.Should().NotContain(f => f.DisplayName.Contains("Boot.Init", StringComparison.Ordinal));
        report.Findings.Should().NotContain(f => f.DisplayName.Contains("Boot.Helper", StringComparison.Ordinal));
    }

    [Fact]
    public void UncertainDispatchTarget_PropagatesUncertaintyToCallee() {
        var source = """
            namespace FixtureApp;

            public interface IHandler { void Run(); }

            internal sealed class Impl : IHandler {
                public void Run() => Helper();
                private static void Helper() { }
            }

            public static class Program {
                public static void Main() { }
            }
            """;
        var compilation = CreateCompilation("FixtureApp", source);
        compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).Should().BeEmpty();
        var facts = ExtractFacts(compilation);
        var graph = DeadCodeGlobalAnalyzer.BuildGraph([facts]);
        var reach = DeadCodeGlobalAnalyzer.ComputeReachability(graph);
        var report = DeadCodeGlobalAnalyzer.BuildReport(graph, reach, "test", 1, new DeadCodeTimings());
        var run = report.Findings.FirstOrDefault(f => f.DisplayName.Contains("Impl.Run", StringComparison.Ordinal));
        var helper = report.Findings.FirstOrDefault(f => f.DisplayName.Contains("Impl.Helper", StringComparison.Ordinal));
        var runValue = run ?? throw new InvalidOperationException("Impl.Run 应进入候选报告");
        var helperValue = helper ?? throw new InvalidOperationException("Impl.Helper 应进入候选报告");
        runValue.Verdict.Should().Be(DeadCodeVerdicts.Uncertain);
        helperValue.Verdict.Should().Be(DeadCodeVerdicts.Uncertain);
    }
}