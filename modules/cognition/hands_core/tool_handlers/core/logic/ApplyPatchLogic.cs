namespace Tools.Handlers;

/// <summary>
/// ApplyPatch 应用逻辑,解析 unified diff 补丁并按 hunk 上下文逐文件应用修改。
/// <para>补丁解析/校验/应用/诊断算法由 <see cref="PatchCore"/> 单一提供，本类只负责 IFileSystem 读写、编码探测与结果汇总。</para>
/// </summary>
public sealed partial class ApplyPatchLogic : ServiceEntity {

    /// <summary>
    /// 初始化 ApplyPatchLogic 的新实例。
    /// </summary>
    /// <param name="fs">文件系统抽象。</param>
    public ApplyPatchLogic(IFileSystem fs) {
        _fs = fs;
    }
    private readonly IFileSystem _fs;

    /// <summary>
    /// 异步应用 unified diff 补丁到工作目录,支持 dry-run 预演模式。
    /// </summary>
    /// <param name="patch">unified diff 补丁文本。</param>
    /// <param name="dryRun">是否仅预演不实际写入。</param>
    /// <param name="workingDirectory">工作目录,用于解析补丁中的相对路径;null 表示当前目录。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>包含修改统计、详情与已修改文件路径的应用结果。</returns>
    public async Task<ApplyPatchResult> ApplyAsync(
        string patch,
        bool dryRun,
        string? workingDirectory = null,
        CancellationToken cancellationToken = default) {
        ArgumentNullException.ThrowIfNull(patch);

        var hunks = PatchCore.ParsePatch(patch);
        if (hunks.Count == 0)
            return ApplyPatchResult.FailureResult("No valid hunks found in patch");

        var details = new List<string>();
        var modifiedPaths = new List<string>();
        var filesModified = 0;
        var failures = 0;

        var fileHunks = hunks.GroupBy(h => h.FilePath);

        foreach (var group in fileHunks) {
            var filePath = PatchCore.ResolvePath(group.Key, workingDirectory);

            if (!_fs.FileExists(filePath)) {
                details.Add($"FAIL {filePath}: file not found");
                failures++;
                continue;
            }

            try {
                var (hunkFailed, hunkCount) = await _fs.EditFileAsync<PatchHunkOutcome>(filePath,
                    (bytes, _) => Task.FromResult(TransformFile(bytes, filePath, group, dryRun, details)),
                    cancellationToken).ConfigureAwait(false);

                if (hunkFailed) {
                    details.Add($"SKIP {filePath}: left unchanged (patch did not apply cleanly)");
                    failures++;
                    continue;
                }

                if (!dryRun)
                    modifiedPaths.Add(filePath);

                var verb = dryRun ? "Would modify" : "Modified";
                details.Add($"OK {verb} {filePath} ({hunkCount} hunk(s))");
                filesModified++;
            } catch (FileNotFoundException) {
                details.Add($"FAIL {filePath}: file not found");
                failures++;
            }
        }

        return BuildResult(filesModified, failures, details, dryRun, modifiedPaths);
    }

    private EditFileTransformResult<PatchHunkOutcome> TransformFile(
        byte[] bytes, string filePath, IEnumerable<PatchCore.PatchHunk> hunks, bool dryRun, List<string> details) {
        var (originalContent, encoding) = FileEncodingDetector.DecodeBytes(bytes);
        var modifiedLines = PatchCore.SplitLinesForRoundTrip(originalContent);
        var offset = 0;
        var total = hunks.Count();

        foreach (var hunk in hunks.OrderBy(h => h.StartLine)) {
            var adjustedStart = hunk.StartLine - 1 + offset;
            if (!PatchCore.VerifyContext(modifiedLines, adjustedStart, hunk)) {
                details.Add(PatchCore.BuildContextMismatchMessage(filePath, hunk, modifiedLines, adjustedStart));
                return new EditFileTransformResult<PatchHunkOutcome>(null, new PatchHunkOutcome(true, total));
            }

            var (newLines, linesRemoved, linesAdded) = PatchCore.ApplyHunk(modifiedLines, adjustedStart, hunk);
            modifiedLines = newLines;
            offset += linesAdded - linesRemoved;
        }

        if (dryRun)
            return new EditFileTransformResult<PatchHunkOutcome>(null, new PatchHunkOutcome(false, total));

        var newBytes = FileEncodingDetector.EncodeString(string.Join("\n", modifiedLines), encoding);
        return new EditFileTransformResult<PatchHunkOutcome>(newBytes, new PatchHunkOutcome(false, total));
    }

    private static ApplyPatchResult BuildResult(
        int filesModified, int failures, List<string> details, bool dryRun, List<string> modifiedPaths) =>
        failures > 0
            ? ApplyPatchResult.PartialResult(filesModified, failures, details, dryRun, modifiedPaths)
            : ApplyPatchResult.SuccessResult(filesModified, details, dryRun, modifiedPaths);
}

/// <summary>
/// 单个文件补丁应用结果 — 是否有 hunk 应用失败与 hunk 数量
/// </summary>
/// <param name="Failed">是否至少有一个 hunk 上下文不匹配</param>
/// <param name="Count">该文件的 hunk 数量</param>
public sealed record PatchHunkOutcome(bool Failed, int Count);
