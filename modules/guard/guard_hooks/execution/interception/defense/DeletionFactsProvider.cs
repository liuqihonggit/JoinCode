namespace Core.Hooks.Execution.Interception.Defense;

/// <summary>
/// 删除事实提供者 — 递归累加目标容量，检测路径截断嫌疑，fail-closed（ADR 0211 §2.1/§2.3、ADR 0213）。
/// <para>
/// 只依赖 <see cref="IFileSystem"/>；递归时跳过 ReparsePoint（junction/symlink）防环与防越界计数，
/// 但会把命中数记入 <see cref="DeletionFacts.ReparsePointCount"/> 供硬闸阻断；
/// 双预算（文件数 + 时限）触顶即停并置 <see cref="DeletionFacts.IsLowerBound"/>；
/// 同时固化排序路径指纹、最大单文件与扫描完整性。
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

        if (IsReparsePoint(normalized)) {
            return new DeletionFacts {
                TargetPath = normalized,
                Status = DeletionPathStatus.Found,
                IsTargetReparsePoint = true,
                Truncation = truncation,
                Fingerprint = ComputeFingerprint([normalized]),
            };
        }

        var scan = ScanTarget(normalized, maxFiles, budgetMs);
        return new DeletionFacts {
            TargetPath = normalized,
            TotalBytes = scan.TotalBytes,
            FileCount = scan.FileCount,
            DirectoryCount = scan.DirCount,
            ReparsePointCount = scan.ReparsePointCount,
            MaxFileBytes = scan.MaxFileBytes,
            IsLowerBound = scan.IsLowerBound,
            IsIncomplete = scan.IsIncomplete,
            Status = scan.Status,
            Truncation = truncation,
            Fingerprint = scan.Fingerprint,
            IsBuildArtifact = DeletionFacts.IsBuildArtifactPath(normalized, _fs.GetCurrentDirectory()),
        };
    }

    private readonly record struct TargetScanResult(
        long TotalBytes,
        int FileCount,
        int DirCount,
        int ReparsePointCount,
        long MaxFileBytes,
        DeletionPathStatus Status,
        bool IsLowerBound,
        bool IsIncomplete,
        string? Fingerprint);

    private TargetScanResult ScanTarget(string normalized, int maxFiles, int budgetMs) {
        long totalBytes;
        int fileCount;
        int dirCount;
        var reparsePointCount = 0;
        var maxFileBytes = 0L;
        DeletionPathStatus status;
        var isLowerBound = false;
        var isIncomplete = false;
        string? fingerprint = null;
        try {
            var isFile = _fs.FileExists(normalized);
            var isDir = !isFile && _fs.DirectoryExists(normalized);
            if (isFile) {
                var (length, failed) = SafeFileLength(normalized);
                totalBytes = length;
                fileCount = 1;
                dirCount = 0;
                maxFileBytes = length;
                isIncomplete = failed;
                status = DeletionPathStatus.Found;
                fingerprint = ComputeFingerprint([normalized]);
            } else if (isDir) {
                var result = ComputeDirectory(normalized, maxFiles, budgetMs);
                totalBytes = result.TotalBytes;
                fileCount = result.FileCount;
                dirCount = result.DirCount;
                reparsePointCount = result.ReparsePointCount;
                maxFileBytes = result.MaxFileBytes;
                isLowerBound = result.IsLowerBound;
                isIncomplete = result.IsIncomplete;
                fingerprint = result.Fingerprint;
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
            isIncomplete = true;
        } catch (IOException) {
            totalBytes = 0;
            fileCount = 0;
            dirCount = 0;
            status = DeletionPathStatus.Unknown;
            isLowerBound = true;
            isIncomplete = true;
        }
        return new TargetScanResult(totalBytes, fileCount, dirCount, reparsePointCount, maxFileBytes, status, isLowerBound, isIncomplete, fingerprint);
    }

    /// <summary>目录容量统计结果。</summary>
    private readonly record struct DirectoryScanResult(
        long TotalBytes,
        int FileCount,
        int DirCount,
        int ReparsePointCount,
        long MaxFileBytes,
        bool IsLowerBound,
        bool IsIncomplete,
        string Fingerprint);

    /// <summary>
    /// 递归统计目录容量 — 双预算（文件数 + 时限）触顶即停。
    /// <para>逐层枚举而非 <see cref="SearchOption.AllDirectories"/>：目录重解析点必须跳过，
    /// 否则 junction 指向上级目录会把容量放大甚至耗尽预算。</para>
    /// </summary>
    private DirectoryScanResult ComputeDirectory(string dir, int maxFiles, int budgetMs) {
        var limit = Math.Max(1, maxFiles);
        var deadline = DateTime.UtcNow.AddMilliseconds(Math.Max(1, budgetMs));
        long totalBytes = 0;
        var fileCount = 0;
        var dirCount = 0;
        var reparsePointCount = 0;
        var maxFileBytes = 0L;
        var isIncomplete = false;
        var paths = new List<string>();
        var pending = new Stack<string>();
        pending.Push(dir);

        while (pending.Count > 0) {
            if (fileCount >= limit || dirCount >= limit || DateTime.UtcNow >= deadline)
                return BuildScanResult(totalBytes, fileCount, dirCount, reparsePointCount, maxFileBytes,
                    isLowerBound: true, isIncomplete, paths);

            var current = pending.Pop();
            foreach (var subDirectory in _fs.EnumerateDirectories(current, "*", SearchOption.TopDirectoryOnly)) {
                paths.Add(subDirectory);
                if (IsReparsePoint(subDirectory)) {
                    reparsePointCount++;
                    continue;
                }
                dirCount++;
                if (dirCount >= limit || DateTime.UtcNow >= deadline)
                    return BuildScanResult(totalBytes, fileCount, dirCount, reparsePointCount, maxFileBytes,
                        isLowerBound: true, isIncomplete, paths);
                pending.Push(subDirectory);
            }

            foreach (var file in _fs.EnumerateFiles(current, "*", SearchOption.TopDirectoryOnly)) {
                paths.Add(file);
                if (fileCount >= limit || DateTime.UtcNow >= deadline)
                    return BuildScanResult(totalBytes, fileCount, dirCount, reparsePointCount, maxFileBytes,
                        isLowerBound: true, isIncomplete, paths);
                if (IsReparsePoint(file)) {
                    reparsePointCount++;
                    continue;
                }
                var (length, failed) = SafeFileLength(file);
                if (failed) isIncomplete = true;
                totalBytes += length;
                if (length > maxFileBytes) maxFileBytes = length;
                fileCount++;
            }
        }

        return BuildScanResult(totalBytes, fileCount, dirCount, reparsePointCount, maxFileBytes,
            isLowerBound: fileCount >= limit || dirCount >= limit, isIncomplete, paths);
    }

    private static DirectoryScanResult BuildScanResult(
        long totalBytes, int fileCount, int dirCount, int reparsePointCount, long maxFileBytes,
        bool isLowerBound, bool isIncomplete, List<string> paths) =>
        new(totalBytes, fileCount, dirCount, reparsePointCount, maxFileBytes,
            isLowerBound, isIncomplete, ComputeFingerprint(paths));

    /// <summary>计算排序路径列表的 SHA256 指纹 — 确认与审计绑定该指纹，而不是命令字符串。</summary>
    /// <param name="paths">枚举得到的完整路径。</param>
    /// <returns><c>sha256:...</c> 格式指纹。</returns>
    internal static string ComputeFingerprint(IReadOnlyList<string> paths) {
        if (paths.Count == 0) {
            return "sha256:" + Convert.ToHexString(SHA256.HashData([])).ToLowerInvariant();
        }
        var sorted = paths.OrderBy(static path => path, StringComparer.OrdinalIgnoreCase);
        var payload = Encoding.UTF8.GetBytes(string.Join('\n', sorted));
        return "sha256:" + Convert.ToHexString(SHA256.HashData(payload)).ToLowerInvariant();
    }

    private (long Length, bool Failed) SafeFileLength(string path) {
        try {
            return (_fs.GetFileLength(path), false);
        } catch (UnauthorizedAccessException) {
            return (0, true);
        } catch (IOException) {
            return (0, true);
        }
    }

    private bool IsReparsePoint(string path) {
        try {
            return _fs.GetFileAttributes(path).HasFlag(FileAttributes.ReparsePoint);
        } catch (FileNotFoundException) {
            return false; // 不存在不是链接；由 NotFound 分支处理
        } catch (DirectoryNotFoundException) {
            return false;
        } catch {
            return true; // 无法判定按命中处理（fail-closed）
        }
    }

    private static string NormalizePath(string path) {
        if (string.IsNullOrWhiteSpace(path)) return path;
        try {
            var normalized = PathNormalizer.Normalize(path);
            if (normalized.Length == 0) return path.Trim(); // 根路径 "/" / "\" 不能被去尾成空串
            if (normalized.Length == 2 && normalized[1] == ':'
                && (path.Trim().EndsWith('\\') || path.Trim().EndsWith('/')))
                return normalized + Path.DirectorySeparatorChar;
            return normalized;
        } catch {
            return path;
        }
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
        return (token.Length >= 3 && char.IsLetter(token[0]) && token[1] == ':'
                && (token[2] == '\\' || token[2] == '/'))
            || token.StartsWith("\\\\", StringComparison.Ordinal)
            || token.StartsWith('/')
            || token.StartsWith(".\\", StringComparison.Ordinal)
            || token.StartsWith("../", StringComparison.Ordinal);
    }

    /// <summary>轻量分词：按空白切分，保留引号包裹为单个 token。</summary>
    private static IReadOnlyList<string> Tokenize(string input) {
        var result = new List<string>();
        var current = new System.Text.StringBuilder();
        var quoteChar = '\0';
        foreach (var c in input) {
            if (quoteChar != '\0') {
                if (c == quoteChar) quoteChar = '\0';
                else current.Append(c);
                continue;
            }
            if (c is '"' or '\'') {
                quoteChar = c;
                continue;
            }
            if (char.IsWhiteSpace(c)) {
                if (current.Length > 0) { result.Add(current.ToString()); current.Clear(); }
                continue;
            }
            current.Append(c);
        }
        if (current.Length > 0) result.Add(current.ToString());
        return result;
    }
}
