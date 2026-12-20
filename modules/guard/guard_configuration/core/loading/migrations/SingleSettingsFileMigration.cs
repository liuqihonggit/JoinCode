namespace Core.Configuration;

/// <summary>
/// v2 — 单文件配置收敛（DSG070）：把 <c>current/*.yml</c> 与 <c>global.yml</c> 折回 <c>settings.yml</c>，
/// 顺手把旧 <c>statusline</c> 字段名统一为 <c>statusLine</c>，然后把已折叠的源文件移入
/// <c>~/.jcc/.legacy/&lt;时间戳&gt;/</c> 归档（不物理删除）。
/// <para><b>为什么需要</b>：TASK054 的物理拆分让同一份 <c>current</c> 配置存在三处形态
/// （主文件 / current 子文件 / global 键值），而 <c>/config</c> 只读主文件、运行时却按
/// 「子文件覆盖主文件」合并 —— 出现「<c>/config set</c> 报成功但运行时不生效」和
/// 「同一个键父文件一份、global 一份且值相反」。收敛为唯一主文件后，读写与运行时看到同一份数据。</para>
/// <para><b>优先级</b>：与迁移前运行时实际生效值一致 ——
/// <c>current/*.yml</c> 覆盖主文件；<c>theme</c>/<c>editorMode</c> 以 <c>global.yml</c> 为准
/// （此前运行时经 ConfigurationService 读 global），其余 global 键以主文件/子文件的 current 值为准
/// （此前运行时经 settings.Current 读 settings）。</para>
/// <para><b>幂等</b>：写完 settings.yml 后再搬文件；中途失败时下一次重跑会看到「子文件/global 仍在」，
/// 重新按同样优先级合并并写同一结果；键值相同不会产生差异。</para>
/// </summary>
public sealed class SingleSettingsFileMigration : IConfigMigration {
    private static readonly string[] GlobalAuthoritativeKeys = ["theme", "editorMode"];

    /// <inheritdoc/>
    public int Version => 2;

    /// <inheritdoc/>
    public string Name => "single-settings-file";

    private static JsonSerializerOptions WriteOptions => ConfigIndentedJsonContext.Default.RelaxedOptions();

    /// <inheritdoc/>
    public async Task<ConfigMigrationOutcome> ApplyAsync(
        IFileSystem fs, ILogger? logger, CancellationToken cancellationToken) {
        var paths = AppDataConstants.Paths;
        var settingsPath = paths.SettingsFilePath;
        var jccDir = paths.JccDirectory;
        var currentDir = Path.Combine(jccDir, "current");
        var globalPath = paths.GlobalConfigFilePath;

        var moved = new List<string>();
        var conflicted = new List<string>();

        // 触发遗留 settings.json → settings.yml（旧 json 由格式层归档）
        var root = await ReadObjectAsync(fs, settingsPath, logger, cancellationToken).ConfigureAwait(false)
            ?? new JsonObject();
        var current = EnsureCurrentObject(root);

        var changed = await FoldCurrentSubFilesAsync(
            fs, currentDir, current, moved, conflicted, logger, cancellationToken).ConfigureAwait(false);
        var global = await ReadObjectAsync(fs, globalPath, logger, cancellationToken).ConfigureAwait(false);
        changed |= FoldGlobal(global, current, moved, conflicted);
        changed |= NormalizeStatuslineKey(current, moved);

        if (changed) {
            await ConfigFileFormat.WriteAsync(fs, settingsPath, root.ToJsonString(WriteOptions), cancellationToken)
                .ConfigureAwait(false);
            // 写后回读校验：不一致就不归档旧源（抛异常让迁移保持未完成，下次启动重试），避免把用户配置搬丢
            await VerifyWrittenAsync(fs, settingsPath, root, cancellationToken).ConfigureAwait(false);
            logger?.LogInformation("配置迁移：current/global 已折回 settings.yml（{Keys}）", string.Join(", ", moved));
        }

        // 先写主文件再搬源文件：任何时刻中断都不丢值。旧 json 即使 yml 早已存在（历史双份）也一并归档。
        // 只在主路径是 yml 时才有「同名旧 json」可归档；主路径本身叫 settings.json（测试覆盖）时不能把主文件搬走
        var legacySiblings = new[] {
            (Primary: settingsPath, Legacy: ConfigFileFormat.LegacyJsonPath(settingsPath)),
            (Primary: paths.AuthFilePath, Legacy: ConfigFileFormat.LegacyJsonPath(paths.AuthFilePath)),
            (Primary: paths.ConfigMigrationsFilePath, Legacy: ConfigFileFormat.LegacyJsonPath(paths.ConfigMigrationsFilePath)),
            (Primary: globalPath, Legacy: ConfigFileFormat.LegacyJsonPath(globalPath)),
        }
            .Where(p => !string.Equals(p.Primary, p.Legacy, StringComparison.OrdinalIgnoreCase))
            .Select(p => p.Legacy)
            .ToArray();
        var archived = await ArchiveFoldedSourcesAsync(
            fs, currentDir, globalPath, legacySiblings, jccDir, logger, cancellationToken).ConfigureAwait(false);
        moved.AddRange(archived);
        changed |= archived.Count > 0;

        return changed || conflicted.Count > 0
            ? new ConfigMigrationOutcome(moved, conflicted)
            : ConfigMigrationOutcome.None;
    }

    /// <summary>写后回读：落盘的 settings.yml 必须与内存合并结果语义一致，否则保留旧源并让迁移失败重试。</summary>
    private static async Task VerifyWrittenAsync(
        IFileSystem fs, string settingsPath, JsonObject expected, CancellationToken cancellationToken) {
        var readBack = await ConfigFileFormat.ReadAsync(
            fs, settingsPath, json => JsonNode.Parse(json) as JsonObject, cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        if (readBack is null || !JsonNode.DeepEquals(expected, readBack))
            throw new InvalidOperationException(
                $"配置迁移写后校验失败：{settingsPath} 回读内容与合并结果不一致；旧配置文件未归档，已保留原状");
    }

    private static async Task<bool> FoldCurrentSubFilesAsync(
        IFileSystem fs, string currentDir, JsonObject current,
        List<string> moved, List<string> conflicted, ILogger? logger, CancellationToken cancellationToken) {
        if (!fs.DirectoryExists(currentDir)) return false;

        var changed = false;
        foreach (var stem in EnumerateCurrentStems(fs, currentDir)) {
            var sub = await ReadSubConfigObjectAsync(fs, currentDir, stem, logger, cancellationToken).ConfigureAwait(false);
            if (sub is null) continue;
            changed |= MergeCurrentObject(stem, sub, current, moved, conflicted);
        }
        return changed;
    }

    private static bool MergeCurrentObject(
        string stem, JsonObject sub, JsonObject current, List<string> moved, List<string> conflicted) {
        var changed = false;
        foreach (var (rawKey, value) in sub) {
            if (value is null) continue;
            var key = NormalizeKey(rawKey);
            var cloned = value.DeepClone();
            if (current[key] is not null && !JsonNode.DeepEquals(current[key], cloned))
                conflicted.Add($"{stem}.{key}");
            current[key] = cloned;
            moved.Add($"{stem}.{key}");
            changed = true;
        }
        return changed;
    }

    private static bool FoldGlobal(
        JsonObject? global, JsonObject current, List<string> moved, List<string> conflicted) {
        if (global is not { Count: > 0 }) return false;

        var changed = false;
        foreach (var (rawKey, value) in global) {
            if (value is null) continue;
            changed |= MergeGlobalValue(NormalizeKey(rawKey), value, current, moved, conflicted);
        }
        return changed;
    }

    private static bool MergeGlobalValue(
        string key, JsonNode value, JsonObject current, List<string> moved, List<string> conflicted) {
        var cloned = value.DeepClone();
        if (current[key] is null) {
            current[key] = cloned;
            moved.Add(key);
            return true;
        }
        if (JsonNode.DeepEquals(current[key], cloned)) return false;

        conflicted.Add(key);
        // 迁移前运行时权威源：theme/editorMode 读 global；其余读 settings.Current
        if (!GlobalAuthoritativeKeys.Contains(key, StringComparer.Ordinal)) return false;
        current[key] = cloned;
        moved.Add(key);
        return true;
    }

    /// <summary>旧字段名 <c>statusline</c> → <c>statusLine</c>（只改名，不丢 enabled/format）。</summary>
    private static bool NormalizeStatuslineKey(JsonObject current, List<string> moved) {
        if (current["statusline"] is not JsonObject legacy) return false;

        if (current["statusLine"] is JsonObject target) {
            foreach (var (k, v) in legacy) {
                if (v is null || target[k] is not null) continue;
                target[k] = v.DeepClone();
            }
        } else {
            current["statusLine"] = legacy.DeepClone();
        }
        current.Remove("statusline");
        moved.Add("current.statusline→current.statusLine");
        return true;
    }

    private static string NormalizeKey(string key) => key == "statusline" ? "statusLine" : key;

    private static JsonObject EnsureCurrentObject(JsonObject root) {
        if (root["current"] is JsonObject existing)
            return existing;
        var current = new JsonObject();
        root["current"] = current;
        return current;
    }

    private static IEnumerable<string> EnumerateCurrentStems(IFileSystem fs, string currentDir) {
        var stems = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in fs.EnumerateFiles(currentDir, "*", SearchOption.TopDirectoryOnly)) {
            var name = Path.GetFileName(file);
            if (IsYamlExt(name) || name.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                stems.Add(Path.GetFileNameWithoutExtension(name));
        }
        return stems;
    }

    /// <summary>读 current/&lt;stem&gt;.yml（缺失时读同名旧 json）为 JSON 对象 —— 不触发格式层归档，
    /// 由本迁移把整个 current 目录一起归档。</summary>
    private static async Task<JsonObject?> ReadSubConfigObjectAsync(
        IFileSystem fs, string currentDir, string stem, ILogger? logger, CancellationToken cancellationToken) {
        var yamlPath = Path.Combine(currentDir, stem + ".yml");
        var formatPath = yamlPath;
        string text;
        if (fs.FileExists(yamlPath)) {
            text = await fs.ReadAllTextAsync(yamlPath, cancellationToken).ConfigureAwait(false);
        } else {
            formatPath = Path.Combine(currentDir, stem + ".json");
            if (!fs.FileExists(formatPath)) return null;
            text = await fs.ReadAllTextAsync(formatPath, cancellationToken).ConfigureAwait(false);
        }

        try {
            return JsonNode.Parse(ConfigFileFormat.ToJson(yamlPath, text)) as JsonObject;
        } catch (Exception ex) when (ex is JsonException or InvalidOperationException) {
            logger?.LogWarning(ex, "配置迁移：跳过无法解析的子文件 {Path}", formatPath);
            return null;
        }
    }

    private static bool IsYamlExt(string name) =>
        name.EndsWith(".yml", StringComparison.OrdinalIgnoreCase) ||
        name.EndsWith(".yaml", StringComparison.OrdinalIgnoreCase);

    private static async Task<JsonObject?> ReadObjectAsync(
        IFileSystem fs, string path, ILogger? logger, CancellationToken cancellationToken) {
        return await ConfigFileFormat.ReadAsync(
            fs,
            path,
            json => {
                try {
                    return JsonNode.Parse(json) as JsonObject;
                } catch (JsonException) {
                    return null;
                }
            },
            logger,
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 把已经折回主文件的 current/* 与 global.yml 移入 <c>.legacy/&lt;时间戳&gt;/</c>。
    /// 返回搬动的文件相对名（用于迁移报告）。
    /// </summary>
    private static async Task<List<string>> ArchiveFoldedSourcesAsync(
        IFileSystem fs, string currentDir, string globalPath, string[] legacySiblings, string jccDir,
        ILogger? logger, CancellationToken cancellationToken) {
        var archived = new List<string>();
        var currentFiles = fs.DirectoryExists(currentDir)
            ? fs.EnumerateFiles(currentDir, "*", SearchOption.TopDirectoryOnly).ToList()
            : [];
        var hasGlobal = fs.FileExists(globalPath);
        var existingLegacy = legacySiblings
            .Where(p => !string.Equals(p, globalPath, StringComparison.OrdinalIgnoreCase)
                && !string.Equals(p, currentDir, StringComparison.OrdinalIgnoreCase)
                && fs.FileExists(p))
            .ToList();
        if (currentFiles.Count == 0 && !hasGlobal && existingLegacy.Count == 0)
            return archived;

        var archiveRoot = UniqueArchiveRoot(fs, jccDir);
        var archiveCurrent = Path.Combine(archiveRoot, "current");
        fs.CreateDirectory(archiveCurrent);

        foreach (var file in currentFiles) {
            cancellationToken.ThrowIfCancellationRequested();
            var name = Path.GetFileName(file);
            fs.MoveFile(file, Path.Combine(archiveCurrent, name), overwrite: false);
            archived.Add($"archive:current/{name}");
        }

        if (hasGlobal) {
            fs.MoveFile(globalPath, Path.Combine(archiveRoot, "global.yml"), overwrite: false);
            archived.Add("archive:global.yml");
        }

        foreach (var legacyPath in existingLegacy) {
            var name = Path.GetFileName(legacyPath);
            fs.MoveFile(legacyPath, Path.Combine(archiveRoot, name), overwrite: false);
            archived.Add($"archive:{name}");
        }

        logger?.LogInformation("配置迁移：已归档 {Count} 个旧配置源 → {Archive}", archived.Count, archiveRoot);
        await Task.CompletedTask.ConfigureAwait(false);
        return archived;
    }

    private static string UniqueArchiveRoot(IFileSystem fs, string jccDir) {
        var stamp = DateTime.UtcNow.ToString("yyyyMMddHHmmss");
        var archiveRoot = Path.Combine(jccDir, ".legacy", stamp);
        var suffix = 0;
        while (fs.DirectoryExists(archiveRoot)) {
            suffix++;
            archiveRoot = Path.Combine(jccDir, ".legacy", $"{stamp}-{suffix}");
        }
        return archiveRoot;
    }
}
