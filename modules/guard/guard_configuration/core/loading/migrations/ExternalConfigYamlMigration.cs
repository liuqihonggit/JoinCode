namespace Core.Configuration;

/// <summary>
/// v3 — 外部配置文件统一 YAML（DSG070 第三批）：把仍在用 JSON 的用户可编辑外部配置迁成同内容 YAML，
/// 旧 JSON 移入 <c>~/.jcc/.legacy/&lt;时间戳&gt;/</c> 归档（不物理删除）。
/// <para>覆盖：<c>gui-preferences</c>、<c>dsh-settings</c>、<c>lsp-servers</c>、<c>keyword-sections</c>、
/// <c>mcp/connections</c>、<c>mcp/auth</c>。规则：YAML 已存在则只归档旧 JSON（不覆盖用户新编辑）；
/// JSON 无法解析则保留原文件不改写（交给 <c>/config check</c> 报告）。</para>
/// <para>会话/遥测等追加式 <c>.jsonl</c> 与机器状态 JSON 不属于"用户可编辑配置"，不在此迁移范围。</para>
/// </summary>
public sealed class ExternalConfigYamlMigration : IConfigMigration {
    /// <inheritdoc/>
    public int Version => 3;

    /// <inheritdoc/>
    public string Name => "external-config-yaml";

    /// <summary>
    /// 参与 YAML 统一的外部配置主路径（.yml）列表 —— 供迁移与 <c>/config check</c> 的旧 JSON 检查共用。
    /// </summary>
    /// <param name="paths">路径根。</param>
    public static IReadOnlyList<string> YamlPrimaryPaths(AppDataPaths paths) {
        var mcpDir = paths.McpDirectory;
        return [
            paths.GuiPreferencesFilePath,
            paths.DshSettingsFilePath,
            paths.LspServersFilePath,
            paths.KeywordSectionsFilePath,
            Path.Combine(mcpDir, paths.Files.McpConnectionsFileName),
            Path.Combine(mcpDir, paths.Files.McpAuthFileName),
        ];
    }

    /// <summary>当前仍存在于磁盘的旧 JSON 外部配置路径（迁移未完成或转换失败时非空）。</summary>
    /// <param name="fs">文件系统。</param>
    /// <param name="paths">路径根。</param>
    public static IReadOnlyList<string> ExistingLegacyJsonFiles(IFileSystem fs, AppDataPaths paths) {
        return YamlPrimaryPaths(paths)
            .Select(primary => (Primary: primary, Legacy: ConfigFileFormat.LegacyJsonPath(primary)))
            .Where(p => !string.Equals(p.Primary, p.Legacy, StringComparison.OrdinalIgnoreCase) && fs.FileExists(p.Legacy))
            .Select(p => p.Legacy)
            .ToList();
    }

    /// <inheritdoc/>
    public async Task<ConfigMigrationOutcome> ApplyAsync(
        IFileSystem fs, ILogger? logger, CancellationToken cancellationToken) {
        var paths = AppDataConstants.Paths;
        var moved = new List<string>();
        var conflicted = new List<string>();
        var archiveRoot = (string?)null;

        foreach (var primary in YamlPrimaryPaths(paths)) {
            cancellationToken.ThrowIfCancellationRequested();
            var legacy = ConfigFileFormat.LegacyJsonPath(primary);
            if (string.Equals(primary, legacy, StringComparison.OrdinalIgnoreCase)) continue;
            if (!fs.FileExists(legacy)) continue;

            if (!fs.FileExists(primary)) {
                var json = await fs.ReadAllTextAsync(legacy, cancellationToken).ConfigureAwait(false);
                if (!TryValidateJson(json)) {
                    conflicted.Add($"{Relative(paths, legacy)}(JSON 无法解析，保留原文件)");
                    logger?.LogWarning("外部配置 YAML 迁移跳过无法解析的 {Legacy}", legacy);
                    continue;
                }
                await ConfigFileFormat.WriteAsync(fs, primary, json, cancellationToken).ConfigureAwait(false);
                await VerifyConvertedAsync(fs, primary, legacy, cancellationToken).ConfigureAwait(false);
                moved.Add($"yaml:{Relative(paths, primary)}");
            }

            archiveRoot ??= UniqueArchiveRoot(fs, paths.JccDirectory);
            var destination = Path.Combine(archiveRoot, Relative(paths, legacy));
            DirectoryHelper.EnsureDirectoryExists(fs, Path.GetDirectoryName(destination));
            fs.MoveFile(legacy, destination, overwrite: false);
            moved.Add($"archive:{Relative(paths, legacy)}");
        }

        if (moved.Count > 0)
            logger?.LogInformation("外部配置统一 YAML 完成：{Moved}", string.Join(", ", moved));
        return moved.Count > 0 || conflicted.Count > 0
            ? new ConfigMigrationOutcome(moved, conflicted)
            : ConfigMigrationOutcome.None;
    }

    private static bool TryValidateJson(string text) {
        if (string.IsNullOrWhiteSpace(text)) return false;
        try {
            _ = JsonNode.Parse(text);
            return true;
        } catch (JsonException) {
            return false;
        }
    }

    private static async Task VerifyConvertedAsync(
        IFileSystem fs, string primary, string legacy, CancellationToken cancellationToken) {
        var expected = await fs.ReadAllTextAsync(legacy, cancellationToken).ConfigureAwait(false);
        var actual = await ConfigFileFormat.ReadAsync(
            fs, primary, json => json, cancellationToken: cancellationToken).ConfigureAwait(false);
        if (actual is null || !JsonNode.DeepEquals(JsonNode.Parse(expected), JsonNode.Parse(actual)))
            throw new InvalidOperationException(
                $"外部配置 YAML 写后校验失败：{primary} 与 {legacy} 内容不一致；旧文件未归档，已保留原状");
    }

    private static string Relative(AppDataPaths paths, string path) =>
        Path.GetRelativePath(paths.JccDirectory, path).Replace('\\', '/');

    private static string UniqueArchiveRoot(IFileSystem fs, string jccDir) {
        var stamp = DateTime.UtcNow.ToString("yyyyMMddHHmmss");
        var root = Path.Combine(jccDir, ".legacy", stamp);
        var suffix = 0;
        while (fs.DirectoryExists(root)) {
            suffix++;
            root = Path.Combine(jccDir, ".legacy", $"{stamp}-{suffix}");
        }
        return root;
    }
}
