namespace AotSafety.Tests;

public class NullForgivingOperatorRuleTests {
    [Fact]
    public async Task NullForgivingOnVariable_ReportsJCC11003() {
        var test = new CSharpAnalyzerTest<NullableContainerRules, DefaultVerifier> {
            ReferenceAssemblies = ReferenceAssemblies.Net.Net80,
            TestCode = """
                #nullable enable
                class Foo
                {
                    void Bar(string? x)
                    {
                        string y = x{|JCC11003:!|};
                    }
                }
                """,
        };
        await test.RunAsync().ConfigureAwait(true);
    }

    [Fact]
    public async Task NullForgivingOnNullLiteral_ReportsJCC11003() {
        var test = new CSharpAnalyzerTest<NullableContainerRules, DefaultVerifier> {
            ReferenceAssemblies = ReferenceAssemblies.Net.Net80,
            TestCode = """
                #nullable enable
                class Foo
                {
                    void Bar()
                    {
                        string y = null{|JCC11003:!|};
                    }
                }
                """,
        };
        await test.RunAsync().ConfigureAwait(true);
    }

    [Fact]
    public async Task NoNullForgiving_NoReport() {
        var test = new CSharpAnalyzerTest<NullableContainerRules, DefaultVerifier> {
            ReferenceAssemblies = ReferenceAssemblies.Net.Net80,
            TestCode = """
                #nullable enable
                class Foo
                {
                    void Bar(string x)
                    {
                        string y = x;
                    }
                }
                """,
        };
        await test.RunAsync().ConfigureAwait(true);
    }

    [Fact]
    public async Task PragmaSuppress_NoReport() {
        var test = new CSharpAnalyzerTest<NullableContainerRules, DefaultVerifier> {
            ReferenceAssemblies = ReferenceAssemblies.Net.Net80,
            TestCode = """
                #nullable enable
                class Foo
                {
                    void Bar(string? x)
                    {
                #pragma warning disable JCC11003
                        string y = x!;
                #pragma warning restore JCC11003
                    }
                }
                """,
        };
        await test.RunAsync().ConfigureAwait(true);
    }

    [Fact]
    public async Task NullForgivingAsArgument_NoReport() {
        var test = new CSharpAnalyzerTest<NullableContainerRules, DefaultVerifier> {
            ReferenceAssemblies = ReferenceAssemblies.Net.Net80,
            TestCode = """
                #nullable enable
                class Foo
                {
                    void Bar(string name) { }
                    void Baz()
                    {
                        Bar(null!);
                        Bar(default!);
                    }
                }
                """,
        };
        await test.RunAsync().ConfigureAwait(true);
    }

    [Fact]
    public async Task NullForgivingOnLateInitializedField_NoReport() {
        var test = new CSharpAnalyzerTest<NullableContainerRules, DefaultVerifier> {
            ReferenceAssemblies = ReferenceAssemblies.Net.Net80,
            TestCode = """
                #nullable enable
                class Foo
                {
                    private string _name = null!;
                    public void Set(string value) { _name = value; }
                }
                """,
        };
        await test.RunAsync().ConfigureAwait(true);
    }

    [Fact]
    public async Task NullForgivingAfterAssertNotNull_NoReport() {
        var test = new CSharpAnalyzerTest<NullableContainerRules, DefaultVerifier> {
            ReferenceAssemblies = ReferenceAssemblies.Net.Net80,
            TestCode = """
                #nullable enable
                static class Assert
                {
                    public static void NotNull(object? value) { }
                    public static void True(bool value) { }
                }
                class Foo
                {
                    void Bar(string? x)
                    {
                        Assert.NotNull(x);
                        int y = x!.Length;
                    }
                }
                """,
        };
        await test.RunAsync().ConfigureAwait(true);
    }

    [Fact]
    public async Task NullForgivingAfterOutVarTrueAssert_NoReport() {
        var test = new CSharpAnalyzerTest<NullableContainerRules, DefaultVerifier> {
            ReferenceAssemblies = ReferenceAssemblies.Net.Net80,
            TestCode = """
                #nullable enable
                static class Assert
                {
                    public static void True(bool value) { }
                }
                class Foo
                {
                    void Bar()
                    {
                        Assert.True(int.TryParse("5", out var n));
                        string s = n!.ToString();
                    }
                }
                """,
        };
        await test.RunAsync().ConfigureAwait(true);
    }

    [Fact]
    public async Task NullForgivingWithoutGuard_ReportsJCC11003() {
        var test = new CSharpAnalyzerTest<NullableContainerRules, DefaultVerifier> {
            ReferenceAssemblies = ReferenceAssemblies.Net.Net80,
            TestCode = """
                #nullable enable
                class Box
                {
                    public string? Value { get; set; }
                }
                class Foo
                {
                    void Bar(Box box)
                    {
                        int len = box.Value{|JCC11003:!|}.Length;
                    }
                }
                """,
        };
        await test.RunAsync().ConfigureAwait(true);
    }
}
