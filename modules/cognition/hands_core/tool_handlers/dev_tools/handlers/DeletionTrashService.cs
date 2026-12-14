namespace Tools.Handlers;

/// <summary>
/// 软删除隔离区 — ADR 0213：删除默认移动到 <c>.jcc/trash</c>，保留期后再物理清除。
/// <para>
/// 只做同盘移动（<see cref="IFileSystem.MoveFile"/>/<see cref="IFileSystem.MoveDirectory"/>）；
/// 跨盘或移动失败直接返回错误，绝不在失败时回退为物理删除（fail-safe）。
/// 每个隔离条目写 <c>manifest.json</c>（原路径/指纹/过期时间），供后续恢复与清理。
/// </para>
/// </summary>
internal static class DeletionTrashService {
    private const string TimestampFormat = "yyyyMMddHHmmss";

    /// <summary>移动到隔离区。</summary>
    /// <param name="fs">文件系统。</param>
    /// <param name="target">已解析的目标绝对路径。</param>
    /// <param name="isDirectory">目标是否目录。</param>
    /// <param name="fingerprint">清单指纹。</param>
    /// <param name="retentionDays">保留天数。</param>
    /// <returns>隔离区结果。</returns>
    internal static async Task<TrashMoveResult> MoveToTrashAsync(
        IFileSystem fs, string target, bool isDirectory, string fingerprint, int retentionDays) {
        var trashRoot = Path.Combine(fs.GetCurrentDirectory(), ".jcc", "trash");
        fs.CreateDirectory(trashRoot);
        PurgeExpired(fs, trashRoot, retentionDays);

        var timestamp = DateTimeOffset.UtcNow.ToString(TimestampFormat, CultureInfo.InvariantCulture);
        var fingerprintToken = ExtractFingerprintToken(fingerprint);
        var entryDirectory = Path.Combine(trashRoot, $"{timestamp}_{fingerprintToken}");
        fs.CreateDirectory(entryDirectory);

        var name = Path.GetFileName(target.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        if (string.IsNullOrWhiteSpace(name)) name = "item";
        var destination = Path.Combine(entryDirectory, name);
        if (isDirectory) {
            fs.MoveDirectory(target, destination);
        } else {
            fs.MoveFile(target, destination);
        }

        var movedAt = DateTimeOffset.UtcNow;
        var manifest = new DeletionTrashManifest(
            target, destination, movedAt, movedAt.AddDays(Math.Max(1, retentionDays)), fingerprint);
        var manifestPath = Path.Combine(entryDirectory, "manifest.json");
        await fs.WriteAllText(manifestPath, RelaxedJsonSerializer.Serialize(manifest, DeletionTrashJsonContext.Default))
            .ConfigureAwait(false);

        return new TrashMoveResult(destination, manifestPath, manifest.ExpiresAt);
    }

    private static string ExtractFingerprintToken(string fingerprint) {
        if (string.IsNullOrWhiteSpace(fingerprint)) return "nofingerprint";
        var token = fingerprint.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)
            ? fingerprint["sha256:".Length..]
            : fingerprint;
        return token.Length > 12 ? token[..12] : token;
    }

    /// <summary>惰性清理：删除超过保留期的隔离条目（目录名前 14 位是移入时间戳）。</summary>
    private static void PurgeExpired(IFileSystem fs, string trashRoot, int retentionDays) {
        var cutoff = DateTimeOffset.UtcNow.AddDays(-Math.Max(1, retentionDays));
        foreach (var directory in fs.EnumerateDirectories(trashRoot, "*", SearchOption.TopDirectoryOnly)) {
            var name = Path.GetFileName(directory);
            if (name.Length < 14) continue;
            if (!DateTimeOffset.TryParseExact(name[..14], TimestampFormat, CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal, out var movedAt)) {
                continue;
            }
            if (movedAt >= cutoff) continue;
            try {
                fs.DeleteDirectory(directory, recursive: true);
            } catch (IOException ex) {
                // 清理失败不阻断本次软删除；下次移动时重试。
                Console.Error.WriteLine($"[DELETION-TRASH] 清理过期条目失败：{directory}: {ex.Message}");
            } catch (UnauthorizedAccessException ex) {
                // 权限不足时留给人工处理，不把失败升级为删除失败。
                Console.Error.WriteLine($"[DELETION-TRASH] 清理过期条目无权限：{directory}: {ex.Message}");
            }
        }
    }

    /// <summary>隔离区移动结果。</summary>
    /// <param name="TrashPath">隔离区内的目标路径。</param>
    /// <param name="ManifestPath">manifest.json 路径。</param>
    /// <param name="ExpiresAt">保留到期时间。</param>
    internal sealed record TrashMoveResult(string TrashPath, string ManifestPath, DateTimeOffset ExpiresAt);
}

/// <summary>隔离区清单 — 记录原路径、指纹与保留期。</summary>
/// <param name="OriginalPath">原路径。</param>
/// <param name="TrashPath">隔离区路径。</param>
/// <param name="MovedAt">移入时间。</param>
/// <param name="ExpiresAt">保留到期时间。</param>
/// <param name="Fingerprint">清单指纹。</param>
internal sealed record DeletionTrashManifest(
    string OriginalPath, string TrashPath, DateTimeOffset MovedAt, DateTimeOffset ExpiresAt, string Fingerprint);

/// <summary>隔离区清单 JSON 上下文（AOT）。</summary>
[JsonSerializable(typeof(DeletionTrashManifest))]
internal sealed partial class DeletionTrashJsonContext : JsonSerializerContext;