namespace Core.Tests.Agents.Coordinator;

/// <summary>
/// 公平轮盘调度器关键点单测 — 只守核心业务规则（ADR 0194）。
/// <para>钉死：公平不变量 / 沉默计入 / 水位正交 / 让贤 / 空成员边界。</para>
/// </summary>
public sealed class RoundRobinSchedulerTests {
    private static readonly string[] s_members = ["alice", "bob", "carol"];

    private static TeamMessage Msg(string id) => new() {
        MessageId = MessageId.From(id),
        TeamId = TeamId.From("team_test"),
        SenderId = AgentId.From("sender"),
        Content = id,
    };

    private static AgentId RequireSpeaker(RoundTurn turn) =>
        turn.SpeakerId ?? throw new InvalidOperationException("本轮应有被点名者");

    [Fact]
    public void Advance_FullRound_EachMemberExactlyOnce() {
        var state = new RoundRobinState();
        var seen = new List<AgentId>();

        for (var i = 0; i < s_members.Length; i++) {
            var result = RoundRobinScheduler.Advance(state, s_members, [Msg($"m{i}")]);
            state = result.State;
            seen.Add(RequireSpeaker(result.Turn));
        }

        seen.Should().BeEquivalentTo(s_members.Select(AgentId.From), "公平轮转：一轮内每个成员恰好被点名一次");
    }

    [Fact]
    public void Advance_AfterFullRound_StartsNewRoundWithFirstMember() {
        var state = new RoundRobinState();
        RoundTurn? last = null;
        for (var i = 0; i < s_members.Length; i++) {
            var result = RoundRobinScheduler.Advance(state, s_members, []);
            state = result.State;
            last = result.Turn;
        }

        if (last is null) throw new InvalidOperationException("应有最后一轮输出");
        last.RoundCompleted.Should().BeTrue("第 3 次点名后本轮遍历完成");
        state.Round.Should().Be(2, "换轮后轮次 +1");
        state.Cursor.Should().Be(0, "换轮后 cursor 回绕");
        state.Spoken.Should().BeEmpty("换轮后本轮集合清空");

        var round2 = RoundRobinScheduler.Advance(state, s_members, []);
        RequireSpeaker(round2.Turn).Value.Should().Be(s_members[0], "新一轮从第一位重新开始，保证公平");
    }

    [Fact]
    public void Advance_StaySilent_CountsAsSpoken() {
        var state = new RoundRobinState();
        var result = RoundRobinScheduler.Advance(state, s_members, []);
        var speaker = RequireSpeaker(result.Turn);
        state = RoundRobinScheduler.ApplyChoice(result.State, s_members, speaker, SpeechChoice.StaySilent);

        state.Spoken.Should().Contain(speaker.Value, "沉默也占用本轮机会，不留到下一轮重复点名");
        state.Waterline.Should().Be(1, "沉默累加水位（压力上升）");
    }

    [Fact]
    public void Advance_Speak_ResetsWaterline() {
        var state = new RoundRobinState { Waterline = 5 };
        var result = RoundRobinScheduler.Advance(state, s_members, []);
        state = RoundRobinScheduler.ApplyChoice(result.State, s_members, RequireSpeaker(result.Turn), SpeechChoice.Speak);

        state.Waterline.Should().Be(0, "发言后水位清零");
    }

    [Fact]
    public void Advance_Yield_KeepsFairnessAndPassesToNext() {
        var state = new RoundRobinState();
        var result = RoundRobinScheduler.Advance(state, s_members, []);
        var yielded = RequireSpeaker(result.Turn);
        state = RoundRobinScheduler.ApplyChoice(result.State, s_members, yielded, SpeechChoice.Yield);

        state.Spoken.Should().Contain(yielded.Value, "让贤仍消耗本轮机会");
        var nextTurn = RoundRobinScheduler.Advance(state, s_members, []).Turn;
        RequireSpeaker(nextTurn).Should().NotBe(yielded, "让贤后立即转下一位，不重复点自己");

        // 整轮仍覆盖全员（公平不被让贤破坏）
        for (var i = 1; i < s_members.Length; i++) {
            state = RoundRobinScheduler.Advance(state, s_members, []).State;
        }
        state.Round.Should().Be(2, "让贤不破坏公平：一轮仍能走完并换轮");
    }

    [Fact]
    public void Advance_WaterlineReached_SetsNeedsSpeak() {
        var state = new RoundRobinState { Waterline = RoundRobinScheduler.DefaultWaterlineThreshold };
        var turn = RoundRobinScheduler.Advance(state, s_members, []).Turn;

        turn.NeedsSpeak.Should().BeTrue("水位达到阈值 → 有实质内容待回应");
        turn.WaterlineThreshold.Should().Be(RoundRobinScheduler.DefaultWaterlineThreshold);
    }

    [Fact]
    public void Advance_BelowWaterline_NeedsSpeakFalse() {
        var state = new RoundRobinState { Waterline = RoundRobinScheduler.DefaultWaterlineThreshold - 1 };
        var turn = RoundRobinScheduler.Advance(state, s_members, []).Turn;

        turn.NeedsSpeak.Should().BeFalse("未达水位 → 不必强行发言");
    }

    [Fact]
    public void Advance_EmptyMembers_ReturnsNullSpeaker() {
        var state = new RoundRobinState();
        var result = RoundRobinScheduler.Advance(state, [], []);

        result.Turn.SpeakerId.Should().BeNull("无活跃成员时无人可点名");
        result.State.Should().Be(state, "空成员不改变状态");
    }

    [Fact]
    public void OnMessage_IncrementsWaterline() {
        var state = new RoundRobinState { Waterline = 2 };
        var next = RoundRobinScheduler.OnMessage(state);
        next.Waterline.Should().Be(3);
        state.Waterline.Should().Be(2, "不可变状态：原状态不变");
    }

    [Fact]
    public void Advance_MembersChanged_StillFair() {
        var state = new RoundRobinState();
        string[] withNewMember = ["alice", "bob", "carol", "dave"];
        var seen = new List<AgentId>();

        for (var i = 0; i < withNewMember.Length; i++) {
            var result = RoundRobinScheduler.Advance(state, withNewMember, []);
            state = result.State;
            seen.Add(RequireSpeaker(result.Turn));
        }

        seen.Should().BeEquivalentTo(withNewMember.Select(AgentId.From), "成员增减后重算有序活跃表，一轮仍覆盖全员且公平");
    }
}
