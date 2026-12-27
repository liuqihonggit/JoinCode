namespace JoinCode.Updater;

/// <summary>更新器日志 — 内存累积、退出时一次落盘（宿主无控制台时靠 .update/update.log 排障）。</summary>
internal sealed class UpdateLog {
    private readonly StringBuilder _buffer = new();

    /// <summary>记录一条信息。</summary>
    /// <param name="message">日志文本。</param>
    internal void Info(string message) => Write("INFO", message);

    /// <summary>记录一条错误。</summary>
    /// <param name="message">错误文本。</param>
    internal void Error(string message) => Write("ERROR", message);

    private void Write(string level, string message) {
        var line = $"{DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture)} [{level}] {message}";
        _buffer.AppendLine(line);
        Console.WriteLine(line);
    }

    /// <summary>把累积日志写入文件（best-effort：写失败不影响更新主流程）。</summary>
    /// <param name="fs">文件系统。</param>
    /// <param name="path">日志路径。</param>
    internal async Task FlushAsync(IFileSystem fs, string path) {
        try {
            var dir = fs.GetParentPath(path);
            if (!string.IsNullOrEmpty(dir)) fs.CreateDirectory(dir);
            await fs.WriteAllTextAsync(path, _buffer.ToString()).ConfigureAwait(false);
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            Debug.WriteLine($"[jcc-update] 日志写入失败 {path}: {ex.Message}");
        }
    }
}
