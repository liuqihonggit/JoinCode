namespace Abs.Tests.Ids;

/// <summary>
/// 强类型 ID 的 JSON 线上契约（分卷）：<see cref="TypedIdJsonContractTests"/> 的 partial 定义。
/// </summary>
public sealed partial class TypedIdJsonContractTests {
    internal sealed record DagNodeRef {
        public DagNodeId Id { get; init; }
        public DagNodeId? OptionalId { get; init; }
    }

    [Fact]
    public void DagNodeId_Serializes_AsBareString() {
        var dto = new DagNodeRef { Id = DagNodeId.From("dag-node-1") };
        var json = JsonSerializer.Serialize(dto, PaneIdTestJsonContext.Default.DagNodeRef);
        json.Should().Be("""{"id":"dag-node-1","optionalId":null}""");
    }

    [Fact]
    public void DagNodeId_Deserializes_FromBareString() {
        var dto = JsonSerializer.Deserialize("""{"id":"dag-node-2","optionalId":"dag-node-3"}""", PaneIdTestJsonContext.Default.DagNodeRef);
        dto.Should().NotBeNull();
        dto.Id.Should().Be(DagNodeId.From("dag-node-2"));
        dto.OptionalId.Should().Be(DagNodeId.From("dag-node-3"));
    }

    [Fact]
    public void DagNodeId_Null_Deserializes_ToEmpty() {
        var dto = JsonSerializer.Deserialize("""{"id":null}""", PaneIdTestJsonContext.Default.DagNodeRef);
        dto.Should().NotBeNull();
        dto.Id.IsEmpty.Should().BeTrue();
        dto.Id.Should().Be(DagNodeId.Empty);
    }

    [Fact]
    public void DagNodeId_NullAndEmpty_AreEquivalent() {
        DagNodeId.From(null).Should().Be(DagNodeId.Empty);
        DagNodeId.From("").Should().Be(DagNodeId.Empty);
        DagNodeId.Parse("dag-node-4").Value.Should().Be("dag-node-4");
        DagNodeId.TryParse(null, out _).Should().BeFalse();
        DagNodeId.TryParse("dag-node-5", out var parsed).Should().BeTrue();
        parsed.Value.Should().Be("dag-node-5");
    }


    internal sealed record DagEdgeRef {
        public DagEdgeId Id { get; init; }
        public DagEdgeId? OptionalId { get; init; }
    }

    [Fact]
    public void DagEdgeId_Serializes_AsBareString() {
        var dto = new DagEdgeRef { Id = DagEdgeId.From("dag-edge-1") };
        var json = JsonSerializer.Serialize(dto, PaneIdTestJsonContext.Default.DagEdgeRef);
        json.Should().Be("""{"id":"dag-edge-1","optionalId":null}""");
    }

    [Fact]
    public void DagEdgeId_Deserializes_FromBareString() {
        var dto = JsonSerializer.Deserialize("""{"id":"dag-edge-2","optionalId":"dag-edge-3"}""", PaneIdTestJsonContext.Default.DagEdgeRef);
        dto.Should().NotBeNull();
        dto.Id.Should().Be(DagEdgeId.From("dag-edge-2"));
        dto.OptionalId.Should().Be(DagEdgeId.From("dag-edge-3"));
    }

    [Fact]
    public void DagEdgeId_Null_Deserializes_ToEmpty() {
        var dto = JsonSerializer.Deserialize("""{"id":null}""", PaneIdTestJsonContext.Default.DagEdgeRef);
        dto.Should().NotBeNull();
        dto.Id.IsEmpty.Should().BeTrue();
        dto.Id.Should().Be(DagEdgeId.Empty);
    }

    [Fact]
    public void DagEdgeId_NullAndEmpty_AreEquivalent() {
        DagEdgeId.From(null).Should().Be(DagEdgeId.Empty);
        DagEdgeId.From("").Should().Be(DagEdgeId.Empty);
        DagEdgeId.Parse("dag-edge-4").Value.Should().Be("dag-edge-4");
        DagEdgeId.TryParse(null, out _).Should().BeFalse();
        DagEdgeId.TryParse("dag-edge-5", out var parsed).Should().BeTrue();
        parsed.Value.Should().Be("dag-edge-5");
    }


    internal sealed record ClaimRef {
        public ClaimId Id { get; init; }
        public ClaimId? OptionalId { get; init; }
    }

    [Fact]
    public void ClaimId_Serializes_AsBareString() {
        var dto = new ClaimRef { Id = ClaimId.From("claim-1") };
        var json = JsonSerializer.Serialize(dto, PaneIdTestJsonContext.Default.ClaimRef);
        json.Should().Be("""{"id":"claim-1","optionalId":null}""");
    }

    [Fact]
    public void ClaimId_Deserializes_FromBareString() {
        var dto = JsonSerializer.Deserialize("""{"id":"claim-2","optionalId":"claim-3"}""", PaneIdTestJsonContext.Default.ClaimRef);
        dto.Should().NotBeNull();
        dto.Id.Should().Be(ClaimId.From("claim-2"));
        dto.OptionalId.Should().Be(ClaimId.From("claim-3"));
    }

    [Fact]
    public void ClaimId_Null_Deserializes_ToEmpty() {
        var dto = JsonSerializer.Deserialize("""{"id":null}""", PaneIdTestJsonContext.Default.ClaimRef);
        dto.Should().NotBeNull();
        dto.Id.IsEmpty.Should().BeTrue();
        dto.Id.Should().Be(ClaimId.Empty);
    }

    [Fact]
    public void ClaimId_NullAndEmpty_AreEquivalent() {
        ClaimId.From(null).Should().Be(ClaimId.Empty);
        ClaimId.From("").Should().Be(ClaimId.Empty);
        ClaimId.Parse("claim-4").Value.Should().Be("claim-4");
        ClaimId.TryParse(null, out _).Should().BeFalse();
        ClaimId.TryParse("claim-5", out var parsed).Should().BeTrue();
        parsed.Value.Should().Be("claim-5");
    }


    internal sealed record EvidenceRef {
        public EvidenceId Id { get; init; }
        public EvidenceId? OptionalId { get; init; }
    }

    [Fact]
    public void EvidenceId_Serializes_AsBareString() {
        var dto = new EvidenceRef { Id = EvidenceId.From("evidence-1") };
        var json = JsonSerializer.Serialize(dto, PaneIdTestJsonContext.Default.EvidenceRef);
        json.Should().Be("""{"id":"evidence-1","optionalId":null}""");
    }

    [Fact]
    public void EvidenceId_Deserializes_FromBareString() {
        var dto = JsonSerializer.Deserialize("""{"id":"evidence-2","optionalId":"evidence-3"}""", PaneIdTestJsonContext.Default.EvidenceRef);
        dto.Should().NotBeNull();
        dto.Id.Should().Be(EvidenceId.From("evidence-2"));
        dto.OptionalId.Should().Be(EvidenceId.From("evidence-3"));
    }

    [Fact]
    public void EvidenceId_Null_Deserializes_ToEmpty() {
        var dto = JsonSerializer.Deserialize("""{"id":null}""", PaneIdTestJsonContext.Default.EvidenceRef);
        dto.Should().NotBeNull();
        dto.Id.IsEmpty.Should().BeTrue();
        dto.Id.Should().Be(EvidenceId.Empty);
    }

    [Fact]
    public void EvidenceId_NullAndEmpty_AreEquivalent() {
        EvidenceId.From(null).Should().Be(EvidenceId.Empty);
        EvidenceId.From("").Should().Be(EvidenceId.Empty);
        EvidenceId.Parse("evidence-4").Value.Should().Be("evidence-4");
        EvidenceId.TryParse(null, out _).Should().BeFalse();
        EvidenceId.TryParse("evidence-5", out var parsed).Should().BeTrue();
        parsed.Value.Should().Be("evidence-5");
    }


    internal sealed record FragmentRef {
        public FragmentId Id { get; init; }
        public FragmentId? OptionalId { get; init; }
    }

    [Fact]
    public void FragmentId_Serializes_AsBareString() {
        var dto = new FragmentRef { Id = FragmentId.From("fragment-1") };
        var json = JsonSerializer.Serialize(dto, PaneIdTestJsonContext.Default.FragmentRef);
        json.Should().Be("""{"id":"fragment-1","optionalId":null}""");
    }

    [Fact]
    public void FragmentId_Deserializes_FromBareString() {
        var dto = JsonSerializer.Deserialize("""{"id":"fragment-2","optionalId":"fragment-3"}""", PaneIdTestJsonContext.Default.FragmentRef);
        dto.Should().NotBeNull();
        dto.Id.Should().Be(FragmentId.From("fragment-2"));
        dto.OptionalId.Should().Be(FragmentId.From("fragment-3"));
    }

    [Fact]
    public void FragmentId_Null_Deserializes_ToEmpty() {
        var dto = JsonSerializer.Deserialize("""{"id":null}""", PaneIdTestJsonContext.Default.FragmentRef);
        dto.Should().NotBeNull();
        dto.Id.IsEmpty.Should().BeTrue();
        dto.Id.Should().Be(FragmentId.Empty);
    }

    [Fact]
    public void FragmentId_NullAndEmpty_AreEquivalent() {
        FragmentId.From(null).Should().Be(FragmentId.Empty);
        FragmentId.From("").Should().Be(FragmentId.Empty);
        FragmentId.Parse("fragment-4").Value.Should().Be("fragment-4");
        FragmentId.TryParse(null, out _).Should().BeFalse();
        FragmentId.TryParse("fragment-5", out var parsed).Should().BeTrue();
        parsed.Value.Should().Be("fragment-5");
    }


    internal sealed record SourceItemRef {
        public SourceItemId Id { get; init; }
        public SourceItemId? OptionalId { get; init; }
    }

    [Fact]
    public void SourceItemId_Serializes_AsBareString() {
        var dto = new SourceItemRef { Id = SourceItemId.From("source-item-1") };
        var json = JsonSerializer.Serialize(dto, PaneIdTestJsonContext.Default.SourceItemRef);
        json.Should().Be("""{"id":"source-item-1","optionalId":null}""");
    }

    [Fact]
    public void SourceItemId_Deserializes_FromBareString() {
        var dto = JsonSerializer.Deserialize("""{"id":"source-item-2","optionalId":"source-item-3"}""", PaneIdTestJsonContext.Default.SourceItemRef);
        dto.Should().NotBeNull();
        dto.Id.Should().Be(SourceItemId.From("source-item-2"));
        dto.OptionalId.Should().Be(SourceItemId.From("source-item-3"));
    }

    [Fact]
    public void SourceItemId_Null_Deserializes_ToEmpty() {
        var dto = JsonSerializer.Deserialize("""{"id":null}""", PaneIdTestJsonContext.Default.SourceItemRef);
        dto.Should().NotBeNull();
        dto.Id.IsEmpty.Should().BeTrue();
        dto.Id.Should().Be(SourceItemId.Empty);
    }

    [Fact]
    public void SourceItemId_NullAndEmpty_AreEquivalent() {
        SourceItemId.From(null).Should().Be(SourceItemId.Empty);
        SourceItemId.From("").Should().Be(SourceItemId.Empty);
        SourceItemId.Parse("source-item-4").Value.Should().Be("source-item-4");
        SourceItemId.TryParse(null, out _).Should().BeFalse();
        SourceItemId.TryParse("source-item-5", out var parsed).Should().BeTrue();
        parsed.Value.Should().Be("source-item-5");
    }


    internal sealed record ExperimentRef {
        public ExperimentId Id { get; init; }
        public ExperimentId? OptionalId { get; init; }
    }

    [Fact]
    public void ExperimentId_Serializes_AsBareString() {
        var dto = new ExperimentRef { Id = ExperimentId.From("experiment-1") };
        var json = JsonSerializer.Serialize(dto, PaneIdTestJsonContext.Default.ExperimentRef);
        json.Should().Be("""{"id":"experiment-1","optionalId":null}""");
    }

    [Fact]
    public void ExperimentId_Deserializes_FromBareString() {
        var dto = JsonSerializer.Deserialize("""{"id":"experiment-2","optionalId":"experiment-3"}""", PaneIdTestJsonContext.Default.ExperimentRef);
        dto.Should().NotBeNull();
        dto.Id.Should().Be(ExperimentId.From("experiment-2"));
        dto.OptionalId.Should().Be(ExperimentId.From("experiment-3"));
    }

    [Fact]
    public void ExperimentId_Null_Deserializes_ToEmpty() {
        var dto = JsonSerializer.Deserialize("""{"id":null}""", PaneIdTestJsonContext.Default.ExperimentRef);
        dto.Should().NotBeNull();
        dto.Id.IsEmpty.Should().BeTrue();
        dto.Id.Should().Be(ExperimentId.Empty);
    }

    [Fact]
    public void ExperimentId_NullAndEmpty_AreEquivalent() {
        ExperimentId.From(null).Should().Be(ExperimentId.Empty);
        ExperimentId.From("").Should().Be(ExperimentId.Empty);
        ExperimentId.Parse("experiment-4").Value.Should().Be("experiment-4");
        ExperimentId.TryParse(null, out _).Should().BeFalse();
        ExperimentId.TryParse("experiment-5", out var parsed).Should().BeTrue();
        parsed.Value.Should().Be("experiment-5");
    }


    internal sealed record RecommendationRef {
        public RecommendationId Id { get; init; }
        public RecommendationId? OptionalId { get; init; }
    }

    [Fact]
    public void RecommendationId_Serializes_AsBareString() {
        var dto = new RecommendationRef { Id = RecommendationId.From("recommendation-1") };
        var json = JsonSerializer.Serialize(dto, PaneIdTestJsonContext.Default.RecommendationRef);
        json.Should().Be("""{"id":"recommendation-1","optionalId":null}""");
    }

    [Fact]
    public void RecommendationId_Deserializes_FromBareString() {
        var dto = JsonSerializer.Deserialize("""{"id":"recommendation-2","optionalId":"recommendation-3"}""", PaneIdTestJsonContext.Default.RecommendationRef);
        dto.Should().NotBeNull();
        dto.Id.Should().Be(RecommendationId.From("recommendation-2"));
        dto.OptionalId.Should().Be(RecommendationId.From("recommendation-3"));
    }

    [Fact]
    public void RecommendationId_Null_Deserializes_ToEmpty() {
        var dto = JsonSerializer.Deserialize("""{"id":null}""", PaneIdTestJsonContext.Default.RecommendationRef);
        dto.Should().NotBeNull();
        dto.Id.IsEmpty.Should().BeTrue();
        dto.Id.Should().Be(RecommendationId.Empty);
    }

    [Fact]
    public void RecommendationId_NullAndEmpty_AreEquivalent() {
        RecommendationId.From(null).Should().Be(RecommendationId.Empty);
        RecommendationId.From("").Should().Be(RecommendationId.Empty);
        RecommendationId.Parse("recommendation-4").Value.Should().Be("recommendation-4");
        RecommendationId.TryParse(null, out _).Should().BeFalse();
        RecommendationId.TryParse("recommendation-5", out var parsed).Should().BeTrue();
        parsed.Value.Should().Be("recommendation-5");
    }


    internal sealed record OptionRef {
        public OptionId Id { get; init; }
        public OptionId? OptionalId { get; init; }
    }

    [Fact]
    public void OptionId_Serializes_AsBareString() {
        var dto = new OptionRef { Id = OptionId.From("option-1") };
        var json = JsonSerializer.Serialize(dto, PaneIdTestJsonContext.Default.OptionRef);
        json.Should().Be("""{"id":"option-1","optionalId":null}""");
    }

    [Fact]
    public void OptionId_Deserializes_FromBareString() {
        var dto = JsonSerializer.Deserialize("""{"id":"option-2","optionalId":"option-3"}""", PaneIdTestJsonContext.Default.OptionRef);
        dto.Should().NotBeNull();
        dto.Id.Should().Be(OptionId.From("option-2"));
        dto.OptionalId.Should().Be(OptionId.From("option-3"));
    }

    [Fact]
    public void OptionId_Null_Deserializes_ToEmpty() {
        var dto = JsonSerializer.Deserialize("""{"id":null}""", PaneIdTestJsonContext.Default.OptionRef);
        dto.Should().NotBeNull();
        dto.Id.IsEmpty.Should().BeTrue();
        dto.Id.Should().Be(OptionId.Empty);
    }

    [Fact]
    public void OptionId_NullAndEmpty_AreEquivalent() {
        OptionId.From(null).Should().Be(OptionId.Empty);
        OptionId.From("").Should().Be(OptionId.Empty);
        OptionId.Parse("option-4").Value.Should().Be("option-4");
        OptionId.TryParse(null, out _).Should().BeFalse();
        OptionId.TryParse("option-5", out var parsed).Should().BeTrue();
        parsed.Value.Should().Be("option-5");
    }


    internal sealed record EvaluationRef {
        public EvaluationId Id { get; init; }
        public EvaluationId? OptionalId { get; init; }
    }

    [Fact]
    public void EvaluationId_Serializes_AsBareString() {
        var dto = new EvaluationRef { Id = EvaluationId.From("evaluation-1") };
        var json = JsonSerializer.Serialize(dto, PaneIdTestJsonContext.Default.EvaluationRef);
        json.Should().Be("""{"id":"evaluation-1","optionalId":null}""");
    }

    [Fact]
    public void EvaluationId_Deserializes_FromBareString() {
        var dto = JsonSerializer.Deserialize("""{"id":"evaluation-2","optionalId":"evaluation-3"}""", PaneIdTestJsonContext.Default.EvaluationRef);
        dto.Should().NotBeNull();
        dto.Id.Should().Be(EvaluationId.From("evaluation-2"));
        dto.OptionalId.Should().Be(EvaluationId.From("evaluation-3"));
    }

    [Fact]
    public void EvaluationId_Null_Deserializes_ToEmpty() {
        var dto = JsonSerializer.Deserialize("""{"id":null}""", PaneIdTestJsonContext.Default.EvaluationRef);
        dto.Should().NotBeNull();
        dto.Id.IsEmpty.Should().BeTrue();
        dto.Id.Should().Be(EvaluationId.Empty);
    }

    [Fact]
    public void EvaluationId_NullAndEmpty_AreEquivalent() {
        EvaluationId.From(null).Should().Be(EvaluationId.Empty);
        EvaluationId.From("").Should().Be(EvaluationId.Empty);
        EvaluationId.Parse("evaluation-4").Value.Should().Be("evaluation-4");
        EvaluationId.TryParse(null, out _).Should().BeFalse();
        EvaluationId.TryParse("evaluation-5", out var parsed).Should().BeTrue();
        parsed.Value.Should().Be("evaluation-5");
    }


    internal sealed record WatchRef {
        public WatchId Id { get; init; }
        public WatchId? OptionalId { get; init; }
    }

    [Fact]
    public void WatchId_Serializes_AsBareString() {
        var dto = new WatchRef { Id = WatchId.From("watch-1") };
        var json = JsonSerializer.Serialize(dto, PaneIdTestJsonContext.Default.WatchRef);
        json.Should().Be("""{"id":"watch-1","optionalId":null}""");
    }

    [Fact]
    public void WatchId_Deserializes_FromBareString() {
        var dto = JsonSerializer.Deserialize("""{"id":"watch-2","optionalId":"watch-3"}""", PaneIdTestJsonContext.Default.WatchRef);
        dto.Should().NotBeNull();
        dto.Id.Should().Be(WatchId.From("watch-2"));
        dto.OptionalId.Should().Be(WatchId.From("watch-3"));
    }

    [Fact]
    public void WatchId_Null_Deserializes_ToEmpty() {
        var dto = JsonSerializer.Deserialize("""{"id":null}""", PaneIdTestJsonContext.Default.WatchRef);
        dto.Should().NotBeNull();
        dto.Id.IsEmpty.Should().BeTrue();
        dto.Id.Should().Be(WatchId.Empty);
    }

    [Fact]
    public void WatchId_NullAndEmpty_AreEquivalent() {
        WatchId.From(null).Should().Be(WatchId.Empty);
        WatchId.From("").Should().Be(WatchId.Empty);
        WatchId.Parse("watch-4").Value.Should().Be("watch-4");
        WatchId.TryParse(null, out _).Should().BeFalse();
        WatchId.TryParse("watch-5", out var parsed).Should().BeTrue();
        parsed.Value.Should().Be("watch-5");
    }


    internal sealed record HandleRef {
        public HandleId Id { get; init; }
        public HandleId? OptionalId { get; init; }
    }

    [Fact]
    public void HandleId_Serializes_AsBareString() {
        var dto = new HandleRef { Id = HandleId.From("handle-1") };
        var json = JsonSerializer.Serialize(dto, PaneIdTestJsonContext.Default.HandleRef);
        json.Should().Be("""{"id":"handle-1","optionalId":null}""");
    }

    [Fact]
    public void HandleId_Deserializes_FromBareString() {
        var dto = JsonSerializer.Deserialize("""{"id":"handle-2","optionalId":"handle-3"}""", PaneIdTestJsonContext.Default.HandleRef);
        dto.Should().NotBeNull();
        dto.Id.Should().Be(HandleId.From("handle-2"));
        dto.OptionalId.Should().Be(HandleId.From("handle-3"));
    }

    [Fact]
    public void HandleId_Null_Deserializes_ToEmpty() {
        var dto = JsonSerializer.Deserialize("""{"id":null}""", PaneIdTestJsonContext.Default.HandleRef);
        dto.Should().NotBeNull();
        dto.Id.IsEmpty.Should().BeTrue();
        dto.Id.Should().Be(HandleId.Empty);
    }

    [Fact]
    public void HandleId_NullAndEmpty_AreEquivalent() {
        HandleId.From(null).Should().Be(HandleId.Empty);
        HandleId.From("").Should().Be(HandleId.Empty);
        HandleId.Parse("handle-4").Value.Should().Be("handle-4");
        HandleId.TryParse(null, out _).Should().BeFalse();
        HandleId.TryParse("handle-5", out var parsed).Should().BeTrue();
        parsed.Value.Should().Be("handle-5");
    }


    internal sealed record CellRef {
        public CellId Id { get; init; }
        public CellId? OptionalId { get; init; }
    }

    [Fact]
    public void CellId_Serializes_AsBareString() {
        var dto = new CellRef { Id = CellId.From("cell-1") };
        var json = JsonSerializer.Serialize(dto, PaneIdTestJsonContext.Default.CellRef);
        json.Should().Be("""{"id":"cell-1","optionalId":null}""");
    }

    [Fact]
    public void CellId_Deserializes_FromBareString() {
        var dto = JsonSerializer.Deserialize("""{"id":"cell-2","optionalId":"cell-3"}""", PaneIdTestJsonContext.Default.CellRef);
        dto.Should().NotBeNull();
        dto.Id.Should().Be(CellId.From("cell-2"));
        dto.OptionalId.Should().Be(CellId.From("cell-3"));
    }

    [Fact]
    public void CellId_Null_Deserializes_ToEmpty() {
        var dto = JsonSerializer.Deserialize("""{"id":null}""", PaneIdTestJsonContext.Default.CellRef);
        dto.Should().NotBeNull();
        dto.Id.IsEmpty.Should().BeTrue();
        dto.Id.Should().Be(CellId.Empty);
    }

    [Fact]
    public void CellId_NullAndEmpty_AreEquivalent() {
        CellId.From(null).Should().Be(CellId.Empty);
        CellId.From("").Should().Be(CellId.Empty);
        CellId.Parse("cell-4").Value.Should().Be("cell-4");
        CellId.TryParse(null, out _).Should().BeFalse();
        CellId.TryParse("cell-5", out var parsed).Should().BeTrue();
        parsed.Value.Should().Be("cell-5");
    }


    internal sealed record FoldRef {
        public FoldId Id { get; init; }
        public FoldId? OptionalId { get; init; }
    }

    [Fact]
    public void FoldId_Serializes_AsBareString() {
        var dto = new FoldRef { Id = FoldId.From("fold-1") };
        var json = JsonSerializer.Serialize(dto, PaneIdTestJsonContext.Default.FoldRef);
        json.Should().Be("""{"id":"fold-1","optionalId":null}""");
    }

    [Fact]
    public void FoldId_Deserializes_FromBareString() {
        var dto = JsonSerializer.Deserialize("""{"id":"fold-2","optionalId":"fold-3"}""", PaneIdTestJsonContext.Default.FoldRef);
        dto.Should().NotBeNull();
        dto.Id.Should().Be(FoldId.From("fold-2"));
        dto.OptionalId.Should().Be(FoldId.From("fold-3"));
    }

    [Fact]
    public void FoldId_Null_Deserializes_ToEmpty() {
        var dto = JsonSerializer.Deserialize("""{"id":null}""", PaneIdTestJsonContext.Default.FoldRef);
        dto.Should().NotBeNull();
        dto.Id.IsEmpty.Should().BeTrue();
        dto.Id.Should().Be(FoldId.Empty);
    }

    [Fact]
    public void FoldId_NullAndEmpty_AreEquivalent() {
        FoldId.From(null).Should().Be(FoldId.Empty);
        FoldId.From("").Should().Be(FoldId.Empty);
        FoldId.Parse("fold-4").Value.Should().Be("fold-4");
        FoldId.TryParse(null, out _).Should().BeFalse();
        FoldId.TryParse("fold-5", out var parsed).Should().BeTrue();
        parsed.Value.Should().Be("fold-5");
    }


    internal sealed record DToTStateRef {
        public DToTStateId Id { get; init; }
        public DToTStateId? OptionalId { get; init; }
    }

    [Fact]
    public void DToTStateId_Serializes_AsBareString() {
        var dto = new DToTStateRef { Id = DToTStateId.From("d-to-t-state-1") };
        var json = JsonSerializer.Serialize(dto, PaneIdTestJsonContext.Default.DToTStateRef);
        json.Should().Be("""{"id":"d-to-t-state-1","optionalId":null}""");
    }

    [Fact]
    public void DToTStateId_Deserializes_FromBareString() {
        var dto = JsonSerializer.Deserialize("""{"id":"d-to-t-state-2","optionalId":"d-to-t-state-3"}""", PaneIdTestJsonContext.Default.DToTStateRef);
        dto.Should().NotBeNull();
        dto.Id.Should().Be(DToTStateId.From("d-to-t-state-2"));
        dto.OptionalId.Should().Be(DToTStateId.From("d-to-t-state-3"));
    }

    [Fact]
    public void DToTStateId_Null_Deserializes_ToEmpty() {
        var dto = JsonSerializer.Deserialize("""{"id":null}""", PaneIdTestJsonContext.Default.DToTStateRef);
        dto.Should().NotBeNull();
        dto.Id.IsEmpty.Should().BeTrue();
        dto.Id.Should().Be(DToTStateId.Empty);
    }

    [Fact]
    public void DToTStateId_NullAndEmpty_AreEquivalent() {
        DToTStateId.From(null).Should().Be(DToTStateId.Empty);
        DToTStateId.From("").Should().Be(DToTStateId.Empty);
        DToTStateId.Parse("d-to-t-state-4").Value.Should().Be("d-to-t-state-4");
        DToTStateId.TryParse(null, out _).Should().BeFalse();
        DToTStateId.TryParse("d-to-t-state-5", out var parsed).Should().BeTrue();
        parsed.Value.Should().Be("d-to-t-state-5");
    }


    internal sealed record BridgeRef {
        public BridgeId Id { get; init; }
        public BridgeId? OptionalId { get; init; }
    }

    [Fact]
    public void BridgeId_Serializes_AsBareString() {
        var dto = new BridgeRef { Id = BridgeId.From("bridge-1") };
        var json = JsonSerializer.Serialize(dto, PaneIdTestJsonContext.Default.BridgeRef);
        json.Should().Be("""{"id":"bridge-1","optionalId":null}""");
    }

    [Fact]
    public void BridgeId_Deserializes_FromBareString() {
        var dto = JsonSerializer.Deserialize("""{"id":"bridge-2","optionalId":"bridge-3"}""", PaneIdTestJsonContext.Default.BridgeRef);
        dto.Should().NotBeNull();
        dto.Id.Should().Be(BridgeId.From("bridge-2"));
        dto.OptionalId.Should().Be(BridgeId.From("bridge-3"));
    }

    [Fact]
    public void BridgeId_Null_Deserializes_ToEmpty() {
        var dto = JsonSerializer.Deserialize("""{"id":null}""", PaneIdTestJsonContext.Default.BridgeRef);
        dto.Should().NotBeNull();
        dto.Id.IsEmpty.Should().BeTrue();
        dto.Id.Should().Be(BridgeId.Empty);
    }

    [Fact]
    public void BridgeId_NullAndEmpty_AreEquivalent() {
        BridgeId.From(null).Should().Be(BridgeId.Empty);
        BridgeId.From("").Should().Be(BridgeId.Empty);
        BridgeId.Parse("bridge-4").Value.Should().Be("bridge-4");
        BridgeId.TryParse(null, out _).Should().BeFalse();
        BridgeId.TryParse("bridge-5", out var parsed).Should().BeTrue();
        parsed.Value.Should().Be("bridge-5");
    }


    internal sealed record BridgeSessionRef {
        public BridgeSessionId Id { get; init; }
        public BridgeSessionId? OptionalId { get; init; }
    }

    [Fact]
    public void BridgeSessionId_Serializes_AsBareString() {
        var dto = new BridgeSessionRef { Id = BridgeSessionId.From("bridge-session-1") };
        var json = JsonSerializer.Serialize(dto, PaneIdTestJsonContext.Default.BridgeSessionRef);
        json.Should().Be("""{"id":"bridge-session-1","optionalId":null}""");
    }

    [Fact]
    public void BridgeSessionId_Deserializes_FromBareString() {
        var dto = JsonSerializer.Deserialize("""{"id":"bridge-session-2","optionalId":"bridge-session-3"}""", PaneIdTestJsonContext.Default.BridgeSessionRef);
        dto.Should().NotBeNull();
        dto.Id.Should().Be(BridgeSessionId.From("bridge-session-2"));
        dto.OptionalId.Should().Be(BridgeSessionId.From("bridge-session-3"));
    }

    [Fact]
    public void BridgeSessionId_Null_Deserializes_ToEmpty() {
        var dto = JsonSerializer.Deserialize("""{"id":null}""", PaneIdTestJsonContext.Default.BridgeSessionRef);
        dto.Should().NotBeNull();
        dto.Id.IsEmpty.Should().BeTrue();
        dto.Id.Should().Be(BridgeSessionId.Empty);
    }

    [Fact]
    public void BridgeSessionId_NullAndEmpty_AreEquivalent() {
        BridgeSessionId.From(null).Should().Be(BridgeSessionId.Empty);
        BridgeSessionId.From("").Should().Be(BridgeSessionId.Empty);
        BridgeSessionId.Parse("bridge-session-4").Value.Should().Be("bridge-session-4");
        BridgeSessionId.TryParse(null, out _).Should().BeFalse();
        BridgeSessionId.TryParse("bridge-session-5", out var parsed).Should().BeTrue();
        parsed.Value.Should().Be("bridge-session-5");
    }


    internal sealed record CompatRef {
        public CompatId Id { get; init; }
        public CompatId? OptionalId { get; init; }
    }

    [Fact]
    public void CompatId_Serializes_AsBareString() {
        var dto = new CompatRef { Id = CompatId.From("compat-1") };
        var json = JsonSerializer.Serialize(dto, PaneIdTestJsonContext.Default.CompatRef);
        json.Should().Be("""{"id":"compat-1","optionalId":null}""");
    }

    [Fact]
    public void CompatId_Deserializes_FromBareString() {
        var dto = JsonSerializer.Deserialize("""{"id":"compat-2","optionalId":"compat-3"}""", PaneIdTestJsonContext.Default.CompatRef);
        dto.Should().NotBeNull();
        dto.Id.Should().Be(CompatId.From("compat-2"));
        dto.OptionalId.Should().Be(CompatId.From("compat-3"));
    }

    [Fact]
    public void CompatId_Null_Deserializes_ToEmpty() {
        var dto = JsonSerializer.Deserialize("""{"id":null}""", PaneIdTestJsonContext.Default.CompatRef);
        dto.Should().NotBeNull();
        dto.Id.IsEmpty.Should().BeTrue();
        dto.Id.Should().Be(CompatId.Empty);
    }

    [Fact]
    public void CompatId_NullAndEmpty_AreEquivalent() {
        CompatId.From(null).Should().Be(CompatId.Empty);
        CompatId.From("").Should().Be(CompatId.Empty);
        CompatId.Parse("compat-4").Value.Should().Be("compat-4");
        CompatId.TryParse(null, out _).Should().BeFalse();
        CompatId.TryParse("compat-5", out var parsed).Should().BeTrue();
        parsed.Value.Should().Be("compat-5");
    }


    internal sealed record ForwardRef {
        public ForwardId Id { get; init; }
        public ForwardId? OptionalId { get; init; }
    }

    [Fact]
    public void ForwardId_Serializes_AsBareString() {
        var dto = new ForwardRef { Id = ForwardId.From("forward-1") };
        var json = JsonSerializer.Serialize(dto, PaneIdTestJsonContext.Default.ForwardRef);
        json.Should().Be("""{"id":"forward-1","optionalId":null}""");
    }

    [Fact]
    public void ForwardId_Deserializes_FromBareString() {
        var dto = JsonSerializer.Deserialize("""{"id":"forward-2","optionalId":"forward-3"}""", PaneIdTestJsonContext.Default.ForwardRef);
        dto.Should().NotBeNull();
        dto.Id.Should().Be(ForwardId.From("forward-2"));
        dto.OptionalId.Should().Be(ForwardId.From("forward-3"));
    }

    [Fact]
    public void ForwardId_Null_Deserializes_ToEmpty() {
        var dto = JsonSerializer.Deserialize("""{"id":null}""", PaneIdTestJsonContext.Default.ForwardRef);
        dto.Should().NotBeNull();
        dto.Id.IsEmpty.Should().BeTrue();
        dto.Id.Should().Be(ForwardId.Empty);
    }

    [Fact]
    public void ForwardId_NullAndEmpty_AreEquivalent() {
        ForwardId.From(null).Should().Be(ForwardId.Empty);
        ForwardId.From("").Should().Be(ForwardId.Empty);
        ForwardId.Parse("forward-4").Value.Should().Be("forward-4");
        ForwardId.TryParse(null, out _).Should().BeFalse();
        ForwardId.TryParse("forward-5", out var parsed).Should().BeTrue();
        parsed.Value.Should().Be("forward-5");
    }


    internal sealed record PeerRef {
        public PeerId Id { get; init; }
        public PeerId? OptionalId { get; init; }
    }

    [Fact]
    public void PeerId_Serializes_AsBareString() {
        var dto = new PeerRef { Id = PeerId.From("peer-1") };
        var json = JsonSerializer.Serialize(dto, PaneIdTestJsonContext.Default.PeerRef);
        json.Should().Be("""{"id":"peer-1","optionalId":null}""");
    }

    [Fact]
    public void PeerId_Deserializes_FromBareString() {
        var dto = JsonSerializer.Deserialize("""{"id":"peer-2","optionalId":"peer-3"}""", PaneIdTestJsonContext.Default.PeerRef);
        dto.Should().NotBeNull();
        dto.Id.Should().Be(PeerId.From("peer-2"));
        dto.OptionalId.Should().Be(PeerId.From("peer-3"));
    }

    [Fact]
    public void PeerId_Null_Deserializes_ToEmpty() {
        var dto = JsonSerializer.Deserialize("""{"id":null}""", PaneIdTestJsonContext.Default.PeerRef);
        dto.Should().NotBeNull();
        dto.Id.IsEmpty.Should().BeTrue();
        dto.Id.Should().Be(PeerId.Empty);
    }

    [Fact]
    public void PeerId_NullAndEmpty_AreEquivalent() {
        PeerId.From(null).Should().Be(PeerId.Empty);
        PeerId.From("").Should().Be(PeerId.Empty);
        PeerId.Parse("peer-4").Value.Should().Be("peer-4");
        PeerId.TryParse(null, out _).Should().BeFalse();
        PeerId.TryParse("peer-5", out var parsed).Should().BeTrue();
        parsed.Value.Should().Be("peer-5");
    }


    internal sealed record MonitorRef {
        public MonitorId Id { get; init; }
        public MonitorId? OptionalId { get; init; }
    }

    [Fact]
    public void MonitorId_Serializes_AsBareString() {
        var dto = new MonitorRef { Id = MonitorId.From("monitor-1") };
        var json = JsonSerializer.Serialize(dto, PaneIdTestJsonContext.Default.MonitorRef);
        json.Should().Be("""{"id":"monitor-1","optionalId":null}""");
    }

    [Fact]
    public void MonitorId_Deserializes_FromBareString() {
        var dto = JsonSerializer.Deserialize("""{"id":"monitor-2","optionalId":"monitor-3"}""", PaneIdTestJsonContext.Default.MonitorRef);
        dto.Should().NotBeNull();
        dto.Id.Should().Be(MonitorId.From("monitor-2"));
        dto.OptionalId.Should().Be(MonitorId.From("monitor-3"));
    }

    [Fact]
    public void MonitorId_Null_Deserializes_ToEmpty() {
        var dto = JsonSerializer.Deserialize("""{"id":null}""", PaneIdTestJsonContext.Default.MonitorRef);
        dto.Should().NotBeNull();
        dto.Id.IsEmpty.Should().BeTrue();
        dto.Id.Should().Be(MonitorId.Empty);
    }

    [Fact]
    public void MonitorId_NullAndEmpty_AreEquivalent() {
        MonitorId.From(null).Should().Be(MonitorId.Empty);
        MonitorId.From("").Should().Be(MonitorId.Empty);
        MonitorId.Parse("monitor-4").Value.Should().Be("monitor-4");
        MonitorId.TryParse(null, out _).Should().BeFalse();
        MonitorId.TryParse("monitor-5", out var parsed).Should().BeTrue();
        parsed.Value.Should().Be("monitor-5");
    }


    internal sealed record TicketRef {
        public TicketId Id { get; init; }
        public TicketId? OptionalId { get; init; }
    }

    [Fact]
    public void TicketId_Serializes_AsBareString() {
        var dto = new TicketRef { Id = TicketId.From("ticket-1") };
        var json = JsonSerializer.Serialize(dto, PaneIdTestJsonContext.Default.TicketRef);
        json.Should().Be("""{"id":"ticket-1","optionalId":null}""");
    }

    [Fact]
    public void TicketId_Deserializes_FromBareString() {
        var dto = JsonSerializer.Deserialize("""{"id":"ticket-2","optionalId":"ticket-3"}""", PaneIdTestJsonContext.Default.TicketRef);
        dto.Should().NotBeNull();
        dto.Id.Should().Be(TicketId.From("ticket-2"));
        dto.OptionalId.Should().Be(TicketId.From("ticket-3"));
    }

    [Fact]
    public void TicketId_Null_Deserializes_ToEmpty() {
        var dto = JsonSerializer.Deserialize("""{"id":null}""", PaneIdTestJsonContext.Default.TicketRef);
        dto.Should().NotBeNull();
        dto.Id.IsEmpty.Should().BeTrue();
        dto.Id.Should().Be(TicketId.Empty);
    }

    [Fact]
    public void TicketId_NullAndEmpty_AreEquivalent() {
        TicketId.From(null).Should().Be(TicketId.Empty);
        TicketId.From("").Should().Be(TicketId.Empty);
        TicketId.Parse("ticket-4").Value.Should().Be("ticket-4");
        TicketId.TryParse(null, out _).Should().BeFalse();
        TicketId.TryParse("ticket-5", out var parsed).Should().BeTrue();
        parsed.Value.Should().Be("ticket-5");
    }


    internal sealed record ConnectionRef {
        public ConnectionId Id { get; init; }
        public ConnectionId? OptionalId { get; init; }
    }

    [Fact]
    public void ConnectionId_Serializes_AsBareString() {
        var dto = new ConnectionRef { Id = ConnectionId.From("connection-1") };
        var json = JsonSerializer.Serialize(dto, PaneIdTestJsonContext.Default.ConnectionRef);
        json.Should().Be("""{"id":"connection-1","optionalId":null}""");
    }

    [Fact]
    public void ConnectionId_Deserializes_FromBareString() {
        var dto = JsonSerializer.Deserialize("""{"id":"connection-2","optionalId":"connection-3"}""", PaneIdTestJsonContext.Default.ConnectionRef);
        dto.Should().NotBeNull();
        dto.Id.Should().Be(ConnectionId.From("connection-2"));
        dto.OptionalId.Should().Be(ConnectionId.From("connection-3"));
    }

    [Fact]
    public void ConnectionId_Null_Deserializes_ToEmpty() {
        var dto = JsonSerializer.Deserialize("""{"id":null}""", PaneIdTestJsonContext.Default.ConnectionRef);
        dto.Should().NotBeNull();
        dto.Id.IsEmpty.Should().BeTrue();
        dto.Id.Should().Be(ConnectionId.Empty);
    }

    [Fact]
    public void ConnectionId_NullAndEmpty_AreEquivalent() {
        ConnectionId.From(null).Should().Be(ConnectionId.Empty);
        ConnectionId.From("").Should().Be(ConnectionId.Empty);
        ConnectionId.Parse("connection-4").Value.Should().Be("connection-4");
        ConnectionId.TryParse(null, out _).Should().BeFalse();
        ConnectionId.TryParse("connection-5", out var parsed).Should().BeTrue();
        parsed.Value.Should().Be("connection-5");
    }


    internal sealed record TriggerRef {
        public TriggerId Id { get; init; }
        public TriggerId? OptionalId { get; init; }
    }

    [Fact]
    public void TriggerId_Serializes_AsBareString() {
        var dto = new TriggerRef { Id = TriggerId.From("trigger-1") };
        var json = JsonSerializer.Serialize(dto, PaneIdTestJsonContext.Default.TriggerRef);
        json.Should().Be("""{"id":"trigger-1","optionalId":null}""");
    }

    [Fact]
    public void TriggerId_Deserializes_FromBareString() {
        var dto = JsonSerializer.Deserialize("""{"id":"trigger-2","optionalId":"trigger-3"}""", PaneIdTestJsonContext.Default.TriggerRef);
        dto.Should().NotBeNull();
        dto.Id.Should().Be(TriggerId.From("trigger-2"));
        dto.OptionalId.Should().Be(TriggerId.From("trigger-3"));
    }

    [Fact]
    public void TriggerId_Null_Deserializes_ToEmpty() {
        var dto = JsonSerializer.Deserialize("""{"id":null}""", PaneIdTestJsonContext.Default.TriggerRef);
        dto.Should().NotBeNull();
        dto.Id.IsEmpty.Should().BeTrue();
        dto.Id.Should().Be(TriggerId.Empty);
    }

    [Fact]
    public void TriggerId_NullAndEmpty_AreEquivalent() {
        TriggerId.From(null).Should().Be(TriggerId.Empty);
        TriggerId.From("").Should().Be(TriggerId.Empty);
        TriggerId.Parse("trigger-4").Value.Should().Be("trigger-4");
        TriggerId.TryParse(null, out _).Should().BeFalse();
        TriggerId.TryParse("trigger-5", out var parsed).Should().BeTrue();
        parsed.Value.Should().Be("trigger-5");
    }


    internal sealed record GrantRef {
        public GrantId Id { get; init; }
        public GrantId? OptionalId { get; init; }
    }

    [Fact]
    public void GrantId_Serializes_AsBareString() {
        var dto = new GrantRef { Id = GrantId.From("grant-1") };
        var json = JsonSerializer.Serialize(dto, PaneIdTestJsonContext.Default.GrantRef);
        json.Should().Be("""{"id":"grant-1","optionalId":null}""");
    }

    [Fact]
    public void GrantId_Deserializes_FromBareString() {
        var dto = JsonSerializer.Deserialize("""{"id":"grant-2","optionalId":"grant-3"}""", PaneIdTestJsonContext.Default.GrantRef);
        dto.Should().NotBeNull();
        dto.Id.Should().Be(GrantId.From("grant-2"));
        dto.OptionalId.Should().Be(GrantId.From("grant-3"));
    }

    [Fact]
    public void GrantId_Null_Deserializes_ToEmpty() {
        var dto = JsonSerializer.Deserialize("""{"id":null}""", PaneIdTestJsonContext.Default.GrantRef);
        dto.Should().NotBeNull();
        dto.Id.IsEmpty.Should().BeTrue();
        dto.Id.Should().Be(GrantId.Empty);
    }

    [Fact]
    public void GrantId_NullAndEmpty_AreEquivalent() {
        GrantId.From(null).Should().Be(GrantId.Empty);
        GrantId.From("").Should().Be(GrantId.Empty);
        GrantId.Parse("grant-4").Value.Should().Be("grant-4");
        GrantId.TryParse(null, out _).Should().BeFalse();
        GrantId.TryParse("grant-5", out var parsed).Should().BeTrue();
        parsed.Value.Should().Be("grant-5");
    }


    internal sealed record ProjectRef {
        public ProjectId Id { get; init; }
        public ProjectId? OptionalId { get; init; }
    }

    [Fact]
    public void ProjectId_Serializes_AsBareString() {
        var dto = new ProjectRef { Id = ProjectId.From("project-1") };
        var json = JsonSerializer.Serialize(dto, PaneIdTestJsonContext.Default.ProjectRef);
        json.Should().Be("""{"id":"project-1","optionalId":null}""");
    }

    [Fact]
    public void ProjectId_Deserializes_FromBareString() {
        var dto = JsonSerializer.Deserialize("""{"id":"project-2","optionalId":"project-3"}""", PaneIdTestJsonContext.Default.ProjectRef);
        dto.Should().NotBeNull();
        dto.Id.Should().Be(ProjectId.From("project-2"));
        dto.OptionalId.Should().Be(ProjectId.From("project-3"));
    }

    [Fact]
    public void ProjectId_Null_Deserializes_ToEmpty() {
        var dto = JsonSerializer.Deserialize("""{"id":null}""", PaneIdTestJsonContext.Default.ProjectRef);
        dto.Should().NotBeNull();
        dto.Id.IsEmpty.Should().BeTrue();
        dto.Id.Should().Be(ProjectId.Empty);
    }

    [Fact]
    public void ProjectId_NullAndEmpty_AreEquivalent() {
        ProjectId.From(null).Should().Be(ProjectId.Empty);
        ProjectId.From("").Should().Be(ProjectId.Empty);
        ProjectId.Parse("project-4").Value.Should().Be("project-4");
        ProjectId.TryParse(null, out _).Should().BeFalse();
        ProjectId.TryParse("project-5", out var parsed).Should().BeTrue();
        parsed.Value.Should().Be("project-5");
    }


    internal sealed record ContentRef {
        public ContentId Id { get; init; }
        public ContentId? OptionalId { get; init; }
    }

    [Fact]
    public void ContentId_Serializes_AsBareString() {
        var dto = new ContentRef { Id = ContentId.From("content-1") };
        var json = JsonSerializer.Serialize(dto, PaneIdTestJsonContext.Default.ContentRef);
        json.Should().Be("""{"id":"content-1","optionalId":null}""");
    }

    [Fact]
    public void ContentId_Deserializes_FromBareString() {
        var dto = JsonSerializer.Deserialize("""{"id":"content-2","optionalId":"content-3"}""", PaneIdTestJsonContext.Default.ContentRef);
        dto.Should().NotBeNull();
        dto.Id.Should().Be(ContentId.From("content-2"));
        dto.OptionalId.Should().Be(ContentId.From("content-3"));
    }

    [Fact]
    public void ContentId_Null_Deserializes_ToEmpty() {
        var dto = JsonSerializer.Deserialize("""{"id":null}""", PaneIdTestJsonContext.Default.ContentRef);
        dto.Should().NotBeNull();
        dto.Id.IsEmpty.Should().BeTrue();
        dto.Id.Should().Be(ContentId.Empty);
    }

    [Fact]
    public void ContentId_NullAndEmpty_AreEquivalent() {
        ContentId.From(null).Should().Be(ContentId.Empty);
        ContentId.From("").Should().Be(ContentId.Empty);
        ContentId.Parse("content-4").Value.Should().Be("content-4");
        ContentId.TryParse(null, out _).Should().BeFalse();
        ContentId.TryParse("content-5", out var parsed).Should().BeTrue();
        parsed.Value.Should().Be("content-5");
    }


    internal sealed record ExploreRef {
        public ExploreId Id { get; init; }
        public ExploreId? OptionalId { get; init; }
    }

    [Fact]
    public void ExploreId_Serializes_AsBareString() {
        var dto = new ExploreRef { Id = ExploreId.From("explore-1") };
        var json = JsonSerializer.Serialize(dto, PaneIdTestJsonContext.Default.ExploreRef);
        json.Should().Be("""{"id":"explore-1","optionalId":null}""");
    }

    [Fact]
    public void ExploreId_Deserializes_FromBareString() {
        var dto = JsonSerializer.Deserialize("""{"id":"explore-2","optionalId":"explore-3"}""", PaneIdTestJsonContext.Default.ExploreRef);
        dto.Should().NotBeNull();
        dto.Id.Should().Be(ExploreId.From("explore-2"));
        dto.OptionalId.Should().Be(ExploreId.From("explore-3"));
    }

    [Fact]
    public void ExploreId_Null_Deserializes_ToEmpty() {
        var dto = JsonSerializer.Deserialize("""{"id":null}""", PaneIdTestJsonContext.Default.ExploreRef);
        dto.Should().NotBeNull();
        dto.Id.IsEmpty.Should().BeTrue();
        dto.Id.Should().Be(ExploreId.Empty);
    }

    [Fact]
    public void ExploreId_NullAndEmpty_AreEquivalent() {
        ExploreId.From(null).Should().Be(ExploreId.Empty);
        ExploreId.From("").Should().Be(ExploreId.Empty);
        ExploreId.Parse("explore-4").Value.Should().Be("explore-4");
        ExploreId.TryParse(null, out _).Should().BeFalse();
        ExploreId.TryParse("explore-5", out var parsed).Should().BeTrue();
        parsed.Value.Should().Be("explore-5");
    }


    internal sealed record MapRef {
        public MapId Id { get; init; }
        public MapId? OptionalId { get; init; }
    }

    [Fact]
    public void MapId_Serializes_AsBareString() {
        var dto = new MapRef { Id = MapId.From("map-1") };
        var json = JsonSerializer.Serialize(dto, PaneIdTestJsonContext.Default.MapRef);
        json.Should().Be("""{"id":"map-1","optionalId":null}""");
    }

    [Fact]
    public void MapId_Deserializes_FromBareString() {
        var dto = JsonSerializer.Deserialize("""{"id":"map-2","optionalId":"map-3"}""", PaneIdTestJsonContext.Default.MapRef);
        dto.Should().NotBeNull();
        dto.Id.Should().Be(MapId.From("map-2"));
        dto.OptionalId.Should().Be(MapId.From("map-3"));
    }

    [Fact]
    public void MapId_Null_Deserializes_ToEmpty() {
        var dto = JsonSerializer.Deserialize("""{"id":null}""", PaneIdTestJsonContext.Default.MapRef);
        dto.Should().NotBeNull();
        dto.Id.IsEmpty.Should().BeTrue();
        dto.Id.Should().Be(MapId.Empty);
    }

    [Fact]
    public void MapId_NullAndEmpty_AreEquivalent() {
        MapId.From(null).Should().Be(MapId.Empty);
        MapId.From("").Should().Be(MapId.Empty);
        MapId.Parse("map-4").Value.Should().Be("map-4");
        MapId.TryParse(null, out _).Should().BeFalse();
        MapId.TryParse("map-5", out var parsed).Should().BeTrue();
        parsed.Value.Should().Be("map-5");
    }


    internal sealed record PatientRef {
        public PatientId Id { get; init; }
        public PatientId? OptionalId { get; init; }
    }

    [Fact]
    public void PatientId_Serializes_AsBareString() {
        var dto = new PatientRef { Id = PatientId.From("patient-1") };
        var json = JsonSerializer.Serialize(dto, PaneIdTestJsonContext.Default.PatientRef);
        json.Should().Be("""{"id":"patient-1","optionalId":null}""");
    }

    [Fact]
    public void PatientId_Deserializes_FromBareString() {
        var dto = JsonSerializer.Deserialize("""{"id":"patient-2","optionalId":"patient-3"}""", PaneIdTestJsonContext.Default.PatientRef);
        dto.Should().NotBeNull();
        dto.Id.Should().Be(PatientId.From("patient-2"));
        dto.OptionalId.Should().Be(PatientId.From("patient-3"));
    }

    [Fact]
    public void PatientId_Null_Deserializes_ToEmpty() {
        var dto = JsonSerializer.Deserialize("""{"id":null}""", PaneIdTestJsonContext.Default.PatientRef);
        dto.Should().NotBeNull();
        dto.Id.IsEmpty.Should().BeTrue();
        dto.Id.Should().Be(PatientId.Empty);
    }

    [Fact]
    public void PatientId_NullAndEmpty_AreEquivalent() {
        PatientId.From(null).Should().Be(PatientId.Empty);
        PatientId.From("").Should().Be(PatientId.Empty);
        PatientId.Parse("patient-4").Value.Should().Be("patient-4");
        PatientId.TryParse(null, out _).Should().BeFalse();
        PatientId.TryParse("patient-5", out var parsed).Should().BeTrue();
        parsed.Value.Should().Be("patient-5");
    }


    internal sealed record PersistRef {
        public PersistId Id { get; init; }
        public PersistId? OptionalId { get; init; }
    }

    [Fact]
    public void PersistId_Serializes_AsBareString() {
        var dto = new PersistRef { Id = PersistId.From("persist-1") };
        var json = JsonSerializer.Serialize(dto, PaneIdTestJsonContext.Default.PersistRef);
        json.Should().Be("""{"id":"persist-1","optionalId":null}""");
    }

    [Fact]
    public void PersistId_Deserializes_FromBareString() {
        var dto = JsonSerializer.Deserialize("""{"id":"persist-2","optionalId":"persist-3"}""", PaneIdTestJsonContext.Default.PersistRef);
        dto.Should().NotBeNull();
        dto.Id.Should().Be(PersistId.From("persist-2"));
        dto.OptionalId.Should().Be(PersistId.From("persist-3"));
    }

    [Fact]
    public void PersistId_Null_Deserializes_ToEmpty() {
        var dto = JsonSerializer.Deserialize("""{"id":null}""", PaneIdTestJsonContext.Default.PersistRef);
        dto.Should().NotBeNull();
        dto.Id.IsEmpty.Should().BeTrue();
        dto.Id.Should().Be(PersistId.Empty);
    }

    [Fact]
    public void PersistId_NullAndEmpty_AreEquivalent() {
        PersistId.From(null).Should().Be(PersistId.Empty);
        PersistId.From("").Should().Be(PersistId.Empty);
        PersistId.Parse("persist-4").Value.Should().Be("persist-4");
        PersistId.TryParse(null, out _).Should().BeFalse();
        PersistId.TryParse("persist-5", out var parsed).Should().BeTrue();
        parsed.Value.Should().Be("persist-5");
    }


    internal sealed record ReminderRef {
        public ReminderId Id { get; init; }
        public ReminderId? OptionalId { get; init; }
    }

    [Fact]
    public void ReminderId_Serializes_AsBareString() {
        var dto = new ReminderRef { Id = ReminderId.From("reminder-1") };
        var json = JsonSerializer.Serialize(dto, PaneIdTestJsonContext.Default.ReminderRef);
        json.Should().Be("""{"id":"reminder-1","optionalId":null}""");
    }

    [Fact]
    public void ReminderId_Deserializes_FromBareString() {
        var dto = JsonSerializer.Deserialize("""{"id":"reminder-2","optionalId":"reminder-3"}""", PaneIdTestJsonContext.Default.ReminderRef);
        dto.Should().NotBeNull();
        dto.Id.Should().Be(ReminderId.From("reminder-2"));
        dto.OptionalId.Should().Be(ReminderId.From("reminder-3"));
    }

    [Fact]
    public void ReminderId_Null_Deserializes_ToEmpty() {
        var dto = JsonSerializer.Deserialize("""{"id":null}""", PaneIdTestJsonContext.Default.ReminderRef);
        dto.Should().NotBeNull();
        dto.Id.IsEmpty.Should().BeTrue();
        dto.Id.Should().Be(ReminderId.Empty);
    }

    [Fact]
    public void ReminderId_NullAndEmpty_AreEquivalent() {
        ReminderId.From(null).Should().Be(ReminderId.Empty);
        ReminderId.From("").Should().Be(ReminderId.Empty);
        ReminderId.Parse("reminder-4").Value.Should().Be("reminder-4");
        ReminderId.TryParse(null, out _).Should().BeFalse();
        ReminderId.TryParse("reminder-5", out var parsed).Should().BeTrue();
        parsed.Value.Should().Be("reminder-5");
    }


    internal sealed record ReportRef {
        public ReportId Id { get; init; }
        public ReportId? OptionalId { get; init; }
    }

    [Fact]
    public void ReportId_Serializes_AsBareString() {
        var dto = new ReportRef { Id = ReportId.From("report-1") };
        var json = JsonSerializer.Serialize(dto, PaneIdTestJsonContext.Default.ReportRef);
        json.Should().Be("""{"id":"report-1","optionalId":null}""");
    }

    [Fact]
    public void ReportId_Deserializes_FromBareString() {
        var dto = JsonSerializer.Deserialize("""{"id":"report-2","optionalId":"report-3"}""", PaneIdTestJsonContext.Default.ReportRef);
        dto.Should().NotBeNull();
        dto.Id.Should().Be(ReportId.From("report-2"));
        dto.OptionalId.Should().Be(ReportId.From("report-3"));
    }

    [Fact]
    public void ReportId_Null_Deserializes_ToEmpty() {
        var dto = JsonSerializer.Deserialize("""{"id":null}""", PaneIdTestJsonContext.Default.ReportRef);
        dto.Should().NotBeNull();
        dto.Id.IsEmpty.Should().BeTrue();
        dto.Id.Should().Be(ReportId.Empty);
    }

    [Fact]
    public void ReportId_NullAndEmpty_AreEquivalent() {
        ReportId.From(null).Should().Be(ReportId.Empty);
        ReportId.From("").Should().Be(ReportId.Empty);
        ReportId.Parse("report-4").Value.Should().Be("report-4");
        ReportId.TryParse(null, out _).Should().BeFalse();
        ReportId.TryParse("report-5", out var parsed).Should().BeTrue();
        parsed.Value.Should().Be("report-5");
    }


    internal sealed record SegmentRef {
        public SegmentId Id { get; init; }
        public SegmentId? OptionalId { get; init; }
    }

    [Fact]
    public void SegmentId_Serializes_AsBareString() {
        var dto = new SegmentRef { Id = SegmentId.From("segment-1") };
        var json = JsonSerializer.Serialize(dto, PaneIdTestJsonContext.Default.SegmentRef);
        json.Should().Be("""{"id":"segment-1","optionalId":null}""");
    }

    [Fact]
    public void SegmentId_Deserializes_FromBareString() {
        var dto = JsonSerializer.Deserialize("""{"id":"segment-2","optionalId":"segment-3"}""", PaneIdTestJsonContext.Default.SegmentRef);
        dto.Should().NotBeNull();
        dto.Id.Should().Be(SegmentId.From("segment-2"));
        dto.OptionalId.Should().Be(SegmentId.From("segment-3"));
    }

    [Fact]
    public void SegmentId_Null_Deserializes_ToEmpty() {
        var dto = JsonSerializer.Deserialize("""{"id":null}""", PaneIdTestJsonContext.Default.SegmentRef);
        dto.Should().NotBeNull();
        dto.Id.IsEmpty.Should().BeTrue();
        dto.Id.Should().Be(SegmentId.Empty);
    }

    [Fact]
    public void SegmentId_NullAndEmpty_AreEquivalent() {
        SegmentId.From(null).Should().Be(SegmentId.Empty);
        SegmentId.From("").Should().Be(SegmentId.Empty);
        SegmentId.Parse("segment-4").Value.Should().Be("segment-4");
        SegmentId.TryParse(null, out _).Should().BeFalse();
        SegmentId.TryParse("segment-5", out var parsed).Should().BeTrue();
        parsed.Value.Should().Be("segment-5");
    }


    internal sealed record StageRef {
        public StageId Id { get; init; }
        public StageId? OptionalId { get; init; }
    }

    [Fact]
    public void StageId_Serializes_AsBareString() {
        var dto = new StageRef { Id = StageId.From("stage-1") };
        var json = JsonSerializer.Serialize(dto, PaneIdTestJsonContext.Default.StageRef);
        json.Should().Be("""{"id":"stage-1","optionalId":null}""");
    }

    [Fact]
    public void StageId_Deserializes_FromBareString() {
        var dto = JsonSerializer.Deserialize("""{"id":"stage-2","optionalId":"stage-3"}""", PaneIdTestJsonContext.Default.StageRef);
        dto.Should().NotBeNull();
        dto.Id.Should().Be(StageId.From("stage-2"));
        dto.OptionalId.Should().Be(StageId.From("stage-3"));
    }

    [Fact]
    public void StageId_Null_Deserializes_ToEmpty() {
        var dto = JsonSerializer.Deserialize("""{"id":null}""", PaneIdTestJsonContext.Default.StageRef);
        dto.Should().NotBeNull();
        dto.Id.IsEmpty.Should().BeTrue();
        dto.Id.Should().Be(StageId.Empty);
    }

    [Fact]
    public void StageId_NullAndEmpty_AreEquivalent() {
        StageId.From(null).Should().Be(StageId.Empty);
        StageId.From("").Should().Be(StageId.Empty);
        StageId.Parse("stage-4").Value.Should().Be("stage-4");
        StageId.TryParse(null, out _).Should().BeFalse();
        StageId.TryParse("stage-5", out var parsed).Should().BeTrue();
        parsed.Value.Should().Be("stage-5");
    }


    internal sealed record BeeNodeRef {
        public BeeNodeId Id { get; init; }
        public BeeNodeId? OptionalId { get; init; }
    }

    [Fact]
    public void BeeNodeId_Serializes_AsBareString() {
        var dto = new BeeNodeRef { Id = BeeNodeId.From("bee-node-1") };
        var json = JsonSerializer.Serialize(dto, PaneIdTestJsonContext.Default.BeeNodeRef);
        json.Should().Be("""{"id":"bee-node-1","optionalId":null}""");
    }

    [Fact]
    public void BeeNodeId_Deserializes_FromBareString() {
        var dto = JsonSerializer.Deserialize("""{"id":"bee-node-2","optionalId":"bee-node-3"}""", PaneIdTestJsonContext.Default.BeeNodeRef);
        dto.Should().NotBeNull();
        dto.Id.Should().Be(BeeNodeId.From("bee-node-2"));
        dto.OptionalId.Should().Be(BeeNodeId.From("bee-node-3"));
    }

    [Fact]
    public void BeeNodeId_Null_Deserializes_ToEmpty() {
        var dto = JsonSerializer.Deserialize("""{"id":null}""", PaneIdTestJsonContext.Default.BeeNodeRef);
        dto.Should().NotBeNull();
        dto.Id.IsEmpty.Should().BeTrue();
        dto.Id.Should().Be(BeeNodeId.Empty);
    }

    [Fact]
    public void BeeNodeId_NullAndEmpty_AreEquivalent() {
        BeeNodeId.From(null).Should().Be(BeeNodeId.Empty);
        BeeNodeId.From("").Should().Be(BeeNodeId.Empty);
        BeeNodeId.Parse("bee-node-4").Value.Should().Be("bee-node-4");
        BeeNodeId.TryParse(null, out _).Should().BeFalse();
        BeeNodeId.TryParse("bee-node-5", out var parsed).Should().BeTrue();
        parsed.Value.Should().Be("bee-node-5");
    }


    internal sealed record ElicitationRef {
        public ElicitationId Id { get; init; }
        public ElicitationId? OptionalId { get; init; }
    }

    [Fact]
    public void ElicitationId_Serializes_AsBareString() {
        var dto = new ElicitationRef { Id = ElicitationId.From("elicitation-1") };
        var json = JsonSerializer.Serialize(dto, PaneIdTestJsonContext.Default.ElicitationRef);
        json.Should().Be("""{"id":"elicitation-1","optionalId":null}""");
    }

    [Fact]
    public void ElicitationId_Deserializes_FromBareString() {
        var dto = JsonSerializer.Deserialize("""{"id":"elicitation-2","optionalId":"elicitation-3"}""", PaneIdTestJsonContext.Default.ElicitationRef);
        dto.Should().NotBeNull();
        dto.Id.Should().Be(ElicitationId.From("elicitation-2"));
        dto.OptionalId.Should().Be(ElicitationId.From("elicitation-3"));
    }

    [Fact]
    public void ElicitationId_Null_Deserializes_ToEmpty() {
        var dto = JsonSerializer.Deserialize("""{"id":null}""", PaneIdTestJsonContext.Default.ElicitationRef);
        dto.Should().NotBeNull();
        dto.Id.IsEmpty.Should().BeTrue();
        dto.Id.Should().Be(ElicitationId.Empty);
    }

    [Fact]
    public void ElicitationId_NullAndEmpty_AreEquivalent() {
        ElicitationId.From(null).Should().Be(ElicitationId.Empty);
        ElicitationId.From("").Should().Be(ElicitationId.Empty);
        ElicitationId.Parse("elicitation-4").Value.Should().Be("elicitation-4");
        ElicitationId.TryParse(null, out _).Should().BeFalse();
        ElicitationId.TryParse("elicitation-5", out var parsed).Should().BeTrue();
        parsed.Value.Should().Be("elicitation-5");
    }
}
