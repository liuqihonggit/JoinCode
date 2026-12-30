namespace Abs.Tests.Ids;

/// <summary>
/// 强类型 ID 的 JSON 线上契约 — 必须与历史裸字符串字段兼容（AOT 源码生成上下文）。
/// </summary>
public sealed partial class TypedIdJsonContractTests {
    internal sealed record PaneRef {
        public PaneId PaneId { get; init; }
        public PaneId? OptionalPaneId { get; init; }
    }

    [Fact]
    public void PaneId_Serializes_AsBareString() {
        var dto = new PaneRef { PaneId = PaneId.From("%1") };
        var json = JsonSerializer.Serialize(dto, PaneIdTestJsonContext.Default.PaneRef);
        json.Should().Be("""{"paneId":"%1","optionalPaneId":null}""");
    }

    [Fact]
    public void PaneId_Deserializes_FromBareString() {
        var dto = JsonSerializer.Deserialize("""{"paneId":"%2","optionalPaneId":"iterm2-3"}""", PaneIdTestJsonContext.Default.PaneRef);
        dto.Should().NotBeNull();
        dto.PaneId.Should().Be(PaneId.From("%2"));
        dto.OptionalPaneId.Should().Be(PaneId.From("iterm2-3"));
    }

    [Fact]
    public void PaneId_Null_Deserializes_ToEmpty() {
        var dto = JsonSerializer.Deserialize("""{"paneId":null}""", PaneIdTestJsonContext.Default.PaneRef);
        dto.Should().NotBeNull();
        dto.PaneId.IsEmpty.Should().BeTrue();
        dto.PaneId.Should().Be(PaneId.Empty);
    }

    [Fact]
    public void PaneId_NullAndEmpty_AreEquivalent() {
        PaneId.From(null).Should().Be(PaneId.Empty);
        PaneId.From("").Should().Be(PaneId.Empty);
        PaneId.Parse("%3").Value.Should().Be("%3");
        PaneId.TryParse(null, out _).Should().BeFalse();
        PaneId.TryParse("%4", out var parsed).Should().BeTrue();
        parsed.Value.Should().Be("%4");
    }

    internal sealed record GoalRef {
        public GoalId GoalId { get; init; }
        public GoalId? OptionalGoalId { get; init; }
    }

    [Fact]
    public void GoalId_Serializes_AsBareString() {
        var dto = new GoalRef { GoalId = GoalId.From("goal_0001_20261224") };
        var json = JsonSerializer.Serialize(dto, PaneIdTestJsonContext.Default.GoalRef);
        json.Should().Be("""{"goalId":"goal_0001_20261224","optionalGoalId":null}""");
    }

    [Fact]
    public void GoalId_Deserializes_FromBareString() {
        var dto = JsonSerializer.Deserialize("""{"goalId":"g1","optionalGoalId":"goal_0002_20261224"}""", PaneIdTestJsonContext.Default.GoalRef);
        dto.Should().NotBeNull();
        dto.GoalId.Should().Be(GoalId.From("g1"));
        dto.OptionalGoalId.Should().Be(GoalId.From("goal_0002_20261224"));
    }

    [Fact]
    public void GoalId_Null_Deserializes_ToEmpty() {
        var dto = JsonSerializer.Deserialize("""{"goalId":null}""", PaneIdTestJsonContext.Default.GoalRef);
        dto.Should().NotBeNull();
        dto.GoalId.IsEmpty.Should().BeTrue();
        dto.GoalId.Should().Be(GoalId.Empty);
    }

    [Fact]
    public void GoalId_NullAndEmpty_AreEquivalent() {
        GoalId.From(null).Should().Be(GoalId.Empty);
        GoalId.From("").Should().Be(GoalId.Empty);
        GoalId.Parse("g2").Value.Should().Be("g2");
        GoalId.TryParse(null, out _).Should().BeFalse();
        GoalId.TryParse("g3", out var parsed).Should().BeTrue();
        parsed.Value.Should().Be("g3");
    }

    internal sealed record TeammateRef {
        public TeammateId TeammateId { get; init; }
        public TeammateId? OptionalTeammateId { get; init; }
    }

    [Fact]
    public void TeammateId_Serializes_AsBareString() {
        var dto = new TeammateRef { TeammateId = TeammateId.From("teammate-abc") };
        var json = JsonSerializer.Serialize(dto, PaneIdTestJsonContext.Default.TeammateRef);
        json.Should().Be("""{"teammateId":"teammate-abc","optionalTeammateId":null}""");
    }

    [Fact]
    public void TeammateId_Deserializes_FromBareString() {
        var dto = JsonSerializer.Deserialize("""{"teammateId":"teammate-1","optionalTeammateId":"teammate-2"}""", PaneIdTestJsonContext.Default.TeammateRef);
        dto.Should().NotBeNull();
        dto.TeammateId.Should().Be(TeammateId.From("teammate-1"));
        dto.OptionalTeammateId.Should().Be(TeammateId.From("teammate-2"));
    }

    [Fact]
    public void TeammateId_Null_Deserializes_ToEmpty() {
        var dto = JsonSerializer.Deserialize("""{"teammateId":null}""", PaneIdTestJsonContext.Default.TeammateRef);
        dto.Should().NotBeNull();
        dto.TeammateId.IsEmpty.Should().BeTrue();
        dto.TeammateId.Should().Be(TeammateId.Empty);
    }

    [Fact]
    public void TeammateId_NullAndEmpty_AreEquivalent() {
        TeammateId.From(null).Should().Be(TeammateId.Empty);
        TeammateId.From("").Should().Be(TeammateId.Empty);
        TeammateId.Parse("teammate-x").Value.Should().Be("teammate-x");
        TeammateId.TryParse(null, out _).Should().BeFalse();
        TeammateId.TryParse("teammate-y", out var parsed).Should().BeTrue();
        parsed.Value.Should().Be("teammate-y");
    }

    internal sealed record ForkRef {
        public ForkId ForkId { get; init; }
        public ForkId? OptionalForkId { get; init; }
    }

    [Fact]
    public void ForkId_Serializes_AsBareString() {
        var dto = new ForkRef { ForkId = ForkId.From("fork-abc") };
        var json = JsonSerializer.Serialize(dto, PaneIdTestJsonContext.Default.ForkRef);
        json.Should().Be("""{"forkId":"fork-abc","optionalForkId":null}""");
    }

    [Fact]
    public void ForkId_Deserializes_FromBareString() {
        var dto = JsonSerializer.Deserialize("""{"forkId":"fork-1","optionalForkId":"fork-2"}""", PaneIdTestJsonContext.Default.ForkRef);
        dto.Should().NotBeNull();
        dto.ForkId.Should().Be(ForkId.From("fork-1"));
        dto.OptionalForkId.Should().Be(ForkId.From("fork-2"));
    }

    [Fact]
    public void ForkId_Null_Deserializes_ToEmpty() {
        var dto = JsonSerializer.Deserialize("""{"forkId":null}""", PaneIdTestJsonContext.Default.ForkRef);
        dto.Should().NotBeNull();
        dto.ForkId.IsEmpty.Should().BeTrue();
        dto.ForkId.Should().Be(ForkId.Empty);
    }

    [Fact]
    public void ForkId_NullAndEmpty_AreEquivalent() {
        ForkId.From(null).Should().Be(ForkId.Empty);
        ForkId.From("").Should().Be(ForkId.Empty);
        ForkId.Parse("fork-x").Value.Should().Be("fork-x");
        ForkId.TryParse(null, out _).Should().BeFalse();
        ForkId.TryParse("fork-y", out var parsed).Should().BeTrue();
        parsed.Value.Should().Be("fork-y");
    }

    internal sealed record TeamRef {
        public TeamId TeamId { get; init; }
        public TeamId? OptionalTeamId { get; init; }
    }

    [Fact]
    public void TeamId_Serializes_AsBareString() {
        var dto = new TeamRef { TeamId = TeamId.From("team-abc") };
        var json = JsonSerializer.Serialize(dto, PaneIdTestJsonContext.Default.TeamRef);
        json.Should().Be("""{"teamId":"team-abc","optionalTeamId":null}""");
    }

    [Fact]
    public void TeamId_Deserializes_FromBareString() {
        var dto = JsonSerializer.Deserialize("""{"teamId":"team-1","optionalTeamId":"team-2"}""", PaneIdTestJsonContext.Default.TeamRef);
        dto.Should().NotBeNull();
        dto.TeamId.Should().Be(TeamId.From("team-1"));
        dto.OptionalTeamId.Should().Be(TeamId.From("team-2"));
    }

    [Fact]
    public void TeamId_Null_Deserializes_ToEmpty() {
        var dto = JsonSerializer.Deserialize("""{"teamId":null}""", PaneIdTestJsonContext.Default.TeamRef);
        dto.Should().NotBeNull();
        dto.TeamId.IsEmpty.Should().BeTrue();
        dto.TeamId.Should().Be(TeamId.Empty);
    }

    [Fact]
    public void TeamId_NullAndEmpty_AreEquivalent() {
        TeamId.From(null).Should().Be(TeamId.Empty);
        TeamId.From("").Should().Be(TeamId.Empty);
        TeamId.Parse("team-x").Value.Should().Be("team-x");
        TeamId.TryParse(null, out _).Should().BeFalse();
        TeamId.TryParse("team-y", out var parsed).Should().BeTrue();
        parsed.Value.Should().Be("team-y");
    }

    internal sealed record TaskRef {
        public TaskId TaskId { get; init; }
        public TaskId? OptionalTaskId { get; init; }
    }

    [Fact]
    public void TaskId_Serializes_AsBareString() {
        var dto = new TaskRef { TaskId = TaskId.From("task-abc") };
        var json = JsonSerializer.Serialize(dto, PaneIdTestJsonContext.Default.TaskRef);
        json.Should().Be("""{"taskId":"task-abc","optionalTaskId":null}""");
    }

    [Fact]
    public void TaskId_Deserializes_FromBareString() {
        var dto = JsonSerializer.Deserialize("""{"taskId":"task-1","optionalTaskId":"task-2"}""", PaneIdTestJsonContext.Default.TaskRef);
        dto.Should().NotBeNull();
        dto.TaskId.Should().Be(TaskId.From("task-1"));
        dto.OptionalTaskId.Should().Be(TaskId.From("task-2"));
    }

    [Fact]
    public void TaskId_Null_Deserializes_ToEmpty() {
        var dto = JsonSerializer.Deserialize("""{"taskId":null}""", PaneIdTestJsonContext.Default.TaskRef);
        dto.Should().NotBeNull();
        dto.TaskId.IsEmpty.Should().BeTrue();
        dto.TaskId.Should().Be(TaskId.Empty);
    }

    [Fact]
    public void TaskId_NullAndEmpty_AreEquivalent() {
        TaskId.From(null).Should().Be(TaskId.Empty);
        TaskId.From("").Should().Be(TaskId.Empty);
        TaskId.Parse("task-x").Value.Should().Be("task-x");
        TaskId.TryParse(null, out _).Should().BeFalse();
        TaskId.TryParse("task-y", out var parsed).Should().BeTrue();
        parsed.Value.Should().Be("task-y");
    }

    internal sealed record AgentRef {
        public AgentId AgentId { get; init; }
        public AgentId? OptionalAgentId { get; init; }
    }

    [Fact]
    public void AgentId_Serializes_AsBareString() {
        var dto = new AgentRef { AgentId = AgentId.From("agent-abc") };
        var json = JsonSerializer.Serialize(dto, PaneIdTestJsonContext.Default.AgentRef);
        json.Should().Be("""{"agentId":"agent-abc","optionalAgentId":null}""");
    }

    [Fact]
    public void AgentId_Deserializes_FromBareString() {
        var dto = JsonSerializer.Deserialize("""{"agentId":"agent-1","optionalAgentId":"agent-2"}""", PaneIdTestJsonContext.Default.AgentRef);
        dto.Should().NotBeNull();
        dto.AgentId.Should().Be(AgentId.From("agent-1"));
        dto.OptionalAgentId.Should().Be(AgentId.From("agent-2"));
    }

    [Fact]
    public void AgentId_Null_Deserializes_ToEmpty() {
        var dto = JsonSerializer.Deserialize("""{"agentId":null}""", PaneIdTestJsonContext.Default.AgentRef);
        dto.Should().NotBeNull();
        dto.AgentId.IsEmpty.Should().BeTrue();
        dto.AgentId.Should().Be(AgentId.Empty);
    }

    [Fact]
    public void AgentId_NullAndEmpty_AreEquivalent() {
        AgentId.From(null).Should().Be(AgentId.Empty);
        AgentId.From("").Should().Be(AgentId.Empty);
        AgentId.Parse("agent-x").Value.Should().Be("agent-x");
        AgentId.TryParse(null, out _).Should().BeFalse();
        AgentId.TryParse("agent-y", out var parsed).Should().BeTrue();
        parsed.Value.Should().Be("agent-y");
    }

    internal sealed record SessionRef {
        public SessionId SessionId { get; init; }
        public SessionId? OptionalSessionId { get; init; }
    }

    [Fact]
    public void SessionId_Serializes_AsBareString() {
        var dto = new SessionRef { SessionId = SessionId.From("session-abc") };
        var json = JsonSerializer.Serialize(dto, PaneIdTestJsonContext.Default.SessionRef);
        json.Should().Be("""{"sessionId":"session-abc","optionalSessionId":null}""");
    }

    [Fact]
    public void SessionId_Deserializes_FromBareString() {
        var dto = JsonSerializer.Deserialize("""{"sessionId":"session-1","optionalSessionId":"session-2"}""", PaneIdTestJsonContext.Default.SessionRef);
        dto.Should().NotBeNull();
        dto.SessionId.Should().Be(SessionId.From("session-1"));
        dto.OptionalSessionId.Should().Be(SessionId.From("session-2"));
    }

    [Fact]
    public void SessionId_Null_Deserializes_ToEmpty() {
        var dto = JsonSerializer.Deserialize("""{"sessionId":null}""", PaneIdTestJsonContext.Default.SessionRef);
        dto.Should().NotBeNull();
        dto.SessionId.IsEmpty.Should().BeTrue();
        dto.SessionId.Should().Be(SessionId.Empty);
    }

    [Fact]
    public void SessionId_NullAndEmpty_AreEquivalent() {
        SessionId.From(null).Should().Be(SessionId.Empty);
        SessionId.From("").Should().Be(SessionId.Empty);
        SessionId.Parse("session-x").Value.Should().Be("session-x");
        SessionId.TryParse(null, out _).Should().BeFalse();
        SessionId.TryParse("session-y", out var parsed).Should().BeTrue();
        parsed.Value.Should().Be("session-y");
    }

    internal sealed record ExecutionRef {
        public ExecutionId ExecutionId { get; init; } = ExecutionId.From("exec-default");
        public ExecutionId? OptionalExecutionId { get; init; }
    }

    [Fact]
    public void ExecutionId_Serializes_AsBareString() {
        var dto = new ExecutionRef { ExecutionId = ExecutionId.From("exec-abc") };
        var json = JsonSerializer.Serialize(dto, PaneIdTestJsonContext.Default.ExecutionRef);
        json.Should().Be("""{"executionId":"exec-abc","optionalExecutionId":null}""");
    }

    [Fact]
    public void ExecutionId_Deserializes_FromBareString() {
        var dto = JsonSerializer.Deserialize("""{"executionId":"exec-1","optionalExecutionId":"exec-2"}""", PaneIdTestJsonContext.Default.ExecutionRef);
        dto.Should().NotBeNull();
        dto.ExecutionId.Should().Be(ExecutionId.From("exec-1"));
        dto.OptionalExecutionId.Should().Be(ExecutionId.From("exec-2"));
    }

    [Fact]
    public void ExecutionId_OptionalNull_DeserializesToNull_AndBlankThrows() {
        var dto = JsonSerializer.Deserialize("""{"executionId":"exec-1"}""", PaneIdTestJsonContext.Default.ExecutionRef);
        dto.Should().NotBeNull();
        dto.OptionalExecutionId.Should().BeNull();
        var blankJsonAct = () => JsonSerializer.Deserialize("""{"executionId":""}""", PaneIdTestJsonContext.Default.ExecutionRef);
        blankJsonAct.Should().Throw<JsonException>();
        var blankAct = () => ExecutionId.From("  ");
        blankAct.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void ExecutionId_ParseAndTryParse_RejectBlank() {
        ExecutionId.TryParse(null, out _).Should().BeFalse();
        ExecutionId.TryParse("  ", out _).Should().BeFalse();
        ExecutionId.TryParse("exec-y", out var parsed).Should().BeTrue();
        parsed.Should().Be(ExecutionId.From("exec-y"));
        parsed!.Value.Should().Be("exec-y");
        parsed.ToString().Should().Be("exec-y");
    }

    internal sealed record ToolUseRef {
        public ToolUseId ToolUseId { get; init; } = ToolUseId.Empty;
        public ToolUseId? OptionalToolUseId { get; init; }
    }

    [Fact]
    public void ToolUseId_Serializes_AsBareString() {
        var dto = new ToolUseRef { ToolUseId = ToolUseId.From("toolu_abc") };
        var json = JsonSerializer.Serialize(dto, PaneIdTestJsonContext.Default.ToolUseRef);
        json.Should().Be("""{"toolUseId":"toolu_abc","optionalToolUseId":null}""");
    }

    [Fact]
    public void ToolUseId_Deserializes_FromBareString() {
        var dto = JsonSerializer.Deserialize("""{"toolUseId":"toolu_1","optionalToolUseId":"toolu_2"}""", PaneIdTestJsonContext.Default.ToolUseRef);
        dto.Should().NotBeNull();
        dto.ToolUseId.Should().Be(ToolUseId.From("toolu_1"));
        dto.OptionalToolUseId.Should().Be(ToolUseId.From("toolu_2"));
        var empty = JsonSerializer.Deserialize("""{"toolUseId":""}""", PaneIdTestJsonContext.Default.ToolUseRef);
        empty.Should().NotBeNull();
        empty!.ToolUseId.Should().Be(ToolUseId.Empty);
        empty.OptionalToolUseId.Should().BeNull();
    }

    [Fact]
    public void ToolUseId_NonStringJson_Throws() {
        var act = () => JsonSerializer.Deserialize("""{"toolUseId":123}""", PaneIdTestJsonContext.Default.ToolUseRef);
        act.Should().Throw<JsonException>();
    }

    [Fact]
    public void ToolUseId_FromParseTryParse_NormalizesEmpty() {
        ToolUseId.From(null).Should().Be(ToolUseId.Empty);
        ToolUseId.From("").IsEmpty.Should().BeTrue();
        ToolUseId.From("toolu_x").ToString().Should().Be("toolu_x");
        ToolUseId.TryParse(null, out _).Should().BeFalse();
        ToolUseId.TryParse("", out _).Should().BeFalse();
        ToolUseId.TryParse("toolu_y", out var parsed).Should().BeTrue();
        parsed.Should().Be(ToolUseId.From("toolu_y"));
    }

    internal sealed record ToolCallRef {
        public ToolCallId ToolCallId { get; init; } = ToolCallId.Empty;
        public ToolCallId? OptionalToolCallId { get; init; }
    }

    [Fact]
    public void ToolCallId_Serializes_AsBareString() {
        var dto = new ToolCallRef { ToolCallId = ToolCallId.From("call_abc") };
        var json = JsonSerializer.Serialize(dto, PaneIdTestJsonContext.Default.ToolCallRef);
        json.Should().Be("""{"toolCallId":"call_abc","optionalToolCallId":null}""");
    }

    [Fact]
    public void ToolCallId_Deserializes_FromBareString() {
        var dto = JsonSerializer.Deserialize("""{"toolCallId":"call_1","optionalToolCallId":"call_2"}""", PaneIdTestJsonContext.Default.ToolCallRef);
        dto.Should().NotBeNull();
        dto.ToolCallId.Should().Be(ToolCallId.From("call_1"));
        dto.OptionalToolCallId.Should().Be(ToolCallId.From("call_2"));
        var empty = JsonSerializer.Deserialize("""{"toolCallId":""}""", PaneIdTestJsonContext.Default.ToolCallRef);
        empty.Should().NotBeNull();
        empty!.ToolCallId.Should().Be(ToolCallId.Empty);
        empty.OptionalToolCallId.Should().BeNull();
    }

    [Fact]
    public void ToolCallId_NonStringJson_Throws() {
        var act = () => JsonSerializer.Deserialize("""{"toolCallId":123}""", PaneIdTestJsonContext.Default.ToolCallRef);
        act.Should().Throw<JsonException>();
    }

    [Fact]
    public void ToolCallId_FromParseTryParse_NormalizesEmpty() {
        ToolCallId.From(null).Should().Be(ToolCallId.Empty);
        ToolCallId.From("").IsEmpty.Should().BeTrue();
        ToolCallId.From("call_x").ToString().Should().Be("call_x");
        ToolCallId.TryParse(null, out _).Should().BeFalse();
        ToolCallId.TryParse("", out _).Should().BeFalse();
        ToolCallId.TryParse("call_y", out var parsed).Should().BeTrue();
        parsed.Should().Be(ToolCallId.From("call_y"));
    }

    internal sealed record SandboxRef {
        public SandboxId? SandboxId { get; init; }
    }

    [Fact]
    public void SandboxId_Serializes_AsBareString() {
        var dto = new SandboxRef { SandboxId = SandboxId.From("abcdef123456") };
        var json = JsonSerializer.Serialize(dto, PaneIdTestJsonContext.Default.SandboxRef);
        json.Should().Be("""{"sandboxId":"abcdef123456"}""");
    }

    [Fact]
    public void SandboxId_Deserializes_FromBareString() {
        var dto = JsonSerializer.Deserialize("""{"sandboxId":"sb-1"}""", PaneIdTestJsonContext.Default.SandboxRef);
        dto.Should().NotBeNull();
        dto.SandboxId.Should().Be(SandboxId.From("sb-1"));
        var empty = JsonSerializer.Deserialize("""{"sandboxId":null}""", PaneIdTestJsonContext.Default.SandboxRef);
        empty.Should().NotBeNull();
        empty!.SandboxId.Should().BeNull();
    }

    [Fact]
    public void SandboxId_NonStringOrBlankJson_Throws() {
        var nonString = () => JsonSerializer.Deserialize("""{"sandboxId":123}""", PaneIdTestJsonContext.Default.SandboxRef);
        nonString.Should().Throw<JsonException>();
        var blank = () => JsonSerializer.Deserialize("""{"sandboxId":" "}""", PaneIdTestJsonContext.Default.SandboxRef);
        blank.Should().Throw<JsonException>();
    }

    [Fact]
    public void SandboxId_FromParseTryParse_RejectsBlank() {
        var fromBlank = () => SandboxId.From(" ");
        fromBlank.Should().Throw<ArgumentException>();
        SandboxId.TryParse(null, out _).Should().BeFalse();
        SandboxId.TryParse("", out _).Should().BeFalse();
        SandboxId.TryParse("sb-2", out var parsed).Should().BeTrue();
        parsed.Should().Be(SandboxId.From("sb-2"));
        SandboxId.From("sb-3").ToString().Should().Be("sb-3");
    }

    internal sealed record QueryRef {
        public QueryId QueryId { get; init; } = QueryId.Empty;
        public QueryId? OptionalQueryId { get; init; }
    }

    [Fact]
    public void QueryId_Serializes_AsBareString() {
        var dto = new QueryRef { QueryId = QueryId.From("q-abc"), OptionalQueryId = null };
        var json = JsonSerializer.Serialize(dto, PaneIdTestJsonContext.Default.QueryRef);
        json.Should().Be("""{"queryId":"q-abc","optionalQueryId":null}""");
    }

    [Fact]
    public void QueryId_Deserializes_FromBareString() {
        var dto = JsonSerializer.Deserialize("""{"queryId":"q-1","optionalQueryId":"q-2"}""", PaneIdTestJsonContext.Default.QueryRef);
        dto.Should().NotBeNull();
        dto.QueryId.Should().Be(QueryId.From("q-1"));
        dto.OptionalQueryId.Should().Be(QueryId.From("q-2"));
        var absent = JsonSerializer.Deserialize("""{"queryId":"  ","optionalQueryId":null}""", PaneIdTestJsonContext.Default.QueryRef);
        absent.Should().NotBeNull();
        absent!.QueryId.Should().Be(QueryId.Empty);
        absent.OptionalQueryId.Should().BeNull();
    }

    [Fact]
    public void QueryId_NonStringJson_Throws() {
        var nonString = () => JsonSerializer.Deserialize("""{"queryId":123}""", PaneIdTestJsonContext.Default.QueryRef);
        nonString.Should().Throw<JsonException>();
    }

    [Fact]
    public void QueryId_FromParseTryParse_NormalizesBlank() {
        QueryId.From(null).Should().Be(QueryId.Empty);
        QueryId.From(" ").Should().Be(QueryId.Empty);
        QueryId.Parse("q-x").ToString().Should().Be("q-x");
        var parseBlank = () => QueryId.Parse(" ");
        parseBlank.Should().Throw<ArgumentException>();
        QueryId.TryParse(null, out _).Should().BeFalse();
        QueryId.TryParse(" ", out _).Should().BeFalse();
        QueryId.TryParse("q-y", out var parsed).Should().BeTrue();
        parsed.Should().Be(QueryId.From("q-y"));
        QueryId.New().Value.Should().StartWith("q-");
    }

    internal sealed record RequestRef {
        public RequestId RequestId { get; init; } = RequestId.Empty;
        public RequestId? OptionalRequestId { get; init; }
    }

    [Fact]
    public void RequestId_Serializes_AsBareString() {
        var dto = new RequestRef { RequestId = RequestId.From("req-abc"), OptionalRequestId = null };
        var json = JsonSerializer.Serialize(dto, PaneIdTestJsonContext.Default.RequestRef);
        json.Should().Be("""{"requestId":"req-abc","optionalRequestId":null}""");
    }

    [Fact]
    public void RequestId_Deserializes_FromBareString() {
        var dto = JsonSerializer.Deserialize("""{"requestId":"req-1","optionalRequestId":"req-2"}""", PaneIdTestJsonContext.Default.RequestRef);
        dto.Should().NotBeNull();
        dto.RequestId.Should().Be(RequestId.From("req-1"));
        dto.OptionalRequestId.Should().Be(RequestId.From("req-2"));
        var blank = JsonSerializer.Deserialize("""{"requestId":"  ","optionalRequestId":null}""", PaneIdTestJsonContext.Default.RequestRef);
        blank.Should().NotBeNull();
        blank!.RequestId.Should().Be(RequestId.Empty);
        blank.OptionalRequestId.Should().BeNull();
    }

    [Fact]
    public void RequestId_NonStringJson_Throws() {
        var nonString = () => JsonSerializer.Deserialize("""{"requestId":123}""", PaneIdTestJsonContext.Default.RequestRef);
        nonString.Should().Throw<JsonException>();
    }

    [Fact]
    public void RequestId_FromParseTryParse_NormalizesBlank() {
        RequestId.From(null).Should().Be(RequestId.Empty);
        RequestId.From(" ").Should().Be(RequestId.Empty);
        RequestId.Parse("req-x").ToString().Should().Be("req-x");
        var parseBlank = () => RequestId.Parse(" ");
        parseBlank.Should().Throw<ArgumentException>();
        RequestId.TryParse(null, out _).Should().BeFalse();
        RequestId.TryParse(" ", out _).Should().BeFalse();
        RequestId.TryParse("req-y", out var parsed).Should().BeTrue();
        parsed.Should().Be(RequestId.From("req-y"));
        RequestId.New().Value.Should().HaveLength(32);
    }
    internal sealed record ClientRef {
        public ClientId ClientId { get; init; } = ClientId.Empty;
        public ClientId? OptionalClientId { get; init; }
    }

    [Fact]
    public void ClientId_Serializes_AsBareString() {
        var dto = new ClientRef { ClientId = ClientId.From("client-abc"), OptionalClientId = null };
        var json = JsonSerializer.Serialize(dto, PaneIdTestJsonContext.Default.ClientRef);
        json.Should().Be("""{"clientId":"client-abc","optionalClientId":null}""");
    }

    [Fact]
    public void ClientId_Deserializes_FromBareString() {
        var dto = JsonSerializer.Deserialize("""{"clientId":"client-1","optionalClientId":"client-2"}""", PaneIdTestJsonContext.Default.ClientRef);
        dto.Should().NotBeNull();
        dto.ClientId.Should().Be(ClientId.From("client-1"));
        dto.OptionalClientId.Should().Be(ClientId.From("client-2"));
        var blank = JsonSerializer.Deserialize("""{"clientId":"  ","optionalClientId":null}""", PaneIdTestJsonContext.Default.ClientRef);
        blank.Should().NotBeNull();
        blank!.ClientId.Should().Be(ClientId.Empty);
        blank.OptionalClientId.Should().BeNull();
    }

    [Fact]
    public void ClientId_NonStringJson_Throws() {
        var nonString = () => JsonSerializer.Deserialize("""{"clientId":123}""", PaneIdTestJsonContext.Default.ClientRef);
        nonString.Should().Throw<JsonException>();
    }

    [Fact]
    public void ClientId_FromParseTryParse_NormalizesBlank() {
        ClientId.From(null).Should().Be(ClientId.Empty);
        ClientId.From(" ").Should().Be(ClientId.Empty);
        ClientId.Parse("client-x").ToString().Should().Be("client-x");
        var parseBlank = () => ClientId.Parse(" ");
        parseBlank.Should().Throw<ArgumentException>();
        ClientId.TryParse(null, out _).Should().BeFalse();
        ClientId.TryParse(" ", out _).Should().BeFalse();
        ClientId.TryParse("client-y", out var parsed).Should().BeTrue();
        parsed.Should().Be(ClientId.From("client-y"));
        ClientId.New().Value.Should().HaveLength(32);
    }

    internal sealed record BuildRef {
        public BuildId BuildId { get; init; } = BuildId.Empty;
        public BuildId? OptionalBuildId { get; init; }
    }

    [Fact]
    public void BuildId_Serializes_AsBareString() {
        var dto = new BuildRef { BuildId = BuildId.From("b-0001"), OptionalBuildId = null };
        var json = JsonSerializer.Serialize(dto, PaneIdTestJsonContext.Default.BuildRef);
        json.Should().Be("""{"buildId":"b-0001","optionalBuildId":null}""");
    }

    [Fact]
    public void BuildId_Deserializes_FromBareString() {
        var dto = JsonSerializer.Deserialize("""{"buildId":"b-0001","optionalBuildId":"b-0002"}""", PaneIdTestJsonContext.Default.BuildRef);
        dto.Should().NotBeNull();
        dto.BuildId.Should().Be(BuildId.From("b-0001"));
        dto.OptionalBuildId.Should().Be(BuildId.From("b-0002"));
        var empty = JsonSerializer.Deserialize("""{"buildId":"","optionalBuildId":null}""", PaneIdTestJsonContext.Default.BuildRef);
        empty.Should().NotBeNull();
        empty!.BuildId.Should().Be(BuildId.Empty);
        empty.OptionalBuildId.Should().BeNull();
    }

    [Fact]
    public void BuildId_NonStringJson_Throws() {
        var nonString = () => JsonSerializer.Deserialize("""{"buildId":123}""", PaneIdTestJsonContext.Default.BuildRef);
        nonString.Should().Throw<JsonException>();
    }

    [Fact]
    public void BuildId_FromParseTryParse_NormalizesEmpty() {
        BuildId.From(null).Should().Be(BuildId.Empty);
        BuildId.From("").Should().Be(BuildId.Empty);
        BuildId.Parse("b-0001").ToString().Should().Be("b-0001");
        var parseEmpty = () => BuildId.Parse("");
        parseEmpty.Should().Throw<ArgumentException>();
        BuildId.TryParse(null, out _).Should().BeFalse();
        BuildId.TryParse("", out _).Should().BeFalse();
        BuildId.TryParse("b-0002", out var parsed).Should().BeTrue();
        parsed.Should().Be(BuildId.From("b-0002"));
        BuildId.Empty.Value.Should().Be("");
    }

    internal sealed record WorkflowRef {
        public WorkflowId WorkflowId { get; init; } = WorkflowId.Empty;
        public WorkflowId? OptionalWorkflowId { get; init; }
    }

    [Fact]
    public void WorkflowId_Serializes_AsBareString() {
        var dto = new WorkflowRef { WorkflowId = WorkflowId.From("wf-001"), OptionalWorkflowId = null };
        var json = JsonSerializer.Serialize(dto, PaneIdTestJsonContext.Default.WorkflowRef);
        json.Should().Be("""{"workflowId":"wf-001","optionalWorkflowId":null}""");
    }

    [Fact]
    public void WorkflowId_Deserializes_FromBareString() {
        var dto = JsonSerializer.Deserialize("""{"workflowId":"wf-001","optionalWorkflowId":"wf-002"}""", PaneIdTestJsonContext.Default.WorkflowRef);
        dto.Should().NotBeNull();
        dto.WorkflowId.Should().Be(WorkflowId.From("wf-001"));
        dto.OptionalWorkflowId.Should().Be(WorkflowId.From("wf-002"));
        var empty = JsonSerializer.Deserialize("""{"workflowId":"","optionalWorkflowId":null}""", PaneIdTestJsonContext.Default.WorkflowRef);
        empty.Should().NotBeNull();
        empty!.WorkflowId.Should().Be(WorkflowId.Empty);
        empty.OptionalWorkflowId.Should().BeNull();
    }

    [Fact]
    public void WorkflowId_NonStringJson_Throws() {
        var nonString = () => JsonSerializer.Deserialize("""{"workflowId":123}""", PaneIdTestJsonContext.Default.WorkflowRef);
        nonString.Should().Throw<JsonException>();
    }

    [Fact]
    public void WorkflowId_FromParseTryParse_NormalizesEmpty() {
        WorkflowId.From(null).Should().Be(WorkflowId.Empty);
        WorkflowId.From("").Should().Be(WorkflowId.Empty);
        WorkflowId.Parse("wf-001").ToString().Should().Be("wf-001");
        var parseEmpty = () => WorkflowId.Parse("");
        parseEmpty.Should().Throw<ArgumentException>();
        WorkflowId.TryParse(null, out _).Should().BeFalse();
        WorkflowId.TryParse("", out _).Should().BeFalse();
        WorkflowId.TryParse("wf-002", out var parsed).Should().BeTrue();
        parsed.Should().Be(WorkflowId.From("wf-002"));
        WorkflowId.Empty.Value.Should().Be("");
    }

    internal sealed record SpanRef {
        public SpanId SpanId { get; init; } = SpanId.Empty;
        public SpanId? OptionalSpanId { get; init; }
    }

    [Fact]
    public void SpanId_Serializes_AsBareString() {
        var dto = new SpanRef { SpanId = SpanId.From("span-abc"), OptionalSpanId = null };
        var json = JsonSerializer.Serialize(dto, PaneIdTestJsonContext.Default.SpanRef);
        json.Should().Be("""{"spanId":"span-abc","optionalSpanId":null}""");
    }

    [Fact]
    public void SpanId_Deserializes_FromBareString() {
        var dto = JsonSerializer.Deserialize("""{"spanId":"span-1","optionalSpanId":"span-2"}""", PaneIdTestJsonContext.Default.SpanRef);
        dto.Should().NotBeNull();
        dto.SpanId.Should().Be(SpanId.From("span-1"));
        dto.OptionalSpanId.Should().Be(SpanId.From("span-2"));
        var empty = JsonSerializer.Deserialize("""{"spanId":"","optionalSpanId":null}""", PaneIdTestJsonContext.Default.SpanRef);
        empty.Should().NotBeNull();
        empty!.SpanId.Should().Be(SpanId.Empty);
        empty.OptionalSpanId.Should().BeNull();
    }

    [Fact]
    public void SpanId_NonStringJson_Throws() {
        var nonString = () => JsonSerializer.Deserialize("""{"spanId":123}""", PaneIdTestJsonContext.Default.SpanRef);
        nonString.Should().Throw<JsonException>();
    }

    [Fact]
    public void SpanId_FromParseTryParse_NormalizesBlank() {
        SpanId.From(null).Should().Be(SpanId.Empty);
        SpanId.From(" ").Should().Be(SpanId.Empty);
        SpanId.Parse("span-x").ToString().Should().Be("span-x");
        var parseBlank = () => SpanId.Parse(" ");
        parseBlank.Should().Throw<ArgumentException>();
        SpanId.TryParse(null, out _).Should().BeFalse();
        SpanId.TryParse(" ", out _).Should().BeFalse();
        SpanId.TryParse("span-y", out var parsed).Should().BeTrue();
        parsed.Should().Be(SpanId.From("span-y"));
        SpanId.New().Value.Should().HaveLength(16);
    }

    internal sealed record EnvironmentRef {
        public EnvironmentId EnvironmentId { get; init; } = EnvironmentId.Empty;
        public EnvironmentId? OptionalEnvironmentId { get; init; }
    }

    [Fact]
    public void EnvironmentId_Serializes_AsBareString() {
        var dto = new EnvironmentRef { EnvironmentId = EnvironmentId.From("env-123"), OptionalEnvironmentId = null };
        var json = JsonSerializer.Serialize(dto, PaneIdTestJsonContext.Default.EnvironmentRef);
        json.Should().Be("""{"environmentId":"env-123","optionalEnvironmentId":null}""");
    }

    [Fact]
    public void EnvironmentId_Deserializes_FromBareString() {
        var dto = JsonSerializer.Deserialize("""{"environmentId":"env-1","optionalEnvironmentId":"env-2"}""", PaneIdTestJsonContext.Default.EnvironmentRef);
        dto.Should().NotBeNull();
        dto.EnvironmentId.Should().Be(EnvironmentId.From("env-1"));
        dto.OptionalEnvironmentId.Should().Be(EnvironmentId.From("env-2"));
        var empty = JsonSerializer.Deserialize("""{"environmentId":"","optionalEnvironmentId":null}""", PaneIdTestJsonContext.Default.EnvironmentRef);
        empty.Should().NotBeNull();
        empty!.EnvironmentId.Should().Be(EnvironmentId.Empty);
        empty.OptionalEnvironmentId.Should().BeNull();
    }

    [Fact]
    public void EnvironmentId_NonStringJson_Throws() {
        var nonString = () => JsonSerializer.Deserialize("""{"environmentId":123}""", PaneIdTestJsonContext.Default.EnvironmentRef);
        nonString.Should().Throw<JsonException>();
    }

    [Fact]
    public void EnvironmentId_FromParseTryParse_NormalizesBlank() {
        EnvironmentId.From(null).Should().Be(EnvironmentId.Empty);
        EnvironmentId.From(" ").Should().Be(EnvironmentId.Empty);
        EnvironmentId.Parse("env-x").ToString().Should().Be("env-x");
        var parseBlank = () => EnvironmentId.Parse(" ");
        parseBlank.Should().Throw<ArgumentException>();
        EnvironmentId.TryParse(null, out _).Should().BeFalse();
        EnvironmentId.TryParse(" ", out _).Should().BeFalse();
        EnvironmentId.TryParse("env-y", out var parsed).Should().BeTrue();
        parsed.Should().Be(EnvironmentId.From("env-y"));
        EnvironmentId.New().Value.Should().HaveLength(32);
    }

    internal sealed record SceneRef {
        public SceneId SceneId { get; init; } = SceneId.Empty;
        public SceneId? OptionalSceneId { get; init; }
    }

    [Fact]
    public void SceneId_Serializes_AsBareString() {
        var dto = new SceneRef { SceneId = SceneId.From("sc_001"), OptionalSceneId = null };
        var json = JsonSerializer.Serialize(dto, PaneIdTestJsonContext.Default.SceneRef);
        json.Should().Be("""{"sceneId":"sc_001","optionalSceneId":null}""");
    }

    [Fact]
    public void SceneId_Deserializes_FromBareString() {
        var dto = JsonSerializer.Deserialize("""{"sceneId":"sc_1","optionalSceneId":"sc_2"}""", PaneIdTestJsonContext.Default.SceneRef);
        dto.Should().NotBeNull();
        dto.SceneId.Should().Be(SceneId.From("sc_1"));
        dto.OptionalSceneId.Should().Be(SceneId.From("sc_2"));
        var empty = JsonSerializer.Deserialize("""{"sceneId":"","optionalSceneId":null}""", PaneIdTestJsonContext.Default.SceneRef);
        empty.Should().NotBeNull();
        empty!.SceneId.Should().Be(SceneId.Empty);
        empty.OptionalSceneId.Should().BeNull();
    }

    [Fact]
    public void SceneId_NonStringJson_Throws() {
        var nonString = () => JsonSerializer.Deserialize("""{"sceneId":123}""", PaneIdTestJsonContext.Default.SceneRef);
        nonString.Should().Throw<JsonException>();
    }

    [Fact]
    public void SceneId_FromParseTryParse_NormalizesBlank() {
        SceneId.From(null).Should().Be(SceneId.Empty);
        SceneId.From(" ").Should().Be(SceneId.Empty);
        SceneId.Parse("sc-x").ToString().Should().Be("sc-x");
        var parseBlank = () => SceneId.Parse(" ");
        parseBlank.Should().Throw<ArgumentException>();
        SceneId.TryParse(null, out _).Should().BeFalse();
        SceneId.TryParse(" ", out _).Should().BeFalse();
        SceneId.TryParse("sc-y", out var parsed).Should().BeTrue();
        parsed.Should().Be(SceneId.From("sc-y"));
        SceneId.Empty.Value.Should().Be("");
    }

    internal sealed record MessageRef {
        public MessageId MessageId { get; init; } = MessageId.Empty;
        public MessageId? OptionalMessageId { get; init; }
    }

    [Fact]
    public void MessageId_Serializes_AsBareString() {
        var dto = new MessageRef { MessageId = MessageId.From("msg_001"), OptionalMessageId = null };
        var json = JsonSerializer.Serialize(dto, PaneIdTestJsonContext.Default.MessageRef);
        json.Should().Be("""{"messageId":"msg_001","optionalMessageId":null}""");
    }

    [Fact]
    public void MessageId_Deserializes_FromBareString() {
        var dto = JsonSerializer.Deserialize("""{"messageId":"m1","optionalMessageId":"m2"}""", PaneIdTestJsonContext.Default.MessageRef);
        dto.Should().NotBeNull();
        dto.MessageId.Should().Be(MessageId.From("m1"));
        dto.OptionalMessageId.Should().Be(MessageId.From("m2"));
        var empty = JsonSerializer.Deserialize("""{"messageId":"","optionalMessageId":null}""", PaneIdTestJsonContext.Default.MessageRef);
        empty.Should().NotBeNull();
        empty!.MessageId.Should().Be(MessageId.Empty);
        empty.OptionalMessageId.Should().BeNull();
    }

    [Fact]
    public void MessageId_NonStringJson_Throws() {
        var nonString = () => JsonSerializer.Deserialize("""{"messageId":123}""", PaneIdTestJsonContext.Default.MessageRef);
        nonString.Should().Throw<JsonException>();
    }

    [Fact]
    public void MessageId_FromParseTryParse_NormalizesBlank() {
        MessageId.From(null).Should().Be(MessageId.Empty);
        MessageId.From(" ").Should().Be(MessageId.Empty);
        MessageId.Parse("msg-x").ToString().Should().Be("msg-x");
        var parseBlank = () => MessageId.Parse(" ");
        parseBlank.Should().Throw<ArgumentException>();
        MessageId.TryParse(null, out _).Should().BeFalse();
        MessageId.TryParse(" ", out _).Should().BeFalse();
        MessageId.TryParse("msg-y", out var parsed).Should().BeTrue();
        parsed.Should().Be(MessageId.From("msg-y"));
        MessageId.New().Value.Should().HaveLength(32);
    }

    internal sealed record ChunkRef {
        public ChunkId ChunkId { get; init; } = ChunkId.Empty;
    }

    [Fact]
    public void ChunkId_Serializes_AsBareString() {
        var dto = new ChunkRef { ChunkId = ChunkId.From("chunk_hash_001") };
        var json = JsonSerializer.Serialize(dto, PaneIdTestJsonContext.Default.ChunkRef);
        json.Should().Be("""{"chunkId":"chunk_hash_001"}""");
    }

    [Fact]
    public void ChunkId_Deserializes_FromBareString() {
        var dto = JsonSerializer.Deserialize("""{"chunkId":"chunk_hash_001"}""", PaneIdTestJsonContext.Default.ChunkRef);
        dto.Should().NotBeNull();
        dto.ChunkId.Should().Be(ChunkId.From("chunk_hash_001"));
        var blank = JsonSerializer.Deserialize("""{"chunkId":" "}""", PaneIdTestJsonContext.Default.ChunkRef);
        blank.Should().NotBeNull();
        blank!.ChunkId.Should().Be(ChunkId.Empty);
    }

    [Fact]
    public void ChunkId_NonStringJson_Throws() {
        var nonString = () => JsonSerializer.Deserialize("""{"chunkId":123}""", PaneIdTestJsonContext.Default.ChunkRef);
        nonString.Should().Throw<JsonException>();
    }

    [Fact]
    public void ChunkId_FromParseTryParse_NormalizesBlank() {
        ChunkId.From(null).Should().Be(ChunkId.Empty);
        ChunkId.From(" ").Should().Be(ChunkId.Empty);
        ChunkId.Empty.Value.Should().Be("");
        ChunkId.Parse("chunk-x").ToString().Should().Be("chunk-x");
        var parseBlank = () => ChunkId.Parse(" ");
        parseBlank.Should().Throw<ArgumentException>();
        ChunkId.TryParse(null, out _).Should().BeFalse();
        ChunkId.TryParse(" ", out _).Should().BeFalse();
        ChunkId.TryParse("chunk-y", out var parsed).Should().BeTrue();
        parsed.Should().Be(ChunkId.From("chunk-y"));
    }

    internal sealed record HookRef {
        public HookId HookId { get; init; } = HookId.Empty;
    }

    [Fact]
    public void HookId_Serializes_AsBareString() {
        var dto = new HookRef { HookId = HookId.From("hook_001") };
        var json = JsonSerializer.Serialize(dto, PaneIdTestJsonContext.Default.HookRef);
        json.Should().Be("""{"hookId":"hook_001"}""");
    }

    [Fact]
    public void HookId_Deserializes_FromBareString() {
        var dto = JsonSerializer.Deserialize("""{"hookId":"function-hook-abc"}""", PaneIdTestJsonContext.Default.HookRef);
        dto.Should().NotBeNull();
        dto.HookId.Should().Be(HookId.From("function-hook-abc"));
        var blank = JsonSerializer.Deserialize("""{"hookId":" "}""", PaneIdTestJsonContext.Default.HookRef);
        blank.Should().NotBeNull();
        blank!.HookId.Should().Be(HookId.Empty);
    }

    [Fact]
    public void HookId_NonStringJson_Throws() {
        var nonString = () => JsonSerializer.Deserialize("""{"hookId":123}""", PaneIdTestJsonContext.Default.HookRef);
        nonString.Should().Throw<JsonException>();
    }

    [Fact]
    public void HookId_FromParseTryParse_NormalizesBlank() {
        HookId.From(null).Should().Be(HookId.Empty);
        HookId.From(" ").Should().Be(HookId.Empty);
        HookId.Empty.Value.Should().Be("");
        HookId.Parse("hook-x").ToString().Should().Be("hook-x");
        var parseBlank = () => HookId.Parse(" ");
        parseBlank.Should().Throw<ArgumentException>();
        HookId.TryParse(null, out _).Should().BeFalse();
        HookId.TryParse(" ", out _).Should().BeFalse();
        HookId.TryParse("hook-y", out var parsed).Should().BeTrue();
        parsed.Should().Be(HookId.From("hook-y"));
        HookId.New().Value.Should().HaveLength(32);
    }

    internal sealed record TraceRef {
        public TraceId TraceId { get; init; } = TraceId.Empty;
    }

    [Fact]
    public void TraceId_Serializes_AsBareString() {
        var dto = new TraceRef { TraceId = TraceId.From("4bf92f3577b34da6a3ce929d0e0e4736") };
        var json = JsonSerializer.Serialize(dto, PaneIdTestJsonContext.Default.TraceRef);
        json.Should().Be("""{"traceId":"4bf92f3577b34da6a3ce929d0e0e4736"}""");
    }

    [Fact]
    public void TraceId_Deserializes_FromBareString() {
        var dto = JsonSerializer.Deserialize("""{"traceId":"trace_001"}""", PaneIdTestJsonContext.Default.TraceRef);
        dto.Should().NotBeNull();
        dto.TraceId.Should().Be(TraceId.From("trace_001"));
        var blank = JsonSerializer.Deserialize("""{"traceId":" "}""", PaneIdTestJsonContext.Default.TraceRef);
        blank.Should().NotBeNull();
        blank!.TraceId.Should().Be(TraceId.Empty);
    }

    [Fact]
    public void TraceId_NonStringJson_Throws() {
        var nonString = () => JsonSerializer.Deserialize("""{"traceId":123}""", PaneIdTestJsonContext.Default.TraceRef);
        nonString.Should().Throw<JsonException>();
    }

    [Fact]
    public void TraceId_FromParseTryParse_NormalizesBlank() {
        TraceId.From(null).Should().Be(TraceId.Empty);
        TraceId.From(" ").Should().Be(TraceId.Empty);
        TraceId.Empty.Value.Should().Be("");
        TraceId.Parse("trace-x").ToString().Should().Be("trace-x");
        var parseBlank = () => TraceId.Parse(" ");
        parseBlank.Should().Throw<ArgumentException>();
        TraceId.TryParse(null, out _).Should().BeFalse();
        TraceId.TryParse(" ", out _).Should().BeFalse();
        TraceId.TryParse("trace-y", out var parsed).Should().BeTrue();
        parsed.Should().Be(TraceId.From("trace-y"));
        TraceId.New().Value.Should().HaveLength(32);
    }

    internal sealed record WorkRef {
        public WorkId WorkId { get; init; } = WorkId.Empty;
    }

    [Fact]
    public void WorkId_Serializes_AsBareString() {
        var dto = new WorkRef { WorkId = WorkId.From("work-001") };
        var json = JsonSerializer.Serialize(dto, PaneIdTestJsonContext.Default.WorkRef);
        json.Should().Be("""{"workId":"work-001"}""");
    }

    [Fact]
    public void WorkId_Deserializes_FromBareString() {
        var dto = JsonSerializer.Deserialize("""{"workId":"work_abc"}""", PaneIdTestJsonContext.Default.WorkRef);
        dto.Should().NotBeNull();
        dto.WorkId.Should().Be(WorkId.From("work_abc"));
        var blank = JsonSerializer.Deserialize("""{"workId":" "}""", PaneIdTestJsonContext.Default.WorkRef);
        blank.Should().NotBeNull();
        blank!.WorkId.Should().Be(WorkId.Empty);
    }

    [Fact]
    public void WorkId_NonStringJson_Throws() {
        var nonString = () => JsonSerializer.Deserialize("""{"workId":123}""", PaneIdTestJsonContext.Default.WorkRef);
        nonString.Should().Throw<JsonException>();
    }

    [Fact]
    public void WorkId_FromParseTryParse_NormalizesBlank() {
        WorkId.From(null).Should().Be(WorkId.Empty);
        WorkId.From(" ").Should().Be(WorkId.Empty);
        WorkId.Empty.Value.Should().Be("");
        WorkId.Parse("work-x").ToString().Should().Be("work-x");
        var parseBlank = () => WorkId.Parse(" ");
        parseBlank.Should().Throw<ArgumentException>();
        WorkId.TryParse(null, out _).Should().BeFalse();
        WorkId.TryParse(" ", out _).Should().BeFalse();
        WorkId.TryParse("work-y", out var parsed).Should().BeTrue();
        parsed.Should().Be(WorkId.From("work-y"));
        WorkId.New().Value.Should().HaveLength(32);
    }

    internal sealed record NodeRef {
        public NodeId NodeId { get; init; } = NodeId.Empty;
    }

    [Fact]
    public void NodeId_Serializes_AsBareString() {
        var dto = new NodeRef { NodeId = NodeId.From("nodeId-001") };
        var json = JsonSerializer.Serialize(dto, PaneIdTestJsonContext.Default.NodeRef);
        json.Should().Be("""{"nodeId":"nodeId-001"}""");
    }

    [Fact]
    public void NodeId_Deserializes_FromBareString() {
        var dto = JsonSerializer.Deserialize("""{"nodeId":"nodeId_abc"}""", PaneIdTestJsonContext.Default.NodeRef);
        dto.Should().NotBeNull();
        dto.NodeId.Should().Be(NodeId.From("nodeId_abc"));
        var empty = JsonSerializer.Deserialize("""{"nodeId":""}""", PaneIdTestJsonContext.Default.NodeRef);
        empty.Should().NotBeNull();
        empty!.NodeId.Should().Be(NodeId.Empty);
        var nullJson = JsonSerializer.Deserialize("""{"nodeId":null}""", PaneIdTestJsonContext.Default.NodeRef);
        nullJson.Should().NotBeNull();
        nullJson!.NodeId.Should().Be(NodeId.Empty);
    }

    [Fact]
    public void NodeId_NonStringJson_Throws() {
        var nonString = () => JsonSerializer.Deserialize("""{"nodeId":123}""", PaneIdTestJsonContext.Default.NodeRef);
        nonString.Should().Throw<JsonException>();
    }

    [Fact]
    public void NodeId_FromParseTryParse_NormalizesBlank() {
        NodeId.From(null).Should().Be(NodeId.Empty);
        NodeId.From("").Should().Be(NodeId.Empty);
        NodeId.Empty.Value.Should().Be("");
        NodeId.Parse("nodeId-x").ToString().Should().Be("nodeId-x");
        var parseNull = () => NodeId.Parse(null!);
        parseNull.Should().Throw<ArgumentNullException>();
        NodeId.TryParse(null, out _).Should().BeFalse();
        NodeId.TryParse("", out _).Should().BeFalse();
        NodeId.TryParse("nodeId-y", out var parsed).Should().BeTrue();
        parsed.Should().Be(NodeId.From("nodeId-y"));
    }

    internal sealed record ActorRef {
        public ActorId ActorId { get; init; } = ActorId.Empty;
    }

    [Fact]
    public void ActorId_Serializes_AsBareString() {
        var dto = new ActorRef { ActorId = ActorId.From("actorId-001") };
        var json = JsonSerializer.Serialize(dto, PaneIdTestJsonContext.Default.ActorRef);
        json.Should().Be("""{"actorId":"actorId-001"}""");
    }

    [Fact]
    public void ActorId_Deserializes_FromBareString() {
        var dto = JsonSerializer.Deserialize("""{"actorId":"actorId_abc"}""", PaneIdTestJsonContext.Default.ActorRef);
        dto.Should().NotBeNull();
        dto.ActorId.Should().Be(ActorId.From("actorId_abc"));
        var empty = JsonSerializer.Deserialize("""{"actorId":""}""", PaneIdTestJsonContext.Default.ActorRef);
        empty.Should().NotBeNull();
        empty!.ActorId.Should().Be(ActorId.Empty);
        var nullJson = JsonSerializer.Deserialize("""{"actorId":null}""", PaneIdTestJsonContext.Default.ActorRef);
        nullJson.Should().NotBeNull();
        nullJson!.ActorId.Should().Be(ActorId.Empty);
    }

    [Fact]
    public void ActorId_NonStringJson_Throws() {
        var nonString = () => JsonSerializer.Deserialize("""{"actorId":123}""", PaneIdTestJsonContext.Default.ActorRef);
        nonString.Should().Throw<JsonException>();
    }

    [Fact]
    public void ActorId_FromParseTryParse_NormalizesBlank() {
        ActorId.From(null).Should().Be(ActorId.Empty);
        ActorId.From("").Should().Be(ActorId.Empty);
        ActorId.Empty.Value.Should().Be("");
        ActorId.Parse("actorId-x").ToString().Should().Be("actorId-x");
        var parseNull = () => ActorId.Parse(null!);
        parseNull.Should().Throw<ArgumentNullException>();
        ActorId.TryParse(null, out _).Should().BeFalse();
        ActorId.TryParse("", out _).Should().BeFalse();
        ActorId.TryParse("actorId-y", out var parsed).Should().BeTrue();
        parsed.Should().Be(ActorId.From("actorId-y"));
    }

    internal sealed record WorkerRef {
        public WorkerId WorkerId { get; init; } = WorkerId.Empty;
    }

    [Fact]
    public void WorkerId_Serializes_AsBareString() {
        var dto = new WorkerRef { WorkerId = WorkerId.From("workerId-001") };
        var json = JsonSerializer.Serialize(dto, PaneIdTestJsonContext.Default.WorkerRef);
        json.Should().Be("""{"workerId":"workerId-001"}""");
    }

    [Fact]
    public void WorkerId_Deserializes_FromBareString() {
        var dto = JsonSerializer.Deserialize("""{"workerId":"workerId_abc"}""", PaneIdTestJsonContext.Default.WorkerRef);
        dto.Should().NotBeNull();
        dto.WorkerId.Should().Be(WorkerId.From("workerId_abc"));
        var empty = JsonSerializer.Deserialize("""{"workerId":""}""", PaneIdTestJsonContext.Default.WorkerRef);
        empty.Should().NotBeNull();
        empty!.WorkerId.Should().Be(WorkerId.Empty);
        var nullJson = JsonSerializer.Deserialize("""{"workerId":null}""", PaneIdTestJsonContext.Default.WorkerRef);
        nullJson.Should().NotBeNull();
        nullJson!.WorkerId.Should().Be(WorkerId.Empty);
    }

    [Fact]
    public void WorkerId_NonStringJson_Throws() {
        var nonString = () => JsonSerializer.Deserialize("""{"workerId":123}""", PaneIdTestJsonContext.Default.WorkerRef);
        nonString.Should().Throw<JsonException>();
    }

    [Fact]
    public void WorkerId_FromParseTryParse_NormalizesBlank() {
        WorkerId.From(null).Should().Be(WorkerId.Empty);
        WorkerId.From("").Should().Be(WorkerId.Empty);
        WorkerId.Empty.Value.Should().Be("");
        WorkerId.Parse("workerId-x").ToString().Should().Be("workerId-x");
        var parseNull = () => WorkerId.Parse(null!);
        parseNull.Should().Throw<ArgumentNullException>();
        WorkerId.TryParse(null, out _).Should().BeFalse();
        WorkerId.TryParse("", out _).Should().BeFalse();
        WorkerId.TryParse("workerId-y", out var parsed).Should().BeTrue();
        parsed.Should().Be(WorkerId.From("workerId-y"));
    }

    internal sealed record TargetRef {
        public TargetId TargetId { get; init; } = TargetId.Empty;
    }

    [Fact]
    public void TargetId_Serializes_AsBareString() {
        var dto = new TargetRef { TargetId = TargetId.From("targetId-001") };
        var json = JsonSerializer.Serialize(dto, PaneIdTestJsonContext.Default.TargetRef);
        json.Should().Be("""{"targetId":"targetId-001"}""");
    }

    [Fact]
    public void TargetId_Deserializes_FromBareString() {
        var dto = JsonSerializer.Deserialize("""{"targetId":"targetId_abc"}""", PaneIdTestJsonContext.Default.TargetRef);
        dto.Should().NotBeNull();
        dto.TargetId.Should().Be(TargetId.From("targetId_abc"));
        var empty = JsonSerializer.Deserialize("""{"targetId":""}""", PaneIdTestJsonContext.Default.TargetRef);
        empty.Should().NotBeNull();
        empty!.TargetId.Should().Be(TargetId.Empty);
        var nullJson = JsonSerializer.Deserialize("""{"targetId":null}""", PaneIdTestJsonContext.Default.TargetRef);
        nullJson.Should().NotBeNull();
        nullJson!.TargetId.Should().Be(TargetId.Empty);
    }

    [Fact]
    public void TargetId_NonStringJson_Throws() {
        var nonString = () => JsonSerializer.Deserialize("""{"targetId":123}""", PaneIdTestJsonContext.Default.TargetRef);
        nonString.Should().Throw<JsonException>();
    }

    [Fact]
    public void TargetId_FromParseTryParse_NormalizesBlank() {
        TargetId.From(null).Should().Be(TargetId.Empty);
        TargetId.From("").Should().Be(TargetId.Empty);
        TargetId.Empty.Value.Should().Be("");
        TargetId.Parse("targetId-x").ToString().Should().Be("targetId-x");
        var parseNull = () => TargetId.Parse(null!);
        parseNull.Should().Throw<ArgumentNullException>();
        TargetId.TryParse(null, out _).Should().BeFalse();
        TargetId.TryParse("", out _).Should().BeFalse();
        TargetId.TryParse("targetId-y", out var parsed).Should().BeTrue();
        parsed.Should().Be(TargetId.From("targetId-y"));
    }

    internal sealed record StepRef {
        public StepId StepId { get; init; } = StepId.Empty;
    }

    [Fact]
    public void StepId_Serializes_AsBareString() {
        var dto = new StepRef { StepId = StepId.From("stepId-001") };
        var json = JsonSerializer.Serialize(dto, PaneIdTestJsonContext.Default.StepRef);
        json.Should().Be("""{"stepId":"stepId-001"}""");
    }

    [Fact]
    public void StepId_Deserializes_FromBareString() {
        var dto = JsonSerializer.Deserialize("""{"stepId":"stepId_abc"}""", PaneIdTestJsonContext.Default.StepRef);
        dto.Should().NotBeNull();
        dto.StepId.Should().Be(StepId.From("stepId_abc"));
        var empty = JsonSerializer.Deserialize("""{"stepId":""}""", PaneIdTestJsonContext.Default.StepRef);
        empty.Should().NotBeNull();
        empty!.StepId.Should().Be(StepId.Empty);
        var nullJson = JsonSerializer.Deserialize("""{"stepId":null}""", PaneIdTestJsonContext.Default.StepRef);
        nullJson.Should().NotBeNull();
        nullJson!.StepId.Should().Be(StepId.Empty);
    }

    [Fact]
    public void StepId_NonStringJson_Throws() {
        var nonString = () => JsonSerializer.Deserialize("""{"stepId":123}""", PaneIdTestJsonContext.Default.StepRef);
        nonString.Should().Throw<JsonException>();
    }

    [Fact]
    public void StepId_FromParseTryParse_NormalizesBlank() {
        StepId.From(null).Should().Be(StepId.Empty);
        StepId.From("").Should().Be(StepId.Empty);
        StepId.Empty.Value.Should().Be("");
        StepId.Parse("stepId-x").ToString().Should().Be("stepId-x");
        var parseNull = () => StepId.Parse(null!);
        parseNull.Should().Throw<ArgumentNullException>();
        StepId.TryParse(null, out _).Should().BeFalse();
        StepId.TryParse("", out _).Should().BeFalse();
        StepId.TryParse("stepId-y", out var parsed).Should().BeTrue();
        parsed.Should().Be(StepId.From("stepId-y"));
    }

    internal sealed record AttachmentRef {
        public AttachmentId AttachmentId { get; init; } = AttachmentId.Empty;
    }

    [Fact]
    public void AttachmentId_Serializes_AsBareString() {
        var dto = new AttachmentRef { AttachmentId = AttachmentId.From("attachmentId-001") };
        var json = JsonSerializer.Serialize(dto, PaneIdTestJsonContext.Default.AttachmentRef);
        json.Should().Be("""{"attachmentId":"attachmentId-001"}""");
    }

    [Fact]
    public void AttachmentId_Deserializes_FromBareString() {
        var dto = JsonSerializer.Deserialize("""{"attachmentId":"attachmentId_abc"}""", PaneIdTestJsonContext.Default.AttachmentRef);
        dto.Should().NotBeNull();
        dto.AttachmentId.Should().Be(AttachmentId.From("attachmentId_abc"));
        var empty = JsonSerializer.Deserialize("""{"attachmentId":""}""", PaneIdTestJsonContext.Default.AttachmentRef);
        empty.Should().NotBeNull();
        empty!.AttachmentId.Should().Be(AttachmentId.Empty);
        var nullJson = JsonSerializer.Deserialize("""{"attachmentId":null}""", PaneIdTestJsonContext.Default.AttachmentRef);
        nullJson.Should().NotBeNull();
        nullJson!.AttachmentId.Should().Be(AttachmentId.Empty);
    }

    [Fact]
    public void AttachmentId_NonStringJson_Throws() {
        var nonString = () => JsonSerializer.Deserialize("""{"attachmentId":123}""", PaneIdTestJsonContext.Default.AttachmentRef);
        nonString.Should().Throw<JsonException>();
    }

    [Fact]
    public void AttachmentId_FromParseTryParse_NormalizesBlank() {
        AttachmentId.From(null).Should().Be(AttachmentId.Empty);
        AttachmentId.From("").Should().Be(AttachmentId.Empty);
        AttachmentId.Empty.Value.Should().Be("");
        AttachmentId.Parse("attachmentId-x").ToString().Should().Be("attachmentId-x");
        var parseNull = () => AttachmentId.Parse(null!);
        parseNull.Should().Throw<ArgumentNullException>();
        AttachmentId.TryParse(null, out _).Should().BeFalse();
        AttachmentId.TryParse("", out _).Should().BeFalse();
        AttachmentId.TryParse("attachmentId-y", out var parsed).Should().BeTrue();
        parsed.Should().Be(AttachmentId.From("attachmentId-y"));
    }

    internal sealed record WorkspaceRef {
        public WorkspaceId WorkspaceId { get; init; } = WorkspaceId.Empty;
    }

    [Fact]
    public void WorkspaceId_Serializes_AsBareString() {
        var dto = new WorkspaceRef { WorkspaceId = WorkspaceId.From("workspaceId-001") };
        var json = JsonSerializer.Serialize(dto, PaneIdTestJsonContext.Default.WorkspaceRef);
        json.Should().Be("""{"workspaceId":"workspaceId-001"}""");
    }

    [Fact]
    public void WorkspaceId_Deserializes_FromBareString() {
        var dto = JsonSerializer.Deserialize("""{"workspaceId":"workspaceId_abc"}""", PaneIdTestJsonContext.Default.WorkspaceRef);
        dto.Should().NotBeNull();
        dto.WorkspaceId.Should().Be(WorkspaceId.From("workspaceId_abc"));
        var empty = JsonSerializer.Deserialize("""{"workspaceId":""}""", PaneIdTestJsonContext.Default.WorkspaceRef);
        empty.Should().NotBeNull();
        empty!.WorkspaceId.Should().Be(WorkspaceId.Empty);
        var nullJson = JsonSerializer.Deserialize("""{"workspaceId":null}""", PaneIdTestJsonContext.Default.WorkspaceRef);
        nullJson.Should().NotBeNull();
        nullJson!.WorkspaceId.Should().Be(WorkspaceId.Empty);
    }

    [Fact]
    public void WorkspaceId_NonStringJson_Throws() {
        var nonString = () => JsonSerializer.Deserialize("""{"workspaceId":123}""", PaneIdTestJsonContext.Default.WorkspaceRef);
        nonString.Should().Throw<JsonException>();
    }

    [Fact]
    public void WorkspaceId_FromParseTryParse_NormalizesBlank() {
        WorkspaceId.From(null).Should().Be(WorkspaceId.Empty);
        WorkspaceId.From("").Should().Be(WorkspaceId.Empty);
        WorkspaceId.Empty.Value.Should().Be("");
        WorkspaceId.Parse("workspaceId-x").ToString().Should().Be("workspaceId-x");
        var parseNull = () => WorkspaceId.Parse(null!);
        parseNull.Should().Throw<ArgumentNullException>();
        WorkspaceId.TryParse(null, out _).Should().BeFalse();
        WorkspaceId.TryParse("", out _).Should().BeFalse();
        WorkspaceId.TryParse("workspaceId-y", out var parsed).Should().BeTrue();
        parsed.Should().Be(WorkspaceId.From("workspaceId-y"));
    }

    internal sealed record DeviceRef {
        public DeviceId DeviceId { get; init; } = DeviceId.Empty;
    }

    [Fact]
    public void DeviceId_Serializes_AsBareString() {
        var dto = new DeviceRef { DeviceId = DeviceId.From("deviceId-001") };
        var json = JsonSerializer.Serialize(dto, PaneIdTestJsonContext.Default.DeviceRef);
        json.Should().Be("""{"deviceId":"deviceId-001"}""");
    }

    [Fact]
    public void DeviceId_Deserializes_FromBareString() {
        var dto = JsonSerializer.Deserialize("""{"deviceId":"deviceId_abc"}""", PaneIdTestJsonContext.Default.DeviceRef);
        dto.Should().NotBeNull();
        dto.DeviceId.Should().Be(DeviceId.From("deviceId_abc"));
        var empty = JsonSerializer.Deserialize("""{"deviceId":""}""", PaneIdTestJsonContext.Default.DeviceRef);
        empty.Should().NotBeNull();
        empty!.DeviceId.Should().Be(DeviceId.Empty);
        var nullJson = JsonSerializer.Deserialize("""{"deviceId":null}""", PaneIdTestJsonContext.Default.DeviceRef);
        nullJson.Should().NotBeNull();
        nullJson!.DeviceId.Should().Be(DeviceId.Empty);
    }

    [Fact]
    public void DeviceId_NonStringJson_Throws() {
        var nonString = () => JsonSerializer.Deserialize("""{"deviceId":123}""", PaneIdTestJsonContext.Default.DeviceRef);
        nonString.Should().Throw<JsonException>();
    }

    [Fact]
    public void DeviceId_FromParseTryParse_NormalizesBlank() {
        DeviceId.From(null).Should().Be(DeviceId.Empty);
        DeviceId.From("").Should().Be(DeviceId.Empty);
        DeviceId.Empty.Value.Should().Be("");
        DeviceId.Parse("deviceId-x").ToString().Should().Be("deviceId-x");
        var parseNull = () => DeviceId.Parse(null!);
        parseNull.Should().Throw<ArgumentNullException>();
        DeviceId.TryParse(null, out _).Should().BeFalse();
        DeviceId.TryParse("", out _).Should().BeFalse();
        DeviceId.TryParse("deviceId-y", out var parsed).Should().BeTrue();
        parsed.Should().Be(DeviceId.From("deviceId-y"));
    }

    internal sealed record SecretRef {
        public SecretId SecretId { get; init; } = SecretId.Empty;
    }

    [Fact]
    public void SecretId_Serializes_AsBareString() {
        var dto = new SecretRef { SecretId = SecretId.From("secretId-001") };
        var json = JsonSerializer.Serialize(dto, PaneIdTestJsonContext.Default.SecretRef);
        json.Should().Be("""{"secretId":"secretId-001"}""");
    }

    [Fact]
    public void SecretId_Deserializes_FromBareString() {
        var dto = JsonSerializer.Deserialize("""{"secretId":"secretId_abc"}""", PaneIdTestJsonContext.Default.SecretRef);
        dto.Should().NotBeNull();
        dto.SecretId.Should().Be(SecretId.From("secretId_abc"));
        var empty = JsonSerializer.Deserialize("""{"secretId":""}""", PaneIdTestJsonContext.Default.SecretRef);
        empty.Should().NotBeNull();
        empty!.SecretId.Should().Be(SecretId.Empty);
        var nullJson = JsonSerializer.Deserialize("""{"secretId":null}""", PaneIdTestJsonContext.Default.SecretRef);
        nullJson.Should().NotBeNull();
        nullJson!.SecretId.Should().Be(SecretId.Empty);
    }

    [Fact]
    public void SecretId_NonStringJson_Throws() {
        var nonString = () => JsonSerializer.Deserialize("""{"secretId":123}""", PaneIdTestJsonContext.Default.SecretRef);
        nonString.Should().Throw<JsonException>();
    }

    [Fact]
    public void SecretId_FromParseTryParse_NormalizesBlank() {
        SecretId.From(null).Should().Be(SecretId.Empty);
        SecretId.From("").Should().Be(SecretId.Empty);
        SecretId.Empty.Value.Should().Be("");
        SecretId.Parse("secretId-x").ToString().Should().Be("secretId-x");
        var parseNull = () => SecretId.Parse(null!);
        parseNull.Should().Throw<ArgumentNullException>();
        SecretId.TryParse(null, out _).Should().BeFalse();
        SecretId.TryParse("", out _).Should().BeFalse();
        SecretId.TryParse("secretId-y", out var parsed).Should().BeTrue();
        parsed.Should().Be(SecretId.From("secretId-y"));
    }

    internal sealed record PluginRef {
        public PluginId PluginId { get; init; } = PluginId.Empty;
    }

    [Fact]
    public void PluginId_Serializes_AsBareString() {
        var dto = new PluginRef { PluginId = PluginId.From("pluginId-001") };
        var json = JsonSerializer.Serialize(dto, PaneIdTestJsonContext.Default.PluginRef);
        json.Should().Be("""{"pluginId":"pluginId-001"}""");
    }

    [Fact]
    public void PluginId_Deserializes_FromBareString() {
        var dto = JsonSerializer.Deserialize("""{"pluginId":"pluginId_abc"}""", PaneIdTestJsonContext.Default.PluginRef);
        dto.Should().NotBeNull();
        dto.PluginId.Should().Be(PluginId.From("pluginId_abc"));
        var empty = JsonSerializer.Deserialize("""{"pluginId":""}""", PaneIdTestJsonContext.Default.PluginRef);
        empty.Should().NotBeNull();
        empty!.PluginId.Should().Be(PluginId.Empty);
        var nullJson = JsonSerializer.Deserialize("""{"pluginId":null}""", PaneIdTestJsonContext.Default.PluginRef);
        nullJson.Should().NotBeNull();
        nullJson!.PluginId.Should().Be(PluginId.Empty);
    }

    [Fact]
    public void PluginId_NonStringJson_Throws() {
        var nonString = () => JsonSerializer.Deserialize("""{"pluginId":123}""", PaneIdTestJsonContext.Default.PluginRef);
        nonString.Should().Throw<JsonException>();
    }

    [Fact]
    public void PluginId_FromParseTryParse_NormalizesBlank() {
        PluginId.From(null).Should().Be(PluginId.Empty);
        PluginId.From("").Should().Be(PluginId.Empty);
        PluginId.Empty.Value.Should().Be("");
        PluginId.Parse("pluginId-x").ToString().Should().Be("pluginId-x");
        var parseNull = () => PluginId.Parse(null!);
        parseNull.Should().Throw<ArgumentNullException>();
        PluginId.TryParse(null, out _).Should().BeFalse();
        PluginId.TryParse("", out _).Should().BeFalse();
        PluginId.TryParse("pluginId-y", out var parsed).Should().BeTrue();
        parsed.Should().Be(PluginId.From("pluginId-y"));
    }

    internal sealed record MemoryRef {
        public MemoryId MemoryId { get; init; } = MemoryId.Empty;
    }

    [Fact]
    public void MemoryId_Serializes_AsBareString() {
        var dto = new MemoryRef { MemoryId = MemoryId.From("memoryId-001") };
        var json = JsonSerializer.Serialize(dto, PaneIdTestJsonContext.Default.MemoryRef);
        json.Should().Be("""{"memoryId":"memoryId-001"}""");
    }

    [Fact]
    public void MemoryId_Deserializes_FromBareString() {
        var dto = JsonSerializer.Deserialize("""{"memoryId":"memoryId_abc"}""", PaneIdTestJsonContext.Default.MemoryRef);
        dto.Should().NotBeNull();
        dto.MemoryId.Should().Be(MemoryId.From("memoryId_abc"));
        var empty = JsonSerializer.Deserialize("""{"memoryId":""}""", PaneIdTestJsonContext.Default.MemoryRef);
        empty.Should().NotBeNull();
        empty!.MemoryId.Should().Be(MemoryId.Empty);
        var nullJson = JsonSerializer.Deserialize("""{"memoryId":null}""", PaneIdTestJsonContext.Default.MemoryRef);
        nullJson.Should().NotBeNull();
        nullJson!.MemoryId.Should().Be(MemoryId.Empty);
    }

    [Fact]
    public void MemoryId_NonStringJson_Throws() {
        var nonString = () => JsonSerializer.Deserialize("""{"memoryId":123}""", PaneIdTestJsonContext.Default.MemoryRef);
        nonString.Should().Throw<JsonException>();
    }

    [Fact]
    public void MemoryId_FromParseTryParse_NormalizesBlank() {
        MemoryId.From(null).Should().Be(MemoryId.Empty);
        MemoryId.From("").Should().Be(MemoryId.Empty);
        MemoryId.Empty.Value.Should().Be("");
        MemoryId.Parse("memoryId-x").ToString().Should().Be("memoryId-x");
        var parseNull = () => MemoryId.Parse(null!);
        parseNull.Should().Throw<ArgumentNullException>();
        MemoryId.TryParse(null, out _).Should().BeFalse();
        MemoryId.TryParse("", out _).Should().BeFalse();
        MemoryId.TryParse("memoryId-y", out var parsed).Should().BeTrue();
        parsed.Should().Be(MemoryId.From("memoryId-y"));
    }

    internal sealed record TodoRef {
        public TodoId TodoId { get; init; } = TodoId.Empty;
    }

    [Fact]
    public void TodoId_Serializes_AsBareString() {
        var dto = new TodoRef { TodoId = TodoId.From("todoId-001") };
        var json = JsonSerializer.Serialize(dto, PaneIdTestJsonContext.Default.TodoRef);
        json.Should().Be("""{"todoId":"todoId-001"}""");
    }

    [Fact]
    public void TodoId_Deserializes_FromBareString() {
        var dto = JsonSerializer.Deserialize("""{"todoId":"todoId_abc"}""", PaneIdTestJsonContext.Default.TodoRef);
        dto.Should().NotBeNull();
        dto.TodoId.Should().Be(TodoId.From("todoId_abc"));
        var empty = JsonSerializer.Deserialize("""{"todoId":""}""", PaneIdTestJsonContext.Default.TodoRef);
        empty.Should().NotBeNull();
        empty!.TodoId.Should().Be(TodoId.Empty);
        var nullJson = JsonSerializer.Deserialize("""{"todoId":null}""", PaneIdTestJsonContext.Default.TodoRef);
        nullJson.Should().NotBeNull();
        nullJson!.TodoId.Should().Be(TodoId.Empty);
    }

    [Fact]
    public void TodoId_NonStringJson_Throws() {
        var nonString = () => JsonSerializer.Deserialize("""{"todoId":123}""", PaneIdTestJsonContext.Default.TodoRef);
        nonString.Should().Throw<JsonException>();
    }

    [Fact]
    public void TodoId_FromParseTryParse_NormalizesBlank() {
        TodoId.From(null).Should().Be(TodoId.Empty);
        TodoId.From("").Should().Be(TodoId.Empty);
        TodoId.Empty.Value.Should().Be("");
        TodoId.Parse("todoId-x").ToString().Should().Be("todoId-x");
        var parseNull = () => TodoId.Parse(null!);
        parseNull.Should().Throw<ArgumentNullException>();
        TodoId.TryParse(null, out _).Should().BeFalse();
        TodoId.TryParse("", out _).Should().BeFalse();
        TodoId.TryParse("todoId-y", out var parsed).Should().BeTrue();
        parsed.Should().Be(TodoId.From("todoId-y"));
    }

    internal sealed record ProcessRef {
        public ProcessId ProcessId { get; init; } = ProcessId.Empty;
    }

    [Fact]
    public void ProcessId_Serializes_AsBareString() {
        var dto = new ProcessRef { ProcessId = ProcessId.From("processId-001") };
        var json = JsonSerializer.Serialize(dto, PaneIdTestJsonContext.Default.ProcessRef);
        json.Should().Be("""{"processId":"processId-001"}""");
    }

    [Fact]
    public void ProcessId_Deserializes_FromBareString() {
        var dto = JsonSerializer.Deserialize("""{"processId":"processId_abc"}""", PaneIdTestJsonContext.Default.ProcessRef);
        dto.Should().NotBeNull();
        dto.ProcessId.Should().Be(ProcessId.From("processId_abc"));
        var empty = JsonSerializer.Deserialize("""{"processId":""}""", PaneIdTestJsonContext.Default.ProcessRef);
        empty.Should().NotBeNull();
        empty!.ProcessId.Should().Be(ProcessId.Empty);
        var nullJson = JsonSerializer.Deserialize("""{"processId":null}""", PaneIdTestJsonContext.Default.ProcessRef);
        nullJson.Should().NotBeNull();
        nullJson!.ProcessId.Should().Be(ProcessId.Empty);
    }

    [Fact]
    public void ProcessId_NonStringJson_Throws() {
        var nonString = () => JsonSerializer.Deserialize("""{"processId":123}""", PaneIdTestJsonContext.Default.ProcessRef);
        nonString.Should().Throw<JsonException>();
    }

    [Fact]
    public void ProcessId_FromParseTryParse_NormalizesBlank() {
        ProcessId.From(null).Should().Be(ProcessId.Empty);
        ProcessId.From("").Should().Be(ProcessId.Empty);
        ProcessId.Empty.Value.Should().Be("");
        ProcessId.Parse("processId-x").ToString().Should().Be("processId-x");
        var parseNull = () => ProcessId.Parse(null!);
        parseNull.Should().Throw<ArgumentNullException>();
        ProcessId.TryParse(null, out _).Should().BeFalse();
        ProcessId.TryParse("", out _).Should().BeFalse();
        ProcessId.TryParse("processId-y", out var parsed).Should().BeTrue();
        parsed.Should().Be(ProcessId.From("processId-y"));
    }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(TypedIdJsonContractTests.PaneRef))]
[JsonSerializable(typeof(TypedIdJsonContractTests.GoalRef))]
[JsonSerializable(typeof(TypedIdJsonContractTests.TeammateRef))]
[JsonSerializable(typeof(TypedIdJsonContractTests.ForkRef))]
[JsonSerializable(typeof(TypedIdJsonContractTests.TeamRef))]
[JsonSerializable(typeof(TypedIdJsonContractTests.TaskRef))]
[JsonSerializable(typeof(TypedIdJsonContractTests.AgentRef))]
[JsonSerializable(typeof(TypedIdJsonContractTests.SessionRef))]
[JsonSerializable(typeof(TypedIdJsonContractTests.ExecutionRef))]
[JsonSerializable(typeof(TypedIdJsonContractTests.ToolUseRef))]
[JsonSerializable(typeof(TypedIdJsonContractTests.ToolCallRef))]
[JsonSerializable(typeof(TypedIdJsonContractTests.SandboxRef))]
[JsonSerializable(typeof(TypedIdJsonContractTests.QueryRef))]
[JsonSerializable(typeof(TypedIdJsonContractTests.RequestRef))]
[JsonSerializable(typeof(TypedIdJsonContractTests.ClientRef))]
[JsonSerializable(typeof(TypedIdJsonContractTests.BuildRef))]
[JsonSerializable(typeof(TypedIdJsonContractTests.WorkflowRef))]
[JsonSerializable(typeof(TypedIdJsonContractTests.SpanRef))]
[JsonSerializable(typeof(TypedIdJsonContractTests.EnvironmentRef))]
[JsonSerializable(typeof(TypedIdJsonContractTests.SceneRef))]
[JsonSerializable(typeof(TypedIdJsonContractTests.MessageRef))]
[JsonSerializable(typeof(TypedIdJsonContractTests.ChunkRef))]
[JsonSerializable(typeof(TypedIdJsonContractTests.HookRef))]
[JsonSerializable(typeof(TypedIdJsonContractTests.TraceRef))]
[JsonSerializable(typeof(TypedIdJsonContractTests.WorkRef))]
[JsonSerializable(typeof(TypedIdJsonContractTests.NodeRef))]
[JsonSerializable(typeof(TypedIdJsonContractTests.ActorRef))]
[JsonSerializable(typeof(TypedIdJsonContractTests.WorkerRef))]
[JsonSerializable(typeof(TypedIdJsonContractTests.TargetRef))]
[JsonSerializable(typeof(TypedIdJsonContractTests.StepRef))]
[JsonSerializable(typeof(TypedIdJsonContractTests.AttachmentRef))]
[JsonSerializable(typeof(TypedIdJsonContractTests.WorkspaceRef))]
[JsonSerializable(typeof(TypedIdJsonContractTests.DeviceRef))]
[JsonSerializable(typeof(TypedIdJsonContractTests.SecretRef))]
[JsonSerializable(typeof(TypedIdJsonContractTests.PluginRef))]
[JsonSerializable(typeof(TypedIdJsonContractTests.MemoryRef))]
[JsonSerializable(typeof(TypedIdJsonContractTests.TodoRef))]
[JsonSerializable(typeof(TypedIdJsonContractTests.ProcessRef))]
[JsonSerializable(typeof(TypedIdJsonContractTests.DagNodeRef))]
[JsonSerializable(typeof(TypedIdJsonContractTests.DagEdgeRef))]
[JsonSerializable(typeof(TypedIdJsonContractTests.ClaimRef))]
[JsonSerializable(typeof(TypedIdJsonContractTests.EvidenceRef))]
[JsonSerializable(typeof(TypedIdJsonContractTests.FragmentRef))]
[JsonSerializable(typeof(TypedIdJsonContractTests.SourceItemRef))]
[JsonSerializable(typeof(TypedIdJsonContractTests.ExperimentRef))]
[JsonSerializable(typeof(TypedIdJsonContractTests.RecommendationRef))]
[JsonSerializable(typeof(TypedIdJsonContractTests.OptionRef))]
[JsonSerializable(typeof(TypedIdJsonContractTests.EvaluationRef))]
[JsonSerializable(typeof(TypedIdJsonContractTests.WatchRef))]
[JsonSerializable(typeof(TypedIdJsonContractTests.HandleRef))]
[JsonSerializable(typeof(TypedIdJsonContractTests.CellRef))]
[JsonSerializable(typeof(TypedIdJsonContractTests.FoldRef))]
[JsonSerializable(typeof(TypedIdJsonContractTests.DToTStateRef))]
[JsonSerializable(typeof(TypedIdJsonContractTests.BridgeRef))]
[JsonSerializable(typeof(TypedIdJsonContractTests.BridgeSessionRef))]
[JsonSerializable(typeof(TypedIdJsonContractTests.CompatRef))]
[JsonSerializable(typeof(TypedIdJsonContractTests.ForwardRef))]
[JsonSerializable(typeof(TypedIdJsonContractTests.PeerRef))]
[JsonSerializable(typeof(TypedIdJsonContractTests.MonitorRef))]
[JsonSerializable(typeof(TypedIdJsonContractTests.TicketRef))]
[JsonSerializable(typeof(TypedIdJsonContractTests.ConnectionRef))]
[JsonSerializable(typeof(TypedIdJsonContractTests.TriggerRef))]
[JsonSerializable(typeof(TypedIdJsonContractTests.GrantRef))]
[JsonSerializable(typeof(TypedIdJsonContractTests.ProjectRef))]
[JsonSerializable(typeof(TypedIdJsonContractTests.ContentRef))]
[JsonSerializable(typeof(TypedIdJsonContractTests.ExploreRef))]
[JsonSerializable(typeof(TypedIdJsonContractTests.MapRef))]
[JsonSerializable(typeof(TypedIdJsonContractTests.PatientRef))]
[JsonSerializable(typeof(TypedIdJsonContractTests.PersistRef))]
[JsonSerializable(typeof(TypedIdJsonContractTests.ReminderRef))]
[JsonSerializable(typeof(TypedIdJsonContractTests.ReportRef))]
[JsonSerializable(typeof(TypedIdJsonContractTests.SegmentRef))]
[JsonSerializable(typeof(TypedIdJsonContractTests.StageRef))]
[JsonSerializable(typeof(TypedIdJsonContractTests.BeeNodeRef))]
[JsonSerializable(typeof(TypedIdJsonContractTests.ElicitationRef))]
[JsonSerializable(typeof(TypedIdJsonContractTests.RootMapRef))]
[JsonSerializable(typeof(TypedIdJsonContractTests.ArchiveRef))]
[JsonSerializable(typeof(TypedIdJsonContractTests.HandoffRef))]
[JsonSerializable(typeof(TypedIdJsonContractTests.CompactRunRef))]
[JsonSerializable(typeof(TypedIdJsonContractTests.PlanRef))]
[JsonSerializable(typeof(TypedIdJsonContractTests.ContextNodeRef))]
internal partial class PaneIdTestJsonContext : JsonSerializerContext;
