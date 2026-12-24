namespace Core.Tests.Agents.Coordinator;

/// <summary>
/// 在场策略与开会提示关键点单测（DSG061 / ADR 0204）— 只守核心规则（ADR 0194）：
/// 额度不足→掉线 / 连续错误阈值 / 准入通过在线 / brief 反映在线离线数与额度。
/// </summary>
public sealed class PresencePolicyTests {
    private static BudgetDecision Allowed(decimal? memberRemaining = null) => new() {
        Allowed = true,
        Shortfall = BudgetShortfall.None,
        MemberRemainingUsd = memberRemaining,
    };

    private static BudgetDecision Denied(BudgetShortfall shortfall) => new() {
        Allowed = false,
        Shortfall = shortfall,
        Reason = $"{shortfall} 额度不足",
    };

    [Fact]
    public void Decide_QuotaDenied_GoesOfflineWithReason() {
        var verdict = PresencePolicy.Decide(Denied(BudgetShortfall.Member), 0);

        verdict.ShouldGoOffline.Should().BeTrue();
        verdict.Status.Should().Be(PresenceStatus.QuotaExhausted);
        verdict.Reason.Should().Contain("额度不足");
    }

    [Fact]
    public void Decide_ConsecutiveErrorsBeyondThreshold_GoesOffline() {
        var verdict = PresencePolicy.Decide(Allowed(), PresencePolicy.DefaultErrorThreshold);

        verdict.ShouldGoOffline.Should().BeTrue();
        verdict.Status.Should().Be(PresenceStatus.TooManyErrors);
        verdict.Reason.Should().Contain("连续");
    }

    [Fact]
    public void Decide_AllowedAndFewErrors_StaysActive() {
        var verdict = PresencePolicy.Decide(Allowed(), PresencePolicy.DefaultErrorThreshold - 1);

        verdict.ShouldGoOffline.Should().BeFalse();
        verdict.Status.Should().Be(PresenceStatus.Active);
    }

    [Fact]
    public void Decide_NonPositiveThreshold_UsesDefault() {
        var verdict = PresencePolicy.Decide(Allowed(), 2, errorThreshold: 0);

        verdict.ShouldGoOffline.Should().BeFalse("阈值 0 应回落到默认 3，2 次错误仍在线");
    }

    [Fact]
    public void Brief_ReflectsActiveOfflineCountsAndQuota() {
        var budget = new MeetingBudget { TotalUsd = 100m, SpentUsd = 10m };
        var members = new List<BriefMember> {
            new() { AgentId = AgentId.From("alice"), Role = "moderator", QuotaUsd = 50m, IsActive = true },
            new() { AgentId = AgentId.From("bob"), IsActive = false, Status = PresenceStatus.QuotaExhausted },
        };

        var brief = MeetingBrief.Build(budget, members);

        brief.ActiveCount.Should().Be(1);
        brief.OfflineCount.Should().Be(1);
        brief.RemainingUsd.Should().Be(90m);
        brief.Lines.Should().Contain(l => l.Contains("总池 100.00") && l.Contains("剩余 90.00"));
        brief.Lines.Should().Contain(l => l.Contains("alice") && l.Contains("在线"));
        brief.Lines.Should().Contain(l => l.Contains("bob") && l.Contains("额度耗尽"));
    }

    [Fact]
    public void Brief_NoQuotaMember_UsesMeetingPoolLabel() {
        var members = new List<BriefMember> { new() { AgentId = AgentId.From("carol"), IsActive = true } };

        var brief = MeetingBrief.Build(new MeetingBudget(), members);

        brief.Lines.Should().Contain(l => l.Contains("未单设（用总池）"));
    }
}
