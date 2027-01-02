namespace JoinCode.Abstractions.Protocol;

/// <summary>
/// 兄弟 exe 默认协议对象存储适配 — 轻量 JSON 文件（~/.jcc/protocol-objects.json），无 Entity/反射，AOT 安全。
/// 宿主通过 EntityResolver 自有适配接入同一 <see cref="ProtocolObjectRuntime"/>，不在此实现。
/// 跨 exe 共享同一用户目录文件；记录带 <see cref="ProtocolObjectRecord.OwnerExe"/> 归属标记，写入走临时文件+替换的原子落盘，不使用显式锁。
/// </summary>
public sealed class ProtocolFileObjectStore : IProtocolObjectStore {
    /// <summary>全局默认实例。</summary>
    public static readonly ProtocolFileObjectStore Default = new();

    private static string StorageFile => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        ".jcc", "protocol-objects.json");

    /// <inheritdoc/>
    public ProtocolObjectRecord[] LoadRecords() {
        if (!File.Exists(StorageFile)) return [];
        var store = JccProtocolJson.ParseObjectStore(File.ReadAllText(StorageFile));
        return store?.Objects ?? [];
    }

    /// <inheritdoc/>
    public void SaveRecords(ProtocolObjectRecord[] records) {
        var directory = Path.GetDirectoryName(StorageFile);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);
        var text = JccProtocolJson.Serialize(new ProtocolObjectStoreFile { Objects = records }) + "\n";
        var temp = StorageFile + ".tmp";
        File.WriteAllText(temp, text, new System.Text.UTF8Encoding(false));
        File.Move(temp, StorageFile, overwrite: true);
    }

    /// <inheritdoc/>
    public ProtocolObjectRecord CreateRecord(RegistryType type, Dictionary<string, string> values, string summary) {
        var fields = values.Select(static kv => new ObjectValueEntry { Name = kv.Key, Value = kv.Value }).ToArray();
        var objectId = $"{type.TypeId.Value}:1:{Guid.NewGuid():N}";
        return new ProtocolObjectRecord {
            ObjectId = objectId,
            ObjectClass = type.TypeId.Value,
            OwnerExe = ResolveOwnerExe(),
            Summary = summary,
            Fields = fields,
        };
    }

    private static string ResolveOwnerExe() {
        var name = Path.GetFileNameWithoutExtension(Environment.ProcessPath ?? string.Empty);
        return string.IsNullOrEmpty(name) ? "unknown" : name;
    }

    /// <inheritdoc/>
    public ProtocolObjectRecord? UpdateRecord(RegistryType type, ProtocolObjectRecord existing, Dictionary<string, string> values, string summary) {
        var fields = values.Select(static kv => new ObjectValueEntry { Name = kv.Key, Value = kv.Value }).ToArray();
        return new ProtocolObjectRecord {
            ObjectId = existing.ObjectId,
            ObjectClass = existing.ObjectClass,
            OwnerExe = existing.OwnerExe,
            Summary = summary,
            Fields = fields,
        };
    }

    /// <inheritdoc/>
    public bool DeleteRecord(string objectId) => TryFindRecord(objectId, out _);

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

/// <summary>
/// 文件存储侧 ObjectRef 校验适配 — 供兄弟 exe 的 `--jcc-config --set` 校验 ObjectRef 配置项：
/// 格式/存在性/类型均走 <see cref="IProtocolObjectStore"/>，不另起第二套查找逻辑。
/// </summary>
public sealed class ProtocolFileObjectRefValidator : IProtocolObjectRefValidator {
    private readonly IProtocolObjectStore _store;

    /// <summary>按指定对象存储构造校验适配。</summary>
    public ProtocolFileObjectRefValidator(IProtocolObjectStore store) => _store = store;

    /// <inheritdoc/>
    public bool TryValidateRef(ConfigEntry entry, string objectId, out string error) {
        error = "";
        if (!_store.TryParseObjectId(objectId)) {
            error = $"配置项 '{entry.Key}' 的 objectId 格式非法: '{objectId}'";
            return false;
        }
        if (!_store.TryFindRecord(objectId, out var record)) {
            error = $"配置项 '{entry.Key}' 引用的对象不存在: {objectId}";
            return false;
        }
        var expected = entry.ObjectTypeId?.Value;
        if (!string.IsNullOrEmpty(expected) && !string.Equals(record.ObjectClass, expected, StringComparison.Ordinal)) {
            error = $"配置项 '{entry.Key}' 需要 {expected} 类型的 objectId，实际为 {record.ObjectClass}";
            return false;
        }
        return true;
    }
}
