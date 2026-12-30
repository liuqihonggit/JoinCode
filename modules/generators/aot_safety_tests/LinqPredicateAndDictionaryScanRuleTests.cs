namespace AotSafety.Tests;

public class LinqPredicateLinearSearchRuleTests {
    [Fact]
    public async Task PredicateLookup_InForEach_ReportsJCC6011() {
        var test = new CSharpAnalyzerTest<PerformanceRules, DefaultVerifier> {
            ReferenceAssemblies = ReferenceAssemblies.Net.Net80,
            TestCode = """
                using System.Collections.Generic;
                using System.Linq;
                class TestClass
                {
                    void Find(List<int> items, int[] ids)
                    {
                        foreach (var id in ids)
                        {
                            var hit = items.FirstOrDefault(x => x == id);
                        }
                    }
                }
                """,
        };

        test.ExpectedDiagnostics.Add(
            new DiagnosticResult("JCC6011", DiagnosticSeverity.Info).WithLocation(9, 23));

        await test.RunAsync().ConfigureAwait(true);
    }

    [Fact]
    public async Task PredicateLookup_OnStaticReadOnlyList_ReportsJCC6011() {
        var test = new CSharpAnalyzerTest<PerformanceRules, DefaultVerifier> {
            ReferenceAssemblies = ReferenceAssemblies.Net.Net80,
            TestCode = """
                using System.Collections.Generic;
                using System.Linq;
                class TestClass
                {
                    static readonly List<int> Items = new();
                    int Find(int id) => Items.FirstOrDefault(x => x == id);
                }
                """,
        };

        test.ExpectedDiagnostics.Add(
            new DiagnosticResult("JCC6011", DiagnosticSeverity.Info).WithLocation(6, 25));

        await test.RunAsync().ConfigureAwait(true);
    }

    [Fact]
    public async Task PredicateLookup_SameReceiverThreeTimes_ReportsJCC6011OnceAtFirst() {
        var test = new CSharpAnalyzerTest<PerformanceRules, DefaultVerifier> {
            ReferenceAssemblies = ReferenceAssemblies.Net.Net80,
            TestCode = """
                using System.Collections.Generic;
                using System.Linq;
                class TestClass
                {
                    int Count(List<int> items, int a, int b, int c)
                    {
                        var x = items.FirstOrDefault(v => v == a);
                        var y = items.FirstOrDefault(v => v == b);
                        var z = items.FirstOrDefault(v => v == c);
                        return x + y + z;
                    }
                }
                """,
        };

        test.ExpectedDiagnostics.Add(
            new DiagnosticResult("JCC6011", DiagnosticSeverity.Info).WithLocation(7, 17));

        await test.RunAsync().ConfigureAwait(true);
    }

    [Fact]
    public async Task PredicateLookup_SingleUseOnParameter_NoDiagnostic() {
        var test = new CSharpAnalyzerTest<PerformanceRules, DefaultVerifier> {
            ReferenceAssemblies = ReferenceAssemblies.Net.Net80,
            TestCode = """
                using System.Collections.Generic;
                using System.Linq;
                class TestClass
                {
                    int Find(List<int> items, int id)
                    {
                        var first = items.FirstOrDefault(x => x == id);
                        var text = "abc".FirstOrDefault(c => c == 'a');
                        return first + text;
                    }
                }
                """,
        };

        await test.RunAsync().ConfigureAwait(true);
    }
}

public class DictionaryValuesLinearScanRuleTests {
    [Fact]
    public async Task ValuesFirstOrDefault_ReportsJCC6012() {
        var test = new CSharpAnalyzerTest<PerformanceRules, DefaultVerifier> {
            ReferenceAssemblies = ReferenceAssemblies.Net.Net80,
            TestCode = """
                using System.Collections.Generic;
                using System.Linq;
                class TestClass
                {
                    int Find(Dictionary<string, int> map, int value)
                    {
                        return map.Values.FirstOrDefault(v => v == value);
                    }
                }
                """,
        };

        test.ExpectedDiagnostics.Add(
            new DiagnosticResult("JCC6012", DiagnosticSeverity.Info).WithLocation(7, 16));

        await test.RunAsync().ConfigureAwait(true);
    }

    [Fact]
    public async Task KeysSingleOrDefault_ReportsJCC6012() {
        var test = new CSharpAnalyzerTest<PerformanceRules, DefaultVerifier> {
            ReferenceAssemblies = ReferenceAssemblies.Net.Net80,
            TestCode = """
                using System.Collections.Generic;
                using System.Linq;
                class TestClass
                {
                    string Find(Dictionary<string, int> map)
                    {
                        return map.Keys.SingleOrDefault(k => k.StartsWith("a"));
                    }
                }
                """,
        };

        test.ExpectedDiagnostics.Add(
            new DiagnosticResult("JCC6012", DiagnosticSeverity.Info).WithLocation(7, 16));

        await test.RunAsync().ConfigureAwait(true);
    }

    [Fact]
    public async Task TryGetValueAndWhere_NoDiagnostic() {
        var test = new CSharpAnalyzerTest<PerformanceRules, DefaultVerifier> {
            ReferenceAssemblies = ReferenceAssemblies.Net.Net80,
            TestCode = """
                using System.Collections.Generic;
                using System.Linq;
                class TestClass
                {
                    int Find(Dictionary<string, int> map, string key, int value)
                    {
                        if (map.TryGetValue(key, out var hit)) return hit;
                        var all = map.Values.Where(x => x == value);
                        return all.Count();
                    }
                }
                """,
        };

        await test.RunAsync().ConfigureAwait(true);
    }
}
