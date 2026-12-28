namespace Core.Tests.Query.Gate;

/// <summary>
/// TASK382 / ADR 0261 审核发现账本测试 — 按类归并、存量分流、nit 不阻塞、Fixed 重报、Settled 不重开。
/// </summary>
public sealed class ReviewFindingLedgerTests {
    [Fact]
    public void ParseDefectEntries_SplitsClassesAndSeverities_WithDefaultAndDedup() {
        var entries = ReviewFindingLedger.ParseDefectEntries("boundary:blocker, doc-typo:nit, boundary:major", FindingSeverity.Major);

        entries.Should().HaveCount(2);
        entries.Single(e => e.ClassName == "boundary").Severity.Should().Be(FindingSeverity.Blocker);
        entries.Single(e => e.ClassName == "doc-typo").Severity.Should().Be(FindingSeverity.Nit);
    }

    [Fact]
    public void ParseDefectEntries_EmptyOrInvalidSeverity_UsesDefaultSeverity() {
        var entries = ReviewFindingLedger.ParseDefectEntries("logic-err", FindingSeverity.Major);

        entries.Should().ContainSingle();
        entries[0].Severity.Should().Be(FindingSeverity.Major);
        ReviewFindingLedger.ParseDefectEntries("  ", FindingSeverity.Blocker).Should().BeEmpty();
    }

    [Fact]
    public void RecordFail_PreExisting_IsSettledAndNeverBlocks() {
        var ledger = new ReviewFindingLedger();
        var entries = ReviewFindingLedger.ParseDefectEntries("legacy-auth:blocker", FindingSeverity.Major);

        var result = ledger.RecordFail(entries, FindingOrigin.PreExisting, "old code", round: 1);

        result.HasIntroducedBlocking.Should().BeFalse();
        ledger.PreExistingCount.Should().Be(1);
        ledger.HasOpenBlocking.Should().BeFalse();
        ledger.GetOpenBlockingClasses().Should().BeEmpty();
        // 存量类后续再报同样不算本轮引入
        var again = ledger.RecordFail(entries, FindingOrigin.Introduced, "seen again", round: 2);
        again.HasIntroducedBlocking.Should().BeFalse();
        ledger.HasOpenBlocking.Should().BeFalse();
    }

    [Fact]
    public void RecordFail_Nit_DoesNotBlockButIsCounted() {
        var ledger = new ReviewFindingLedger();
        var entries = ReviewFindingLedger.ParseDefectEntries("naming:nit", FindingSeverity.Major);

        var result = ledger.RecordFail(entries, FindingOrigin.Introduced, "style", round: 1);

        result.HasIntroducedBlocking.Should().BeFalse();
        ledger.NitCount.Should().Be(1);
        ledger.HasOpenBlocking.Should().BeFalse();
    }

    [Fact]
    public void RecordFail_ReopensFixedClass_AndCountsRepeat() {
        var ledger = new ReviewFindingLedger();
        var entries = ReviewFindingLedger.ParseDefectEntries("boundary:blocker", FindingSeverity.Major);
        ledger.RecordFail(entries, FindingOrigin.Introduced, "r1", round: 1);
        ledger.MarkPassed(1);
        ledger.HasOpenBlocking.Should().BeFalse();

        var result = ledger.RecordFail(entries, FindingOrigin.Introduced, "r2", round: 2);

        result.ReopenedClasses.Should().Contain("boundary");
        result.HasIntroducedBlocking.Should().BeTrue();
        ledger.FindingRepeats.Should().Be(1);
        ledger.HasOpenBlocking.Should().BeTrue();
    }

    [Fact]
    public void RecordFail_SettledClass_IsNotReopened() {
        var ledger = new ReviewFindingLedger();
        var entries = ReviewFindingLedger.ParseDefectEntries("race:major", FindingSeverity.Major);
        ledger.RecordFail(entries, FindingOrigin.Introduced, "r1", round: 1);
        ledger.SettleOpen(1);

        var result = ledger.RecordFail(entries, FindingOrigin.Introduced, "user declined", round: 2);

        result.HasIntroducedBlocking.Should().BeFalse();
        ledger.HasOpenBlocking.Should().BeFalse();
        ledger.FindingRepeats.Should().Be(0);
    }

    [Fact]
    public void RecordRework_IncrementsPerClassReworkCount_AndSummaryListsStates() {
        var ledger = new ReviewFindingLedger();
        ledger.RecordFail(ReviewFindingLedger.ParseDefectEntries("boundary:blocker", FindingSeverity.Major), FindingOrigin.Introduced, "r1", round: 1);
        ledger.RecordRework(["boundary"], round: 1);

        ledger.Findings.Single().ReworkCount.Should().Be(1);
        var summary = ledger.BuildSummary();
        summary.Should().Contain("boundary:blocker");
        summary.Should().Contain("记录 1 类");
    }
}