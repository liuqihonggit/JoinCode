namespace JoinCode.Updater;

/// <summary>
/// 整包更新执行器 — 等主进程退出 → 校验 zip → 解压 staging → 逐文件备份替换（失败回滚）→ 重启宿主。
/// 约定目标目录的 .update 与安装目录同卷（rename 原子），且更新器自身运行在 .update 副本里，
/// 不锁住安装目录中即将被替换的 jcc-update.exe。
/// </summary>
internal static class UpdateInstaller {
    /// <summary>整包必须包含的宿主 exe；缺任何一个都视为不完整包，拒绝替换。</summary>
    private static readonly string[] RequiredExeNames = ["jcc.exe", "jcc-gui.exe", "jcchub.exe", "jccperception.exe", "jcc-update.exe"];

    /// <summary>执行一次整包更新。</summary>
    /// <param name="fs">文件系统抽象。</param>
    /// <param name="options">已解析的启动参数。</param>
    /// <param name="ct">取消令牌。</param>
    /// <returns>0 成功；1 失败。</returns>
    internal static async Task<int> RunAsync(IFileSystem fs, UpdaterOptions options, CancellationToken ct = default) {
        var log = new UpdateLog();
        var targetDir = fs.GetFullPath(options.TargetDirectory.Value);
        var updateDir = fs.CombinePath(targetDir, ".update");
        var zipPath = options.ZipPath.Value;
        var logPath = options.LogPath.IsEmpty ? fs.CombinePath(updateDir, "update.log") : options.LogPath.Value;
        try {
            log.Info($"start pid={Environment.ProcessId} waitPid={options.WaitPid} target={targetDir}");
            if (!fs.FileExists(zipPath))
                throw new InvalidOperationException($"更新包不存在: {zipPath}");
            var actualSha = ComputeSha256(fs, zipPath);
            if (!string.Equals(actualSha, options.ExpectedSha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException($"更新包 SHA256 不匹配: 期望={options.ExpectedSha256} 实际={actualSha}");
            log.Info($"zip sha256 ok: {actualSha}");

            if (options.WaitPid > 0) {
                await WaitForMainExitAsync(options.WaitPid, TimeSpan.FromSeconds(options.WaitSeconds), ct).ConfigureAwait(false);
                log.Info($"main process exited: pid={options.WaitPid}");
            }
            StopResidentProcesses(fs, targetDir, log);

            var stagingDir = fs.CombinePath(updateDir, "staging");
            var backupDir = fs.CombinePath(updateDir, "backup");
            ResetDirectory(fs, stagingDir);
            ResetDirectory(fs, backupDir);
            ExtractAndValidate(fs, zipPath, stagingDir, log);
            ApplyStagedFiles(fs, stagingDir, targetDir, backupDir, log);
            log.Info("files replaced");
            CleanupAfterSuccess(fs, stagingDir, backupDir, zipPath, updateDir, log);
            return StartRestartedHost(fs, targetDir, options.RestartExeName, log);
        } catch (OperationCanceledException) {
            log.Error("取消：更新未完成");
            return 1;
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or InvalidDataException) {
            log.Error(ex.Message);
            return 1;
        } finally {
            await log.FlushAsync(fs, logPath).ConfigureAwait(false);
        }
    }

    private static async Task WaitForMainExitAsync(int pid, TimeSpan timeout, CancellationToken ct) {
        Process proc;
        try {
            proc = Process.GetProcessById(pid);
        } catch (ArgumentException) {
            return; // 已经退出
        }
        using (proc) {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(timeout);
            try {
                await proc.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);
            } catch (OperationCanceledException) when (!ct.IsCancellationRequested) {
                throw new InvalidOperationException($"等待主进程退出超时（pid={pid}, {timeout.TotalSeconds:F0}s）");
            }
        }
    }

    /// <summary>停掉仍然从安装目录运行的同目录常驻进程（如 jcchub / jccperception），否则它们锁住待替换文件。</summary>
    private static void StopResidentProcesses(IFileSystem fs, string targetDir, UpdateLog log) {
        var prefix = WithTrailingSeparator(targetDir);
        var self = Environment.ProcessId;
        var unreadable = 0;
        foreach (var proc in Process.GetProcesses()) {
            using (proc) {
                if (proc.Id == self) continue;
                string? exePath = null;
                try {
                    exePath = proc.MainModule?.FileName;
                } catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or NotSupportedException) {
                    unreadable++; // 系统/提权进程读不到映像路径，不属于可更新的本目录进程
                }
                if (string.IsNullOrEmpty(exePath)) continue;
                if (!fs.GetFullPath(exePath).StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
                log.Info($"stop resident pid={proc.Id} exe={Path.GetFileName(exePath)}");
                try {
                    proc.Kill(entireProcessTree: true);
                    _ = proc.WaitForExit(5000);
                } catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or NotSupportedException) {
                    log.Info($"stop skip pid={proc.Id}: {ex.Message}");
                }
            }
        }
        if (unreadable > 0) log.Info($"unreadable processes skipped={unreadable}");
    }

    private static void ExtractAndValidate(IFileSystem fs, string zipPath, string stagingDir, UpdateLog log) {
        fs.CreateDirectory(stagingDir);
        var stagingRoot = WithTrailingSeparator(fs.GetFullPath(stagingDir));
        var count = 0;
        using var zipStream = fs.OpenRead(zipPath);
        using var archive = new ZipArchive(zipStream, ZipArchiveMode.Read);
        foreach (var entry in archive.Entries) {
            if (string.IsNullOrEmpty(entry.Name)) continue; // 目录条目
            var relative = entry.FullName.Replace('\\', '/');
            if (relative.StartsWith('/') || relative.Split('/').Contains("..", StringComparer.Ordinal))
                throw new InvalidOperationException($"更新包包含非法路径: {entry.FullName}");
            var dest = fs.CombinePath(stagingDir, relative.Replace('/', Path.DirectorySeparatorChar));
            if (!fs.GetFullPath(dest).StartsWith(stagingRoot, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException($"更新包条目越出 staging: {entry.FullName}");
            var parent = fs.GetParentPath(dest);
            if (!string.IsNullOrEmpty(parent)) fs.CreateDirectory(parent);
            using var input = entry.Open();
            using var output = fs.CreateStream(dest, FileMode.Create, FileAccess.Write, FileShare.ReadWrite);
            input.CopyTo(output);
            count++;
        }
        log.Info($"extracted files={count}");
        foreach (var required in RequiredExeNames) {
            if (!fs.FileExists(fs.CombinePath(stagingDir, required)))
                throw new InvalidOperationException($"更新包缺少必需文件: {required}");
        }
    }

    private static void ApplyStagedFiles(IFileSystem fs, string stagingDir, string targetDir, string backupDir, UpdateLog log) {
        var stagingRoot = WithTrailingSeparator(fs.GetFullPath(stagingDir));
        var staged = fs.GetFiles(stagingDir, "*", SearchOption.AllDirectories);
        var backups = new List<(string Dest, string Backup)>();
        var placed = new List<string>();
        try {
            foreach (var file in staged) {
                var full = fs.GetFullPath(file);
                if (!full.StartsWith(stagingRoot, StringComparison.OrdinalIgnoreCase)) continue;
                var relative = full[stagingRoot.Length..];
                var dest = fs.CombinePath(targetDir, relative);
                var destDir = fs.GetParentPath(dest);
                if (!string.IsNullOrEmpty(destDir)) fs.CreateDirectory(destDir);
                if (fs.FileExists(dest)) {
                    var backup = fs.CombinePath(backupDir, relative);
                    var backupParent = fs.GetParentPath(backup);
                    if (!string.IsNullOrEmpty(backupParent)) fs.CreateDirectory(backupParent);
                    fs.MoveFile(dest, backup);
                    backups.Add((dest, backup));
                }
                fs.MoveFile(file, dest);
                placed.Add(dest);
            }
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            log.Error($"替换失败，回滚: {ex.Message}");
            Rollback(fs, placed, backups, log);
            throw new InvalidOperationException($"替换失败已回滚: {ex.Message}");
        }
        log.Info($"replaced files={placed.Count} backedUp={backups.Count}");
    }

    private static void Rollback(IFileSystem fs, List<string> placed, List<(string Dest, string Backup)> backups, UpdateLog log) {
        for (var i = placed.Count - 1; i >= 0; i--) {
            try {
                if (fs.FileExists(placed[i])) fs.DeleteFile(placed[i]);
            } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
                log.Error($"回滚删除失败 {placed[i]}: {ex.Message}");
            }
        }
        for (var i = backups.Count - 1; i >= 0; i--) {
            try {
                fs.MoveFile(backups[i].Backup, backups[i].Dest, overwrite: true);
            } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
                log.Error($"回滚恢复失败 {backups[i].Dest}: {ex.Message}");
            }
        }
    }

    private static void CleanupAfterSuccess(IFileSystem fs, string stagingDir, string backupDir, string zipPath, string updateDir, UpdateLog log) {
        foreach (var dir in new[] { stagingDir, backupDir }) {
            try {
                if (fs.DirectoryExists(dir)) fs.DeleteDirectory(dir, recursive: true);
            } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
                log.Info($"清理目录失败 {dir}: {ex.Message}");
            }
        }
        try {
            if (fs.FileExists(zipPath)) fs.DeleteFile(zipPath);
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            log.Info($"清理更新包失败: {ex.Message}");
        }
        try {
            var pendingPath = fs.CombinePath(updateDir, "pending-update.json");
            if (fs.FileExists(pendingPath)) fs.DeleteFile(pendingPath);
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            log.Info($"清理待安装标记失败: {ex.Message}");
        }
    }

    private static int StartRestartedHost(IFileSystem fs, string targetDir, string restartExeName, UpdateLog log) {
        var restartPath = fs.CombinePath(targetDir, restartExeName);
        if (!fs.FileExists(restartPath)) {
            log.Error($"重启失败：找不到 {restartPath}");
            return 1;
        }
        try {
            var info = new ProcessStartInfo { FileName = restartPath, WorkingDirectory = targetDir, UseShellExecute = true };
            using var started = Process.Start(info);
            log.Info($"restarted {restartExeName} pid={(started is null ? "?" : started.Id.ToString(CultureInfo.InvariantCulture))}");
            return 0;
        } catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) {
            log.Error($"重启失败: {ex.Message}");
            return 1;
        }
    }

    private static void ResetDirectory(IFileSystem fs, string path) {
        if (fs.DirectoryExists(path)) fs.DeleteDirectory(path, recursive: true);
        fs.CreateDirectory(path);
    }

    private static string ComputeSha256(IFileSystem fs, string path) {
        using var stream = fs.OpenRead(path);
        using var sha = SHA256.Create();
        return Convert.ToHexString(sha.ComputeHash(stream)).ToLowerInvariant();
    }

    private static string WithTrailingSeparator(string dir) =>
        dir.EndsWith(Path.DirectorySeparatorChar) ? dir : dir + Path.DirectorySeparatorChar;
}
