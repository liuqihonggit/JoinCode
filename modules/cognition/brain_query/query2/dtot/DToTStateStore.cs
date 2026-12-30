namespace Core.Query.DToT;

/// <summary>
/// D-ToT 状态快照存储 — 每会话一个文件 <c>{sessions}/{sessionId}/dtot/dtot_{sessionId}.json</c>，
/// 原子写（temp + move）。可用 <c>JCC_DTOT_STATE_DIR</c> 整体覆盖目录（DSG055 §8.3/§8.9）。
/// <para>
/// 只承载 S3 跨轮恢复与审计快照；读写失败一律降级为「无快照」，不阻断查询。
/// 全部文件访问经 <see cref="IFileSystem"/>，便于内存文件系统测试。
/// </para>
/// </summary>
internal sealed class DToTStateStore {
    private readonly IFileSystem _fileSystem;
    private readonly string? _overrideDirectory;

    /// <summary>
    /// 构造状态存储。
    /// </summary>
    /// <param name="fileSystem">文件系统抽象。</param>
    /// <param name="overrideDirectory">覆盖目录（测试或 <c>JCC_DTOT_STATE_DIR</c>）；为空时按会话目录解析。</param>
    public DToTStateStore(IFileSystem fileSystem, string? overrideDirectory = null) {
        _fileSystem = fileSystem ?? throw new ArgumentNullException(nameof(fileSystem));
        _overrideDirectory = string.IsNullOrWhiteSpace(overrideDirectory) ? null : overrideDirectory;
    }

    /// <summary>按环境变量与默认会话目录解析实际存储目录。</summary>
    /// <param name="sessionId">会话 id。</param>
    /// <returns>该会话的快照目录。</returns>
    public string ResolveDirectory(SessionId sessionId) {
        if (_overrideDirectory is not null) {
            return _overrideDirectory;
        }

        var configured = Environment.GetEnvironmentVariable(JccEnvVar.DToTStateDir.ToValue());
        if (!string.IsNullOrWhiteSpace(configured)) {
            return configured;
        }

        return Path.Combine(AppDataConstants.Paths.SessionsDirectory, Sanitize(sessionId.Value), "dtot");
    }

    /// <summary>构造快照文件名（不含扩展名）。</summary>
    /// <param name="sessionId">会话 id。</param>
    /// <returns>状态 id。</returns>
    public static DToTStateId BuildStateId(SessionId sessionId) => DToTStateId.From("dtot_" + Sanitize(sessionId.Value));

    /// <summary>
    /// 尝试读取快照；不存在或损坏返回 <see langword="null"/>。
    /// </summary>
    /// <param name="sessionId">会话 id。</param>
    /// <returns>快照或 <see langword="null"/>。</returns>
    public DToTStateSnapshot? TryLoad(SessionId sessionId) {
        var path = GetSnapshotPath(sessionId);
        try {
            if (!_fileSystem.FileExists(path)) {
                return null;
            }

            using var stream = _fileSystem.OpenRead(path);
            using var reader = new StreamReader(stream);
            var json = reader.ReadToEnd();
            return RelaxedJsonSerializer.Deserialize<DToTStateSnapshot>(json, DToTJsonContext.Default.DToTStateSnapshot);
        } catch (Exception ex) {
            Diag.WriteLine($"[DTOT-STATE] 读取快照失败（按无快照处理）: {path}: {ex.Message}");
            return null;
        }
    }

    /// <summary>
    /// 原子写入快照。
    /// </summary>
    /// <param name="snapshot">快照。</param>
    public void Save(DToTStateSnapshot snapshot) {
        ArgumentNullException.ThrowIfNull(snapshot);
        var directory = ResolveDirectory(snapshot.SessionId);
        var path = Path.Combine(directory, snapshot.StateId.Value + ".json");
        var tempPath = path + ".tmp";
        try {
            _fileSystem.CreateDirectory(directory);
            var json = RelaxedJsonSerializer.Serialize(snapshot, DToTJsonContext.Default);
            WriteText(tempPath, json);
            _fileSystem.MoveFile(tempPath, path, overwrite: true);
        } catch (Exception ex) {
            Diag.WriteLine($"[DTOT-STATE] 写入快照失败: {path}: {ex.Message}");
            TryDelete(tempPath);
        }
    }

    private void WriteText(string path, string content) {
        using var stream = _fileSystem.CreateStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
        using var writer = new StreamWriter(stream);
        writer.Write(content);
    }

    private void TryDelete(string path) {
        try {
            if (_fileSystem.FileExists(path)) {
                _fileSystem.DeleteFile(path);
            }
        } catch (Exception cleanupEx) {
            Diag.WriteLine($"[DTOT-STATE] 清理临时快照失败: {path}: {cleanupEx.Message}");
        }
    }

    private string GetSnapshotPath(SessionId sessionId) =>
        Path.Combine(ResolveDirectory(sessionId), BuildStateId(sessionId).Value + ".json");

    private static string Sanitize(string value) {
        if (string.IsNullOrWhiteSpace(value)) {
            return "default";
        }

        return string.Create(value.Length, value, static (span, source) => {
            for (var index = 0; index < source.Length; index++) {
                var ch = source[index];
                span[index] = char.IsLetterOrDigit(ch) || ch is '-' or '_' ? ch : '_';
            }
        });
    }
}
