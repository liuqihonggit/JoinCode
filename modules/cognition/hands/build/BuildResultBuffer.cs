namespace Services.Build;

internal sealed class BuildResultBuffer {
    private readonly ConcurrentDictionary<string, BuildBufferEntry> _buffer = new();
    private readonly SourceFingerprintCache _fingerprintCache;
    private readonly ILogger? _logger;

    internal BuildResultBuffer(SourceFingerprintCache fingerprintCache, ILogger? logger) {
        _fingerprintCache = fingerprintCache;
        _logger = logger;
    }

    internal static string BuildBufferKey(string command, string? workingDirectory) {
        return $"{NormalizeForKey(workingDirectory ?? "")}|{NormalizeForKey(command)}";
    }

    /// <summary>
    /// 归一化键片段：折叠引号外的连续空白、引号外的反斜杠统一为正斜杠、去首尾空白。
    /// 目的：同一目标的等价写法（<c>modules\a\a.csproj</c> 与 <c>modules/a/a.csproj</c>）落到同一键，
    /// 否则一次重复提交会被当成两个目标各编一遍。引号内保持原样 —— 含空格的路径改空白会变语义。
    /// </summary>
    internal static string NormalizeForKey(string value) {
        if (string.IsNullOrEmpty(value))
            return "";

        var builder = new StringBuilder(value.Length);
        var quote = '\0';
        var pendingSpace = false;

        foreach (var ch in value.Trim()) {
            if (quote != '\0') {
                builder.Append(ch);
                if (ch == quote)
                    quote = '\0';
                continue;
            }

            if (ch is '"' or '\'') {
                if (pendingSpace && builder.Length > 0)
                    builder.Append(' ');
                pendingSpace = false;
                quote = ch;
                builder.Append(ch);
                continue;
            }

            if (char.IsWhiteSpace(ch)) {
                pendingSpace = true;
                continue;
            }

            if (pendingSpace && builder.Length > 0)
                builder.Append(' ');
            pendingSpace = false;
            builder.Append(ch == '\\' ? '/' : ch);
        }

        return builder.ToString();
    }

    internal bool TryGet(string bufferKey, [NotNullWhen(true)] out BuildQueueResult? result) {
        result = null;

        if (!_buffer.TryGetValue(bufferKey, out var bufferEntry))
            return false;

        var currentFingerprint = _fingerprintCache.Compute(bufferEntry.WorkingDirectory);
        if (currentFingerprint != 0 && bufferEntry.SourceFingerprint != 0 && currentFingerprint != bufferEntry.SourceFingerprint) {
            _buffer.TryRemove(bufferKey, out _);
            _logger?.LogDebug("Result buffer invalidated by source fingerprint: {BufferKey}", bufferKey);
            return false;
        }

        result = bufferEntry.Result;
        return true;
    }

    internal void Add(string bufferKey, BuildQueueResult result, string? workingDirectory) {
        var fingerprint = _fingerprintCache.Compute(workingDirectory);

        _buffer[bufferKey] = new BuildBufferEntry {
            Result = result,
            WorkingDirectory = workingDirectory,
            SourceFingerprint = fingerprint,
        };

        _logger?.LogInformation("Build result buffered: {BufferKey}", bufferKey);
    }

    internal void Clear() {
        _buffer.Clear();
        _logger?.LogInformation("Build result buffer cleared");
    }

    internal sealed class BuildBufferEntry {
        /// <summary>获取构建结果。</summary>
        public required BuildQueueResult Result { get; init; }
        /// <summary>获取工作目录。</summary>
        public string? WorkingDirectory { get; init; }
        /// <summary>获取源码指纹。</summary>
        public long SourceFingerprint { get; init; }
    }
}