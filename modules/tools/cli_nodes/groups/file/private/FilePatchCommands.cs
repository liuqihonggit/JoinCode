namespace JoinCode.CliNode.File;

/// <summary>
/// unified diff 应用（apply_patch）—— 纯 BCL 薄壳，不依赖 IFileSystem / 引擎。
/// <para>补丁解析/校验/应用/诊断算法由 <see cref="PatchCore"/> 单一提供（与宿主 ApplyPatchLogic 共用）；
/// 本类只保留命令行参数、严格 UTF-8 解码与 CRLF 行尾保持。</para>
/// </summary>
internal static partial class FilePatchCommands {
    private static readonly int MaxDiagnosticDiffs = FeatureFlagCatalog.GetInt("FilePatchCommands.MaxDiagnosticDiffs"); // yaml默认 5
    private static readonly int TruncateAt = FeatureFlagCatalog.GetInt("FilePatchCommands.TruncateAt"); // yaml默认 120

    public static Task<int> ApplyPatchAsync(IReadOnlyDictionary<string, string> options, CancellationToken ct) {
        ct.ThrowIfCancellationRequested();
        var patch = Required(options, "patch");
        var dryRun = IsTrue(options, "dry_run");
        var workingDirectory = Get(options, "working_dir", string.Empty);

        var hunks = PatchCore.ParsePatch(patch);
        if (hunks.Count == 0) {
            Console.Error.WriteLine("补丁里没有可用的 hunk。正确写法: 提供 `--- a/x` / `+++ b/x` / `@@ -n,m +n,m @@` 组成的 unified diff。");
            return Task.FromResult(2);
        }

        var modified = 0;
        var failures = 0;
        var modifiedPaths = new List<string>();

        foreach (var group in hunks.GroupBy(hunk => hunk.FilePath)) {
            ct.ThrowIfCancellationRequested();
            var filePath = PatchCore.ResolvePath(group.Key, workingDirectory);
            if (!global::System.IO.File.Exists(filePath)) {
                Console.Out.WriteLine($"FAIL {filePath}: file not found");
                failures++;
                continue;
            }
            var (failed, hunkCount, detail) = ApplyToFile(filePath, group.ToList(), dryRun);
            if (failed) {
                Console.Out.WriteLine(detail);
                Console.Out.WriteLine($"SKIP {filePath}: left unchanged (patch did not apply cleanly)");
                failures++;
                continue;
            }
            if (!dryRun) modifiedPaths.Add(filePath);
            Console.Out.WriteLine($"OK {(dryRun ? "Would modify" : "Modified")} {filePath} ({hunkCount} hunk(s))");
            modified++;
        }

        Console.Out.WriteLine();
        Console.Out.WriteLine(dryRun
            ? $"预演结束: 将修改 {modified} 个文件，失败 {failures} 个（未写入磁盘）"
            : $"完成: 修改 {modified} 个文件，失败 {failures} 个");
        if (modifiedPaths.Count > 0) Console.Out.WriteLine($"已修改: {string.Join(", ", modifiedPaths)}");
        return Task.FromResult(failures > 0 ? 2 : 0);
    }

    /// <summary>按 hunk 顺序应用到一个文件；失败时返回要打印的逐行诊断。</summary>
    private static (bool Failed, int HunkCount, string Detail) ApplyToFile(
        string filePath, List<PatchCore.PatchHunk> hunks, bool dryRun) {
        var bytes = global::System.IO.File.ReadAllBytes(filePath);
        var (original, encoding) = Decode(bytes);
        var lines = PatchCore.SplitLinesForRoundTrip(original);
        // 行尾风格要跟着原文件走：CRLF 文件被写成 LF，会让整文件在 git 里变成全行修改。
        var newline = UsesCrlf(original) ? "\r\n" : "\n";
        var offset = 0;

        foreach (var hunk in hunks.OrderBy(item => item.StartLine)) {
            var adjustedStart = hunk.StartLine - 1 + offset;
            if (!PatchCore.VerifyContext(lines, adjustedStart, hunk)) {
                return (true, hunks.Count, PatchCore.BuildContextMismatchMessage(
                    filePath, hunk, lines, adjustedStart, MaxDiagnosticDiffs, TruncateAt));
            }
            var (updated, removed, added) = PatchCore.ApplyHunk(lines, adjustedStart, hunk);
            lines = updated;
            offset += added - removed;
        }

        if (dryRun) return (false, hunks.Count, string.Empty);
        var newContent = string.Join(newline, lines);
        global::System.IO.File.WriteAllBytes(filePath, BclFileIO.EncodeString(newContent, encoding));
        return (false, hunks.Count, string.Empty);
    }

    /// <summary>判断原文件以 CRLF 为主 — CRLF 行多于裸 LF 才算（混合行尾文件按多数处理）。</summary>
    private static bool UsesCrlf(string content) {
        var crlf = 0;
        var lf = 0;
        for (var i = 0; i < content.Length; i++) {
            if (content[i] != '\n') continue;
            lf++;
            if (i > 0 && content[i - 1] == '\r') crlf++;
        }
        return crlf > lf - crlf;
    }

    /// <summary>
    /// 解码：签名判定交给 <see cref="BclFileIO.DetectFromBOM"/>（全仓唯一一份），
    /// 这里只负责「不允许静默写坏」——UTF-8 用严格模式，非法字节直接抛。
    /// <para>不猜测 GBK 等本地编码 —— 猜错会静默写坏文件；让用户知道「这个文件不是 UTF-8」，
    /// 而不是给他一个改烂的文件。</para>
    /// </summary>
    private static (string Text, Encoding Encoding) Decode(byte[] bytes) {
        var encoding = BclFileIO.DetectFromBOM(bytes);
        var preambleLength = encoding.GetPreamble().Length;
        var decoder = encoding.CodePage == Encoding.UTF8.CodePage ? new UTF8Encoding(false, true) : encoding;
        return (decoder.GetString(bytes, preambleLength, bytes.Length - preambleLength), encoding);
    }

    private static string Required(IReadOnlyDictionary<string, string> options, string key) =>
        options.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value)
            ? value
            : throw new ArgumentException(
                $"apply_patch 缺少必填参数 --{key}。正确写法: jcc-tool-file.exe apply_patch --patch \"$(cat fix.patch)\"");

    private static string Get(IReadOnlyDictionary<string, string> options, string key, string fallback) =>
        options.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value) ? value : fallback;

    private static bool IsTrue(IReadOnlyDictionary<string, string> options, string key) =>
        options.TryGetValue(key, out var value) && bool.TryParse(value, out var parsed) && parsed;
}
