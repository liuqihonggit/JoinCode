namespace Core.Configuration;

public partial class ConfigLoader {
    /// <summary>
    /// 按 JSON 路径读值 —— <c>{profile}</c> 段由 <c>current.profile</c> 替换。
    /// <para>路径任一段缺失、或 <c>{profile}</c> 无法解析（未选供应商）时返回 null：
    /// 读侧不区分「没配」与「配不了」，写侧才需要区分（见 <see cref="ApplyNestedSetting"/>）。</para>
    /// </summary>
    private static string? TryGetNestedSetting(string json, string[] path) {
        JsonObject? root;
        try {
            root = JsonNode.Parse(json) as JsonObject;
        } catch (JsonException) {
            return null;
        }

        if (root is null) return null;

        var segments = ResolvePathSegments(root, path);
        if (segments is null) return null;

        JsonNode? node = root;
        foreach (var segment in segments) {
            if (node is not JsonObject obj || !obj.TryGetPropertyValue(segment, out node))
                return null;
        }

        return node switch {
            null => null,
            JsonValue => node.GetValueKind() == JsonValueKind.String ? node.GetValue<string>() : node.ToJsonString(),
            _ => node.ToJsonString(),
        };
    }

    /// <summary>
    /// 按 JSON 路径写值 —— 中间层不存在时创建，<paramref name="value"/> 为 null 时删除该字段。
    /// </summary>
    /// <returns>写入后的 JSON 文本；<c>{profile}</c> 无法解析时返回 null（调用方保持原文件不动）。</returns>
    private static string? ApplyNestedSetting(string json, string[] path, string? value) {
        JsonObject root;
        try {
            root = (JsonNode.Parse(json) as JsonObject) ?? new JsonObject();
        } catch (JsonException) {
            return null;
        }

        var segments = ResolvePathSegments(root, path);
        if (segments is null) return null;

        var parent = root;
        for (var i = 0; i < segments.Length - 1; i++) {
            var segment = segments[i];
            if (parent[segment] is not JsonObject child) {
                child = new JsonObject();
                parent[segment] = child;
            }
            parent = child;
        }

        var leaf = segments[^1];
        if (value is null) {
            parent.Remove(leaf);
        } else {
            parent[leaf] = JsonNode.Parse(ParseJsonValueElement(value).GetRawText());
        }

        return root.ToJsonString(ConfigIndentedJsonContext.Default.RelaxedOptions());
    }

    /// <summary>
    /// 展开路径里的 <c>{profile}</c> 占位 —— 取自 <c>current.profile</c>。
    /// 占位存在但拿不到 profile 时返回 null（此时「写到哪」没有答案，不能退回扁平键糊过去）。
    /// </summary>
    private static string[]? ResolvePathSegments(JsonObject root, string[] path) {
        if (!path.Contains(ConfigKeyRegistry.ProfilePlaceholder))
            return path;

        var profile = root["current"]?["profile"]?.GetValue<string>();
        if (string.IsNullOrEmpty(profile))
            return null;

        var resolved = new string[path.Length];
        for (var i = 0; i < path.Length; i++)
            resolved[i] = path[i] == ConfigKeyRegistry.ProfilePlaceholder ? profile : path[i];
        return resolved;
    }

    /// <summary>
    /// 将指定键值对写入 ~/.jcc/settings.json — 对齐 TS updateSettingsForSource
    /// </summary>
    public static async Task SaveSettingToSettingsJsonAsync(string key, string? value, IFileSystem fs, CancellationToken cancellationToken = default, ILogger? logger = null) {
        var settingsPath = Path.Combine(
            AppDataConstants.Paths.JccDirectory,
            AppDataConstants.SettingsFileName);

        var directory = Path.GetDirectoryName(settingsPath);
        DirectoryHelper.EnsureDirectoryExists(fs, directory);

        // 嵌套键（model / permissions.defaultMode）按路径写 —— 与读侧同一张表，
        // 写进去的字段就是运行时读的那个字段（TASK090）
        var nestedPath = ConfigKeyRegistry.PathOf(key);
        if (nestedPath is not null) {
            await SaveNestedSettingAsync(settingsPath, nestedPath, value, fs, cancellationToken, logger).ConfigureAwait(false);
            return;
        }

        try {
            await fs.EditFileAsync<bool>(settingsPath, async (bytes, ct) => {
                var (content, encoding) = FileEncodingDetector.DecodeBytes(bytes);
                var originalJson = ConfigFileFormat.ToJson(settingsPath, content);
                SettingsJson? existingSettings = null;
                try {
                    existingSettings = RelaxedJsonSerializer.Deserialize(originalJson, ConfigJsonContext.Default.SettingsJson);
                } catch (Exception ex) {
                    logger?.LogWarning(ex, "Failed to read settings file '{SettingsPath}'", settingsPath);
                }
                existingSettings ??= new SettingsJson();
                var updatedSettings = UpdateSettingByKey(existingSettings, key, value);
                var outputJson = RelaxedJsonSerializer.SerializeIndented(updatedSettings, ConfigIndentedJsonContext.Default);
                // 强类型只用来决定「这个值该是什么类型」，落盘只取回 current.<key> 这一个字段 ——
                // 整份强类型往返会把 autoFetchModels 之类的原有字段改成默认值，还会塞进一堆空字典
                outputJson = MergeCurrentScalar(originalJson, outputJson, key) ?? outputJson;
                var newBytes = FileEncodingDetector.EncodeString(ConfigFileFormat.FromJson(settingsPath, outputJson), encoding);
                return new EditFileTransformResult<bool>(newBytes, true);
            }, cancellationToken).ConfigureAwait(false);
        } catch (FileNotFoundException) {
            var existingSettings = new SettingsJson();
            var updatedSettings = UpdateSettingByKey(existingSettings, key, value);
            var outputJson = RelaxedJsonSerializer.SerializeIndented(updatedSettings, ConfigIndentedJsonContext.Default);
            await ConfigFileFormat.WriteAsync(fs, settingsPath, outputJson, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// 把强类型写入结果的 <c>current.&lt;key&gt;</c> 合并回原文件，其余字段一律保持原样。
    /// <para><b>为什么不能直接写强类型结果</b>：<see cref="SettingsJson"/> 的往返会把它不认识的顶层字段
    /// 按默认值重写（用户的 <c>autoFetchModels:false</c> 会变回 <c>true</c>，等于悄悄打开联网拉模型），
    /// 并把 <c>env</c>/<c>mcpServers</c>/<c>enabledPlugins</c> 等空字典写进用户文件。
    /// 与嵌套键（TASK090）同一个病根：<b>只想改一个字段，就不要重写整份文件</b>。</para>
    /// </summary>
    /// <returns>合并后的 JSON；原文件无法解析时返回 <c>null</c>（调用方退回整份写入）。</returns>
    private static string? MergeCurrentScalar(string originalJson, string updatedJson, string key) {
        JsonObject root;
        try {
            root = (JsonNode.Parse(originalJson) as JsonObject) ?? new JsonObject();
        } catch (JsonException) {
            return null;
        }

        if (JsonNode.Parse(updatedJson)?["current"] is not JsonObject updatedCurrent)
            return null;

        if (root["current"] is not JsonObject current) {
            current = new JsonObject();
            root["current"] = current;
        }

        var newValue = updatedCurrent[key];
        if (newValue is null)
            current.Remove(key);
        else
            current[key] = newValue.DeepClone();

        return root.ToJsonString(ConfigIndentedJsonContext.Default.RelaxedOptions());
    }

    /// <summary>
    /// 按 JSON 路径写入 settings.json —— 只用 <see cref="JsonNode"/> 定点改那一个字段，
    /// 不做强类型往返（往返会丢掉 <c>autoFetchModels</c> 等本类不认识的字段）。
    /// </summary>
    private static async Task SaveNestedSettingAsync(
        string settingsPath, string[] path, string? value, IFileSystem fs,
        CancellationToken cancellationToken, ILogger? logger) {
        try {
            await fs.EditFileAsync<bool>(settingsPath, (bytes, _) => {
                var (content, encoding) = FileEncodingDetector.DecodeBytes(bytes);
                var updated = ApplyNestedSetting(ConfigFileFormat.ToJson(settingsPath, content), path, value);
                if (updated is null)
                    throw UnresolvableNestedPath(path);

                return Task.FromResult(
                    new EditFileTransformResult<bool>(
                        FileEncodingDetector.EncodeString(ConfigFileFormat.FromJson(settingsPath, updated), encoding), true));
            }, cancellationToken).ConfigureAwait(false);
        } catch (FileNotFoundException) {
            var created = ApplyNestedSetting("{}", path, value) ?? throw UnresolvableNestedPath(path);
            await ConfigFileFormat.WriteAsync(fs, settingsPath, created, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// 路径里的 <c>{profile}</c> 无法解析时的错误 —— 必须抛而不是静默跳过：
    /// 「写成功」却什么都没写，是这个模块历史上最坑的一类故障。
    /// </summary>
    private static InvalidOperationException UnresolvableNestedPath(string[] path) =>
        new($"无法写入 settings.json 的 {string.Join('.', path)}：文件里没有 current.profile（尚未选择供应商）。" +
            "先设置供应商（/config set profile <名字> 或 /init）再写该字段。");

    #region 内部辅助方法

    /// <summary>
    /// 从 ~/.jcc/global.yml 读取全局配置值（缺失时回退旧 global.json）— 对齐 TS getGlobalConfig
    /// </summary>
    public static async Task<string?> LoadSettingFromGlobalConfigAsync(string key, IFileSystem fs, CancellationToken cancellationToken = default, ILogger? logger = null) {
        var globalPath = Path.Combine(
            AppDataConstants.Paths.JccDirectory,
            AppDataConstants.GlobalConfigFileName);

        return await ConfigFileFormat.ReadAsync(
            fs,
            globalPath,
            json => {
                var data = RelaxedJsonSerializer.Deserialize(json, ConfigJsonContext.Default.DictionaryStringJsonElement);
                if (data is not null && data.TryGetValue(key, out var element)) {
                    return element.ValueKind switch {
                        JsonValueKind.String => element.GetString(),
                        JsonValueKind.Number => element.GetRawText(),
                        JsonValueKind.True => "true",
                        JsonValueKind.False => "false",
                        JsonValueKind.Null => null,
                        _ => element.GetRawText(),
                    };
                }
                return null;
            },
            logger,
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 将键值对写入 ~/.jcc/global.yml — 对齐 TS saveGlobalConfig
    /// </summary>
    public static async Task SaveSettingToGlobalConfigAsync(string key, string? value, IFileSystem fs, CancellationToken cancellationToken = default, ILogger? logger = null) {
        var globalPath = Path.Combine(
            AppDataConstants.Paths.JccDirectory,
            AppDataConstants.GlobalConfigFileName);

        try {
            await fs.EditFileAsync<bool>(globalPath, async (bytes, ct) => {
                var (content, encoding) = FileEncodingDetector.DecodeBytes(bytes);
                Dictionary<string, JsonElement> data = new(StringComparer.Ordinal);
                try {
                    data = RelaxedJsonSerializer.Deserialize(ConfigFileFormat.ToJson(globalPath, content), ConfigJsonContext.Default.DictionaryStringJsonElement) ?? new Dictionary<string, JsonElement>(StringComparer.Ordinal);
                } catch (Exception ex) {
                    logger?.LogWarning(ex, "Failed to read global config file '{GlobalPath}'", globalPath);
                }

                if (value is not null) {
                    data[key] = ParseJsonValueElement(value);
                } else {
                    data.Remove(key);
                }

                var outputJson = RelaxedJsonSerializer.SerializeIndented(data, ConfigIndentedJsonContext.Default);
                var newBytes = FileEncodingDetector.EncodeString(ConfigFileFormat.FromJson(globalPath, outputJson), encoding);
                return new EditFileTransformResult<bool>(newBytes, true);
            }, cancellationToken).ConfigureAwait(false);
        } catch (FileNotFoundException) {
            Dictionary<string, JsonElement> data = new(StringComparer.Ordinal);
            if (value is not null) {
                data[key] = ParseJsonValueElement(value);
            }
            var outputJson = RelaxedJsonSerializer.SerializeIndented(data, ConfigIndentedJsonContext.Default);
            await ConfigFileFormat.WriteAsync(fs, globalPath, outputJson, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// 将字符串值解析为 JsonElement，智能推断类型（boolean/number/string）。
    /// <para>null 输入返回 ValueKind.Null 的 JsonElement；空字符串返回空字符串 JsonElement。</para>
    /// </summary>
    internal static JsonElement ParseJsonValueElement(string? value) {
        if (value is null) {
            return JsonSerializer.SerializeToElement((string?)null, ConfigJsonContext.Default.String);
        }

        var lower = value.ToLowerInvariant().Trim();
        return lower switch {
            "true" => JsonSerializer.SerializeToElement(true, ConfigJsonContext.Default.Boolean),
            "false" => JsonSerializer.SerializeToElement(false, ConfigJsonContext.Default.Boolean),
            "null" => JsonSerializer.SerializeToElement((string?)null, ConfigJsonContext.Default.String),
            _ when double.TryParse(lower, out var d) => JsonSerializer.SerializeToElement(d, ConfigJsonContext.Default.Double),
            _ => JsonSerializer.SerializeToElement(value, ConfigJsonContext.Default.String),
        };
    }

    /// <summary>
    /// 从强类型 SettingsJson 中按键名获取值 — 路由到 CurrentSettings.GetSettingByKey
    /// </summary>
    private static string? GetSettingByKey(SettingsJson settings, string key)
        => settings.Current?.GetSettingByKey(key);

    /// <summary>
    /// 更新强类型 SettingsJson 中指定键的值，返回新对象（不可变）— 路由到 CurrentSettings.UpdateSettingByKey
    /// </summary>
    private static SettingsJson UpdateSettingByKey(SettingsJson settings, string key, string? value) {
        var updatedCurrent = settings.Current is not null
            ? settings.Current.UpdateSettingByKey(key, value)
            : new CurrentSettings().UpdateSettingByKey(key, value);

        return new SettingsJson {
            Vendor = settings.Vendor,
            Current = updatedCurrent,
        };
    }

    #endregion

    /// <summary>
    /// 确保环境变量指定的模型在 ModelConfigLoader 中注册
    /// <para>JCC_MODEL_ID 指定的模型必须已在 settings.json 的 vendor.{profile}.models 列表中注册</para>
    /// <para>未注册时无条件抛 ConfigurationException[GRD016] — 配置大于代码，不从模型 ID 推断模态</para>
    /// <para>例外: models 列表为空且 autoFetchModels=true 时跳过检查 — 首次运行时骨架 models 为空，由 AutoFetchModels 异步填充</para>
    /// </summary>
    private void EnsureEnvModelInConfig(SettingsJson settings) {
        if (_modelConfigLoader is null) return;
        if (settings.Vendor is null || settings.Current?.Profile is not { Length: > 0 } profile) return;
        if (!settings.Vendor.TryGetValue(profile, out var profileSettings)) return;

        var modelId = profileSettings.Model;
        if (string.IsNullOrEmpty(modelId)) return;

        if (_modelConfigLoader.FindModel(profile, modelId) is not null) return;

        // 首次运行: models 为空或 null 且启用自动拉取 → 跳过 GRD016，由 AutoFetchModels 异步填充
        // 注意: EnvOverrideApplier.Apply 合并 ProfileSettings 时可能将 Models 置 null
        if ((profileSettings.Models is null || profileSettings.Models.Count == 0) && settings.AutoFetchModels)
            return;

        // 元命令模式跳过模型注册检查 — slash_call/mcp_list 等不需要 LLM 服务
        if (SkipProviderValidation) {
            Diag.WriteLifecycle($"[WARN] 跳过模型注册检查 — 模型 '{modelId}' 未在 vendor.{profile}.models 中注册。元命令模式降级运行。");
            return;
        }

        throw new ConfigurationException(
            $"[GRD016] 模型 '{modelId}' 未在 settings.json 的 vendor.{profile}.models 列表中注册。" +
            $"请在 settings.json 中添加该模型的描述（含 Capabilities/Modalities）后重试。",
            configurationKey: $"{profile}.models[{modelId}]",
            configurationValue: modelId);
    }
}
