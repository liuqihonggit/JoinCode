namespace Abs.Tests.Ids;

/// <summary>
/// 强类型 ID 的 JSON 线上契约（分卷）：<see cref="TypedIdJsonContractTests"/> 的 partial 定义。
/// </summary>
public sealed partial class TypedIdJsonContractTests {
    internal sealed record RootMapRef {
        public RootMapId Id { get; init; }
        public RootMapId? OptionalId { get; init; }
    }

    [Fact]
    public void RootMapId_Serializes_AsBareString() {
        var dto = new RootMapRef { Id = RootMapId.From("root-map-1") };
        var json = JsonSerializer.Serialize(dto, PaneIdTestJsonContext.Default.RootMapRef);
        json.Should().Be("""{"id":"root-map-1","optionalId":null}""");
    }

    [Fact]
    public void RootMapId_Deserializes_FromBareString() {
        var dto = JsonSerializer.Deserialize("""{"id":"root-map-2","optionalId":"root-map-3"}""", PaneIdTestJsonContext.Default.RootMapRef);
        dto.Should().NotBeNull();
        dto.Id.Should().Be(RootMapId.From("root-map-2"));
        dto.OptionalId.Should().Be(RootMapId.From("root-map-3"));
    }

    [Fact]
    public void RootMapId_Null_Deserializes_ToEmpty() {
        var dto = JsonSerializer.Deserialize("""{"id":null}""", PaneIdTestJsonContext.Default.RootMapRef);
        dto.Should().NotBeNull();
        dto.Id.IsEmpty.Should().BeTrue();
        dto.Id.Should().Be(RootMapId.Empty);
    }

    [Fact]
    public void RootMapId_NullAndEmpty_AreEquivalent() {
        RootMapId.From(null).Should().Be(RootMapId.Empty);
        RootMapId.From("").Should().Be(RootMapId.Empty);
        RootMapId.Parse("root-map-4").Value.Should().Be("root-map-4");
        RootMapId.TryParse(null, out _).Should().BeFalse();
        RootMapId.TryParse("root-map-5", out var parsed).Should().BeTrue();
        parsed.Value.Should().Be("root-map-5");
    }


    internal sealed record ArchiveRef {
        public ArchiveId Id { get; init; }
        public ArchiveId? OptionalId { get; init; }
    }

    [Fact]
    public void ArchiveId_Serializes_AsBareString() {
        var dto = new ArchiveRef { Id = ArchiveId.From("archive-1") };
        var json = JsonSerializer.Serialize(dto, PaneIdTestJsonContext.Default.ArchiveRef);
        json.Should().Be("""{"id":"archive-1","optionalId":null}""");
    }

    [Fact]
    public void ArchiveId_Deserializes_FromBareString() {
        var dto = JsonSerializer.Deserialize("""{"id":"archive-2","optionalId":"archive-3"}""", PaneIdTestJsonContext.Default.ArchiveRef);
        dto.Should().NotBeNull();
        dto.Id.Should().Be(ArchiveId.From("archive-2"));
        dto.OptionalId.Should().Be(ArchiveId.From("archive-3"));
    }

    [Fact]
    public void ArchiveId_Null_Deserializes_ToEmpty() {
        var dto = JsonSerializer.Deserialize("""{"id":null}""", PaneIdTestJsonContext.Default.ArchiveRef);
        dto.Should().NotBeNull();
        dto.Id.IsEmpty.Should().BeTrue();
        dto.Id.Should().Be(ArchiveId.Empty);
    }

    [Fact]
    public void ArchiveId_NullAndEmpty_AreEquivalent() {
        ArchiveId.From(null).Should().Be(ArchiveId.Empty);
        ArchiveId.From("").Should().Be(ArchiveId.Empty);
        ArchiveId.Parse("archive-4").Value.Should().Be("archive-4");
        ArchiveId.TryParse(null, out _).Should().BeFalse();
        ArchiveId.TryParse("archive-5", out var parsed).Should().BeTrue();
        parsed.Value.Should().Be("archive-5");
    }


    internal sealed record HandoffRef {
        public HandoffId Id { get; init; }
        public HandoffId? OptionalId { get; init; }
    }

    [Fact]
    public void HandoffId_Serializes_AsBareString() {
        var dto = new HandoffRef { Id = HandoffId.From("handoff-1") };
        var json = JsonSerializer.Serialize(dto, PaneIdTestJsonContext.Default.HandoffRef);
        json.Should().Be("""{"id":"handoff-1","optionalId":null}""");
    }

    [Fact]
    public void HandoffId_Deserializes_FromBareString() {
        var dto = JsonSerializer.Deserialize("""{"id":"handoff-2","optionalId":"handoff-3"}""", PaneIdTestJsonContext.Default.HandoffRef);
        dto.Should().NotBeNull();
        dto.Id.Should().Be(HandoffId.From("handoff-2"));
        dto.OptionalId.Should().Be(HandoffId.From("handoff-3"));
    }

    [Fact]
    public void HandoffId_Null_Deserializes_ToEmpty() {
        var dto = JsonSerializer.Deserialize("""{"id":null}""", PaneIdTestJsonContext.Default.HandoffRef);
        dto.Should().NotBeNull();
        dto.Id.IsEmpty.Should().BeTrue();
        dto.Id.Should().Be(HandoffId.Empty);
    }

    [Fact]
    public void HandoffId_NullAndEmpty_AreEquivalent() {
        HandoffId.From(null).Should().Be(HandoffId.Empty);
        HandoffId.From("").Should().Be(HandoffId.Empty);
        HandoffId.Parse("handoff-4").Value.Should().Be("handoff-4");
        HandoffId.TryParse(null, out _).Should().BeFalse();
        HandoffId.TryParse("handoff-5", out var parsed).Should().BeTrue();
        parsed.Value.Should().Be("handoff-5");
    }


    internal sealed record CompactRunRef {
        public CompactRunId Id { get; init; }
        public CompactRunId? OptionalId { get; init; }
    }

    [Fact]
    public void CompactRunId_Serializes_AsBareString() {
        var dto = new CompactRunRef { Id = CompactRunId.From("compact-run-1") };
        var json = JsonSerializer.Serialize(dto, PaneIdTestJsonContext.Default.CompactRunRef);
        json.Should().Be("""{"id":"compact-run-1","optionalId":null}""");
    }

    [Fact]
    public void CompactRunId_Deserializes_FromBareString() {
        var dto = JsonSerializer.Deserialize("""{"id":"compact-run-2","optionalId":"compact-run-3"}""", PaneIdTestJsonContext.Default.CompactRunRef);
        dto.Should().NotBeNull();
        dto.Id.Should().Be(CompactRunId.From("compact-run-2"));
        dto.OptionalId.Should().Be(CompactRunId.From("compact-run-3"));
    }

    [Fact]
    public void CompactRunId_Null_Deserializes_ToEmpty() {
        var dto = JsonSerializer.Deserialize("""{"id":null}""", PaneIdTestJsonContext.Default.CompactRunRef);
        dto.Should().NotBeNull();
        dto.Id.IsEmpty.Should().BeTrue();
        dto.Id.Should().Be(CompactRunId.Empty);
    }

    [Fact]
    public void CompactRunId_NullAndEmpty_AreEquivalent() {
        CompactRunId.From(null).Should().Be(CompactRunId.Empty);
        CompactRunId.From("").Should().Be(CompactRunId.Empty);
        CompactRunId.Parse("compact-run-4").Value.Should().Be("compact-run-4");
        CompactRunId.TryParse(null, out _).Should().BeFalse();
        CompactRunId.TryParse("compact-run-5", out var parsed).Should().BeTrue();
        parsed.Value.Should().Be("compact-run-5");
    }


    internal sealed record PlanRef {
        public PlanId Id { get; init; }
        public PlanId? OptionalId { get; init; }
    }

    [Fact]
    public void PlanId_Serializes_AsBareString() {
        var dto = new PlanRef { Id = PlanId.From("plan-1") };
        var json = JsonSerializer.Serialize(dto, PaneIdTestJsonContext.Default.PlanRef);
        json.Should().Be("""{"id":"plan-1","optionalId":null}""");
    }

    [Fact]
    public void PlanId_Deserializes_FromBareString() {
        var dto = JsonSerializer.Deserialize("""{"id":"plan-2","optionalId":"plan-3"}""", PaneIdTestJsonContext.Default.PlanRef);
        dto.Should().NotBeNull();
        dto.Id.Should().Be(PlanId.From("plan-2"));
        dto.OptionalId.Should().Be(PlanId.From("plan-3"));
    }

    [Fact]
    public void PlanId_Null_Deserializes_ToEmpty() {
        var dto = JsonSerializer.Deserialize("""{"id":null}""", PaneIdTestJsonContext.Default.PlanRef);
        dto.Should().NotBeNull();
        dto.Id.IsEmpty.Should().BeTrue();
        dto.Id.Should().Be(PlanId.Empty);
    }

    [Fact]
    public void PlanId_NullAndEmpty_AreEquivalent() {
        PlanId.From(null).Should().Be(PlanId.Empty);
        PlanId.From("").Should().Be(PlanId.Empty);
        PlanId.Parse("plan-4").Value.Should().Be("plan-4");
        PlanId.TryParse(null, out _).Should().BeFalse();
        PlanId.TryParse("plan-5", out var parsed).Should().BeTrue();
        parsed.Value.Should().Be("plan-5");
    }
}
