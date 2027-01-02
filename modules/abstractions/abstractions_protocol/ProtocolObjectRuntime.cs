namespace JoinCode.Abstractions.Protocol;

/// <summary>
/// JCC 统一协议对象空间入口（ADR 0271 / TASK424 P6 / TASK424 P11）— 早期拦截 <c>--jcc-object</c>：
/// 列表/详情投影 registry 已声明类型的持久化对象；<c>--create</c> 在 capability 允许时落库并返回新对象 id。
/// 投影、字段校验、ref 解析与 capability 判定为共享逻辑；对象存取由 <see cref="IProtocolObjectStore"/> 适配。
/// </summary>
public static class ProtocolObjectRuntime {
    /// <summary>协议对象入口参数名。</summary>
    public const string ObjectFlag = "--jcc-object";
    private const string CreateCapability = "object-create";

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
        if (objectId is not null)
            return ExecuteDetail(protocol, store, objectId, out exitCode);
        if (listAll || typeId is not null)
            return ExecuteList(protocol, records, typeId, out exitCode);
        return Fail("--jcc-object 需要 --list / --id / --create 之一", out exitCode);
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

        JsonNode? node;
        try {
            node = JsonNode.Parse(createInput);
        } catch (JsonException) {
            return Fail("--create JSON 格式非法", out exitCode);
        }
        if (node is not JsonObject obj)
            return Fail("--create 需要 JSON 对象", out exitCode);

        var fieldByName = (type.Fields ?? []).ToDictionary(static f => f.Name, StringComparer.Ordinal);
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var pair in obj) {
            if (pair.Value is null || pair.Value is JsonArray)
                return Fail("字段值必须是标量: " + pair.Key, out exitCode);
            if (!fieldByName.ContainsKey(pair.Key))
                return Fail("未知字段: " + pair.Key, out exitCode);
            values[pair.Key] = pair.Value.ToString();
        }

        foreach (var field in type.Fields ?? []) {
            if (!values.TryGetValue(field.Name, out var raw)) continue;
            if (field.IsRef) {
                if (!store.TryParseObjectId(raw))
                    return Fail($"字段 {field.Name} 需要 objectId 引用", out exitCode);
                if (!store.TryFindRecord(raw, out var refRecord))
                    return Fail($"字段 {field.Name} 引用的对象不存在", out exitCode);
                if (!string.Equals(refRecord.ObjectClass, field.Type.Value, StringComparison.Ordinal))
                    return Fail($"字段 {field.Name} 需要 {field.Type.Value} 类型的 objectId", out exitCode);
                continue;
            }
            var valid = field.Type.Value.ToLowerInvariant() switch {
                "string" => true,
                "bool" => bool.TryParse(raw, out _),
                "int" => int.TryParse(raw, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out _),
                "float" => double.TryParse(raw, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var d) && double.IsFinite(d),
                _ => false,
            };
            if (!valid)
                return Fail($"字段 {field.Name} 类型非法 ({field.Type.Value})", out exitCode);
        }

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
            ObjectId = record.ObjectId,
            ObjectClass = record.ObjectClass,
            Summary = summary,
        };
        Console.Out.WriteLine(JccProtocolJson.Serialize(result));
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
        exitCode = 3;
        Console.Error.WriteLine(message);
        return true;
    }
}
