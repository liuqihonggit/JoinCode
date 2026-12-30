namespace Core.Tests.Agents.Coordinator;

/// <summary>
/// 会议回合提示词与回复解析零件单测（DSG061）— 只守核心规则（ADR 0194）：
/// 三选项协议可被解析 / 沉默是一等公民 / 不守格式不丢内容 / 水位与预算真的进了提示词。
/// </summary>
public sealed class MeetingTurnPromptTests {
    [Fact]
    public void Parse_SpeakWithPrefix_ExtractsBody() {
        var draft = SpeechReplyParser.Parse("SPEAK: 我同意先补真实链路。");

        draft.Choice.Should().Be(SpeechChoice.Speak);
        draft.Content.Should().Be("我同意先补真实链路。");
    }

    [Fact]
    public void Parse_SpeakPrefixOnOwnLine_KeepsFollowingLines() {
        var draft = SpeechReplyParser.Parse("SPEAK:\n第一行观点\n第二行观点");

        draft.Choice.Should().Be(SpeechChoice.Speak);
        draft.Content.Should().Be("第一行观点\n第二行观点");
    }

    [Fact]
    public void Parse_Pass_IsSilent() {
        var draft = SpeechReplyParser.Parse("PASS");

        draft.Choice.Should().Be(SpeechChoice.StaySilent);
        draft.Content.Should().BeNull();
    }

    [Fact]
    public void Parse_PassWithMarkdownDecoration_StillSilent() {
        var draft = SpeechReplyParser.Parse("**PASS**");

        draft.Choice.Should().Be(SpeechChoice.StaySilent, "模型常把选项加粗，装饰不该影响判定");
    }

    [Fact]
    public void Parse_PassiveWord_IsNotPass() {
        var draft = SpeechReplyParser.Parse("PASSIVE 是一个形容词");

        draft.Choice.Should().Be(SpeechChoice.Speak, "PASS 后面紧跟字母不算命中标记");
    }

    [Fact]
    public void Parse_Yield_KeepsReason() {
        var draft = SpeechReplyParser.Parse("YIELD: 这轮我补不上信息。");

        draft.Choice.Should().Be(SpeechChoice.Yield);
        draft.Content.Should().Be("这轮我补不上信息。");
    }

    [Fact]
    public void Parse_YieldWithoutReason_StillYields() {
        var draft = SpeechReplyParser.Parse("YIELD");

        draft.Choice.Should().Be(SpeechChoice.Yield);
        draft.Content.Should().BeNull();
    }

    [Fact]
    public void Parse_UnformattedText_TreatedAsSpeech() {
        var draft = SpeechReplyParser.Parse("我直接把观点写在正文里，不带任何前缀标记。");

        draft.Choice.Should().Be(SpeechChoice.Speak, "不守格式时丢内容比如实报失败更糟");
        draft.Content.Should().Be("我直接把观点写在正文里，不带任何前缀标记。");
        draft.Note.Should().Contain("未命中约定前缀");
    }

    [Fact]
    public void Parse_EmptyReply_IsSilent() {
        foreach (var input in new[] { null, "", "   \n  " }) {
            var draft = SpeechReplyParser.Parse(input);
            draft.Choice.Should().Be(SpeechChoice.StaySilent);
            draft.Note.Should().Contain("空内容");
        }
    }

    [Fact]
    public void Parse_SpeakPrefixWithoutBody_IsSilent() {
        var draft = SpeechReplyParser.Parse("SPEAK:   ");

        draft.Choice.Should().Be(SpeechChoice.StaySilent);
    }

    [Fact]
    public void Build_ContainsSpeakerRoundWaterlineAndBudget() {
        var prompt = MeetingTurnPrompt.Build(new MeetingTurnPromptInput {
            SpeakerId = AgentId.From("alice"),
            Round = 2,
            Waterline = 3,
            WaterlineThreshold = 3,
            TeamId = TeamId.From("team_1"),
            MeetingName = "架构评审会",
            BriefLines = ["会议预算：总池 200.00 USD，剩余 199.99 USD"],
            RecentMessages = [new MeetingPromptLine { SenderId = AgentId.From("bob"), Content = "我建议先做真实链路" }],
        });

        prompt.Should().Contain("alice");
        prompt.Should().Contain("第 2 轮");
        prompt.Should().Contain("3/3");
        prompt.Should().Contain("架构评审会");
        prompt.Should().Contain("199.99 USD");
        prompt.Should().Contain("bob: 我建议先做真实链路");
        prompt.Should().Contain("SPEAK:");
        prompt.Should().Contain("PASS");
        prompt.Should().Contain("YIELD:");
    }

    [Fact]
    public void Build_WaterlineBelowThreshold_SaysNoNewContent() {
        var prompt = MeetingTurnPrompt.Build(new MeetingTurnPromptInput {
            SpeakerId = AgentId.From("bob"),
            Round = 1,
            Waterline = 0,
            WaterlineThreshold = 3,
        });

        prompt.Should().Contain("本轮还没有新内容");
    }

    [Fact]
    public void Build_TruncatesLongHistoricalMessage() {
        var longText = new string('长', MeetingTurnPrompt.MaxContentChars + 50);
        var prompt = MeetingTurnPrompt.Build(new MeetingTurnPromptInput {
            SpeakerId = AgentId.From("alice"),
            Round = 1,
            Waterline = 1,
            WaterlineThreshold = 3,
            RecentMessages = [new MeetingPromptLine { SenderId = AgentId.From("bob"), Content = longText }],
        });

        prompt.Should().Contain("已截断");
        prompt.Should().NotContain(longText, "超长历史发言必须截断，避免上下文爆炸");
    }
}
