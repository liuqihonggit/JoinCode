namespace Core.Configuration;

/// <summary>
/// 配置文件格式层 —— 用户可见格式统一 YAML，JSON 仅作为内部 DTO 绑定中间表示（ADR 0176）。
/// <para>
/// 所有 settings/auth/global/managed 及其子文件的读写都必须经过本类：
/// 读取时把磁盘文本转成 JSON 文本交给 source-gen DTO，写入时把 JSON 文本转回 YAML。
/// </para>
/// <para>
/// 迁移窗口：主路径是 <c>*.yml</c>；当它不存在而同名旧 <c>*.json</c> 存在时，读旧文件并在校验通过后
/// 原子写出 yml，旧 json 保留不删（ADR 0176 P2）。
/// </para>
/// </summary>
public static class ConfigFileFormat {
    /// <summary>是否为 YAML 扩展名（<c>.yml</c> / <c>.yaml</c>，大小写不敏感）。</summary>
    /// <param name="path">文件路径。</param>
    public static bool IsYaml(string path) => ConfigTextFormat.IsYaml(path);

    /// <summary>同名旧 JSON 路径（迁移窗口读取用）。</summary>
    /// <param name="path">YAML 文件路径。</param>
    public static string LegacyJsonPath(string path) => ConfigTextFormat.LegacyJsonPath(path);

    /// <summary>磁盘文本转 JSON 文本：YAML 转成等价 JSON，其余原样返回。</summary>
    /// <param name="path">文件路径（决定格式）。</param>
    /// <param name="text">磁盘文本。</param>
    public static string ToJson(string path, string text) => ConfigTextFormat.ToJson(path, text);

    /// <summary>JSON 文本转落盘文本：YAML 路径输出 YAML，其余原样返回。</summary>
    /// <param name="path">文件路径（决定格式）。</param>
    /// <param name="json">JSON 文本。</param>
    public static string FromJson(string path, string json) => ConfigTextFormat.FromJson(path, json);

    /// <summary>
    /// 读取文件并解析 —— 主 yml 优先，缺失时回退旧 json（并尝试一次性迁移），
    /// 解析失败按 <see cref="DirtyReadRetry"/> 的脏读策略重试。
    /// </summary>
    /// <typeparam name="T">目标 DTO。</typeparam>
    /// <param name="fs">文件系统。</param>
    /// <param name="path">主路径（yml）。</param>
    /// <param name="parse">JSON 文本 → DTO。</param>
    /// <param name="logger">可选日志。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>解析结果；文件不存在或不可解析时返回 default。</returns>
    public static async Task<T?> ReadAsync<T>(
        IFileSystem fs,
        string path,
        Func<string, T?> parse,
        ILogger? logger = null,
        CancellationToken cancellationToken = default) {
        var sourcePath = await ResolveSourcePathAsync(fs, path, logger, cancellationToken).ConfigureAwait(false);
        if (sourcePath is null) {
            return default;
        }

        return await DirtyReadRetry.ReadWithRetryAsync(
            () => fs.ReadAllTextAsync(sourcePath, cancellationToken),
            text => parse(ToJson(path, text)),
            sourcePath,
            logger,
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>写入 JSON 文本 —— 按路径格式转换后原子替换（临时文件 + rename）。</summary>
    /// <param name="fs">文件系统。</param>
    /// <param name="path">目标路径。</param>
    /// <param name="json">JSON 文本。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    public static async Task WriteAsync(
        IFileSystem fs, string path, string json, CancellationToken cancellationToken = default) {
        DirectoryHelper.EnsureDirectoryExists(fs, Path.GetDirectoryName(path));

        var text = FromJson(path, json);
        var tempPath = path + ".tmp";
        await fs.WriteAllTextAsync(tempPath, text, cancellationToken).ConfigureAwait(false);
        fs.MoveFile(tempPath, path, overwrite: true);
    }

    /// <summary>
    /// 解析本次读取的真实文件：主文件存在直接读；否则读旧 json 并在校验通过后迁移写出 yml。
    /// </summary>
    /// <returns>要读取的文件路径；两者都不存在返回 null。</returns>
    private static async Task<string?> ResolveSourcePathAsync(
        IFileSystem fs, string path, ILogger? logger, CancellationToken cancellationToken) {
        if (fs.FileExists(path)) {
            return path;
        }

        if (!IsYaml(path)) {
            return null;
        }

        var legacyPath = LegacyJsonPath(path);
        if (!fs.FileExists(legacyPath)) {
            return null;
        }

        var json = await fs.ReadAllTextAsync(legacyPath, cancellationToken).ConfigureAwait(false);
        if (!IsValidJson(json)) {
            // 旧文件本身不可解析：交给上层按损坏源处理，不做迁移写出（避免把坏文件固化成 yml）
            return legacyPath;
        }

        try {
            await WriteAsync(fs, path, json, cancellationToken).ConfigureAwait(false);
            // DSG070：yml 已成功落盘后把旧 json 移入 .legacy/<时间戳>/，不再在主路径留一份内容不同的旧配置
            // （旧文件是"保留可回滚"，移进归档目录同样可回滚，但不再被用户误当成生效配置）。
            ArchiveLegacyFile(fs, legacyPath, logger);
            return path;
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            // 迁移失败不影响本次读取：仍用旧 json，下次启动重试
            logger?.LogWarning(ex, "配置迁移写出失败（{Primary}），本次继续读取旧文件 {Legacy}", path, legacyPath);
            return legacyPath;
        }
    }

    /// <summary>
    /// 把已迁移的旧 json 移入同级 <c>.legacy/&lt;UTC 时间戳&gt;/</c> 归档目录（DSG070）。
    /// <para>不物理删除：用户仍可从归档目录回滚；但主配置目录不再同时摆着 yml/json 两份。</para>
    /// </summary>
    private static void ArchiveLegacyFile(IFileSystem fs, string legacyPath, ILogger? logger) {
        try {
            var dir = Path.GetDirectoryName(legacyPath);
            if (string.IsNullOrEmpty(dir)) return;

            var archiveDir = Path.Combine(dir, ".legacy", DateTime.UtcNow.ToString("yyyyMMddHHmmss"));
            if (!fs.DirectoryExists(archiveDir))
                fs.CreateDirectory(archiveDir);

            var destination = Path.Combine(archiveDir, Path.GetFileName(legacyPath));
            fs.MoveFile(legacyPath, destination, overwrite: true);
            logger?.LogInformation("配置迁移：旧文件已归档 {Legacy} → {Archive}", legacyPath, destination);
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            // 归档失败不影响本次读取与 yml 主路径：旧文件留在原地，下次启动再试
            logger?.LogWarning(ex, "配置迁移：旧文件归档失败（保留原处）{Legacy}", legacyPath);
        }
    }

    /// <summary>JSON 语法校验（允许注释与尾逗号，与 <see cref="RelaxedJsonSerializer"/> 对齐）。</summary>
    private static bool IsValidJson(string json) {
        try {
            using var _ = JsonDocument.Parse(json, new JsonDocumentOptions {
                CommentHandling = JsonCommentHandling.Skip,
                AllowTrailingCommas = true,
            });
            return true;
        } catch (JsonException) {
            return false;
        }
    }
}
