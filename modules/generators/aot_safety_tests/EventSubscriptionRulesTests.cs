namespace AotSafety.Tests;

/// <summary>
/// ADR 0219 事件订阅分析器测试 — JCC9313（禁止 event += / -=）与 JCC9314（订阅凭证不得丢弃）。
/// 覆盖核心语义边界：源码事件 vs 委托字段 vs 外部 BCL 事件；凭证持有 vs 丢弃。
/// </summary>
public class EventSubscriptionRulesTests {

    [Fact]
    public async Task CrossTypeEventSubscription_ReportsJcc9313() {
        var test = new CSharpAnalyzerTest<EventSubscriptionRules, DefaultVerifier> {
            ReferenceAssemblies = ReferenceAssemblies.Net.Net80,
            TestCode = """
                using System;
                class Source { public event EventHandler? Changed; }
                class TestClass {
                    private void Wire(Source source) { source.Changed {|#0:+=|} OnChanged; }
                    private void OnChanged(object? sender, EventArgs e) { }
                }
                """,
            ExpectedDiagnostics = {
                new DiagnosticResult("JCC9313", DiagnosticSeverity.Info)
                    .WithLocation(0)
                    .WithArguments("+=", "Changed"),
            },
        };
        await test.RunAsync().ConfigureAwait(true);
    }

    [Fact]
    public async Task SameTypeEventSubscription_ReportsJcc9313() {
        var test = new CSharpAnalyzerTest<EventSubscriptionRules, DefaultVerifier> {
            ReferenceAssemblies = ReferenceAssemblies.Net.Net80,
            TestCode = """
                using System;
                class Source {
                    public event EventHandler? Changed;
                    private void Wire() { Changed {|#0:+=|} OnChanged; }
                    private void OnChanged(object? sender, EventArgs e) { }
                }
                """,
            ExpectedDiagnostics = {
                new DiagnosticResult("JCC9313", DiagnosticSeverity.Info)
                    .WithLocation(0)
                    .WithArguments("+=", "Changed"),
            },
        };
        await test.RunAsync().ConfigureAwait(true);
    }

    [Fact]
    public async Task EventUnsubscribe_ReportsJcc9313() {
        var test = new CSharpAnalyzerTest<EventSubscriptionRules, DefaultVerifier> {
            ReferenceAssemblies = ReferenceAssemblies.Net.Net80,
            TestCode = """
                using System;
                class Source { public event EventHandler? Changed; }
                class TestClass {
                    private void Unwire(Source source) { source.Changed {|#0:-=|} OnChanged; }
                    private void OnChanged(object? sender, EventArgs e) { }
                }
                """,
            ExpectedDiagnostics = {
                new DiagnosticResult("JCC9313", DiagnosticSeverity.Info)
                    .WithLocation(0)
                    .WithArguments("-=", "Changed"),
            },
        };
        await test.RunAsync().ConfigureAwait(true);
    }

    [Fact]
    public async Task DelegateFieldAdd_NoDiagnostic() {
        var test = new CSharpAnalyzerTest<EventSubscriptionRules, DefaultVerifier> {
            ReferenceAssemblies = ReferenceAssemblies.Net.Net80,
            TestCode = """
                using System;
                class Source {
                    private EventHandler? _changed;
                    public void SetChangedHandler(EventHandler? handler) => _changed = handler;
                    public IDisposable SubscribeChanged(EventHandler handler) {
                        _changed += handler;
                        return new Unsubscriber(() => _changed -= handler);
                    }
                    private void Raise() => _changed?.Invoke(this, EventArgs.Empty);
                }
                class Unsubscriber : IDisposable {
                    private readonly Action _action;
                    public Unsubscriber(Action action) => _action = action;
                    public void Dispose() => _action();
                }
                """,
        };
        await test.RunAsync().ConfigureAwait(true);
    }

    [Fact]
    public async Task NumericAddAssignment_NoDiagnostic() {
        var test = new CSharpAnalyzerTest<EventSubscriptionRules, DefaultVerifier> {
            ReferenceAssemblies = ReferenceAssemblies.Net.Net80,
            TestCode = """
                class Counter {
                    private int _value;
                    public void Add() { _value += 1; }
                }
                """,
        };
        await test.RunAsync().ConfigureAwait(true);
    }

    [Fact]
    public async Task ExternalBclEventSubscription_NoDiagnostic() {
        var test = new CSharpAnalyzerTest<EventSubscriptionRules, DefaultVerifier> {
            ReferenceAssemblies = ReferenceAssemblies.Net.Net80,
            TestCode = """
                using System;
                using System.Diagnostics;
                class Adapter {
                    private void Wire(Process process) { process.OutputDataReceived += OnOutput; }
                    private void OnOutput(object sender, DataReceivedEventArgs e) { }
                }
                """,
        };
        await test.RunAsync().ConfigureAwait(true);
    }

    [Fact]
    public async Task SubscriptionTokenBareCall_ReportsJcc9314() {
        var test = new CSharpAnalyzerTest<EventSubscriptionRules, DefaultVerifier> {
            ReferenceAssemblies = ReferenceAssemblies.Net.Net80,
            TestCode = """
                using System;
                class Publisher {
                    public IDisposable SubscribeChanged(EventHandler handler) => new EmptyDisposable();
                }
                class EmptyDisposable : IDisposable { public void Dispose() { } }
                class TestClass {
                    private void Wire(Publisher publisher) { {|#0:publisher.SubscribeChanged(OnChanged)|}; }
                    private void OnChanged(object? sender, EventArgs e) { }
                }
                """,
            ExpectedDiagnostics = {
                new DiagnosticResult("JCC9314", DiagnosticSeverity.Info)
                    .WithLocation(0)
                    .WithArguments("SubscribeChanged"),
            },
        };
        await test.RunAsync().ConfigureAwait(true);
    }

    [Fact]
    public async Task SubscriptionTokenUsing_NoDiagnostic() {
        var test = new CSharpAnalyzerTest<EventSubscriptionRules, DefaultVerifier> {
            ReferenceAssemblies = ReferenceAssemblies.Net.Net80,
            TestCode = """
                using System;
                class Publisher {
                    public IDisposable SubscribeChanged(EventHandler handler) => new EmptyDisposable();
                }
                class EmptyDisposable : IDisposable { public void Dispose() { } }
                class TestClass {
                    private void Wire(Publisher publisher) {
                        using var token = publisher.SubscribeChanged(OnChanged);
                    }
                    private void OnChanged(object? sender, EventArgs e) { }
                }
                """,
        };
        await test.RunAsync().ConfigureAwait(true);
    }

    [Fact]
    public async Task SubscriptionTokenField_NoDiagnostic() {
        var test = new CSharpAnalyzerTest<EventSubscriptionRules, DefaultVerifier> {
            ReferenceAssemblies = ReferenceAssemblies.Net.Net80,
            TestCode = """
                using System;
                class Publisher {
                    public IDisposable SubscribeChanged(EventHandler handler) => new EmptyDisposable();
                }
                class EmptyDisposable : IDisposable { public void Dispose() { } }
                class TestClass {
                    private IDisposable? _token;
                    private void Wire(Publisher publisher) { _token = publisher.SubscribeChanged(OnChanged); }
                    private void OnChanged(object? sender, EventArgs e) { }
                }
                """,
        };
        await test.RunAsync().ConfigureAwait(true);
    }

    [Fact]
    public async Task SubscriptionTokenDiscard_ReportsJcc9314() {
        var test = new CSharpAnalyzerTest<EventSubscriptionRules, DefaultVerifier> {
            ReferenceAssemblies = ReferenceAssemblies.Net.Net80,
            TestCode = """
                using System;
                class Publisher {
                    public IDisposable SubscribeChanged(EventHandler handler) => new EmptyDisposable();
                }
                class EmptyDisposable : IDisposable { public void Dispose() { } }
                class TestClass {
                    private void Wire(Publisher publisher) { _ = {|#0:publisher.SubscribeChanged(OnChanged)|}; }
                    private void OnChanged(object? sender, EventArgs e) { }
                }
                """,
            ExpectedDiagnostics = {
                new DiagnosticResult("JCC9314", DiagnosticSeverity.Info)
                    .WithLocation(0)
                    .WithArguments("SubscribeChanged"),
            },
        };
        await test.RunAsync().ConfigureAwait(true);
    }

    [Fact]
    public async Task SubscriptionTokenPassedAsArgument_ReportsJcc9314() {
        var test = new CSharpAnalyzerTest<EventSubscriptionRules, DefaultVerifier> {
            ReferenceAssemblies = ReferenceAssemblies.Net.Net80,
            TestCode = """
                using System;
                class Publisher {
                    public IDisposable SubscribeChanged(EventHandler handler) => new EmptyDisposable();
                }
                class EmptyDisposable : IDisposable { public void Dispose() { } }
                class TestClass {
                    private void Wire(Publisher publisher) { Register({|#0:publisher.SubscribeChanged(OnChanged)|}); }
                    private void Register(IDisposable token) { }
                    private void OnChanged(object? sender, EventArgs e) { }
                }
                """,
            ExpectedDiagnostics = {
                new DiagnosticResult("JCC9314", DiagnosticSeverity.Info)
                    .WithLocation(0)
                    .WithArguments("SubscribeChanged"),
            },
        };
        await test.RunAsync().ConfigureAwait(true);
    }

    [Fact]
    public async Task SubscriptionTokenReturned_NoDiagnostic() {
        var test = new CSharpAnalyzerTest<EventSubscriptionRules, DefaultVerifier> {
            ReferenceAssemblies = ReferenceAssemblies.Net.Net80,
            TestCode = """
                using System;
                class Publisher {
                    public IDisposable SubscribeChanged(EventHandler handler) => new EmptyDisposable();
                }
                class EmptyDisposable : IDisposable { public void Dispose() { } }
                class TestClass {
                    private IDisposable Wire(Publisher publisher) {
                        return publisher.SubscribeChanged(OnChanged);
                    }
                    private void OnChanged(object? sender, EventArgs e) { }
                }
                """,
        };
        await test.RunAsync().ConfigureAwait(true);
    }
}