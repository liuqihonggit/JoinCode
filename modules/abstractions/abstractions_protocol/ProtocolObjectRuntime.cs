namespace JoinCode.Abstractions.Protocol;

/// <summary>
/// JCC 统一协议对象空间入口（ADR 0271 / TASK424 P6 / TASK424 P11 / P15b）— 早期拦截 <c>--jcc-object</c>：
/// 列表/详情投影 registry 已声明类型的对象；<c>--create/--update/--delete</c> 在对应 capability 允许时落库并返回结果。
/// 投影、字段校验、ref 解析与 capability 判定为共享逻辑；对象存取由 <see cref="IProtocolObjectStore"/> 适配。
/// </summary>
public static class ProtocolObjectRuntime {
    /// <summary>协议对象入口参数名。</summary>
    public const string ObjectFlag = "--jcc-object";
    private const string CreateCapability = "object-create";
    private const string UpdateCapability = "object-update";
    private const string DeleteCapability = "object-delete";

    /// <summary>识别并处理协议对象入口；返回 true 时 <paramref name="exitCode"/> 即进程退出码；开关关闭或未命中返回 false。</summary>
    public static bool TryHandle(string[] args, JccProtocol protocol, IProtocolObjectStore store, out int exitCode) {
        exitCode = 0;
        if (Array.IndexOf(args, ObjectFlag) < 0)
            return false;
        if (!FeatureFlagCatalog.GetBool(JccFeatureFlag.JccProtocol))
            return false;
        if (!FeatureFlagCatalog.GetBool(JccFeatureFlag.JccProtocolObject))
            return false;

        string? objectId = null;
        string? typeId = null;
        string? createJson = null;
        string? updateJson = null;
        var deleteId = false;
        var listAll = false;
        for (var i = 0; i < args.Length; i++) {
            var arg = args[i];
            if (arg == "--list") listAll = true;
            else if (arg == "--id") {
                if (i + 1 >= args.Length) return Fail("--id 缺少值", out exitCode);
                objectId = args[++i];
            } else if (arg == "--type") {
                if (i + 1 >= args.Length) return Fail("--type 缺少值", out exitCode);
                typeId = args[++i];
            } else if (arg == "--create") {
                if (i + 1 >= args.Length) return Fail("--create 缺少值", out exitCode);
                createJson = args[++i];
            } else if (arg == "--update") {
                if (i + 1 >= args.Length) return Fail("--update 缺少值", out exitCode);
                updateJson = args[++i];
            } else if (arg == "--delete") {
                deleteId = true;
            }
        }

        ProtocolObjectRecord[] records;
        try {
            records = store.LoadRecords();
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) {
            return Fail("对象存储读取失败: " + ex.Message, out exitCode);
        }

        if (createJson is not null)
            return ExecuteCreate(protocol, store, records, createJson, typeId, out exitCode);
        if (updateJson is not null)
            return ExecuteUpdate(protocol, store, records, objectId, updateJson, out exitCode);
        if (deleteId)
            return ExecuteDelete(protocol, store, records, objectId, out exitCode);
        if (objectId is not null)
            return ExecuteDetail(protocol, store, objectId, out exitCode);
        if (listAll || typeId is not null)
            return ExecuteList(protocol, records, typeId, out exitCode);
        return Fail("--jcc-object 需要 --list / --id / --create / --update / --delete 之一", out exitCode);
    }

    private static bool ExecuteList(JccProtocol protocol, ProtocolObjectRecord[] records, string? objectClass, out int exitCode) {
        exitCode = 0;
        if (objectClass is not null && ProtocolObjectProjector.FindType(protocol, objectClass) is null)
            return Fail("未知对象类型: " + objectClass, out exitCode);
        var list = ProtocolObjectProjector.List(protocol, records, objectClass);
        Console.Out.WriteLine(JccProtocolJson.Serialize(list));
        return true;
    }

    private static bool ExecuteDetail(JccProtocol protocol, IProtocolObjectStore store, string objectId, out int exitCode) {
        exitCode = 0;
        if (!store.TryParseObjectId(objectId))
            return Fail("无效的 objectId", out exitCode);
        if (!store.TryFindRecord(objectId, out var record))
            return Fail("未找到对象: " + objectId, out exitCode);
        if (ProtocolObjectProjector.FindType(protocol, record.ObjectClass) is null)
            return Fail("对象类型未在协议 registry 声明", out exitCode);
        var detail = ProtocolObjectProjector.Detail(protocol, record);
        Console.Out.WriteLine(JccProtocolJson.Serialize(detail));
        return true;
    }

    private static bool ExecuteCreate(
        JccProtocol protocol, IProtocolObjectStore store, ProtocolObjectRecord[] existing,
        string createInput, string? objectClass, out int exitCode) {
        exitCode = 0;
        if (!HasCapability(protocol, CreateCapability))
            return Fail($"当前 exe 未声明 {CreateCapability} 能力，拒绝创建对象", out exitCode);
        if (objectClass is null)
            return Fail("--create 需要 --type 指定对象类型", out exitCode);
        var type = ProtocolObjectProjector.FindType(protocol, objectClass);
        if (type is null) return Fail("未知对象类型: " + objectClass, out exitCode);
        if (type.Operations?.Contains("create") != true)
            return Fail("对象类型不支持 create 操作: " + objectClass, out exitCode);

        var values = ParseObjectJson(createInput, type, store, out var parseError);
        if (values is null)
            return Fail(parseError, out exitCode);

        foreach (var field in type.Fields ?? []) {
            if (values.TryGetValue(field.Name, out var raw) && !string.IsNullOrWhiteSpace(raw))
                continue;
            if (field.IsRef)
                return Fail($"字段 {field.Name} 需要 objectId 引用", out exitCode);
        }

        string summary;
        if (type.SummaryField is not null) {
            if (!values.TryGetValue(type.SummaryField, out var s) || string.IsNullOrWhiteSpace(s))
                return Fail($"创建 {objectClass} 需要摘要字段 {type.SummaryField}", out exitCode);
            summary = s;
        } else {
            summary = objectClass;
        }

        ProtocolObjectRecord record;
        try {
            record = store.CreateRecord(type, values, summary);
            var all = new List<ProtocolObjectRecord>(existing) { record };
            store.SaveRecords(all.ToArray());
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) {
            return Fail("创建对象失败: " + ex.Message, out exitCode);
        }
        var result = new ObjectCreateResult {
            Name = protocol.Exe.Name,
            ObjectId = record.ObjectId,
            ObjectClass = record.ObjectClass,
            Summary = summary,
        };
        Console.Out.WriteLine(JccProtocolJson.Serialize(result));
        return true;
    }

    private static bool ExecuteUpdate(
        JccProtocol protocol, IProtocolObjectStore store, ProtocolObjectRecord[] existing,
        string? objectId, string updateInput, out int exitCode) {
        exitCode = 0;
        if (!HasCapability(protocol, UpdateCapability))
            return Fail($"当前 exe 未声明 {UpdateCapability} 能力，拒绝更新对象", out exitCode);
        if (string.IsNullOrWhiteSpace(objectId))
            return Fail("--update 需要 --id 指定对象", out exitCode);
        if (!store.TryParseObjectId(objectId))
            return Fail("无效的 objectId", out exitCode);
        if (!store.TryFindRecord(objectId, out var existingRecord))
            return Fail("未找到对象: " + objectId, out exitCode);
        var type = ProtocolObjectProjector.FindType(protocol, existingRecord.ObjectClass);
        if (type is null)
            return Fail("对象类型未在协议 registry 声明", out exitCode);
        if (type.Operations?.Contains("update") != true)
            return Fail("对象类型不支持 update 操作: " + existingRecord.ObjectClass, out exitCode);

        var updates = ParseObjectJson(updateInput, type, store, out var parseError);
        if (updates is null)
            return Fail(parseError, out exitCode);

        var values = MergeValues(existingRecord, updates);
        var summary = ResolveUpdatedSummary(type, existingRecord, updates);

        ProtocolObjectRecord updated;
        try {
            updated = store.UpdateRecord(type, existingRecord, values, summary)
                      ?? throw new InvalidOperationException("对象存储不支持 update");
            var all = ReplaceRecord(existing, updated);
            store.SaveRecords(all);
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException) {
            return Fail("更新对象失败: " + ex.Message, out exitCode);
        }
        var result = new ObjectUpdateResult {
            Name = protocol.Exe.Name,
            ObjectId = updated.ObjectId,
            ObjectClass = updated.ObjectClass,
            Summary = summary,
        };
        Console.Out.WriteLine(JccProtocolJson.Serialize(result));
        return true;
    }

    private static bool ExecuteDelete(
        JccProtocol protocol, IProtocolObjectStore store, ProtocolObjectRecord[] existing,
        string? objectId, out int exitCode) {
        exitCode = 0;
        if (!HasCapability(protocol, DeleteCapability))
            return Fail($"当前 exe 未声明 {DeleteCapability} 能力，拒绝删除对象", out exitCode);
        if (string.IsNullOrWhiteSpace(objectId))
            return Fail("--delete 需要 --id 指定对象", out exitCode);
        if (!store.TryParseObjectId(objectId))
            return Fail("无效的 objectId", out exitCode);
        if (!store.TryFindRecord(objectId, out var existingRecord))
            return Fail("未找到对象: " + objectId, out exitCode);
        var type = ProtocolObjectProjector.FindType(protocol, existingRecord.ObjectClass);
        if (type is null)
            return Fail("对象类型未在协议 registry 声明", out exitCode);
        if (type.Operations?.Contains("delete") != true)
            return Fail("对象类型不支持 delete 操作: " + existingRecord.ObjectClass, out exitCode);

        bool deleted;
        try {
            deleted = store.DeleteRecord(existingRecord.ObjectId);
            if (deleted)
                store.SaveRecords(RemoveRecord(existing, existingRecord.ObjectId));
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) {
            return Fail("删除对象失败: " + ex.Message, out exitCode);
        }
        var result = new ObjectDeleteResult {
            Name = protocol.Exe.Name,
            ObjectId = existingRecord.ObjectId,
            ObjectClass = existingRecord.ObjectClass,
            Summary = existingRecord.Summary,
            Deleted = deleted,
        };
        Console.Out.WriteLine(JccProtocolJson.Serialize(result));
        return true;
    }

    private static Dictionary<string, string>? ParseObjectJson(
        string input, RegistryType type, IProtocolObjectStore store, out string error) {
        error = "";
        JsonNode? node;
        try {
            node = JsonNode.Parse(input);
        } catch (JsonException) {
            error = "对象 JSON 格式非法";
            return null;
        }
        if (node is not JsonObject obj) {
            error = "对象需要 JSON 对象";
            return null;
        }

        var fieldByName = (type.Fields ?? []).ToDictionary(static f => f.Name, StringComparer.Ordinal);
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var pair in obj) {
            if (pair.Value is null || pair.Value is JsonArray) {
                error = "字段值必须是标量: " + pair.Key;
                return null;
            }
            if (!fieldByName.ContainsKey(pair.Key)) {
                error = "未知字段: " + pair.Key;
                return null;
            }
            values[pair.Key] = pair.Value.ToString();
        }

        if (!TryValidateFields(type, values, store, out var fieldError)) {
            error = fieldError;
            return null;
        }
        return values;
    }

    private static bool TryValidateFields(RegistryType type, Dictionary<string, string> values, IProtocolObjectStore store, out string error) {
        error = "";
        foreach (var field in type.Fields ?? []) {
            if (!values.TryGetValue(field.Name, out var raw)) continue;
            if (field.IsRef) {
                if (!store.TryParseObjectId(raw)) {
                    error = $"字段 {field.Name} 需要 objectId 引用";
                    return false;
                }
                if (!store.TryFindRecord(raw, out var refRecord)) {
                    error = $"字段 {field.Name} 引用的对象不存在";
                    return false;
                }
                if (!string.Equals(refRecord.ObjectClass, field.Type.Value, StringComparison.Ordinal)) {
                    error = $"字段 {field.Name} 需要 {field.Type.Value} 类型的 objectId";
                    return false;
                }
                continue;
            }
            var valid = field.Type.Value.ToLowerInvariant() switch {
                "string" => true,
                "bool" => bool.TryParse(raw, out _),
                "int" => int.TryParse(raw, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out _),
                "float" => double.TryParse(raw, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var d) && double.IsFinite(d),
                _ => false,
            };
            if (!valid) {
                error = $"字段 {field.Name} 类型非法 ({field.Type.Value})";
                return false;
            }
        }
        return true;
    }

    private static Dictionary<string, string> MergeValues(ProtocolObjectRecord existing, Dictionary<string, string> updates) {
        var merged = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var entry in existing.Fields ?? [])
            merged[entry.Name] = entry.Value;
        foreach (var pair in updates)
            merged[pair.Key] = pair.Value;
        return merged;
    }

    private static string ResolveUpdatedSummary(RegistryType type, ProtocolObjectRecord existing, Dictionary<string, string> updates) {
        if (type.SummaryField is null)
            return existing.Summary;
        return updates.TryGetValue(type.SummaryField, out var s) && !string.IsNullOrWhiteSpace(s)
            ? s
            : existing.Summary;
    }

    private static ProtocolObjectRecord[] ReplaceRecord(
        ProtocolObjectRecord[] existing, ProtocolObjectRecord updated) {
        var all = new List<ProtocolObjectRecord>(existing.Length);
        foreach (var record in existing) {
            all.Add(string.Equals(record.ObjectId, updated.ObjectId, StringComparison.Ordinal) ? updated : record);
        }
        if (all.Count == existing.Length)
            return all.ToArray();
        all.Add(updated);
        return all.ToArray();
    }

    private static ProtocolObjectRecord[] RemoveRecord(ProtocolObjectRecord[] existing, string objectId) {
        var all = new List<ProtocolObjectRecord>(existing.Length);
        foreach (var record in existing) {
            if (!string.Equals(record.ObjectId, objectId, StringComparison.Ordinal))
                all.Add(record);
        }
        return all.ToArray();
    }

    private static bool HasCapability(JccProtocol protocol, string capability) {
        foreach (var item in protocol.Exe.Capabilities ?? []) {
            if (string.Equals(item, capability, StringComparison.Ordinal))
                return true;
        }
        return false;
    }

    private static bool Fail(string message, out int exitCode) {
        exitCode = 3;
        Console.Error.WriteLine(message);
        return true;
    }
}
