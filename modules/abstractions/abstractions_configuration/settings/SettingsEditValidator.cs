namespace JoinCode.Abstractions.Configuration.Settings;

/// <summary>
/// settings 文件编辑校验器（用户格式 YAML，ADR 0176）。
/// 对齐 TS: validateInputForSettingsFileEdit — 只阻止"从合法变非法"的降级编辑，不阻止修复。
/// </summary>
public static class SettingsEditValidator {
    /// <summary>
    /// 判断文件路径是否为 JCC settings 文件。
    /// 对齐 TS: isClaudeSettingsPath — 识别 .jcc/settings.yml(.yaml) 与 settings.local.yml(.yaml)，
    /// 迁移窗口内旧 .json 也继续识别。
    /// </summary>
    public static bool IsJccSettingsPath(FilePath filePath) {
        if (filePath.IsEmpty)
            return false;

        var normalized = filePath.Value.Replace('/', '\\');
        foreach (var extension in (string[])[".yml", ".yaml", ".json"]) {
            if (normalized.EndsWith($"\\.jcc\\settings{extension}", StringComparison.OrdinalIgnoreCase)
                || normalized.EndsWith($"\\.jcc\\settings.local{extension}", StringComparison.OrdinalIgnoreCase)) {
                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// 校验 settings 文件编辑是否合法。
    /// 对齐 TS: validateInputForSettingsFileEdit
    /// 核心原则: 只阻止"从合法变非法"的降级编辑，不阻止修复。
    /// </summary>
    /// <param name="filePath">文件路径</param>
    /// <param name="originalContent">编辑前的文件内容</param>
    /// <param name="updatedContent">编辑后的文件内容（由调用方模拟编辑得到）</param>
    /// <returns>null 表示允许编辑；非 null 表示拒绝编辑的错误消息</returns>
    public static string? ValidateEdit(FilePath filePath, string originalContent, string updatedContent) {
        if (!IsJccSettingsPath(filePath))
            return null;

        // 编辑前内容无效 → 允许编辑（鼓励修复已损坏的 settings）
        var originalJson = TryConvertToJson(filePath, originalContent);
        if (originalJson is null || !ValidateSettingsContent(originalJson).IsValid)
            return null;

        // 编辑前有效 + 编辑后无效 → 拒绝
        var updatedJson = TryConvertToJson(filePath, updatedContent);
        var afterResult = updatedJson is null
            ? SettingsValidationResult.Invalid("无效的 YAML")
            : ValidateSettingsContent(updatedJson);
        if (!afterResult.IsValid) {
            return $"JCC settings 验证失败:\n{afterResult.Error}\n\n注意: 除非明确指示，否则不要更新 env 字段。";
        }

        return null;
    }

    /// <summary>按扩展名把磁盘文本转成 JSON；YAML 语法错误返回 null（由调用方按「无法校验」处理）。</summary>
    private static string? TryConvertToJson(FilePath filePath, string content) {
        try {
            return ConfigTextFormat.ToJson(filePath.Value, content);
        } catch (InvalidOperationException) {
            return null;
        }
    }

    /// <summary>
    /// 验证 settings.json 内容是否合法。
    /// 对齐 TS: validateSettingsFileContent — 使用 JsonDocument 做基础结构验证。
    /// </summary>
    internal static SettingsValidationResult ValidateSettingsContent(string content) {
        if (string.IsNullOrWhiteSpace(content))
            return SettingsValidationResult.Invalid("内容为空");

        JsonDocument doc;
        try {
            doc = JsonDocument.Parse(content);
        } catch (JsonException ex) {
            return SettingsValidationResult.Invalid($"无效的 JSON: {ex.Message}");
        }

        using (doc) {
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
                return SettingsValidationResult.Invalid("根元素必须是 JSON 对象");

            var errors = new List<string>();
            var root = doc.RootElement;
            ValidateKnownFields(root, errors);
            ValidateEnvValues(root, errors);
            ValidateDefaultMode(root, errors);

            if (errors.Count > 0)
                return SettingsValidationResult.Invalid(string.Join("\n", errors));
        }

        return SettingsValidationResult.Valid();
    }

    private static void ValidateKnownFields(JsonElement root, List<string> errors) {
        ValidateOptionalString(root, "model", errors);
        ValidateOptionalString(root, "apiKeyHelper", errors);
        ValidateOptionalString(root, "customHeadersHelper", errors);
        ValidateOptionalString(root, "lockedEffortLevel", errors);
        ValidateOptionalString(root, "awsCredentialExport", errors);
        ValidateOptionalString(root, "defaultShell", errors);
        ValidateOptionalString(root, "effortLevel", errors);

        ValidateOptionalObject(root, "env", errors);
        ValidateOptionalObject(root, "permissions", errors);
        ValidateOptionalObject(root, "hooks", errors);
        ValidateOptionalObject(root, "mcpServers", errors);
        ValidateOptionalObject(root, "sandbox", errors);
        ValidateOptionalObject(root, "enabledPlugins", errors);

        ValidateOptionalArray(root, "availableModels", errors);
        ValidateOptionalArray(root, "allowedMcpServers", errors);
        ValidateOptionalArray(root, "deniedMcpServers", errors);

        ValidateOptionalNumber(root, "cleanupPeriodDays", errors);
        ValidateOptionalBoolean(root, "strictPluginOnlyCustomization", errors);
    }

    private static void ValidateEnvValues(JsonElement root, List<string> errors) {
        if (root.TryGetProperty("env", out var env) && env.ValueKind == JsonValueKind.Object) {
            foreach (var prop in env.EnumerateObject()) {
                if (prop.Value.ValueKind != JsonValueKind.String)
                    errors.Add($"env.{prop.Name}: 值必须是字符串");
            }
        }
    }

    private static void ValidateDefaultMode(JsonElement root, List<string> errors) {
        if (!(root.TryGetProperty("permissions", out var perms)
            && perms.ValueKind == JsonValueKind.Object
            && perms.TryGetProperty("defaultMode", out var mode)
            && mode.ValueKind == JsonValueKind.String)) {
            return;
        }
        var validModes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            PermissionMode.Plan.ToValue(),
            PermissionMode.Auto.ToValue(),
            PermissionMode.Ask.ToValue(),
            PermissionMode.Bypass.ToValue(),
            PermissionMode.Unattended.ToValue()
        };
        if (!validModes.Contains(mode.GetString() ?? string.Empty))
            errors.Add($"permissions.defaultMode: 无效的模式 '{mode.GetString()}'，有效值: plan, auto, ask, bypass, unattended");
    }

    private static void ValidateOptionalString(JsonElement root, string key, List<string> errors) {
        if (root.TryGetProperty(key, out var prop) && prop.ValueKind != JsonValueKind.String)
            errors.Add($"{key}: 必须是字符串");
    }

    private static void ValidateOptionalObject(JsonElement root, string key, List<string> errors) {
        if (root.TryGetProperty(key, out var prop) && prop.ValueKind != JsonValueKind.Object)
            errors.Add($"{key}: 必须是 JSON 对象");
    }

    private static void ValidateOptionalArray(JsonElement root, string key, List<string> errors) {
        if (root.TryGetProperty(key, out var prop) && prop.ValueKind != JsonValueKind.Array)
            errors.Add($"{key}: 必须是 JSON 数组");
    }

    private static void ValidateOptionalNumber(JsonElement root, string key, List<string> errors) {
        if (root.TryGetProperty(key, out var prop) && prop.ValueKind != JsonValueKind.Number)
            errors.Add($"{key}: 必须是数字");
    }

    private static void ValidateOptionalBoolean(JsonElement root, string key, List<string> errors) {
        if (root.TryGetProperty(key, out var prop) && prop.ValueKind != JsonValueKind.True && prop.ValueKind != JsonValueKind.False)
            errors.Add($"{key}: 必须是布尔值");
    }
}

/// <summary>
/// settings.json 验证结果
/// </summary>
internal sealed record SettingsValidationResult {
    /// <summary>获取是否合法。</summary>
    public bool IsValid { get; init; }
    /// <summary>获取错误信息。</summary>
    public string? Error { get; init; }

    /// <summary>创建合法结果实例。</summary>
    public static SettingsValidationResult Valid() => new() { IsValid = true };
    /// <summary>创建非法结果实例并指定错误信息。</summary>
    public static SettingsValidationResult Invalid(string error) => new() { IsValid = false, Error = error };
}