namespace Core.Configuration;

/// <summary>
/// 脏读重试辅助 — mmap + FileShare.ReadWrite 允许并发读写，脏读时指数退避重试16次
/// <para>16次源自二进制指数退避（以太网冲突解决），1,2,4,8...ms 上限1024ms</para>
/// <para>对 JsonException（脏读特征）和 IOException（文件锁竞争）重试，其他异常不重试</para>
/// </summary>
internal static class DirtyReadRetry {
    /// <summary>
    /// 读取并解析 — 并发写导致 JsonException 时指数退避重试16次
    /// </summary>
    /// <param name="readAsync">文件读取函数（返回文件内容）</param>
    /// <param name="parse">JSON 解析函数（返回解析结果或抛 JsonException）</param>
    /// <param name="path">文件路径（用于日志）</param>
    /// <param name="logger">日志器（可选）</param>
    /// <param name="cancellationToken">取消令牌</param>
    public static async Task<T?> ReadWithRetryAsync<T>(
        Func<Task<string>> readAsync,
        Func<string, T?> parse,
        string path,
        ILogger? logger = null,
        CancellationToken cancellationToken = default) {
        // 上一次解析失败时读到的内容：脏读的特征是「下次读到的内容变了」，一字不差说明写入早已结束
        string? lastTorn = null;
        for (var attempt = 0; attempt < 16; attempt++) {
            var text = (string?)null;
            try {
                text = await readAsync().ConfigureAwait(false);
                return parse(text);
            } catch (Exception ex) when (ex is JsonException or IOException) {
                // 永久损坏的文件不是脏读：内容稳定却解析失败，继续退避只会白等 7 秒（每次加载都重复）。
                // IOException 不适用 —— 读都读不到内容，文件锁竞争仍按完整退避等待写入方释放。
                if (ex is JsonException && string.Equals(text, lastTorn, StringComparison.Ordinal)) {
                    logger?.LogWarning("配置文件内容稳定但无法解析（非脏读，不再重试），使用默认值: {Path}", path);
                    return default;
                }
                lastTorn = text;
                await Task.Delay(Math.Min(1 << attempt, 1024), cancellationToken).ConfigureAwait(false);
            } catch (Exception ex) {
                logger?.LogWarning(ex, "配置文件读取失败: {Path}", path);
                return default;
            }
        }
        logger?.LogWarning("配置文件解析失败（16次重试后仍脏读），使用默认值: {Path}", path);
        return default;
    }
}
