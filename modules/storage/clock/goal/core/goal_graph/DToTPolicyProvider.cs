namespace Core.Goal;

/// <summary>
/// 换向门策略解析 — 内嵌 <c>policy.yml</c> 优先，<c>JCC_DTOT_DIR</c> 同名文件覆盖；读取失败回退默认值。
/// <para>
/// 门控属于执行期增强，策略读不到时用内置默认（3 次）而不是阻断执行（fail-open）。
/// </para>
/// </summary>
internal static class DToTPolicyProvider {
    private static readonly Lazy<DToTPolicy> Embedded = new(DToTPolicyLoader.LoadEmbedded, LazyThreadSafetyMode.ExecutionAndPublication);
    private static DToTPolicy? _cached;

    /// <summary>
    /// 解析当前生效策略（不可变快照 + CAS，避免显式锁，JCC4008）。
    /// </summary>
    /// <param name="fileSystem">文件系统抽象；为空时只用内嵌策略。</param>
    /// <returns>策略。</returns>
    public static DToTPolicy Resolve(IFileSystem? fileSystem) {
        var cached = Volatile.Read(ref _cached);
        if (cached is not null) {
            return cached;
        }

        var resolved = LoadOverride(fileSystem) ?? Embedded.Value;
        var winner = Interlocked.CompareExchange(ref _cached, resolved, null);
        return winner ?? resolved;
    }

    private static DToTPolicy? LoadOverride(IFileSystem? fileSystem) {
        var directory = Environment.GetEnvironmentVariable(JccEnvVar.DToTMutableStateDir.ToValue());
        if (string.IsNullOrWhiteSpace(directory) || fileSystem is null) {
            return null;
        }

        try {
            var path = Path.Combine(directory, "policy.yml");
            if (!fileSystem.FileExists(path)) {
                return null;
            }

            using var stream = fileSystem.OpenRead(path);
            using var reader = new StreamReader(stream);
            return DToTPolicyLoader.Parse(reader.ReadToEnd(), path);
        } catch (Exception ex) {
            Diag.WriteLine($"[DTOT-DIRECTION-CHANGE] 外部策略读取失败，回退内嵌默认: {ex.Message}");
            return null;
        }
    }
}
