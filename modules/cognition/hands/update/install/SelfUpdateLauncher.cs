namespace IO.Services.Update;

/// <summary>独立更新器启动结果。</summary>
public sealed record SelfUpdateLaunchResult(bool Success, string? ErrorMessage = null) {
    /// <summary>成功结果。</summary>
    /// <returns>成功结果。</returns>
    public static SelfUpdateLaunchResult Ok() => new(true);

    /// <summary>失败结果。</summary>
    /// <param name="message">可读失败原因。</param>
    /// <returns>失败结果。</returns>
    public static SelfUpdateLaunchResult Fail(string message) => new(false, message);
}

/// <summary>
/// jcc-update.exe 启动器 — 把更新器复制到 .update 副本再带参启动，
/// 避免更新器锁住安装目录里即将被整包替换的 jcc-update.exe（ADR 0254）。
/// </summary>
public static class SelfUpdateLauncher {
    /// <summary>更新器文件名（安装目录与整包 zip 内同名）。</summary>
    public const string UpdaterFileName = "jcc-update.exe";

    /// <summary>启动更新器（等待 <paramref name="currentPid"/> 退出后替换安装目录并重启 <paramref name="restartExeName"/>）。</summary>
    /// <param name="fs">文件系统。</param>
    /// <param name="exeDir">当前宿主 exe 所在目录（安装目录）。</param>
    /// <param name="currentPid">当前宿主进程 ID。</param>
    /// <param name="restartExeName">更新完成后重启的宿主 exe 文件名。</param>
    /// <param name="bundleZipPath">已校验的整包 zip 路径。</param>
    /// <param name="expectedSha256">整包 zip 的 SHA256。</param>
    /// <returns>启动结果。</returns>
    public static SelfUpdateLaunchResult Launch(IFileSystem fs, string exeDir, int currentPid, string restartExeName, string bundleZipPath, string expectedSha256) {
        ArgumentNullException.ThrowIfNull(fs);
        if (string.IsNullOrWhiteSpace(expectedSha256)) return SelfUpdateLaunchResult.Fail("清单未提供整包 SHA256");
        if (!fs.FileExists(bundleZipPath)) return SelfUpdateLaunchResult.Fail($"更新包不存在: {bundleZipPath}");
        try {
            var updateDir = fs.CombinePath(exeDir, ".update");
            fs.CreateDirectory(updateDir);
            var updaterCopy = fs.CombinePath(updateDir, UpdaterFileName);
            var localUpdater = fs.CombinePath(exeDir, UpdaterFileName);
            if (fs.FileExists(localUpdater)) {
                fs.CopyFile(localUpdater, updaterCopy, overwrite: true);
            } else if (!ExtractUpdaterFromBundle(fs, bundleZipPath, updaterCopy)) {
                return SelfUpdateLaunchResult.Fail($"未找到 {UpdaterFileName}（安装目录与更新包内均缺失），请下载完整 zip 覆盖安装");
            }
            var arguments = $"--wait-pid {currentPid} --zip \"{bundleZipPath}\" --sha256 {expectedSha256} --target \"{exeDir}\" --restart \"{restartExeName}\"";
            var startInfo = new System.Diagnostics.ProcessStartInfo {
                FileName = updaterCopy,
                Arguments = arguments,
                WorkingDirectory = exeDir,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            using var started = System.Diagnostics.Process.Start(startInfo);
            return started is null ? SelfUpdateLaunchResult.Fail("更新器进程启动失败（Process.Start 返回 null）") : SelfUpdateLaunchResult.Ok();
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or InvalidOperationException or InvalidDataException) {
            return SelfUpdateLaunchResult.Fail($"启动更新器失败: {ex.Message}");
        }
    }

    /// <summary>从整包 zip 取出 jcc-update.exe 写入目标路径（兼容 v1.0.0 旧安装目录没有更新器的场景）。</summary>
    /// <param name="fs">文件系统。</param>
    /// <param name="bundleZipPath">整包 zip 路径。</param>
    /// <param name="destinationPath">更新器落盘路径。</param>
    /// <returns>zip 内存在 jcc-update.exe 并已写出返回 true。</returns>
    public static bool ExtractUpdaterFromBundle(IFileSystem fs, string bundleZipPath, string destinationPath) {
        ArgumentNullException.ThrowIfNull(fs);
        using var zipStream = fs.OpenRead(bundleZipPath);
        using var archive = new ZipArchive(zipStream, ZipArchiveMode.Read);
        var entry = archive.Entries.FirstOrDefault(e => string.Equals(e.Name, UpdaterFileName, StringComparison.OrdinalIgnoreCase));
        if (entry is null) return false;
        var parent = Path.GetDirectoryName(destinationPath);
        if (!string.IsNullOrEmpty(parent)) fs.CreateDirectory(parent);
        using var input = entry.Open();
        using var output = fs.CreateStream(destinationPath, FileMode.Create, FileAccess.Write, FileShare.ReadWrite);
        input.CopyTo(output);
        return true;
    }
}
