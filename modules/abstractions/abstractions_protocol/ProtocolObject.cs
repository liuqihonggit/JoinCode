namespace JoinCode.Abstractions.Protocol;

/// <summary>对象字段键值 — 持久化/传输用的有序条目。</summary>
public sealed class ObjectValueEntry {
    /// <summary>字段名。</summary>
    public string Name { get; init; } = "";

    /// <summary>字段值文本。</summary>
    public string Value { get; init; } = "";
}

/// <summary>列表项视图 — 只含 objectId 与摘要，不展开字段。</summary>
public sealed class ObjectSummaryView {
    /// <summary>对象标识（"Type:SequenceId:UniqueId"）。</summary>
    public string ObjectId { get; init; } = "";

    /// <summary>对象摘要（由 registry summaryField 字段生成）。</summary>
    public string Summary { get; init; } = "";
}

/// <summary>`--jcc-object --list` 列表视图信封。</summary>
public sealed class ObjectListView {
    /// <summary>exe 名（线名 exe）。</summary>
    [JsonPropertyName("exe")]
    public string Name { get; init; } = "";

    /// <summary>列表项（仅 objectId + 摘要）。</summary>
    public ObjectSummaryView[] Items { get; init; } = [];
}

/// <summary>对象字段详情视图 — 按 registry 字段声明顺序投影。</summary>
public sealed class ObjectFieldView {
    /// <summary>字段名。</summary>
    public string Name { get; init; } = "";

    /// <summary>字段类型名。</summary>
    public FieldType Type { get; init; }

    /// <summary>字段值文本（引用字段为 objectId）。</summary>
    public string Value { get; init; } = "";

    /// <summary>是否 objectId 引用。</summary>
    public bool IsRef { get; init; }
}

/// <summary>`--jcc-object --id` 对象详情视图。</summary>
public sealed class ObjectDetailView {
    /// <summary>exe 名（线名 exe）。</summary>
    [JsonPropertyName("exe")]
    public string Name { get; init; } = "";

    /// <summary>对象标识。</summary>
    public string ObjectId { get; init; } = "";

    /// <summary>对象类型 id（线名 typeId）。</summary>
    [JsonPropertyName("typeId")]
    public string ObjectClass { get; init; } = "";

    /// <summary>对象摘要。</summary>
    public string Summary { get; init; } = "";

    /// <summary>完整字段列表。</summary>
    public ObjectFieldView[] Fields { get; init; } = [];
}

/// <summary>`--jcc-object --create` 创建结果。</summary>
public sealed class ObjectCreateResult {
    /// <summary>exe 名（线名 exe）。</summary>
    [JsonPropertyName("exe")]
    public string Name { get; init; } = "";

    /// <summary>新对象标识。</summary>
    public string ObjectId { get; init; } = "";

    /// <summary>对象类型 id（线名 typeId）。</summary>
    [JsonPropertyName("typeId")]
    public string ObjectClass { get; init; } = "";

    /// <summary>对象摘要。</summary>
    public string Summary { get; init; } = "";
}

/// <summary>`--jcc-object --update` 更新结果。</summary>
public sealed class ObjectUpdateResult {
    /// <summary>exe 名（线名 exe）。</summary>
    [JsonPropertyName("exe")]
    public string Name { get; init; } = "";

    /// <summary>对象标识。</summary>
    public string ObjectId { get; init; } = "";

    /// <summary>对象类型 id（线名 typeId）。</summary>
    [JsonPropertyName("typeId")]
    public string ObjectClass { get; init; } = "";

    /// <summary>更新后摘要。</summary>
    public string Summary { get; init; } = "";
}

/// <summary>`--jcc-object --delete` 删除结果。</summary>
public sealed class ObjectDeleteResult {
    /// <summary>exe 名（线名 exe）。</summary>
    [JsonPropertyName("exe")]
    public string Name { get; init; } = "";

    /// <summary>被删除对象标识。</summary>
    public string ObjectId { get; init; } = "";

    /// <summary>被删除对象类型 id（线名 typeId）。</summary>
    [JsonPropertyName("typeId")]
    public string ObjectClass { get; init; } = "";

    /// <summary>删除前摘要。</summary>
    public string Summary { get; init; } = "";

    /// <summary>是否已从存储移除。</summary>
    public bool Deleted { get; init; }
}

/// <summary>持久化对象记录 — 协议对象存储文件的单条记录。</summary>
public sealed class ProtocolObjectRecord {
    /// <summary>对象标识文本。</summary>
    public string ObjectId { get; init; } = "";

    /// <summary>对象类型 id（线名 typeId）。</summary>
    [JsonPropertyName("typeId")]
    public string ObjectClass { get; init; } = "";

    /// <summary>对象摘要。</summary>
    public string Summary { get; init; } = "";

    /// <summary>归属 exe 名（线名 ownerExe）；空串表示历史遗留/宿主归属。</summary>
    [JsonPropertyName("ownerExe")]
    public string OwnerExe { get; init; } = "";

    /// <summary>字段键值列表。</summary>
    public ObjectValueEntry[] Fields { get; init; } = [];
}

/// <summary>协议对象存储文件根。</summary>
public sealed class ProtocolObjectStoreFile {
    /// <summary>已持久化对象记录。</summary>
    public ProtocolObjectRecord[] Objects { get; init; } = [];
}

/// <summary>
/// 对象空间投影器（TASK424 P6）— 只从协议 <see cref="ObjectRegistry"/> 描述字段与摘要，
/// list 视图不携带字段、detail 视图按 registry 字段声明顺序投影。
/// </summary>
public static class ProtocolObjectProjector {
    /// <summary>按对象类型 id 查找 registry 类型。</summary>
    public static RegistryType? FindType(JccProtocol protocol, string objectClassId) {
        foreach (var type in protocol.Registry.Types ?? []) {
            if (string.Equals(type.TypeId.Value, objectClassId, StringComparison.Ordinal))
                return type;
        }
        return null;
    }

    /// <summary>投影列表视图（仅 objectId + 摘要，字段不展开）。</summary>
    public static ObjectListView List(JccProtocol protocol, ProtocolObjectRecord[] records, string? objectClassId = null) {
        var items = new List<ObjectSummaryView>();
        foreach (var record in records) {
            if (!string.IsNullOrEmpty(objectClassId) && !string.Equals(record.ObjectClass, objectClassId, StringComparison.Ordinal))
                continue;
            items.Add(new ObjectSummaryView { ObjectId = record.ObjectId, Summary = record.Summary });
        }
        return new ObjectListView { Name = protocol.Exe.Name, Items = items.ToArray() };
    }

    /// <summary>按 registry 字段声明顺序投影对象详情；未声明的持久化字段不会输出。</summary>
    public static ObjectDetailView Detail(JccProtocol protocol, ProtocolObjectRecord record) {
        var type = FindType(protocol, record.ObjectClass);
        var byName = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var entry in record.Fields ?? [])
            byName[entry.Name] = entry.Value;
        var fields = new List<ObjectFieldView>();
        foreach (var field in type?.Fields ?? []) {
            fields.Add(new ObjectFieldView {
                Name = field.Name,
                Type = field.Type,
                Value = byName.TryGetValue(field.Name, out var value) ? value : string.Empty,
                IsRef = field.IsRef,
            });
        }
        return new ObjectDetailView {
            Name = protocol.Exe.Name,
            ObjectId = record.ObjectId,
            ObjectClass = record.ObjectClass,
            Summary = record.Summary,
            Fields = fields.ToArray(),
        };
    }

    /// <summary>从字段键值中取摘要字段值；缺失返回 null。</summary>
    public static string? ResolveSummary(RegistryType type, IReadOnlyDictionary<string, string> values) {
        if (string.IsNullOrEmpty(type.SummaryField))
            return null;
        return values.TryGetValue(type.SummaryField, out var value) && !string.IsNullOrWhiteSpace(value) ? value : null;
    }
}
