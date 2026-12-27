namespace IO.Services.Update;

/// <summary>待安装更新标记 — 自动更新下载完整包后写入 &lt;exeDir&gt;/.update/pending-update.json，下次启动在显示界面前应用。</summary>
public sealed record PendingUpdateState {
    /// <summary>目标版本。</summary>
    public required string Version { get; init; }

    /// <summary>已校验的整包 zip 路径。</summary>
    public required string ZipPath { get; init; }

    /// <summary>整包 zip 的 SHA256（小写十六进制）。</summary>
    public required string Sha256 { get; init; }
}

/// <summary>
/// 启动前应用待安装更新 — 宿主入口（CLI 交互路径 / GUI）在显示界面前调用；
/// 命中有效标记时拉起更新器并返回 true，宿主应立即退出交给更新器替换并重启（ADR 0254）。
/// </summary>
public static class PendingUpdateBootstrap {
    /// <summary>待安装标记文件名（位于 &lt;exeDir&gt;/.update/ 下）。</summary>
    public const string PendingFileName = "pending-update.json";

    /// <summary>待安装标记路径。</summary>
    /// <param name="fs">文件系统。</param>
    /// <param name="exeDir">宿主 exe 目录。</param>
    /// <returns>标记文件完整路径。</returns>
    public static string GetPendingPath(IFileSystem fs, string exeDir) => fs.CombinePath(exeDir, ".update", PendingFileName);

    /// <summary>写入待安装标记（自动更新下载完整包后调用）。</summary>
    /// <param name="fs">文件系统。</param>
    /// <param name="pendingPath">标记路径。</param>
    /// <param name="state">待安装状态。</param>
    /// <param name="ct">取消令牌。</param>
    /// <returns>写入任务。</returns>
    public static async Task SaveAsync(IFileSystem fs, string pendingPath, PendingUpdateState state, CancellationToken ct = default) {
        ArgumentNullException.ThrowIfNull(fs);
        var dir = Path.GetDirectoryName(pendingPath);
        if (!string.IsNullOrEmpty(dir)) fs.CreateDirectory(dir);
        var json = RelaxedJsonSerializer.Serialize(state, PendingUpdateJsonContext.Default);
        await fs.WriteAllTextAsync(pendingPath, json, ct).ConfigureAwait(false);
    }

    /// <summary>读取待安装标记（不存在或损坏返回 null）。</summary>
    /// <param name="fs">文件系统。</param>
    /// <param name="pendingPath">标记路径。</param>
    /// <param name="ct">取消令牌。</param>
    /// <returns>待安装状态或 null。</returns>
    public static async Task<PendingUpdateState?> LoadAsync(IFileSystem fs, string pendingPath, CancellationToken ct = default) {
        ArgumentNullException.ThrowIfNull(fs);
        if (!fs.FileExists(pendingPath)) return null;
        try {
            var json = await fs.ReadAllTextAsync(pendingPath, ct).ConfigureAwait(false);
            return RelaxedJsonSerializer.Deserialize<PendingUpdateState>(json, PendingUpdateJsonContext.Default.PendingUpdateState);
        } catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException) {
            Diag.WriteLine($"[UPDATE] 读取 pending 标记失败: {ex.Message}");
            return null;
        }
    }

    /// <summary>宿主启动入口调用：存在有效标记时拉起更新器并返回 true（宿主应立即退出）。</summary>
    /// <param name="fs">文件系统。</param>
    /// <param name="ct">取消令牌。</param>
    /// <returns>已拉起更新器返回 true。</returns>
    public static Task<bool> TryApplyAsync(IFileSystem fs, CancellationToken ct = default) {
        var processPath = Environment.ProcessPath;
        var exeDir = string.IsNullOrEmpty(processPath) ? null : Path.GetDirectoryName(processPath);
        if (string.IsNullOrEmpty(exeDir) || string.IsNullOrEmpty(processPath)) return Task.FromResult(false);
        return TryApplyCoreAsync(fs, exeDir, Environment.ProcessId, Path.GetFileName(processPath), ct);
    }

    /// <summary>可注入目录与进程信息的核心（宿主与测试共用）。</summary>
    /// <param name="fs">文件系统。</param>
    /// <param name="exeDir">宿主 exe 目录。</param>
    /// <param name="currentPid">当前宿主进程 ID。</param>
    /// <param name="restartExeName">更新后重启的宿主 exe 文件名。</param>
    /// <param name="ct">取消令牌。</param>
    /// <returns>已拉起更新器返回 true。</returns>
    public static async Task<bool> TryApplyCoreAsync(IFileSystem fs, string exeDir, int currentPid, string restartExeName, CancellationToken ct = default) {
        ArgumentNullException.ThrowIfNull(fs);
        var pendingPath = GetPendingPath(fs, exeDir);
        var state = await LoadAsync(fs, pendingPath, ct).ConfigureAwait(false);
        if (state is null) return false;
        if (!fs.FileExists(state.ZipPath)) {
            Diag.WriteLine($"[UPDATE] pending 整包不存在，清除标记: {state.ZipPath}");
            DeletePending(fs, pendingPath);
            return false;
        }
        var actual = ComputeSha256(fs, state.ZipPath);
        if (!string.Equals(actual, state.Sha256, StringComparison.OrdinalIgnoreCase)) {
            Diag.WriteLine("[UPDATE] pending 整包 SHA256 不匹配，清除标记");
            DeletePending(fs, pendingPath);
            return false;
        }
        var launch = SelfUpdateLauncher.Launch(fs, exeDir, currentPid, restartExeName, state.ZipPath, state.Sha256);
        if (!launch.Success) {
            Diag.WriteLine($"[UPDATE] pending 更新器启动失败: {launch.ErrorMessage}");
            return false;
        }
        Diag.WriteLine($"[UPDATE] pending v{state.Version} 更新器已启动，本进程退出");
        return true;
    }

    private static void DeletePending(IFileSystem fs, string pendingPath) {
        try {
            if (fs.FileExists(pendingPath)) fs.DeleteFile(pendingPath);
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            Diag.WriteLine($"[UPDATE] 清除 pending 标记失败: {ex.Message}");
        }
    }

    private static string ComputeSha256(IFileSystem fs, string path) {
        using var stream = fs.OpenRead(path);
        using var sha = SHA256.Create();
        return Convert.ToHexString(sha.ComputeHash(stream)).ToLowerInvariant();
    }
}

/// <summary>待安装更新标记 JSON 序列化上下文（NativeAOT 源码生成）。</summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, WriteIndented = true)]
[JsonSerializable(typeof(PendingUpdateState))]
internal sealed partial class PendingUpdateJsonContext : JsonSerializerContext;
