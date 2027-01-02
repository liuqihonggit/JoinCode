namespace JoinCode.App.Protocol;

/// <summary>
/// 宿主 ObjectRef 校验适配 — `--jcc-config --set` 为 ObjectRef 配置项时，
/// 先查真实 <see cref="EntityResolver"/> 实体表，再回退持久化协议对象；格式/存在性/类型校验与 L0 文件侧同一套判定语义。
/// </summary>
internal sealed class HostObjectRefValidator : IProtocolObjectRefValidator {
    /// <inheritdoc/>
    public bool TryValidateRef(ConfigEntry entry, string objectId, out string error) {
        error = "";
        if (!ObjectId.TryParse(objectId, out var id) || id.IsEmpty) {
            error = $"配置项 '{entry.Key}' 的 objectId 格式非法: '{objectId}'";
            return false;
        }

        var expected = entry.ObjectTypeId?.Value;
        if (EntityResolver.ResolveEntity(id) is not null) {
            if (!IsExpectedType(id.Type, expected)) {
                error = $"配置项 '{entry.Key}' 需要 {expected} 类型的 objectId，实际为 {id.Type}";
                return false;
            }
            return true;
        }

        if (ProtocolObjectStore.TryFindRecord(objectId, out var record)) {
            if (!string.IsNullOrEmpty(expected) && !string.Equals(record.ObjectClass, expected, StringComparison.Ordinal)) {
                error = $"配置项 '{entry.Key}' 需要 {expected} 类型的 objectId，实际为 {record.ObjectClass}";
                return false;
            }
            return true;
        }

        error = $"配置项 '{entry.Key}' 引用的对象不存在: {objectId}";
        return false;
    }

    private static bool IsExpectedType(ObjectType actual, string? expected) {
        if (string.IsNullOrEmpty(expected))
            return true;
        return string.Equals(actual.ToString().ToLowerInvariant(), expected, StringComparison.Ordinal);
    }
}
