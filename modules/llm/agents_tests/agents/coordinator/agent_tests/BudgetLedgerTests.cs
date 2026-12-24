namespace Core.Tests.Agents.Coordinator;

/// <summary>
/// 会议额度账本关键点单测（DSG061 / ADR 0204）— 只守核心规则（ADR 0194）：
/// 默认总池 200 / 双层扣减顺序 / 超限分层判定 / 成员无额度只用会议池 / 预占冲正 / 成员级隔离。
/// </summary>
public sealed class BudgetLedgerTests {
    private const decimal PromptPer1K = 0.01m;
    private const decimal CompletionPer1K = 0.03m;

    [Fact]
    public void DefaultBudget_Is200Usd() {
        var budget = new MeetingBudget();

        budget.TotalUsd.Should().Be(200m);
        budget.RemainingUsd.Should().Be(200m);
        budget.SpentUsd.Should().Be(0m);
    }

    [Fact]
    public void EstimateCost_UsesPromptAndCompletionRates() {
        var cost = BudgetLedger.EstimateCostUsd(2000, 1000, PromptPer1K, CompletionPer1K);

        cost.Should().Be(0.05m, "2000 输入×0.01/1K + 1000 输出×0.03/1K = 0.05 USD");
    }

    [Fact]
    public void Check_MemberQuotaInsufficient_ShortfallIsMember() {
        var budget = new MeetingBudget();

        var decision = BudgetLedger.Check(budget, AgentId.From("alice"), 10m, 20m);

        decision.Allowed.Should().BeFalse();
        decision.Shortfall.Should().Be(BudgetShortfall.Member, "成员额度仅 10，先于会议总池判定");
        decision.MemberRemainingUsd.Should().Be(10m);
        decision.Reason.Should().Contain("alice");
    }

    [Fact]
    public void Check_MeetingPoolInsufficient_ShortfallIsMeeting() {
        var budget = new MeetingBudget { TotalUsd = 30m };

        var decision = BudgetLedger.Check(budget, AgentId.From("bob"), null, 40m);

        decision.Allowed.Should().BeFalse();
        decision.Shortfall.Should().Be(BudgetShortfall.Meeting, "成员无额度时只由会议池判定");
        decision.MeetingRemainingUsd.Should().Be(30m);
    }

    [Fact]
    public void Check_NoMemberQuota_OnlyMeetingPoolApplies() {
        var budget = new MeetingBudget { TotalUsd = 100m };

        var decision = BudgetLedger.Check(budget, AgentId.From("carol"), null, 99m);

        decision.Allowed.Should().BeTrue("无成员额度者只受会议池约束");
        decision.MemberRemainingUsd.Should().BeNull();
        decision.Shortfall.Should().Be(BudgetShortfall.None);
    }

    [Fact]
    public void Check_ReserveThenCheck_ReducedMeetingRemaining() {
        var budget = new MeetingBudget { TotalUsd = 100m };
        var reserved = BudgetLedger.Reserve(budget, AgentId.From("alice"), 30m);

        reserved.ReservedOf(AgentId.From("alice")).Should().Be(30m);
        reserved.RemainingUsd.Should().Be(70m, "预占锁定后会议池剩余下降");
        var decision = BudgetLedger.Check(reserved, AgentId.From("bob"), null, 80m);
        decision.Allowed.Should().BeFalse("预占已占用池容量，后来的成员额度被挤占");
    }

    [Fact]
    public void Settle_ReleasesReservation_AndChargesActualTokens() {
        var budget = new MeetingBudget { TotalUsd = 100m };
        var reserved = BudgetLedger.Reserve(budget, AgentId.From("alice"), 20m);

        var settled = BudgetLedger.Settle(reserved, AgentId.From("alice"), 1000, 500, PromptPer1K, CompletionPer1K);

        settled.ReservedOf(AgentId.From("alice")).Should().Be(0m, "结算必须释放预占");
        settled.SpentOf(AgentId.From("alice")).Should().Be(0.025m, "按实际 token 记账，非预估值");
        settled.SpentUsd.Should().Be(0.025m);
        settled.RemainingUsd.Should().Be(99.975m);
    }

    [Fact]
    public void Settle_MemberSpendIsIsolated() {
        var budget = new MeetingBudget { TotalUsd = 100m };
        var alice = BudgetLedger.Settle(budget, AgentId.From("alice"), 1000, 0, PromptPer1K, CompletionPer1K);
        var both = BudgetLedger.Settle(alice, AgentId.From("bob"), 2000, 0, PromptPer1K, CompletionPer1K);

        both.SpentOf(AgentId.From("alice")).Should().Be(0.01m);
        both.SpentOf(AgentId.From("bob")).Should().Be(0.02m, "成员花费必须隔离，不能串账");
        both.SpentUsd.Should().Be(0.03m, "会议池累计两笔");
    }

    [Fact]
    public void Cancel_ReleasesReservation_NoCharge() {
        var budget = new MeetingBudget { TotalUsd = 100m };
        var reserved = BudgetLedger.Reserve(budget, AgentId.From("alice"), 30m);

        var cancelled = BudgetLedger.Cancel(reserved, AgentId.From("alice"));

        cancelled.RemainingUsd.Should().Be(100m, "掉线取消预占应全额释放");
        cancelled.SpentUsd.Should().Be(0m);
    }

    [Fact]
    public void PersistenceRoundTrip_PreservesBudgetState() {
        var dto = new MeetingBudgetData {
            TotalUsd = 50m,
            SpentUsd = 12.5m,
            Reserved = new Dictionary<string, decimal> { ["alice"] = 3m },
            MemberSpent = new Dictionary<string, decimal> { ["alice"] = 12.5m },
        };

        var restored = dto.ToState();
        var roundTrip = MeetingBudgetData.FromState(restored);

        restored.TotalUsd.Should().Be(50m);
        restored.SpentUsd.Should().Be(12.5m);
        restored.ReservedOf(AgentId.From("alice")).Should().Be(3m);
        restored.SpentOf(AgentId.From("alice")).Should().Be(12.5m);
        roundTrip.Reserved["alice"].Should().Be(3m, "DTO → 状态 → DTO 往返不丢预占");
        roundTrip.MemberSpent["alice"].Should().Be(12.5m, "往返不丢成员花费");
    }

    [Theory]
    [InlineData(0.0021, "0.0021")]
    [InlineData(0.5, "0.50")]
    [InlineData(5, "5.00")]
    [InlineData(0, "0.00")]
    // 第二次真机反馈：5 - 0.0023 = 4.9977 在两位小数下显示 5.00，用户以为没花钱。
    [InlineData(4.9977, "4.9977")]
    [InlineData(4.986, "4.986")]
    [InlineData(150.25, "150.25")]
    [InlineData(200, "200.00")]
    public void FormatUsd_KeepsMicroCostsVisible(decimal value, string expected) {
        // 规则：最多 4 位、至少 2 位小数，去掉无意义尾零 — 小额不被抹平，大额不变成 150.0000。
        MeetingBudget.FormatUsd(value).Should().Be(expected);
    }

    [Fact]
    public void MarkOnline_ClearsOfflineRecordAndErrorCount() {
        var budget = BudgetLedger.MarkOffline(
            BudgetLedger.RegisterError(BudgetLedger.RegisterError(new MeetingBudget(), AgentId.From("alice")), AgentId.From("alice")),
            AgentId.From("alice"), PresenceStatus.TooManyErrors, "连续 2 次错误", DateTime.UtcNow);

        var restored = BudgetLedger.MarkOnline(budget, AgentId.From("alice"));

        restored.OfflineOf(AgentId.From("alice")).Should().BeNull("复会后不应残留离线条目");
        restored.ErrorsOf(AgentId.From("alice")).Should().Be(0, "复会应清零连续错误，否则下一回合立刻又被判掉线");
    }
}
