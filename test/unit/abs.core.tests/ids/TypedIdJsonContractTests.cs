namespace Abs.Tests.Ids;

/// <summary>
/// 强类型 ID 的 JSON 线上契约 — 必须与历史裸字符串字段兼容（AOT 源码生成上下文）。
/// </summary>
public sealed class TypedIdJsonContractTests {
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
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(TypedIdJsonContractTests.PaneRef))]
[JsonSerializable(typeof(TypedIdJsonContractTests.GoalRef))]
internal partial class PaneIdTestJsonContext : JsonSerializerContext;