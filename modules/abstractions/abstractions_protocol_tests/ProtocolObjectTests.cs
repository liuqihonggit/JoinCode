namespace Abstractions.Protocol.Tests;

/// <summary>P6 对象空间：list 不展开字段、detail 按 registry 字段顺序投影、registry JSON 往返。</summary>
public sealed class ProtocolObjectTests {
    [Fact]
    public void List_ReturnsOnlyObjectIdAndSummary() {
        var protocol = BuildProtocol();
        var records = new[] {
            new ProtocolObjectRecord {
                ObjectId = "Plan:1:plan-aaaa1111",
                ObjectClass = "plan",
                Summary = "计划B",
                Fields = [new ObjectValueEntry { Name = "title", Value = "计划B" }, new ObjectValueEntry { Name = "status", Value = "open" }],
            },
        };

        var list = ProtocolObjectProjector.List(protocol, records);
        var wire = JccProtocolJson.Serialize(list);

        var item = Assert.Single(list.Items);
        Assert.Equal("Plan:1:plan-aaaa1111", item.ObjectId);
        Assert.Equal("计划B", item.Summary);
        Assert.DoesNotContain("\"fields\"", wire, StringComparison.Ordinal);
        Assert.DoesNotContain("status", wire, StringComparison.Ordinal);
        Assert.DoesNotContain("open", wire, StringComparison.Ordinal);
    }

    [Fact]
    public void Detail_FollowsRegistryFieldsAndMarksReferences() {
        var protocol = BuildProtocol();
        var record = new ProtocolObjectRecord {
            ObjectId = "Plan:1:plan-aaaa1111",
            ObjectClass = "plan",
            Summary = "计划B",
            Fields = [
                new ObjectValueEntry { Name = "title", Value = "计划B" },
                new ObjectValueEntry { Name = "session", Value = "Session:1:session-bbbb2222" },
                new ObjectValueEntry { Name = "ignored", Value = "hidden" },
            ],
        };

        var detail = ProtocolObjectProjector.Detail(protocol, record);

        Assert.Equal("Plan:1:plan-aaaa1111", detail.ObjectId);
        Assert.Equal(["title", "status", "session"], detail.Fields.Select(static f => f.Name));
        Assert.Equal("Session:1:session-bbbb2222", detail.Fields[2].Value);
        Assert.True(detail.Fields[2].IsRef);
        Assert.DoesNotContain("ignored", JccProtocolJson.Serialize(detail), StringComparison.Ordinal);
    }

    [Fact]
    public void RegistryAndCreateResult_RoundTripThroughProtocolJson() {
        var protocol = BuildProtocol();
        var parsed = JccProtocolJson.Parse(JccProtocolJson.Serialize(protocol));
        var type = ProtocolObjectProjector.FindType(parsed, "plan");
        Assert.NotNull(type);
        Assert.Equal("title", type.SummaryField);
        Assert.Equal(["title", "status", "session"], type.Fields.Select(static f => f.Name));
        Assert.Equal("计划B", ProtocolObjectProjector.ResolveSummary(type, new Dictionary<string, string>(StringComparer.Ordinal) { ["title"] = "计划B" }));
        var config = Assert.Single(parsed.CodingMap.Entries, static e => e.Key == "current.session");
        Assert.Equal(ProtocolValueType.ObjectRef, config.Type);
        Assert.Equal("session", config.ObjectTypeId?.Value);

        var result = new ObjectCreateResult { Name = "demo", ObjectId = "Plan:1:plan-aaaa1111", ObjectClass = "plan", Summary = "计划B" };
        var wire = JccProtocolJson.Serialize(result);
        Assert.Contains("\"exe\": \"demo\"", wire, StringComparison.Ordinal);
        Assert.Contains("\"objectId\": \"Plan:1:plan-aaaa1111\"", wire, StringComparison.Ordinal);
        Assert.Contains("\"typeId\": \"plan\"", wire, StringComparison.Ordinal);
    }

    private static JccProtocol BuildProtocol() => new() {
        ProtocolVersion = new ProtocolVersion("1.1"),
        Exe = new ExeDescriptor { Name = "demo", Version = SemanticVersion.Parse("1.0.0"), Summary = "演示" },
        Root = new CommandNode { Name = "demo", Summary = "根", Examples = [new Example { Description = "根示例", CommandLine = CommandLine.Parse("demo") }] },
        CodingMap = new CodingMap {
            Entries = [new ConfigEntry { Key = "current.session", Type = ProtocolValueType.ObjectRef, Summary = "会话引用", ObjectTypeId = new RegistryTypeId("session") }],
        },
        Registry = new ObjectRegistry {
            Types = [
                new RegistryType {
                    TypeId = new RegistryTypeId("session"),
                    Summary = "会话",
                    SummaryField = "title",
                    Fields = [new ObjectField { Name = "title", Type = new FieldType("string") }],
                },
                new RegistryType {
                    TypeId = new RegistryTypeId("plan"),
                    Summary = "计划",
                    SummaryField = "title",
                    Fields = [
                        new ObjectField { Name = "title", Type = new FieldType("string") },
                        new ObjectField { Name = "status", Type = new FieldType("string") },
                        new ObjectField { Name = "session", Type = new FieldType("session"), IsRef = true },
                    ],
                },
            ],
        },
    };
}
