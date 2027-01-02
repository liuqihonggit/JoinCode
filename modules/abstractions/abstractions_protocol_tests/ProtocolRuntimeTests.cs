namespace Abstractions.Protocol.Tests;

/// <summary>P11 共享运行时：配置/对象入口的拦截、capability 拒绝、未知键与写入 diff（走内存适配）。</summary>
public sealed class ProtocolRuntimeTests {
    private sealed class FakeConfigStore : IProtocolConfigStore {
        public Dictionary<string, Dictionary<string, (string Value, int Line)>> Files { get; } = new(StringComparer.Ordinal);
        public List<ProtocolConfigLayerFile> Layers { get; } = [];

        public IReadOnlyList<ProtocolConfigLayerFile> ResolveLayers(JccProtocol protocol) => Layers;

        public ProtocolConfigHit? TryRead(string? file, string key) {
            if (file is null || !Files.TryGetValue(file, out var values)) return null;
            return values.TryGetValue(key, out var hit) ? new ProtocolConfigHit { Value = hit.Value, Line = hit.Line } : null;
        }

        public int WriteValue(string file, string key, string normalizedValue, ProtocolValueType type) {
            Files.TryAdd(file, new Dictionary<string, (string, int)>(StringComparer.Ordinal));
            Files[file][key] = (normalizedValue, 42);
            return 42;
        }
    }

    private sealed class FakeObjectStore : IProtocolObjectStore {
        public List<ProtocolObjectRecord> Records { get; } = [];

        public ProtocolObjectRecord[] LoadRecords() => Records.ToArray();

        public void SaveRecords(ProtocolObjectRecord[] records) {
            Records.Clear();
            Records.AddRange(records);
        }

        public ProtocolObjectRecord CreateRecord(RegistryType type, Dictionary<string, string> values, string summary) =>
            new() {
                ObjectId = type.TypeId.Value + ":1:test",
                ObjectClass = type.TypeId.Value,
                Summary = summary,
                Fields = values.Select(static kv => new ObjectValueEntry { Name = kv.Key, Value = kv.Value }).ToArray(),
            };

        public ProtocolObjectRecord? UpdateRecord(RegistryType type, ProtocolObjectRecord existing, Dictionary<string, string> values, string summary) {
            var updated = new ProtocolObjectRecord {
                ObjectId = existing.ObjectId,
                ObjectClass = existing.ObjectClass,
                Summary = summary,
                Fields = values.Select(static kv => new ObjectValueEntry { Name = kv.Key, Value = kv.Value }).ToArray(),
            };
            var idx = Records.FindIndex(r => string.Equals(r.ObjectId, existing.ObjectId, StringComparison.Ordinal));
            if (idx >= 0) Records[idx] = updated;
            else Records.Add(updated);
            return updated;
        }

        public bool DeleteRecord(string objectId) {
            var found = Records.FirstOrDefault(r => string.Equals(r.ObjectId, objectId, StringComparison.Ordinal));
            if (found is null) return false;
            Records.Remove(found);
            return true;
        }

        public bool TryParseObjectId(string objectId) => !string.IsNullOrWhiteSpace(objectId);

        public bool TryFindRecord(string objectId, out ProtocolObjectRecord record) {
            var found = Records.FirstOrDefault(r => string.Equals(r.ObjectId, objectId, StringComparison.Ordinal));
            record = found ?? new ProtocolObjectRecord();
            return found is not null;
        }
    }

    [Fact]
    public void Config_List_ProjectsResolvedValuesAndRedactsSecrets() {
        var protocol = BuildConfigProtocol(["config-read"]);
        var store = new FakeConfigStore();
        store.Layers.Add(new ProtocolConfigLayerFile { Layer = protocol.CodingMap.Layers[1], File = "settings.yml" });
        store.Files["settings.yml"] = new Dictionary<string, (string, int)>(StringComparer.Ordinal) {
            ["demo.timeout"] = ("42", 7),
            ["demo.token"] = ("super-secret", 9),
        };

        var (outText, errText, exit) = Capture(() =>
            ProtocolConfigRuntime.TryHandle(["--jcc-config"], protocol, store, out var code) ? code : -1);

        Assert.Equal(0, exit);
        Assert.Contains("\"demo.timeout\"", outText, StringComparison.Ordinal);
        Assert.Contains("\"42\"", outText, StringComparison.Ordinal);
        Assert.Contains(ProtocolConfigProjector.RedactedText, outText, StringComparison.Ordinal);
        Assert.DoesNotContain("super-secret", outText, StringComparison.Ordinal);
        Assert.Empty(errText);
    }

    [Fact]
    public void Config_UnknownKey_ReturnsArgumentError() {
        var protocol = BuildConfigProtocol(["config-read"]);
        var (_, errText, exit) = Capture(() =>
            ProtocolConfigRuntime.TryHandle(["--jcc-config", "--key", "nope.key"], protocol, new FakeConfigStore(), out var code) ? code : -1);

        Assert.Equal(3, exit);
        Assert.Contains("未知配置 key: nope.key", errText, StringComparison.Ordinal);
    }

    [Fact]
    public void Config_Set_WithoutWriteCapability_IsRejected() {
        var protocol = BuildConfigProtocol(["config-read"]);
        var store = new FakeConfigStore();
        var (_, errText, exit) = Capture(() =>
            ProtocolConfigRuntime.TryHandle(["--jcc-config", "--set", "demo.timeout=99"], protocol, store, out var code) ? code : -1);

        Assert.Equal(3, exit);
        Assert.Contains("config-write", errText, StringComparison.Ordinal);
        Assert.Empty(store.Files);
    }

    [Fact]
    public void Config_Set_WithWriteCapability_NormalizesAndWritesDiff() {
        var protocol = BuildConfigProtocol(["config-read", "config-write"]);
        var store = new FakeConfigStore();
        store.Layers.Add(new ProtocolConfigLayerFile { Layer = protocol.CodingMap.Layers[1], File = "settings.yml" });
        store.Files["settings.yml"] = new Dictionary<string, (string, int)>(StringComparer.Ordinal) { ["demo.timeout"] = ("3", 5) };

        var (outText, errText, exit) = Capture(() =>
            ProtocolConfigRuntime.TryHandle(["--jcc-config", "--set", "demo.timeout=007"], protocol, store, out var code) ? code : -1);

        Assert.Equal(0, exit);
        Assert.Contains("\"before\": \"3\"", outText, StringComparison.Ordinal);
        Assert.Contains("\"after\": \"7\"", outText, StringComparison.Ordinal);
        Assert.Contains("\"changed\": true", outText, StringComparison.Ordinal);
        Assert.Equal("7", store.Files["settings.yml"]["demo.timeout"].Value);
        Assert.Empty(errText);
    }

    [Fact]
    public void Object_List_EmptyRegistry_ReturnsEmptyItems() {
        var protocol = BuildObjectProtocol();
        var (outText, _, exit) = Capture(() =>
            ProtocolObjectRuntime.TryHandle(["--jcc-object", "--list"], protocol, new FakeObjectStore(), out var code) ? code : -1);

        Assert.Equal(0, exit);
        Assert.Contains("\"items\": []", outText, StringComparison.Ordinal);
    }

    [Fact]
    public void Object_List_UnknownType_ReturnsArgumentError() {
        var protocol = BuildObjectProtocol();
        var (_, errText, exit) = Capture(() =>
            ProtocolObjectRuntime.TryHandle(["--jcc-object", "--type", "missing"], protocol, new FakeObjectStore(), out var code) ? code : -1);

        Assert.Equal(3, exit);
        Assert.Contains("未知对象类型: missing", errText, StringComparison.Ordinal);
    }

    [Fact]
    public void Object_Create_WithoutCreateCapability_IsRejected() {
        var protocol = BuildObjectProtocol();
        var store = new FakeObjectStore();
        var (_, errText, exit) = Capture(() =>
            ProtocolObjectRuntime.TryHandle(
                ["--jcc-object", "--create", "{\"title\":\"x\"}", "--type", "note"],
                protocol, store, out var code) ? code : -1);

        Assert.Equal(3, exit);
        Assert.Contains("object-create", errText, StringComparison.Ordinal);
        Assert.Empty(store.Records);
    }

    [Fact]
    public void Object_Update_MergesFieldsAndReturnsResult() {
        var protocol = BuildObjectProtocol(["object-create", "object-update"], ["create", "update"]);
        var store = new FakeObjectStore();
        Capture(() => ProtocolObjectRuntime.TryHandle(
            ["--jcc-object", "--create", "{\"title\":\"a\"}", "--type", "note"],
            protocol, store, out var createCode) ? createCode : -1);
        var id = Assert.Single(store.Records).ObjectId;

        var (outText, errText, exit) = Capture(() => ProtocolObjectRuntime.TryHandle(
            ["--jcc-object", "--update", "{\"title\":\"b\"}", "--id", id],
            protocol, store, out var code) ? code : -1);

        Assert.Equal(0, exit);
        Assert.Contains("\"summary\": \"b\"", outText, StringComparison.Ordinal);
        Assert.Equal("b", Assert.Single(store.Records).Fields.Single(f => f.Name == "title").Value);
        Assert.Empty(errText);
    }

    [Fact]
    public void Object_Update_WithoutCapability_IsRejected() {
        var protocol = BuildObjectProtocol(["object-create"], ["create", "update"]);
        var store = new FakeObjectStore();
        Capture(() => ProtocolObjectRuntime.TryHandle(
            ["--jcc-object", "--create", "{\"title\":\"a\"}", "--type", "note"],
            protocol, store, out var createCode) ? createCode : -1);
        var id = Assert.Single(store.Records).ObjectId;

        var (_, errText, exit) = Capture(() => ProtocolObjectRuntime.TryHandle(
            ["--jcc-object", "--update", "{\"title\":\"x\"}", "--id", id],
            protocol, store, out var code) ? code : -1);

        Assert.Equal(3, exit);
        Assert.Contains("object-update", errText, StringComparison.Ordinal);
    }

    [Fact]
    public void Object_Delete_RemovesRecord() {
        var protocol = BuildObjectProtocol(["object-create", "object-delete"], ["create", "delete"]);
        var store = new FakeObjectStore();
        Capture(() => ProtocolObjectRuntime.TryHandle(
            ["--jcc-object", "--create", "{\"title\":\"a\"}", "--type", "note"],
            protocol, store, out var createCode) ? createCode : -1);
        var id = Assert.Single(store.Records).ObjectId;

        var (outText, _, exit) = Capture(() => ProtocolObjectRuntime.TryHandle(
            ["--jcc-object", "--delete", "--id", id],
            protocol, store, out var code) ? code : -1);

        Assert.Equal(0, exit);
        Assert.Contains("\"deleted\": true", outText, StringComparison.Ordinal);
        Assert.Empty(store.Records);
    }

    [Fact]
    public void Object_Delete_WithoutCapability_IsRejected() {
        var protocol = BuildObjectProtocol(["object-create"], ["create", "delete"]);
        var store = new FakeObjectStore();
        Capture(() => ProtocolObjectRuntime.TryHandle(
            ["--jcc-object", "--create", "{\"title\":\"a\"}", "--type", "note"],
            protocol, store, out var createCode) ? createCode : -1);
        var id = Assert.Single(store.Records).ObjectId;

        var (_, errText, exit) = Capture(() => ProtocolObjectRuntime.TryHandle(
            ["--jcc-object", "--delete", "--id", id],
            protocol, store, out var code) ? code : -1);

        Assert.Equal(3, exit);
        Assert.Contains("object-delete", errText, StringComparison.Ordinal);
    }

    [Fact]
    public void Config_Set_ObjectRef_UnknownReference_RejectedAndNotWritten() {
        var protocol = BuildConfigProtocol(["config-read", "config-write"]);
        var store = new FakeConfigStore();
        store.Layers.Add(new ProtocolConfigLayerFile { Layer = protocol.CodingMap.Layers[1], File = "settings.yml" });
        var objectStore = new FakeObjectStore();
        var validator = new ProtocolFileObjectRefValidator(objectStore);

        var (_, errText, exit) = Capture(() => ProtocolConfigRuntime.TryHandle(
            ["--jcc-config", "--set", "demo.session=Session:9:missing"], protocol, store, validator, out var code) ? code : -1);

        Assert.Equal(3, exit);
        Assert.Contains("不存在", errText, StringComparison.Ordinal);
        Assert.Empty(store.Files);
    }

    [Fact]
    public void Config_Set_ObjectRef_WrongType_Rejected() {
        var protocol = BuildConfigProtocol(["config-read", "config-write"]);
        var store = new FakeConfigStore();
        store.Layers.Add(new ProtocolConfigLayerFile { Layer = protocol.CodingMap.Layers[1], File = "settings.yml" });
        var objectStore = new FakeObjectStore();
        objectStore.Records.Add(new ProtocolObjectRecord { ObjectId = "Plan:1:plan-aaaa", ObjectClass = "plan", Summary = "p", Fields = [] });
        var validator = new ProtocolFileObjectRefValidator(objectStore);

        var (_, errText, exit) = Capture(() => ProtocolConfigRuntime.TryHandle(
            ["--jcc-config", "--set", "demo.session=Plan:1:plan-aaaa"], protocol, store, validator, out var code) ? code : -1);

        Assert.Equal(3, exit);
        Assert.Contains("session", errText, StringComparison.Ordinal);
        Assert.Empty(store.Files);
    }

    [Fact]
    public void Config_Set_ObjectRef_ValidReference_Writes() {
        var protocol = BuildConfigProtocol(["config-read", "config-write"]);
        var store = new FakeConfigStore();
        store.Layers.Add(new ProtocolConfigLayerFile { Layer = protocol.CodingMap.Layers[1], File = "settings.yml" });
        var objectStore = new FakeObjectStore();
        objectStore.Records.Add(new ProtocolObjectRecord { ObjectId = "Session:1:session-aaa", ObjectClass = "session", Summary = "s", Fields = [] });
        var validator = new ProtocolFileObjectRefValidator(objectStore);

        var (_, _, exit) = Capture(() => ProtocolConfigRuntime.TryHandle(
            ["--jcc-config", "--set", "demo.session=Session:1:session-aaa"], protocol, store, validator, out var code) ? code : -1);

        Assert.Equal(0, exit);
        Assert.Equal("Session:1:session-aaa", store.Files["settings.yml"]["demo.session"].Value);
    }

    private static (string Out, string Err, int Exit) Capture(Func<int> action) {
        using var outWriter = new StringWriter();
        using var errWriter = new StringWriter();
        var oldOut = Console.Out;
        var oldErr = Console.Error;
        Console.SetOut(outWriter);
        Console.SetError(errWriter);
        try {
            var exit = action();
            return (outWriter.ToString(), errWriter.ToString(), exit);
        } finally {
            Console.SetOut(oldOut);
            Console.SetError(oldErr);
        }
    }

    private static JccProtocol BuildConfigProtocol(string[] capabilities) => new() {
        ProtocolVersion = new ProtocolVersion("1.1"),
        Exe = new ExeDescriptor { Name = "demo", Version = SemanticVersion.Parse("1.0.0"), Summary = "演示", Capabilities = capabilities },
        Root = new CommandNode { Name = "demo", Summary = "根", Examples = [new Example { Description = "根示例", CommandLine = CommandLine.Parse("demo") }] },
        CodingMap = new CodingMap {
            Layers = [
                new ConfigLayer { Name = "default", Rank = 0, Origin = "embedded:protocol.codingMap", Writable = false },
                new ConfigLayer { Name = "user", Rank = 10, Origin = "settings.yml", Writable = true },
            ],
            Entries = [
                new ConfigEntry { Key = "demo.timeout", Type = ProtocolValueType.Int, Summary = "超时秒数", DefaultValue = "3" },
                new ConfigEntry { Key = "demo.token", Type = ProtocolValueType.String, Summary = "访问令牌", IsSensitive = true },
                new ConfigEntry { Key = "demo.session", Type = ProtocolValueType.ObjectRef, Summary = "会话引用", ObjectTypeId = new RegistryTypeId("session") },
            ],
        },
    };

    private static JccProtocol BuildObjectProtocol(string[]? capabilities = null, string[]? operations = null) => new() {
        ProtocolVersion = new ProtocolVersion("1.1"),
        Exe = new ExeDescriptor { Name = "demo", Version = SemanticVersion.Parse("1.0.0"), Summary = "演示", Capabilities = capabilities ?? ["config-read"] },
        Root = new CommandNode { Name = "demo", Summary = "根" },
        Registry = new ObjectRegistry {
            Types = [
                new RegistryType {
                    TypeId = new RegistryTypeId("note"),
                    Summary = "笔记",
                    SummaryField = "title",
                    Operations = operations ?? ["create"],
                    Fields = [new ObjectField { Name = "title", Type = new FieldType("string") }],
                },
            ],
        },
    };
}
