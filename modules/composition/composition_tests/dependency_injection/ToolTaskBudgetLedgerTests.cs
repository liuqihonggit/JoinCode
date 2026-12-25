namespace Core.Tests.DependencyInjection;

/// <summary>
/// TASK367：预算账本与时间参数护栏 — 负值回退报错、实际耗时落账、按上次超预算校准预算。
/// </summary>
[Collection("tool-task-budget")]
public sealed class ToolTaskBudgetLedgerTests : IDisposable {
    private static readonly TimeSpan MemoryWindow = TimeSpan.FromHours(24);

    public void Dispose() => JoinCode.Abstractions.Configuration.FeatureFlags.TimeParameterGuard.ResetErrors();

    [Fact]
    public void DurationMs_Negative_FallsBackAndRegistersError() {
        var result = JoinCode.Abstractions.Configuration.FeatureFlags.TimeParameterGuard.DurationMs(
            "ToolTaskBudget.ShellMs", -5000, 600000);

        result.Should().Be(TimeSpan.FromMilliseconds(600000), "负时长会把 Task.Delay 变成异常，必须回退安全默认值");
        JoinCode.Abstractions.Configuration.FeatureFlags.TimeParameterGuard.GetErrors()
            .Should().ContainSingle().Which.Should()
            .Contain("ToolTaskBudget.ShellMs").And.Contain("为负值（-5000ms）").And.Contain("回退默认 600000ms");
    }

    [Fact]
    public void DurationMs_OverMax_FallsBackAndRegistersError() {
        var result = JoinCode.Abstractions.Configuration.FeatureFlags.TimeParameterGuard.DurationMs(
            "ToolTaskBudget.AgentMs", long.MaxValue, 1800000);

        result.Should().Be(TimeSpan.FromMilliseconds(1800000), "超大时长会溢出 TimeSpan 或等于撤掉护栏");
        JoinCode.Abstractions.Configuration.FeatureFlags.TimeParameterGuard.GetErrors()
            .Should().ContainSingle().Which.Should()
            .Contain("ToolTaskBudget.AgentMs").And.Contain("超出上限");
    }

    [Fact]
    public void DurationMs_Valid_ReturnsValueWithoutError() {
        var result = JoinCode.Abstractions.Configuration.FeatureFlags.TimeParameterGuard.DurationMs(
            "ToolTaskBudget.ShellMs", 600000, 1);

        result.Should().Be(TimeSpan.FromMilliseconds(600000));
        JoinCode.Abstractions.Configuration.FeatureFlags.TimeParameterGuard.GetErrors().Should().BeEmpty();
    }

    [Theory]
    [InlineData(-5)]
    [InlineData(0)]
    [InlineData(101)]
    public void Percent_OutOfRange_FallsBackAndRegistersError(int raw) {
        var result = JoinCode.Abstractions.Configuration.FeatureFlags.TimeParameterGuard.Percent(
            "ToolTaskBudget.WarnPercent", raw, 80);

        result.Should().Be(80, "0 会让软提示静默失效，负值/超 100 无意义，一律回退默认");
        JoinCode.Abstractions.Configuration.FeatureFlags.TimeParameterGuard.GetErrors()
            .Should().ContainSingle().Which.Should().Contain("ToolTaskBudget.WarnPercent").And.Contain("回退默认 80");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(80)]
    [InlineData(100)]
    public void Percent_InRange_ReturnsValueWithoutError(int raw) {
        var result = JoinCode.Abstractions.Configuration.FeatureFlags.TimeParameterGuard.Percent(
            "ToolTaskBudget.WarnPercent", raw, 80);

        result.Should().Be(raw);
        JoinCode.Abstractions.Configuration.FeatureFlags.TimeParameterGuard.GetErrors().Should().BeEmpty();
    }

    [Fact]
    public void Record_PersistsLineAndReloadRestoresOverrunForCalibration() {
        var fs = new IO.FileSystem.InMemoryFileSystem();
        var path = Path.Combine(Path.GetTempPath(), "jcc-budget-test", "tool-task-ledger.jsonl");
        var ledger = new ToolTaskBudgetLedger(fs, path, MemoryWindow);

        var recorded = ledger.Record(new ToolTaskBudgetRecord {
            Category = ToolTaskBudgetLedger.CategoryShell,
            Handle = "local_bash_a1",
            Subject = "ping -n 12 127.0.0.1",
            ActualMs = 660000,
            BudgetMs = 600000,
            Overrun = true,
            FinishedAtMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
        });

        recorded.Should().BeTrue();
        fs.FileExists(path).Should().BeTrue("实际耗时必须落账到 JSONL");
        fs.ReadAllLines(path).Should().ContainSingle();

        var reloaded = new ToolTaskBudgetLedger(fs, path, MemoryWindow);
        reloaded.TryGetLastOverrun(ToolTaskBudgetLedger.CategoryShell, out var last).Should().BeTrue("重启后仍应据上次超预算校准预算");
        last!.ActualMs.Should().Be(660000);
        reloaded.TryGetRecord(ToolTaskBudgetLedger.CategoryShell, "local_bash_a1", out var restored).Should().BeTrue();
        restored!.Overrun.Should().BeTrue();
    }

    [Fact]
    public void Record_SameHandleTwice_IsIdempotent() {
        var fs = new IO.FileSystem.InMemoryFileSystem();
        var path = Path.Combine(Path.GetTempPath(), "jcc-budget-test", "idempotent.jsonl");
        var ledger = new ToolTaskBudgetLedger(fs, path, MemoryWindow);
        var record = new ToolTaskBudgetRecord {
            Category = ToolTaskBudgetLedger.CategoryToolTask,
            Handle = "tooltask-abc123",
            ActualMs = 12000,
            BudgetMs = 300000,
            Overrun = false,
            FinishedAtMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
        };

        ledger.Record(record).Should().BeTrue();
        ledger.Record(record).Should().BeFalse("同一句柄每轮摘要收集都会再次看到，不能重复落账");
        fs.ReadAllLines(path).Should().ContainSingle();
    }

    [Fact]
    public void TryGetLastOverrun_ExpiredOrNonOverrun_IsIgnored() {
        var ledger = ToolTaskBudgetLedger.InMemory(MemoryWindow);
        var old = DateTimeOffset.UtcNow.AddHours(-25).ToUnixTimeMilliseconds();
        ledger.Record(new ToolTaskBudgetRecord {
            Category = ToolTaskBudgetLedger.CategoryShell,
            Handle = "old-overrun",
            ActualMs = 700000,
            BudgetMs = 600000,
            Overrun = true,
            FinishedAtMs = old,
        });
        ledger.Record(new ToolTaskBudgetRecord {
            Category = ToolTaskBudgetLedger.CategoryShell,
            Handle = "fresh-in-budget",
            ActualMs = 10000,
            BudgetMs = 600000,
            Overrun = false,
            FinishedAtMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
        });

        ledger.TryGetLastOverrun(ToolTaskBudgetLedger.CategoryShell, out _).Should().BeFalse("过期超预算不再校准，未超预算记录不参与校准");
    }
}