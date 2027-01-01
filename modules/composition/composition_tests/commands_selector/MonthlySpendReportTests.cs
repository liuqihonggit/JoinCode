namespace Composition.Tests.Commands;

/// <summary>
/// 月度花费显示与阈值告警测试 — 覆盖开关族三态门控、70% / 85% 阈值边界、超额与无月限额降级。
/// </summary>
[Collection("command-output")]
public sealed class MonthlySpendReportTests : IDisposable {
    private readonly List<(string Slot, string? Saved)> _saved = [];
    private bool _disposed;

    private void SetEnv(string slot, string? value) {
        _saved.Add((slot, Environment.GetEnvironmentVariable(slot)));
        Environment.SetEnvironmentVariable(slot, value);
    }

    public void Dispose() {
        if (_disposed) return;
        _disposed = true;
        for (var i = _saved.Count - 1; i >= 0; i--) {
            Environment.SetEnvironmentVariable(_saved[i].Slot, _saved[i].Saved);
        }
    }

    [Fact]
    public void AllOff_GatesReadoutAndWarnings() {
        SetEnv("JCC_MONTHLY_SPEND", "0");
        SetEnv("JCC_MONTHLY_SPEND_ALERTS", "0");

        Environment.GetEnvironmentVariable("JCC_MONTHLY_SPEND").Should().Be("0");
        MonthlySpendReport.BuildReadoutLine(75m, 100m).Should().BeNull();
        MonthlySpendReport.BuildWarning(75m, 100m).Should().BeNull();
        MonthlySpendReport.BuildWarning(120m, 100m).Should().BeNull();
    }

    [Fact]
    public void MasterOn_AlertsOff_ShowsReadoutOnly() {
        SetEnv("JCC_MONTHLY_SPEND", "1");
        SetEnv("JCC_MONTHLY_SPEND_ALERTS", "0");

        var line = MonthlySpendReport.BuildReadoutLine(75m, 100m);
        line.Should().Be("月度花费:   $75.00 / $100.00 USD（已用 75.0%）");
        MonthlySpendReport.BuildWarning(75m, 100m).Should().BeNull();
        MonthlySpendReport.BuildWarning(88m, 100m).Should().BeNull();
    }

    [Fact]
    public void AllOn_ThresholdsAtSeventyAndEightyFive() {
        SetEnv("JCC_MONTHLY_SPEND", "1");
        SetEnv("JCC_MONTHLY_SPEND_ALERTS", "1");

        MonthlySpendReport.BuildWarning(69.9m, 100m).Should().BeNull();
        MonthlySpendReport.BuildWarning(70m, 100m).Should().Be("本月已使用 70.0%（$70.00 / $100.00），已达 70% 告警线");
        MonthlySpendReport.BuildWarning(84.9m, 100m).Should().Contain("70% 告警线");
        MonthlySpendReport.BuildWarning(85m, 100m).Should().Be("本月已使用 85.0%（$85.00 / $100.00），已达 85% 告警线");
        MonthlySpendReport.BuildWarning(100m, 100m).Should().Be("本月已使用 100.0%（$100.00 / $100.00），已超月度限额");
    }

    [Fact]
    public void Readout_ZeroOrNegativeCeiling_ShowsAmountOnly() {
        SetEnv("JCC_MONTHLY_SPEND", "1");
        SetEnv("JCC_MONTHLY_SPEND_ALERTS", "0");

        MonthlySpendReport.BuildReadoutLine(12.5m, 0m).Should().Be("月度花费:   $12.50 USD");
        MonthlySpendReport.BuildReadoutLine(0.1234m, -1m).Should().Be("月度花费:   $0.1234 USD");
        MonthlySpendReport.BuildWarning(12.5m, 0m).Should().BeNull();
        MonthlySpendReport.BuildWarning(0m, 100m).Should().BeNull();
    }
}
