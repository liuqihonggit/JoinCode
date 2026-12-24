namespace JoinCode.Dream;

/// <summary>
/// Dream 元记忆落盘 — 无工具单次补全路径的确定性读写实现（TASK360）。
/// 读取当前规范元记忆与会话转录摘录，构造合并提示词；对 LLM 返回正文按 <see cref="MetaMemoryContract"/> 校验预算后整篇写入。
/// </summary>
public static class DreamMetaMemoryStore {
    private const int MaxCharsPerSession = 2000;
    private const int MaxTotalTranscriptChars = 6000;

    /// <summary>是否启用 Dream 元记忆落盘（总开关 + 子开关 + 元记忆总开关）。</summary>
    public static bool IsEnabled =>
        JccFeatureFlags.MetaMemoryEnabled && JccFeatureFlags.MemoryWiringEnabled && JccFeatureFlags.MemoryWiringDreamPersistEnabled;

    /// <summary>解析规范元记忆文件路径。</summary>
    /// <param name="config">Dream 配置（可提供 ProjectDir）。</param>
    /// <param name="fs">文件系统。</param>
    /// <returns>规范路径。</returns>
    public static string ResolveMetaPath(AutoDreamConfig? config, IFileSystem fs) {
        var projectDir = config?.ProjectDir ?? fs.GetCurrentDirectory();
        return MetaMemoryContract.ResolvePath(projectDir);
    }

    /// <summary>构建元记忆整合提示词（含当前元记忆与会话摘录）。</summary>
    /// <param name="fs">文件系统。</param>
    /// <param name="config">Dream 配置。</param>
    /// <param name="sessionIds">会话 ID 列表。</param>
    /// <param name="ct">取消令牌。</param>
    /// <returns>系统提示词与用户提示词。</returns>
    public static async Task<DreamPrompts> BuildPromptsAsync(
        IFileSystem fs,
        AutoDreamConfig? config,
        IEnumerable<string> sessionIds,
        CancellationToken ct = default) {
        var projectDir = config?.ProjectDir ?? fs.GetCurrentDirectory();
        var maxChars = MetaMemoryContract.GetMaxChars();
        var sessionList = sessionIds.ToList();
        var excerpts = await BuildTranscriptExcerptsAsync(fs, sessionList, ct).ConfigureAwait(false);
        if (JccFeatureFlags.MetaMemoryTopicLayersEnabled) {
            var indexRead = await MemoryTopicFiles.ReadIndexAsync(fs, projectDir, ct).ConfigureAwait(false);
            var topics = await MemoryTopicFiles.ReadAllTopicsAsync(fs, projectDir, maxChars, ct).ConfigureAwait(false);
            var combined = string.IsNullOrWhiteSpace(topics)
                ? indexRead.Content
                : $"{indexRead.Content}\n\n--- 主题正文 ---\n{topics}";
            return ConsolidationPrompt.BuildTopicMemoryPrompts(combined, maxChars, excerpts, sessionList.Count);
        }
        var metaPath = ResolveMetaPath(config, fs);
        var current = fs.FileExists(metaPath)
            ? await fs.ReadAllTextAsync(metaPath, ct).ConfigureAwait(false)
            : string.Empty;
        return ConsolidationPrompt.BuildMetaMemoryPrompts(current, maxChars, excerpts, sessionList.Count);
    }

    /// <summary>校验并整篇写入元记忆（超预算/空内容拒绝且不落盘）。</summary>
    /// <param name="fs">文件系统。</param>
    /// <param name="config">Dream 配置。</param>
    /// <param name="rawResult">LLM 返回文本。</param>
    /// <param name="ct">取消令牌。</param>
    /// <returns>落盘结果。</returns>
    public static async Task<DreamPersistResult> TryPersistAsync(
        IFileSystem fs,
        AutoDreamConfig? config,
        string rawResult,
        CancellationToken ct = default) {
        var content = Normalize(rawResult);
        if (string.IsNullOrWhiteSpace(content)) {
            return new DreamPersistResult(false, null, string.Empty, 0, "整合结果为空");
        }

        var maxChars = MetaMemoryContract.GetMaxChars();
        var chars = MetaMemoryContract.CountChars(content);
        if (chars > maxChars) {
            return new DreamPersistResult(false, null, content, chars, $"整合结果 {chars} 字符超出元记忆预算 {maxChars} 字符");
        }

        if (JccFeatureFlags.MetaMemoryTopicLayersEnabled) {
            var projectDir = config?.ProjectDir ?? fs.GetCurrentDirectory();
            var topicResult = await MemoryTopicFiles.WriteTopicAsync(
                fs, projectDir, "dream-digest", "Dream 整合摘要", "最近会话整合结论（Dream 自动维护）", "project", content, ct).ConfigureAwait(false);
            return topicResult.Success
                ? new DreamPersistResult(true, topicResult.TopicPath, content, chars, topicResult.Message)
                : new DreamPersistResult(false, null, content, chars, topicResult.Message);
        }

        var metaPath = ResolveMetaPath(config, fs);
        var dir = Path.GetDirectoryName(metaPath);
        if (!string.IsNullOrEmpty(dir) && !fs.DirectoryExists(dir)) {
            fs.CreateDirectory(dir);
        }
        await fs.WriteAllTextAsync(metaPath, content, ct).ConfigureAwait(false);
        return new DreamPersistResult(true, metaPath, content, chars, $"已写入 {chars}/{maxChars} 字符");
    }

    private static string Normalize(string raw) {
        var text = raw.Trim();
        if (!text.StartsWith("```", StringComparison.Ordinal)) return text;

        var firstNewline = text.IndexOf('\n');
        if (firstNewline < 0) return string.Empty;
        var body = text[(firstNewline + 1)..];
        if (body.EndsWith("```", StringComparison.Ordinal)) {
            body = body[..^3];
        }
        return body.Trim();
    }

    private static async Task<string> BuildTranscriptExcerptsAsync(IFileSystem fs, IReadOnlyList<string> sessionIds, CancellationToken ct) {
        var sb = new StringBuilder();
        var used = 0;
        foreach (var sessionId in sessionIds) {
            if (used >= MaxTotalTranscriptChars) break;
            var sessionDir = Path.Combine(AppDataConstants.Paths.SessionsDirectory, sessionId);
            var transcriptPath = Path.Combine(sessionDir, "transcript.jsonl");
            if (!fs.FileExists(transcriptPath)) {
                transcriptPath = Path.Combine(sessionDir, "transcript.json");
                if (!fs.FileExists(transcriptPath)) continue;
            }

            string text;
            try {
                text = await fs.ReadAllTextAsync(transcriptPath, ct).ConfigureAwait(false);
            } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
                continue;
            }

            if (text.Length > MaxCharsPerSession) {
                text = text[^MaxCharsPerSession..];
            }
            var remaining = MaxTotalTranscriptChars - used;
            if (text.Length > remaining) {
                text = text[^remaining..];
            }
            sb.Append("### session ").Append(sessionId).AppendLine();
            sb.AppendLine(text.Trim());
            used += text.Length;
        }
        return sb.ToString();
    }
}

/// <summary>Dream 提示词对。</summary>
/// <param name="SystemPrompt">系统提示词。</param>
/// <param name="UserPrompt">用户提示词。</param>
public sealed record DreamPrompts(string SystemPrompt, string UserPrompt);

/// <summary>Dream 元记忆落盘结果。</summary>
/// <param name="Success">是否成功写入。</param>
/// <param name="Path">写入路径（失败为 null）。</param>
/// <param name="Content">规范化后的完整正文。</param>
/// <param name="Chars">Unicode 字符数。</param>
/// <param name="Message">说明信息。</param>
public sealed record DreamPersistResult(bool Success, string? Path, string Content, int Chars, string Message);