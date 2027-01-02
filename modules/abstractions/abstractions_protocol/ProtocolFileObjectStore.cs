namespace JoinCode.Abstractions.Protocol;

/// <summary>
/// 兄弟 exe 默认协议对象存储适配 — 轻量 JSON 文件（~/.jcc/protocol-objects.json），无 Entity/反射，AOT 安全。
/// 宿主通过 EntityResolver 自有适配接入同一 <see cref="ProtocolObjectRuntime"/>，不在此实现。
/// </summary>
public sealed class ProtocolFileObjectStore : IProtocolObjectStore {
    /// <summary>全局默认实例。</summary>
    public static readonly ProtocolFileObjectStore Default = new();

    private static string StoreFilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        ".jcc", "protocol-objects.json");

    /// <inheritdoc/>
    public ProtocolObjectRecord[] LoadRecords() {
        if (!File.Exists(StoreFilePath)) return [];
        var store = JccProtocolJson.ParseObjectStore(File.ReadAllText(StoreFilePath));
        return store?.Objects ?? [];
    }

    /// <inheritdoc/>
    public void SaveRecords(ProtocolObjectRecord[] records) {
        File.WriteAllText(StoreFilePath, JccProtocolJson.Serialize(new ProtocolObjectStoreFile { Objects = records }));
    }

    /// <inheritdoc/>
    public ProtocolObjectRecord CreateRecord(RegistryType type, Dictionary<string, string> values, string summary) {
        var fields = values.Select(static kv => new ObjectValueEntry { Name = kv.Key, Value = kv.Value }).ToArray();
        var objectId = $"{type.TypeId.Value}:1:{Guid.NewGuid():N}";
        return new ProtocolObjectRecord {
            ObjectId = objectId,
            ObjectClass = type.TypeId.Value,
            Summary = summary,
            Fields = fields,
        };
    }

    /// <inheritdoc/>
    public bool TryParseObjectId(string objectId) => !string.IsNullOrWhiteSpace(objectId);

    /// <inheritdoc/>
    public bool TryFindRecord(string objectId, out ProtocolObjectRecord record) {
        foreach (var candidate in LoadRecords()) {
            if (string.Equals(candidate.ObjectId, objectId, StringComparison.Ordinal)) {
                record = candidate;
                return true;
            }
        }
        record = new ProtocolObjectRecord();
        return false;
    }
}
