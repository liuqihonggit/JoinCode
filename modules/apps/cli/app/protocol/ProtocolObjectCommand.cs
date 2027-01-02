namespace JoinCode.App.Protocol;

/// <summary>
/// JCC 统一协议对象入口（ADR 0271 / TASK422 P6）— 早期拦截 <c>--jcc-object</c>：
/// <c>--list</c> 只回 objectId+摘要、<c>--id</c> 回完整字段、<c>--create</c> 创建对象并返回 objectId。
/// 对象实体经 <see cref="EntityResolver"/> 对象表注册/解析；错误 ID 只返回明确错误，不暴露内部结构。
/// </summary>
internal static class ProtocolObjectCommand {
    private const string ObjectFlag = "--jcc-object";
    private const string CreateCapability = "object-create";

    /// <summary>识别并处理协议对象入口；返回 true 时 <paramref name="exitCode"/> 即进程退出码。</summary>
    public static bool TryHandle(string[] args, out int exitCode) {
        exitCode = 0;
        if (Array.IndexOf(args, ObjectFlag) < 0)
            return false;
        if (!JccFeatureFlags.JccProtocolEnabled || !JccFeatureFlags.JccProtocolObjectEnabled)
            return false;

        var list = false;
        string? id = null;
        string? objectClassId = null;
        string? createText = null;
        for (var i = 0; i < args.Length; i++) {
            var arg = args[i];
            if (arg == "--list") {
                list = true;
            } else if (arg == "--id") {
                if (i + 1 >= args.Length) return Fail("--id 缺少值", out exitCode);
                id = args[++i];
            } else if (arg == "--type") {
                if (i + 1 >= args.Length) return Fail("--type 缺少值", out exitCode);
                objectClassId = args[++i];
            } else if (arg == "--create") {
                if (i + 1 >= args.Length) return Fail("--create 缺少值", out exitCode);
                createText = args[++i];
            }
        }

        var protocol = ProtocolRuntime.Model;
        ProtocolObjectStoreFile store;
        try {
            store = ProtocolObjectStore.LoadFile();
            ProtocolObjectStore.Hydrate(store);
        } catch (Exception ex) when (ex is IOException or JsonException or InvalidOperationException) {
            return Fail("对象存储读取失败: " + ex.Message, out exitCode);
        }

        if (createText is not null)
            return ExecuteCreate(protocol, store, objectClassId, createText, out exitCode);
        if (id is not null)
            return ExecuteDetail(protocol, id, out exitCode);
        if (list || objectClassId is null)
            return ExecuteList(protocol, objectClassId, out exitCode);
        return Fail("--jcc-object 需要 --list / --id / --create 之一", out exitCode);
    }

    private static bool ExecuteList(JccProtocol protocol, string? objectClassId, out int exitCode) {
        exitCode = 0;
        if (!string.IsNullOrEmpty(objectClassId) && ProtocolObjectProjector.FindType(protocol, objectClassId) is null)
            return Fail("未知对象类型: " + objectClassId, out exitCode);
        var records = ProtocolObjectStore.Records();
        var view = ProtocolObjectProjector.List(protocol, records, objectClassId);
        Console.Out.WriteLine(JccProtocolJson.Serialize(view));
        return true;
    }

    private static bool ExecuteDetail(JccProtocol protocol, string idText, out int exitCode) {
        exitCode = 0;
        if (!ObjectId.TryParse(idText, out var objectId) || objectId.IsEmpty)
            return Fail("无效的 objectId", out exitCode);
        if (!EntityResolver.TryResolve<ProtocolObjectEntity>(objectId, out var entity))
            return Fail("未找到对象: " + idText, out exitCode);
        if (ProtocolObjectProjector.FindType(protocol, entity.ObjectClass) is null)
            return Fail("对象类型未在协议 registry 声明", out exitCode);
        var record = new ProtocolObjectRecord {
            ObjectId = entity.ObjectId.ToString(),
            ObjectClass = entity.ObjectClass,
            Summary = entity.Summary,
            Fields = entity.Values,
        };
        Console.Out.WriteLine(JccProtocolJson.Serialize(ProtocolObjectProjector.Detail(protocol, record)));
        return true;
    }

    private static bool ExecuteCreate(
        JccProtocol protocol, ProtocolObjectStoreFile store, string? objectClassId, string createText, out int exitCode) {
        exitCode = 0;
        if (!HasCapability(protocol, CreateCapability))
            return Fail($"当前 exe 未声明 {CreateCapability} 能力，拒绝创建对象", out exitCode);
        if (string.IsNullOrWhiteSpace(objectClassId))
            return Fail("--create 需要 --type 指定对象类型", out exitCode);
        var type = ProtocolObjectProjector.FindType(protocol, objectClassId);
        if (type is null)
            return Fail("未知对象类型: " + objectClassId, out exitCode);
        if (Array.IndexOf(type.Operations ?? [], "create") < 0)
            return Fail("对象类型不支持 create 操作: " + objectClassId, out exitCode);
        if (!Enum.TryParse<ObjectType>(type.TypeId.Value, ignoreCase: true, out var objectType)
            || objectType == ObjectType.None
            || !Enum.IsDefined(objectType))
            return Fail("registry typeId 未映射到 ObjectType: " + type.TypeId.Value, out exitCode);

        var input = ParseCreateJson(createText, out var parseError);
        if (input is null)
            return Fail(parseError, out exitCode);
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var pair in input) {
            var field = FindField(type, pair.Key);
            if (field is null)
                return Fail("未知字段: " + pair.Key, out exitCode);
            values[field.Name] = pair.Value;
        }
        if (!ValidateValues(type, values, out var valueError))
            return Fail(valueError, out exitCode);
        var summary = ProtocolObjectProjector.ResolveSummary(type, values);
        if (summary is null)
            return Fail("创建 " + objectClassId + " 需要摘要字段 " + (type.SummaryField ?? "summaryField"), out exitCode);

        var entries = BuildEntries(type, values);
        var objectId = new ObjectId(objectType, summary);
        _ = new ProtocolObjectEntity(objectId, type.TypeId.Value, summary, entries);
        var record = new ProtocolObjectRecord {
            ObjectId = objectId.ToString(),
            ObjectClass = type.TypeId.Value,
            Summary = summary,
            Fields = entries,
        };
        if (!TryAppendRecord(store, record, out exitCode))
            return true;
        Console.Out.WriteLine(JccProtocolJson.Serialize(new ObjectCreateResult {
            Name = protocol.Exe.Name,
            ObjectId = record.ObjectId,
            ObjectClass = record.ObjectClass,
            Summary = record.Summary,
        }));
        return true;
    }

    private static ObjectValueEntry[] BuildEntries(RegistryType type, Dictionary<string, string> values) {
        var entries = new ObjectValueEntry[type.Fields.Length];
        for (var i = 0; i < type.Fields.Length; i++) {
            var field = type.Fields[i];
            entries[i] = new ObjectValueEntry { Name = field.Name, Value = values.TryGetValue(field.Name, out var v) ? v : string.Empty };
        }
        return entries;
    }

    private static bool TryAppendRecord(ProtocolObjectStoreFile store, ProtocolObjectRecord record, out int exitCode) {
        exitCode = 0;
        var existing = store.Objects ?? [];
        var updated = new ProtocolObjectRecord[existing.Length + 1];
        Array.Copy(existing, updated, existing.Length);
        updated[existing.Length] = record;
        try {
            ProtocolObjectStore.SaveFile(new ProtocolObjectStoreFile { Objects = updated });
            return true;
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            exitCode = (int)ExitCode.ArgumentParseError;
            Console.Error.WriteLine("对象存储写入失败: " + ex.Message);
            return false;
        }
    }

    private static Dictionary<string, string>? ParseCreateJson(string text, out string error) {
        error = "";
        try {
            if (JsonNode.Parse(text) is not JsonObject obj) {
                error = "--create 需要 JSON 对象";
                return null;
            }
            var result = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var pair in obj) {
                if (pair.Value is not JsonValue value) {
                    error = "字段值必须是标量: " + pair.Key;
                    return null;
                }
                result[pair.Key] = value.TryGetValue<string>(out var s) ? s : value.ToJsonString();
            }
            return result;
        } catch (JsonException) {
            error = "--create JSON 格式非法";
            return null;
        }
    }

    private static ObjectField? FindField(RegistryType type, string name) {
        foreach (var field in type.Fields ?? []) {
            if (string.Equals(field.Name, name, StringComparison.Ordinal))
                return field;
        }
        return null;
    }

    private static bool ValidateValues(RegistryType type, Dictionary<string, string> values, out string error) {
        error = "";
        foreach (var pair in values) {
            var field = FindField(type, pair.Key);
            if (field is null) continue;
            if (field.IsRef) {
                if (!ObjectId.TryParse(pair.Value, out var refId) || refId.IsEmpty) {
                    error = "字段 " + field.Name + " 需要 objectId 引用";
                    return false;
                }
                if (!Enum.TryParse<ObjectType>(field.Type.Value, ignoreCase: true, out var targetType)
                    || refId.Type != targetType) {
                    error = "字段 " + field.Name + " 需要 " + field.Type.Value + " 类型的 objectId";
                    return false;
                }
                if (!EntityResolver.TryResolve<ProtocolObjectEntity>(refId, out _)) {
                    error = "字段 " + field.Name + " 引用的对象不存在";
                    return false;
                }
                continue;
            }
            var typeName = field.Type.Value.ToLowerInvariant();
            var valid = typeName switch {
                "string" => true,
                "bool" => bool.TryParse(pair.Value, out _),
                "int" => int.TryParse(pair.Value, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out _),
                "float" => double.TryParse(pair.Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var d) && double.IsFinite(d),
                _ => false,
            };
            if (!valid) {
                error = "字段 " + field.Name + " 类型非法 (" + field.Type.Value + ")";
                return false;
            }
        }
        return true;
    }

    private static bool HasCapability(JccProtocol protocol, string capability) {
        foreach (var item in protocol.Exe.Capabilities ?? []) {
            if (string.Equals(item, capability, StringComparison.Ordinal))
                return true;
        }
        return false;
    }

    private static bool Fail(string message, out int exitCode) {
        exitCode = (int)ExitCode.ArgumentParseError;
        Console.Error.WriteLine(message);
        return true;
    }
}
