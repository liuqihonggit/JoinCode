namespace JoinCode.App.Protocol;

/// <summary>
/// 协议对象存储适配器 — 把持久化记录回灌到 <see cref="EntityResolver"/>（走 ObjectId 与 Entity 全局对象表），
/// 读取时只按协议 registry 投影，不暴露存储内部结构。
/// </summary>
internal static class ProtocolObjectStore {
    /// <summary>解析对象存储文件路径（~/.jcc/protocol-objects.json）。</summary>
    public static string ResolveFile() {
        var profile = Environment.GetEnvironmentVariable("USERPROFILE");
        var home = !string.IsNullOrEmpty(profile) ? profile : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return Path.Combine(home, ".jcc", "protocol-objects.json");
    }

    /// <summary>读取对象存储文件；不存在或为空返回空集合。</summary>
    public static ProtocolObjectStoreFile LoadFile() {
        var file = ResolveFile();
        if (!File.Exists(file))
            return new ProtocolObjectStoreFile();
        var text = File.ReadAllText(file);
        if (string.IsNullOrWhiteSpace(text))
            return new ProtocolObjectStoreFile();
        return JccProtocolJson.ParseObjectStore(text) ?? new ProtocolObjectStoreFile();
    }

    /// <summary>写入对象存储文件（UTF-8 无 BOM；临时文件+替换原子落盘，不使用显式锁）。</summary>
    public static void SaveFile(ProtocolObjectStoreFile store) {
        var file = ResolveFile();
        var directory = Path.GetDirectoryName(file);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);
        var temp = file + ".tmp";
        File.WriteAllText(temp, JccProtocolJson.Serialize(store) + "\n", new System.Text.UTF8Encoding(false));
        File.Move(temp, file, overwrite: true);
    }

    /// <summary>把持久化记录还原成 <see cref="ProtocolObjectEntity"/> 并注册进 EntityResolver 全局对象表。</summary>
    public static void Hydrate(ProtocolObjectStoreFile store) {
        foreach (var record in store.Objects ?? []) {
            if (!ObjectId.TryParse(record.ObjectId, out var objectId) || objectId.IsEmpty)
                continue;
            if (EntityResolver.IsRegistered(objectId))
                continue;
            if (!Enum.TryParse<ObjectType>(record.ObjectClass, ignoreCase: true, out var objectType)
                || objectType == ObjectType.None
                || !Enum.IsDefined(objectType))
                continue;
            _ = new ProtocolObjectEntity(objectId, record.ObjectClass, record.Summary, record.Fields ?? []);
        }
    }

    /// <summary>从 EntityResolver 全局对象表读取当前协议对象记录。</summary>
    public static ProtocolObjectRecord[] Records() {
        var entities = EntityResolver.GetAll<ProtocolObjectEntity>();
        var records = new List<ProtocolObjectRecord>(entities.Count);
        foreach (var entity in entities) {
            records.Add(new ProtocolObjectRecord {
                ObjectId = entity.ObjectId.ToString(),
                ObjectClass = entity.ObjectClass,
                OwnerExe = HostObjectStore.OwnerExe,
                Summary = entity.Summary,
                Fields = entity.Values,
            });
        }
        return records.ToArray();
    }

    /// <summary>按 objectId 在持久化文件中查找记录；不存在返回 false（不经过 EntityResolver）。</summary>
    public static bool TryFindRecord(string objectId, out ProtocolObjectRecord record) {
        foreach (var candidate in LoadFile().Objects ?? []) {
            if (string.Equals(candidate.ObjectId, objectId, StringComparison.Ordinal)) {
                record = candidate;
                return true;
            }
        }
        record = new ProtocolObjectRecord();
        return false;
    }
}
