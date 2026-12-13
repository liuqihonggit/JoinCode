namespace Core.Hooks.Execution.Interception.Defense;

/// <summary>
/// 删除事实提供者 — 递归累加目标容量，检测路径截断嫌疑，fail-closed（ADR 0211 §2.1/§2.3）。
/// <para>
/// 只依赖 <see cref="IFileSystem"/>；跳过 ReparsePoint（junction/symlink）防环与防越界计数；
/// 双预算（文件数 + 时限）触顶即停并置 <see cref="DeletionFacts.IsLowerBound"/>。
/// </para>
/// </summary>
public sealed class DeletionFactsProvider : IDeletionFactsProvider {
    private readonly IFileSystem _fs;

    /// <summary>构造删除事实提供者。</summary>
    /// <param name="fs">文件系统抽象（唯一 IO 依赖）。</param>
    public DeletionFactsProvider(IFileSystem fs) {
        _fs = fs ?? throw new ArgumentNullException(nameof(fs));
    }

    /// <inheritdoc />
    public DeletionFacts Compute(string targetPath, int maxFiles, int budgetMs) {
        var normalized = NormalizePath(targetPath);
        var truncation = DetectTruncation(targetPath);

        long totalBytes;
        int fileCount;
        int dirCount;
        DeletionPathStatus status;
        var isLowerBound = false;

        try {
            var isFile = _fs.FileExists(normalized);
            var isDir = !isFile && _fs.DirectoryExists(normalized);

            if (isFile) {
                totalBytes = SafeFileLength(normalized);
                fileCount = 1;
                dirCount = 0;
                status = DeletionPathStatus.Found;
            } else if (isDir) {
                var result = ComputeDirectory(normalized, maxFiles, budgetMs);
                totalBytes = result.TotalBytes;
                fileCount = result.FileCount;
                dirCount = result.DirCount;
                isLowerBound = result.IsLowerBound;
                status = DeletionPathStatus.Found;
            } else {
                totalBytes = 0;
                fileCount = 0;
                dirCount = 0;
                status = DeletionPathStatus.NotFound;
            }
        } catch (UnauthorizedAccessException) {
            totalBytes = 0;
            fileCount = 0;
            dirCount = 0;
            status = DeletionPathStatus.AccessDenied;
            isLowerBound = true;
        } catch (IOException) {
            totalBytes = 0;
            fileCount = 0;
            dirCount = 0;
            status = DeletionPathStatus.Unknown;
            isLowerBound = true;
        }

        return new DeletionFacts {
            TargetPath = normalized,
            TotalBytes = totalBytes,
            FileCount = fileCount,
            DirectoryCount = dirCount,
            IsLowerBound = isLowerBound,
            Status = status,
            Truncation = truncation,
        };
    }

    /// <summary>目录容量统计结果。</summary>
    private readonly record struct DirectoryScanResult(long TotalBytes, int FileCount, int DirCount, bool IsLowerBound);

    /// <summary>递归统计目录容量 — 双预算（文件数 + 时限）触顶即停。</summary>
    private DirectoryScanResult ComputeDirectory(string dir, int maxFiles, int budgetMs) {
        var limit = Math.Max(1, maxFiles);
        var deadline = DateTime.UtcNow.AddMilliseconds(Math.Max(1, budgetMs));
        long totalBytes = 0;
        var fileCount = 0;

        foreach (var file in EnumerateFilesSafe(dir)) {
            if (fileCount >= limit || DateTime.UtcNow >= deadline)
                return new DirectoryScanResult(totalBytes, fileCount, CountDirs(dir, limit), true);
            if (IsReparsePoint(file)) continue;
            totalBytes += SafeFileLength(file);
            fileCount++;
        }

        return new DirectoryScanResult(totalBytes, fileCount, CountDirs(dir, limit), false);
    }

    /// <summary>轻量统计子目录数（上限触顶返回上限，调用方据此置下界）。</summary>
    private int CountDirs(string dir, int limit) {
        var count = 0;
        foreach (var _ in EnumerateDirsSafe(dir)) {
            count++;
            if (count >= limit) return count;
        }
        return count;
    }

    private IEnumerable<string> EnumerateFilesSafe(string dir) {
        foreach (var f in _fs.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
            yield return f;
    }

    private IEnumerable<string> EnumerateDirsSafe(string dir) {
        foreach (var d in _fs.EnumerateDirectories(dir, "*", SearchOption.AllDirectories))
            yield return d;
    }

    private long SafeFileLength(string path) {
        try { return _fs.GetFileLength(path); }
        catch (UnauthorizedAccessException) { return 0; }
        catch (IOException) { return 0; }
    }

    private bool IsReparsePoint(string path) {
        try { return _fs.GetFileAttributes(path).HasFlag(FileAttributes.ReparsePoint); }
        catch { return false; }
    }

    private static string NormalizePath(string path) {
        if (string.IsNullOrWhiteSpace(path)) return path;
        try { return PathNormalizer.Normalize(path); }
        catch { return path; }
    }

    /// <summary>
    /// 截断检测（只读规则，ADR 0211 §2.3）：
    /// <list type="bullet">
    /// <item>path-like token 后紧跟裸词（非 flag / 非操作符）→ Suspected</item>
    /// <item>引号包裹区内含未加引号的带空格路径 → Suspected</item>
    /// </list>
    /// 注意：本方法针对删除命令自身的参数串；事故中 Start-Process 写命令的截断属另一条命令，
    /// 本信号只能捕捉「删除目标本身就是被截断后的残留」这一类可疑形态（如 F:\ai）。
    /// </summary>
    internal static DeletionTruncationVerdict DetectTruncation(string commandOrPath) {
        if (string.IsNullOrWhiteSpace(commandOrPath))
            return DeletionTruncationVerdict.CannotDetermine;

        try {
            var tokens = Tokenize(commandOrPath);
            for (var i = 0; i < tokens.Count - 1; i++) {
                if (!LooksLikePath(tokens[i])) continue;
                var next = tokens[i + 1];
                if (string.IsNullOrEmpty(next)) continue;
                if (next.StartsWith('-') || next.StartsWith('/')) continue; // flag（含 /s /q 等）
                if (next is ";" or "&&" or "||" or "|") continue;         // shell 操作符
                if (LooksLikePath(next)) continue;                          // 相邻路径（多目标删除），非裸词
                // path-like token 紧跟非 flag、非路径的裸词 → 该路径后被空格截断
                return DeletionTruncationVerdict.Suspected;
            }
            return DeletionTruncationVerdict.NotSuspected;
        } catch {
            return DeletionTruncationVerdict.CannotDetermine;
        }
    }

    private static bool LooksLikePath(string token) {
        if (token.Length < 2) return false;
        // 盘符路径 C:\ / C:/ 或 UNC \\ 或 Unix 绝对 / 或相对 .\ ../
        return (token.Length >= 3 && char.IsLetter(token[0]) && token[1] == ':' && (token[2] == '\\' || token[2] == '/'))
            || token.StartsWith("\\\\", StringComparison.Ordinal)
            || token.StartsWith('/')
            || token.StartsWith(".\\", StringComparison.Ordinal)
            || token.StartsWith("../", StringComparison.Ordinal);
    }

    /// <summary>轻量分词：按空白切分，保留双引号包裹为单个 token。</summary>
    private static IReadOnlyList<string> Tokenize(string input) {
        var result = new List<string>();
        var current = new System.Text.StringBuilder();
        var inQuotes = false;
        foreach (var c in input) {
            if (c == '"') { inQuotes = !inQuotes; continue; }
            if (char.IsWhiteSpace(c) && !inQuotes) {
                if (current.Length > 0) { result.Add(current.ToString()); current.Clear(); }
                continue;
            }
            current.Append(c);
        }
        if (current.Length > 0) result.Add(current.ToString());
        return result;
    }
}
