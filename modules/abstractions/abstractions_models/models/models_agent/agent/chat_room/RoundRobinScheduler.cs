namespace JoinCode.Abstractions.Models.Agent;

/// <summary>
/// 聊天室发言模式 — 决定成员如何获得发言权。
/// <para>FreeChat=事件驱动自由广播（兼容现有行为）；RoundRobin=公平轮盘点名。</para>
/// <para>模式是房间级配置，仅群主/管理员可切换 — DSG060 / ADR 0203。</para>
/// </summary>
public enum SpeakingMode {
    /// <summary>自由聊天：任何成员随时可发言，无调度（默认）。</summary>
    FreeChat = 0,

    /// <summary>轮盘辩论：按公平轮转点名，每次一人获得发言权。</summary>
    RoundRobin = 1,
}

/// <summary>
/// 发言选择 — 被点名者对"是否发言"的结构化回答，模拟真人发言机制。
/// <para>Speak 广播消息；StaySilent 不广播但轮盘前进（乱序来源）；Yield 不广播且立即转下一位。</para>
/// <para>形态对齐 ADR 0164 的「1 推荐 + 2 备选」。</para>
/// </summary>
public enum SpeechChoice {
    /// <summary>发言：把 content 走现有广播管道投递（推荐）。</summary>
    Speak = 1,

    /// <summary>沉默：不广播，仅记录；机会已给，轮盘照常前进。</summary>
    StaySilent = 2,

    /// <summary>让贤：不广播，主动把本轮机会让给下一位；下轮仍轮得到自己。</summary>
    Yield = 3,
}

/// <summary>单个发言选项 — code 供机器选择，label 供提示词/UI 展示。</summary>
public sealed record SpeechOption {
    /// <summary>选择编码，供机器判定与工具参数传递。</summary>
    public required SpeechChoice Choice { get; init; }
    /// <summary>展示文案，供提示词与 UI 渲染。</summary>
    public required string Label { get; init; }
    /// <summary>是否为推荐项（对齐 round_gate 的「1 推荐」形态）。</summary>
    public bool Recommended { get; init; }

    public static readonly SpeechOption Speak = new() { Choice = SpeechChoice.Speak, Label = "发言", Recommended = true };
    public static readonly SpeechOption StaySilent = new() { Choice = SpeechChoice.StaySilent, Label = "不发言（沉默）" };
    public static readonly SpeechOption Yield = new() { Choice = SpeechChoice.Yield, Label = "让贤（转下一位）" };

    /// <summary>标准三选项集（发言推荐 + 沉默 + 让贤）。</summary>
    public static readonly IReadOnlyList<SpeechOption> DefaultOptions = [Speak, StaySilent, Yield];
}

/// <summary>
/// 轮盘状态 — 挂进 ChatRoomState，随房间持久化。
/// <para>公平不变量：单轮内每个活跃成员恰好进入 Spoken 一次；覆盖全部后 Round++、Cursor 回绕、Spoken 清空。</para>
/// <para>沉默/让贤也计入 Spoken（机会已给，只是没说话）——这是"乱序发言"的机制来源。</para>
/// </summary>
public sealed record RoundRobinState {
    /// <summary>下一发言者在有序活跃成员表中的下标。</summary>
    public int Cursor { get; init; }

    /// <summary>当前轮次，从 1 起。</summary>
    public int Round { get; init; } = 1;

    /// <summary>本轮已获得发言机会（含沉默/让贤）的成员集合。</summary>
    public ImmutableHashSet<string> Spoken { get; init; } = ImmutableHashSet<string>.Empty;

    /// <summary>本轮累计新消息数（压力水位）。</summary>
    public int Waterline { get; init; }
}

/// <summary>
/// 一轮调度的输出 — 被点名者 + 上下文 + 水位线 + 选项。
/// <para>由 <see cref="RoundRobinScheduler"/> 纯函数产出，交工具层投影为提示词/结构化结果。</para>
/// </summary>
public sealed record RoundTurn {
    /// <summary>被点名者 AgentId；成员为空时返回 null。</summary>
    public string? SpeakerId { get; init; }

    /// <summary>当前轮次。</summary>
    public int Round { get; init; }

    /// <summary>当前水位线（本轮累计新消息数）。</summary>
    public int Waterline { get; init; }

    /// <summary>水位线阈值。</summary>
    public int WaterlineThreshold { get; init; }

    /// <summary>水位是否达标（有实质内容待回应）。</summary>
    public bool NeedsSpeak { get; init; }

    /// <summary>最近上下文消息（时间升序）。</summary>
    public IReadOnlyList<TeamMessage> Context { get; init; } = Array.Empty<TeamMessage>();

    /// <summary>给被点名者的结构化选项。</summary>
    public IReadOnlyList<SpeechOption> Options { get; init; } = SpeechOption.DefaultOptions;

    /// <summary>本轮是否已遍历全部成员（推进后触发换轮）。</summary>
    public bool RoundCompleted { get; init; }
}

/// <summary>
/// 一次推进的结果 — 新轮盘状态 + 本轮输出。
/// <para>用具名 record 而非元组，满足公开签名契约约束（JCC10011）。</para>
/// </summary>
public sealed record AdvanceResult {
    /// <summary>推进后的新轮盘状态。</summary>
    public required RoundRobinState State { get; init; }
    /// <summary>本轮调度输出（被点名者/上下文/水位/选项）。</summary>
    public required RoundTurn Turn { get; init; }
}

/// <summary>
/// 公平轮盘调度器 — 纯静态逻辑，零 IO、零外部依赖，可确定性单测（ADR 0203 决策1）。
/// <para>算法：对有序活跃成员表，从 Cursor 起取下一未获得机会者并标记；全部标记后换轮（Round++、回绕、清空）。</para>
/// <para>水位线只决定 NeedsSpeak（是否值得发言），不决定"是否轮到"——两者正交，水位不破坏公平（ADR 0203 决策3）。</para>
/// </summary>
public static class RoundRobinScheduler {
    /// <summary>默认水位线阈值。</summary>
    public static readonly int DefaultWaterlineThreshold = FeatureFlagCatalog.GetInt("RoundRobinScheduler.DefaultWaterlineThreshold"); // yaml默认 3

    /// <summary>
    /// 推进一轮：从有序活跃成员表中选出下一个尚未获得机会的成员。
    /// <para>公平保证：单轮内每个成员恰好被选一次；成员表为空返回 SpeakerId=null。</para>
    /// </summary>
    /// <param name="state">当前轮盘状态（不可变）。</param>
    /// <param name="orderedActiveMembers">有序活跃成员表（调用方按加入顺序/稳定序生成）。</param>
    /// <param name="context">最近上下文消息。</param>
    /// <param name="waterlineThreshold">水位线阈值，非正数时取默认值。</param>
    /// <returns>新轮盘状态与本轮输出。</returns>
    public static AdvanceResult Advance(
        RoundRobinState state,
        IReadOnlyList<string> orderedActiveMembers,
        IReadOnlyList<TeamMessage> context,
        int? waterlineThreshold = null) {
        var threshold = waterlineThreshold is > 0 ? waterlineThreshold.Value : DefaultWaterlineThreshold;

        if (orderedActiveMembers.Count == 0) {
            return new AdvanceResult {
                State = state,
                Turn = new RoundTurn {
                    Round = state.Round,
                    Waterline = state.Waterline,
                    WaterlineThreshold = threshold,
                    NeedsSpeak = state.Waterline >= threshold,
                    Context = context,
                },
            };
        }

        // 从 Cursor 起环形扫描，跳过本轮已获机会者（含沉默/让贤），保证公平。
        var count = orderedActiveMembers.Count;
        var cursor = NormalizeCursor(state.Cursor, count);
        var selected = state.Spoken;
        int? pickedIndex = null;
        for (var offset = 0; offset < count; offset++) {
            var index = (cursor + offset) % count;
            if (selected.Contains(orderedActiveMembers[index])) continue;
            pickedIndex = index;
            break;
        }

        // 全员已获机会（理论上 Advance 前会换轮，这里兜底）：开启新一轮并从头取第一位。
        if (pickedIndex is null) {
            var nextRound = state.Round + 1;
            var fresh = state with { Cursor = 0, Round = nextRound, Spoken = ImmutableHashSet<string>.Empty };
            return Advance(fresh, orderedActiveMembers, context, waterlineThreshold);
        }


        var speaker = orderedActiveMembers[pickedIndex.Value];
        var newSpoken = selected.Add(speaker);
        var completed = newSpoken.Count >= count;

        // 换轮：本轮遍历完成 → Round++、清空、cursor 归零；否则 cursor 指向下一位。
        var nextState = completed
            ? state with { Cursor = 0, Round = state.Round + 1, Spoken = ImmutableHashSet<string>.Empty }
            : state with { Cursor = (pickedIndex.Value + 1) % count, Spoken = newSpoken };

        var turn = new RoundTurn {
            SpeakerId = speaker,
            Round = state.Round,
            Waterline = state.Waterline,
            WaterlineThreshold = threshold,
            NeedsSpeak = state.Waterline >= threshold,
            Context = context,
            RoundCompleted = completed,
        };
        return new AdvanceResult { State = nextState, Turn = turn };
    }

    /// <summary>
    /// 记录发言选择并更新水位：Speak 广播后清零水位；沉默/让贤累加水位（压力上升）。
    /// <para>轮转推进已由 <see cref="Advance"/> 的 cursor 前进 + Spoken 标记完成；沉默/让贤在轮转上等价——</para>
    /// <para>机会已给、顺延下一位、下轮仍轮得到自己。让贤的"立即转下一位"由驱动层再调 Advance 承载。</para>
    /// </summary>
    public static RoundRobinState ApplyChoice(
        RoundRobinState state,
        IReadOnlyList<string> orderedActiveMembers,
        string speakerId,
        SpeechChoice choice) {
        return choice switch {
            SpeechChoice.Speak => state with { Waterline = 0 },
            SpeechChoice.StaySilent => state with { Waterline = state.Waterline + 1 },
            SpeechChoice.Yield => state with { Waterline = state.Waterline + 1 },
            _ => state,
        };
    }

    /// <summary>新消息到达时累加水位。</summary>
    public static RoundRobinState OnMessage(RoundRobinState state) => state with { Waterline = state.Waterline + 1 };

    private static int NormalizeCursor(int cursor, int count) {
        if (count <= 0) return 0;
        var value = cursor % count;
        return value < 0 ? value + count : value;
    }
}
