namespace Abs.Tests.Ids;

/// <summary>
/// 强类型 ID 的 JSON 线上契约（分卷）：<see cref="TypedIdJsonContractTests"/> 的 partial 定义。
/// </summary>
public sealed partial class TypedIdJsonContractTests {
    internal sealed record ContextNodeRef {
        public ContextNodeId Id { get; init; }
        public ContextNodeId? OptionalId { get; init; }
    }

    [Fact]
    public void ContextNodeId_Serializes_AsBareString() {
        var dto = new ContextNodeRef { Id = ContextNodeId.From("map-root-1") };
        var json = JsonSerializer.Serialize(dto, PaneIdTestJsonContext.Default.ContextNodeRef);
        json.Should().Be("""{"id":"map-root-1","optionalId":null}""");
    }

    [Fact]
    public void ContextNodeId_Deserializes_FromBareString() {
        var dto = JsonSerializer.Deserialize("""{"id":"map-00-a","optionalId":"map-01-b"}""", PaneIdTestJsonContext.Default.ContextNodeRef);
        dto.Should().NotBeNull();
        dto.Id.Should().Be(ContextNodeId.From("map-00-a"));
        dto.OptionalId.Should().Be(ContextNodeId.From("map-01-b"));
    }

    [Fact]
    public void ContextNodeId_Null_Deserializes_ToEmpty() {
        var dto = JsonSerializer.Deserialize("""{"id":null}""", PaneIdTestJsonContext.Default.ContextNodeRef);
        dto.Should().NotBeNull();
        dto.Id.IsEmpty.Should().BeTrue();
        dto.Id.Should().Be(ContextNodeId.Empty);
    }

    [Fact]
    public void ContextNodeId_NullAndEmpty_AreEquivalent() {
        ContextNodeId.From(null).Should().Be(ContextNodeId.Empty);
        ContextNodeId.From("").Should().Be(ContextNodeId.Empty);
        ContextNodeId.Parse("map-root-4").Value.Should().Be("map-root-4");
        ContextNodeId.TryParse(null, out _).Should().BeFalse();
        ContextNodeId.TryParse("map-00-5", out var parsed).Should().BeTrue();
        parsed.Value.Should().Be("map-00-5");
    }
}
