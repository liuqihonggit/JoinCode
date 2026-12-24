using System.Collections.Generic;
using System.Text.Json;
using JccAuditCli;

namespace JccAuditCli.Tests;

/// <summary>P5 基线解析与新增判定关键点测试。</summary>
public sealed class DeadCodeBaselineTests {
    [Fact]
    public void ParseText_IgnoresCommentsAndBlankLines() {
        var symbols = DeadCodeBaseline.Parse("# comment\n\nM:A.Run\n M:B.Run \nM:A.Run\n", out var error);
        error.Should().BeNull();
        symbols.Should().BeEquivalentTo(["M:A.Run", "M:B.Run"]);
    }

    [Fact]
    public void ParseReportJson_KeepsOnlyDeadSymbols() {
        var report = new DeadCodeReport {
            Findings = [
                new DeadCodeFinding { Symbol = "M:A.Dead", Verdict = DeadCodeVerdicts.Dead },
                new DeadCodeFinding { Symbol = "M:A.TestOnly", Verdict = DeadCodeVerdicts.TestOnly },
                new DeadCodeFinding { Symbol = "M:A.Uncertain", Verdict = DeadCodeVerdicts.Uncertain },
            ],
        };
        var json = JsonSerializer.Serialize(report, DeadCodeJsonContext.Default.DeadCodeReport);
        var symbols = DeadCodeBaseline.Parse(json, out var error);
        error.Should().BeNull();
        symbols.Should().BeEquivalentTo(["M:A.Dead"]);
    }

    [Fact]
    public void Evaluate_ReportsNewAndResolved() {
        var report = new DeadCodeReport {
            Findings = [
                new DeadCodeFinding { Symbol = "M:A.Old", Verdict = DeadCodeVerdicts.Dead },
                new DeadCodeFinding { Symbol = "M:A.New", Verdict = DeadCodeVerdicts.Dead },
                new DeadCodeFinding { Symbol = "M:A.Uncertain", Verdict = DeadCodeVerdicts.Uncertain },
            ],
        };
        var baseline = new HashSet<string>(["M:A.Old", "M:A.Resolved"], System.StringComparer.Ordinal);
        var evaluation = DeadCodeBaseline.Evaluate(report, baseline);
        evaluation.BaselineCount.Should().Be(2);
        evaluation.NewDead.Should().Equal("M:A.New");
        evaluation.Resolved.Should().Equal("M:A.Resolved");
    }
}