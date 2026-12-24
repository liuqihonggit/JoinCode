namespace Core.Tests.Agents.Coordinator;

/// <summary>
/// 真实请求的用量读取与账本新增计数方法单测（DSG061）— 只守核心规则（ADR 0194）：
/// usage 不许「花了钱记 0」/ 连续错误要能累计与清零 / 掉线记录与预占回滚。
/// </summary>
public sealed class MeetingTurnCostingTests {
    private static ApiMessage AssistantWithUsage(string usageJson, TokenUsage? direct = null) {
        using var document = JsonDocument.Parse(usageJson);
        var metadata = new Dictionary<string, JsonElement> { ["Usage"] = document.RootElement.Clone() };
        return new ApiMessage(MessageRole.Assistant, "SPEAK: 测试", metadata, tokenUsage: direct);
    }

    [Fact]
    public void ReadUsage_ReadsOpenAiStyleMetadata() {
        var usage = MeetingTurnRunner.ReadUsage(
            AssistantWithUsage("{\"prompt_tokens\":165,\"completion_tokens\":15,\"total_tokens\":180}"));

        usage.PromptTokens.Should().Be(165);
        usage.CompletionTokens.Should().Be(15);
    }

    [Fact]
    public void ReadUsage_ReadsAnthropicStyleMetadata() {
        var usage = MeetingTurnRunner.ReadUsage(
            AssistantWithUsage("{\"input_tokens\":900,\"output_tokens\":42}"));

        usage.PromptTokens.Should().Be(900);
        usage.CompletionTokens.Should().Be(42);
    }

    [Fact]
    public void ReadUsage_PrefersDirectTokenUsage() {
        var usage = MeetingTurnRunner.ReadUsage(
            AssistantWithUsage("{\"prompt_tokens\":1,\"completion_tokens\":1}", new TokenUsage(7, 3)));

        usage.PromptTokens.Should().Be(7);
        usage.CompletionTokens.Should().Be(3);
    }

    [Fact]
    public void ReadUsage_WithoutMetadata_ReturnsEmpty() {
        var message = new ApiMessage(MessageRole.Assistant, "hi");

        var usage = MeetingTurnRunner.ReadUsage(message);

        usage.TotalTokens.Should().Be(0);
    }

    [Fact]
    public void EstimateTokens_IsConservativeForChinese() {
        MeetingTurnRunner.EstimateTokens("").Should().Be(0);
        MeetingTurnRunner.EstimateTokens(null).Should().Be(0);
        // 2 字符/token：300 字 → 150 token（对中文偏保守，估值偏高更安全）
        MeetingTurnRunner.EstimateTokens(new string('会', 300)).Should().Be(150);
    }

    [Fact]
    public void RegisterError_AccumulatesAndResetErrors_Clears() {
        var budget = new MeetingBudget();

        budget = BudgetLedger.RegisterError(budget, AgentId.From("alice"));
        budget = BudgetLedger.RegisterError(budget, AgentId.From("alice"));
        budget.ErrorsOf(AgentId.From("alice")).Should().Be(2);

        budget = BudgetLedger.ResetErrors(budget, AgentId.From("alice"));
        budget.ErrorsOf(AgentId.From("alice")).Should().Be(0);
    }

    [Fact]
    public void MarkOffline_ReleasesReservationAndRecordsReason() {
        var budget = BudgetLedger.Reserve(new MeetingBudget(), AgentId.From("alice"), 0.5m);

        var marked = BudgetLedger.MarkOffline(
            budget, AgentId.From("alice"), PresenceStatus.TooManyErrors, "连续 3 次错误", new DateTime(2026, 12, 12, 0, 0, 0, DateTimeKind.Utc));

        marked.ReservedOf(AgentId.From("alice")).Should().Be(0m, "掉线必须回滚在途预占，否则额度永久被占");
        marked.OfflineOf(AgentId.From("alice")).Should().NotBeNull();
        marked.OfflineOf(AgentId.From("alice"))?.Status.Should().Be(PresenceStatus.TooManyErrors);
        marked.SpentUsd.Should().Be(0m, "掉线不记花费");
    }

    [Fact]
    public void MarkOnline_ClearsOfflineAndErrors() {
        var budget = BudgetLedger.MarkOffline(
            BudgetLedger.RegisterError(new MeetingBudget(), AgentId.From("bob")),
            AgentId.From("bob"), PresenceStatus.Manual, "主持人停权", DateTime.UtcNow);

        var online = BudgetLedger.MarkOnline(budget, AgentId.From("bob"));

        online.OfflineOf(AgentId.From("bob")).Should().BeNull();
        online.ErrorsOf(AgentId.From("bob")).Should().Be(0);
    }

    [Fact]
    public void Settle_ReleasesReservationAndChargesActualTokens() {
        var reserved = BudgetLedger.Reserve(new MeetingBudget { TotalUsd = 1m }, AgentId.From("alice"), 0.5m);

        var settled = BudgetLedger.Settle(reserved, AgentId.From("alice"), 1000, 1000, 0.01m, 0.03m);

        settled.ReservedOf(AgentId.From("alice")).Should().Be(0m);
        settled.SpentUsd.Should().Be(0.04m, "1000 输入 + 1000 输出按 0.01/0.03 每 K 计价");
        settled.RemainingUsd.Should().Be(0.96m);
    }
}
