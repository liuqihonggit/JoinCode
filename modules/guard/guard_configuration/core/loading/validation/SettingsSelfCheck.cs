namespace Core.Configuration;

/// <summary>配置自检项级别。</summary>
public enum SettingsCheckLevel {
    /// <summary>通过 / 提示。</summary>
    Ok,
    /// <summary>可以工作但建议修复（如空凭据项、已弃用键）。</summary>
    Warning,
    /// <summary>会导致配置读不到或行为异常，必须修复。</summary>
    Error,
}

/// <summary>单条配置自检结果。</summary>
/// <param name="Level">级别。</param>
/// <param name="Code">稳定代码（测试/日志用）。</param>
/// <param name="Message">面向用户的结论。</param>
/// <param name="Hint">下一步怎么修（可空）。</param>
public sealed record SettingsCheckItem(SettingsCheckLevel Level, string Code, string Message, string? Hint = null);

/// <summary>配置自检报告。</summary>
public sealed class SettingsCheckReport(IReadOnlyList<SettingsCheckItem> items) {
    /// <summary>全部检查项（按检查顺序）。</summary>
    public IReadOnlyList<SettingsCheckItem> Items { get; } = items;

    /// <summary>是否存在必须修复的错误。</summary>
    public bool HasErrors => Items.Any(i => i.Level == SettingsCheckLevel.Error);

    /// <summary>错误数量。</summary>
    public int ErrorCount => Items.Count(i => i.Level == SettingsCheckLevel.Error);

    /// <summary>警告数量。</summary>
    public int WarningCount => Items.Count(i => i.Level == SettingsCheckLevel.Warning);

    /// <summary>没有错误（允许只有警告）。</summary>
    public bool IsHealthy => !HasErrors;
}

/// <summary>
/// 用户配置自检（DSG070）—— 回答「我的 jcc 到底能不能读到配置、有没有无效配置/旧文件冲突」。
/// <para>与写入路径共用同一份格式层（<see cref="ConfigFileFormat"/>）、同一份键清单
/// （<see cref="ConfigKeyRegistry"/>）和根路径（<see cref="AppDataPaths"/>）：
/// 不另写一套解析，避免"检查通过但运行时读不到"。</para>
/// </summary>
public static class SettingsSelfCheck {
    private static readonly string[] DeprecatedKeys = [
        "preferredNotifChannel", "terminalProgressBarEnabled", "todoFeatureEnabled", "teammateMode",
    ];

    /// <summary>
    /// 执行配置自检（会先跑待定迁移，把旧配置折回 settings.yml 并归档）。
    /// </summary>
    /// <param name="fs">文件系统。</param>
    /// <param name="paths">路径根（默认当前 <see cref="AppDataConstants.Paths"/>）。</param>
    /// <param name="logger">可选日志。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    public static async Task<SettingsCheckReport> RunAsync(
        IFileSystem fs, AppDataPaths? paths = null, ILogger? logger = null, CancellationToken cancellationToken = default) {
        var effectivePaths = paths ?? AppDataConstants.Paths;
        var items = new List<SettingsCheckItem>();

        // 先收敛旧配置源：用户跑 /config check 就是想知道"现在到底能不能用"，旧源留在原地会立刻报冲突
        await ConfigMigrationRunner.RunAsync(fs, logger, cancellationToken).ConfigureAwait(false);

        var root = await CheckSettingsFileAsync(fs, effectivePaths.SettingsFilePath, items, logger, cancellationToken)
            .ConfigureAwait(false);
        if (root is not null) {
            CheckTypedModel(root, items);
            CheckRegisteredKeys(root, items);
            CheckProfile(root, items);
            CheckDeprecatedKeys(root, items);
        }

        await CheckLegacyLeftoversAsync(fs, effectivePaths, items, cancellationToken).ConfigureAwait(false);
        await CheckAuthFileAsync(fs, effectivePaths.AuthFilePath, items, cancellationToken).ConfigureAwait(false);
        CheckTopLevelEntries(fs, effectivePaths, items);
        await ConfigSurfaceDocumenter.EnsureReadmeAsync(fs, effectivePaths, cancellationToken).ConfigureAwait(false);

        if (!items.Any(i => i.Level == SettingsCheckLevel.Error))
            items.Add(new SettingsCheckItem(SettingsCheckLevel.Ok, "healthy",
                $"配置健康：{effectivePaths.SettingsFilePath} 可读、字段类型/选项合法、无冲突旧配置源；配置地图已刷新 {Path.Combine(effectivePaths.JccDirectory, ConfigSurfaceDocumenter.ReadmeFileName)}"));
        return new SettingsCheckReport(items);
    }

    /// <summary>顶层条目与 <see cref="ConfigSurfaceCatalog"/> 对账 —— 代码没登记的目录/文件会提示，避免"不知道能不能删"。</summary>
    private static void CheckTopLevelEntries(IFileSystem fs, AppDataPaths paths, List<SettingsCheckItem> items) {
        var root = paths.JccDirectory;
        if (!fs.DirectoryExists(root)) return;

        var names = fs.GetFiles(root, "*", SearchOption.TopDirectoryOnly)
            .Select(Path.GetFileName)
            .Concat(fs.GetDirectories(root, "*", SearchOption.TopDirectoryOnly)
                .Select(d => Path.GetFileName(d) + "/"))
            .Where(n => !string.IsNullOrEmpty(n))
            .OrderBy(n => n, StringComparer.Ordinal);
        foreach (var name in names) {
            if (name is null || ConfigSurfaceCatalog.IsKnown(name)) continue;
            items.Add(new SettingsCheckItem(SettingsCheckLevel.Warning, $"unregistered-entry:{name}",
                $"~/.jcc 下发现未登记条目 \"{name}\"（代码未声明用途，可能是旧版本残留）",
                "确认无用可清理；若是新功能条目，请登记到 ConfigSurfaceCatalog 以同步更新 README/启动摘要"));
        }
    }

    private static async Task<JsonObject?> CheckSettingsFileAsync(
        IFileSystem fs, string settingsPath, List<SettingsCheckItem> items, ILogger? logger, CancellationToken ct) {
        if (!fs.FileExists(settingsPath)) {
            items.Add(new SettingsCheckItem(SettingsCheckLevel.Warning, "settings-missing",
                $"未找到 {settingsPath} —— 当前全部使用默认值",
                "运行 /config set <key> <value> 或 /init quick 生成配置文件"));
            return null;
        }

        string raw;
        try {
            raw = await fs.ReadAllTextAsync(settingsPath, ct).ConfigureAwait(false);
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            items.Add(new SettingsCheckItem(SettingsCheckLevel.Error, "settings-unreadable",
                $"无法读取 {settingsPath}: {ex.Message}", "检查文件权限/是否被其他程序独占"));
            return null;
        }

        try {
            var json = ConfigFileFormat.ToJson(settingsPath, raw);
            if (JsonNode.Parse(json) is not JsonObject root) {
                items.Add(new SettingsCheckItem(SettingsCheckLevel.Error, "settings-not-object",
                    $"{settingsPath} 顶层不是键值对象", "对照 /config where <key> 修正顶层结构；旧备份在 .legacy/ 目录"));
                return null;
            }
            logger?.LogDebug("配置自检：settings.yml 解析成功");
            return root;
        } catch (Exception ex) when (ex is not OperationCanceledException) {
            items.Add(new SettingsCheckItem(SettingsCheckLevel.Error, "settings-parse-failed",
                $"{settingsPath} 解析失败（YAML/JSON 语法错误或缩进不对）: {FirstLine(ex.Message)}",
                "检查该文件缩进与冒号；或从同目录 .legacy/<时间戳>/ 归档里恢复上一版"));
            return null;
        }
    }

    private static void CheckTypedModel(JsonObject root, List<SettingsCheckItem> items) {
        if (root["current"] is not null and not JsonObject) {
            items.Add(new SettingsCheckItem(SettingsCheckLevel.Error, "current-not-object",
                "settings.yml 的 current 必须是键值对象", "把 current 下改为缩进两格的 key: value 形式"));
            return;
        }
        try {
            _ = RelaxedJsonSerializer.Deserialize(root.ToJsonString(), ConfigJsonContext.Default.SettingsJson);
        } catch (Exception ex) when (ex is not OperationCanceledException) {
            items.Add(new SettingsCheckItem(SettingsCheckLevel.Error, "settings-type-mismatch",
                $"settings.yml 字段类型不匹配: {FirstLine(ex.Message)}",
                "对照 /config where <key> 查看字段位置；布尔写 true/false、字符串加引号"));
        }
    }

    private static void CheckRegisteredKeys(JsonObject root, List<SettingsCheckItem> items) {
        foreach (var (key, setting) in ConfigKeyRegistry.All.OrderBy(kv => kv.Key, StringComparer.Ordinal)) {
            if (!TryResolveValue(root, setting, out var value, out var pathError)) {
                if (pathError is not null)
                    items.Add(new SettingsCheckItem(SettingsCheckLevel.Error, $"invalid-path:{key}", pathError,
                        $"运行 /config where {key} 查看字段位置"));
                continue;
            }
            if (value is null) continue;

            if (setting.Type == "boolean" && !IsBooleanValue(value)) {
                items.Add(new SettingsCheckItem(SettingsCheckLevel.Error, $"invalid-boolean:{key}",
                    $"配置项 {key} 期望 true/false，当前是 {DescribeValue(value)}",
                    $"运行 /config set {key} true 或 /config set {key} false"));
                continue;
            }
            ValidateStringSetting(key, setting, value, items);
        }
    }

    private static void ValidateStringSetting(string key, ConfigSetting setting, JsonNode value, List<SettingsCheckItem> items) {
        if (setting.Type != "string" || value is not JsonValue jsonValue || !jsonValue.TryGetValue<string>(out var text))
            return;

        var options = setting.GetOptions is not null ? setting.GetOptions() : setting.Options;
        if (options is not { Length: > 0 }) return;
        if (options.Any(o => string.Equals(o, text, StringComparison.OrdinalIgnoreCase))) return;

        items.Add(new SettingsCheckItem(SettingsCheckLevel.Error, $"invalid-option:{key}",
            $"配置项 {key} 的值 \"{text}\" 不在允许选项内（可选: {string.Join("/", options)}）",
            $"运行 /config set {key} <可选值> 修正"));
    }

    private static void CheckProfile(JsonObject root, List<SettingsCheckItem> items) {
        var profile = ReadProfile(root);
        if (string.IsNullOrWhiteSpace(profile)) {
            items.Add(new SettingsCheckItem(SettingsCheckLevel.Warning, "profile-missing",
                "未设置 current.profile（供应商预设），模型等按供应商字段可能无法解析",
                "运行 /vendor 查看并切换预设"));
            return;
        }
        if (root["vendor"] is not JsonObject vendors) {
            items.Add(new SettingsCheckItem(SettingsCheckLevel.Error, "vendor-missing",
                $"current.profile = \"{profile}\"，但 settings.yml 没有 vendor 字典",
                "在 vendor 下补该预设节点，或用 /vendor 切换到已有预设"));
            return;
        }
        if (vendors.Any(kv => string.Equals(kv.Key, profile, StringComparison.OrdinalIgnoreCase))) return;

        items.Add(new SettingsCheckItem(SettingsCheckLevel.Error, "profile-not-found",
            $"current.profile = \"{profile}\" 在 vendor 字典中不存在（现有: {string.Join(", ", vendors.Select(kv => kv.Key))}）",
            "用 /vendor 查看可用预设，或在 settings.yml 的 vendor 下补该节点"));
    }

    private static void CheckDeprecatedKeys(JsonObject root, List<SettingsCheckItem> items) {
        if (root["current"] is not JsonObject current) return;
        foreach (var key in DeprecatedKeys) {
            if (current[key] is null) continue;
            items.Add(new SettingsCheckItem(SettingsCheckLevel.Warning, $"deprecated:{key}",
                $"已弃用键 {key} 仍在 settings.yml 中（不会生效）",
                $"运行 /config remove {key} 或编辑 settings.yml 删除 current.{key}"));
        }
    }

    private static async Task CheckLegacyLeftoversAsync(
        IFileSystem fs, AppDataPaths paths, List<SettingsCheckItem> items, CancellationToken ct) {
        var currentDir = Path.Combine(paths.JccDirectory, "current");
        if (fs.DirectoryExists(currentDir)) {
            var leftovers = fs.EnumerateFiles(currentDir, "*", SearchOption.TopDirectoryOnly)
                .Where(f => f.EndsWith(".yml", StringComparison.OrdinalIgnoreCase)
                    || f.EndsWith(".yaml", StringComparison.OrdinalIgnoreCase)
                    || f.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (leftovers.Count > 0)
                items.Add(new SettingsCheckItem(SettingsCheckLevel.Error, "legacy-current-dir",
                    $"current/ 下仍有 {leftovers.Count} 个旧子配置文件：运行时可能覆盖 settings.yml 里的同名键",
                    "重启 jcc 会触发迁移折回 settings.yml 并归档；也可运行 /config check 前确认迁移未被权限拦截"));
        }

        if (fs.FileExists(paths.GlobalConfigFilePath))
            items.Add(new SettingsCheckItem(SettingsCheckLevel.Error, "legacy-global-file",
                $"旧 {paths.GlobalConfigFilePath} 仍存在，可能与 settings.yml 里同名键冲突",
                "重启 jcc 自动折回并归档到 .legacy/；或手动把其中键并入 settings.yml 的 current 后移走该文件"));

        foreach (var legacyPath in LegacyJsonSiblings(paths)) {
            if (!fs.FileExists(legacyPath)) continue;
            items.Add(new SettingsCheckItem(SettingsCheckLevel.Warning, "legacy-json",
                $"旧版 JSON 仍存在（已不再读取）: {legacyPath}",
                "重启 jcc 会自动移入 .legacy/ 归档；也可手动移走"));
        }
        foreach (var legacyPath in ExternalConfigYamlMigration.ExistingLegacyJsonFiles(fs, paths)) {
            items.Add(new SettingsCheckItem(SettingsCheckLevel.Warning, "legacy-external-json",
                $"外部配置旧 JSON 仍存在（应统一为 YAML）: {legacyPath}",
                "重启 jcc 或运行 /config check 会触发 v3 迁移转成 .yml 并归档旧 JSON；若 JSON 无法解析请先修复"));
        }
        await Task.CompletedTask.ConfigureAwait(false);
    }

    private static IEnumerable<string> LegacyJsonSiblings(AppDataPaths paths) {
        var primaries = new[] {
            paths.SettingsFilePath, paths.AuthFilePath, paths.ConfigMigrationsFilePath,
        };
        return primaries
            .Select(p => ConfigFileFormat.LegacyJsonPath(p))
            .Where(p => !primaries.Contains(p, StringComparer.OrdinalIgnoreCase));
    }

    private static async Task CheckAuthFileAsync(
        IFileSystem fs, string authPath, List<SettingsCheckItem> items, CancellationToken ct) {
        if (!fs.FileExists(authPath)) return;

        try {
            var text = await fs.ReadAllTextAsync(authPath, ct).ConfigureAwait(false);
            _ = ConfigFileFormat.ToJson(authPath, text);
            var auth = await ConfigFileFormat.ReadAsync(
                fs, authPath,
                json => RelaxedJsonSerializer.Deserialize(json, ConfigJsonContext.Default.DictionaryStringString),
                cancellationToken: ct).ConfigureAwait(false);
            if (auth is null) {
                items.Add(new SettingsCheckItem(SettingsCheckLevel.Error, "auth-not-object",
                    $"{authPath} 不是可解析的 provider→key 映射", "重新运行 /login 写入凭据"));
                return;
            }
            var empty = auth.Count(kv => string.IsNullOrWhiteSpace(kv.Value));
            if (empty > 0)
                items.Add(new SettingsCheckItem(SettingsCheckLevel.Warning, "auth-empty-values",
                    $"{authPath} 里有 {empty} 个空凭据项（不会生效）",
                    "运行 /login 写入凭据，或删除这些空项"));
        } catch (Exception ex) when (ex is not OperationCanceledException) {
            items.Add(new SettingsCheckItem(SettingsCheckLevel.Error, "auth-parse-failed",
                $"{authPath} 解析失败: {FirstLine(ex.Message)}", "重新运行 /login 生成；旧备份在 .legacy/ 目录"));
        }
    }

    private static bool TryResolveValue(JsonObject root, ConfigSetting setting, out JsonNode? value, out string? error) {
        value = null;
        error = null;
        var segments = ResolveSegments(root, setting);
        JsonNode? current = root;
        foreach (var segment in segments) {
            if (current is not JsonObject obj) {
                error = $"配置项 {setting.Key} 的路径 {string.Join('.', segments)} 中间节点不是对象（在 \"{segment}\" 之前）";
                return false;
            }
            obj.TryGetPropertyValue(segment, out current);
            if (current is null) return true;
        }
        value = current;
        return true;
    }

    private static string[] ResolveSegments(JsonObject root, ConfigSetting setting) {
        var raw = setting.Path is { Length: > 0 } ? setting.Path : ["current", setting.Key];
        if (!raw.Contains(ConfigKeyRegistry.ProfilePlaceholder, StringComparer.Ordinal))
            return [.. raw];

        var profile = ReadProfile(root) ?? string.Empty;
        return raw.Select(s => s == ConfigKeyRegistry.ProfilePlaceholder ? profile : s).ToArray();
    }

    private static string? ReadProfile(JsonObject root) {
        if (root["current"] is JsonObject current
            && current["profile"] is JsonValue value
            && value.TryGetValue<string>(out var profile))
            return profile;
        return null;
    }

    private static bool IsBooleanValue(JsonNode value) {
        if (value is not JsonValue jsonValue) return false;
        if (jsonValue.TryGetValue<bool>(out _)) return true;
        // 手写 YAML 里偶尔带引号的 "true"/"false" 也接受（运行时会按字符串解析）
        return jsonValue.TryGetValue<string>(out var s)
            && (string.Equals(s, "true", StringComparison.OrdinalIgnoreCase)
                || string.Equals(s, "false", StringComparison.OrdinalIgnoreCase));
    }

    private static string DescribeValue(JsonNode value) {
        var text = value.ToJsonString();
        return text.Length > 40 ? text[..40] + "…" : text;
    }

    private static string FirstLine(string text) {
        var index = text.IndexOfAny(['\r', '\n']);
        return index < 0 ? text : text[..index];
    }
}
