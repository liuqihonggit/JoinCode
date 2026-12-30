namespace Core.Tests.Query.DToT;

/// <summary>
/// D-ToT 状态快照存储 — 原子写 + round-trip，全部走内存文件系统（DSG055 §8.3）。
/// </summary>
[Collection("DToT-Env")]
public sealed class DToTStateStoreTests {
    [Fact]
    public async Task SaveAndLoad_RoundTripsAllFactKinds() {
        await using var fileSystem = new IOFileSystem();
        var store = new DToTStateStore(fileSystem, Path.Combine(Path.GetTempPath(), "dtot-state-test", Guid.NewGuid().ToString("N")));
        var snapshot = new DToTStateSnapshot(
            SessionId.From("s1"),
            DToTStateStore.BuildStateId(SessionId.From("s1")),
            NodeId.From("dtot.clarify.intent"),
            new Dictionary<string, FactValue>(StringComparer.Ordinal) {
                [DToTFacts.HistoryHits] = FactValue.FromInt(3),
                [DToTFacts.IntentKind] = FactValue.FromString("purpose"),
                [DToTFacts.ParseOk] = FactValue.FromBool(true),
                ["items"] = FactValue.FromArray(["fully", "partial"]),
            },
            [new EvidenceRecord(NodeId.From("dtot.check.history"), "docs", "q", 3, ["docs/a.md:1"])],
            [],
            1,
            DateTimeOffset.UnixEpoch);

        store.Save(snapshot);
        var loaded = store.TryLoad(SessionId.From("s1"));

        loaded.Should().NotBeNull();
        var actual = loaded ?? throw new InvalidOperationException("快照未加载");
        actual.CurrentNodeId.Should().Be(NodeId.From("dtot.clarify.intent"));
        actual.Facts[DToTFacts.HistoryHits].Kind.Should().Be(FactKind.Int);
        actual.Facts[DToTFacts.HistoryHits].IntValue.Should().Be(3);
        actual.Facts[DToTFacts.IntentKind].StringValue.Should().Be("purpose");
        actual.Facts[DToTFacts.ParseOk].BoolValue.Should().BeTrue();
        actual.Facts["items"].Items.Should().BeEquivalentTo("fully", "partial");
        actual.Evidence.Should().ContainSingle().Which.TopRefs.Should().ContainSingle();
        actual.S3Turns.Should().Be(1);
    }

    [Fact]
    public async Task MissingSnapshot_ReturnsNull() {
        await using var fileSystem = new IOFileSystem();
        var store = new DToTStateStore(fileSystem, Path.Combine(Path.GetTempPath(), "dtot-state-test", Guid.NewGuid().ToString("N")));

        store.TryLoad(SessionId.From("nobody")).Should().BeNull();
    }

    [Fact]
    public void StateId_SanitizesSessionId() {
        DToTStateStore.BuildStateId(SessionId.From("20260101-1200-proj-branch/parent-1")).Value.Should().NotContain("/");
        DToTStateStore.BuildStateId(SessionId.From("a:b")).Value.Should().Be("dtot_a_b");
    }
}
