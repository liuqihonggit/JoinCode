namespace JoinCode.Rg;

/// <summary>
/// 高性能 ripgrep 兼容搜索引擎 — mmap + PLINQ 并行 + 零 GC 行遍历。
/// <para>ADR: 0070 — 独立于 ISearchService，直接用 MemoryMappedFile 零拷贝读取大文件，
/// PLINQ 链式组织并行搜索，Regex.IsMatch(ReadOnlySpan&lt;char&gt;) 零分配匹配。</para>
/// </summary>
internal static class RgEngine {
    private const long MmapThresholdBytes = 64 * 1024;
    private const int MaxContentLineLength = 500;

    private static ImmutableHamT<string, GitignoreMatcher?> _gitignoreCache = ImmutableHamT<string, GitignoreMatcher?>.Empty.WithComparers(StringComparer.Ordinal);

    /// <summary>
    /// 执行搜索。PLINQ 链式：收集文件 → 并行搜索 → 过滤 → 排序 → 分页。
    /// <para>流式模式（onFileResult 非 null）：每搜完一个文件立即回调输出，跳过排序/分页。</para>
    /// </summary>

    public static RgOutcome Search(RgQuery q, CancellationToken ct, Action<RgFileResult>? onFileResult = null) {
        ct.ThrowIfCancellationRequested();

        var (regex, compileError) = CompileRegex(q);
        if (regex is null)
            return RgOutcome.Failure($"无效正则表达式: {compileError}");

        var files = CollectFiles(q, ct);
        if (files.Count == 0)
            return RgOutcome.Empty();

        var degree = q.Output.Threads is > 0 ? q.Output.Threads.Value : Environment.ProcessorCount;

        if (onFileResult is not null) {
            var channel = Channel.CreateBounded<RgFileResult>(new BoundedChannelOptions(Math.Max(64, degree * 8)) {
                SingleReader = true,
                SingleWriter = false,
                FullMode = BoundedChannelFullMode.Wait,
            });
            var consumer = Task.Run(async () => {
                try {
                    await foreach (var result in channel.Reader.ReadAllAsync(ct).ConfigureAwait(false)) {
                        onFileResult(result);
                    }
                } finally {
                    channel.Writer.TryComplete();
                }
            }, CancellationToken.None);

            Exception? producerError = null;
            try {
                files.AsCpuParallel()
                    .WithCancellation(ct)
                    .WithDegreeOfParallelism(degree)
                    .Select(f => SearchFile(f, regex, q, ct))
                    .Where(r => r is not null)
                    // 同步 API 内的背压等待：无 SynchronizationContext，消费端为独立线程池任务
                    .ForAll(r => {
                        if (r is null) return;
                        channel.Writer.WriteAsync(r, ct).AsTask().GetAwaiter().GetResult();  // style-allow: sync-block — 同步并行管道契约: rg 结果消费端同步拉取
                    });
            } catch (Exception ex) {
                producerError = ex;
            } finally {
                channel.Writer.TryComplete(producerError);
            }

            consumer.GetAwaiter().GetResult();  // style-allow: sync-block — 同步并行管道契约: rg 结果消费端同步拉取
            if (producerError is not null) {
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(producerError).Throw();
            }
            return RgOutcome.Ok([], null, null);
        }

        var results = new ConcurrentBag<RgFileResult>();

        files.AsCpuParallel()
            .WithCancellation(ct)
            .WithDegreeOfParallelism(degree)
            .Select(f => SearchFile(f, regex, q, ct))
            .Where(r => r is not null)
            .ForAll(r => {
                if (r is null) return;
                results.Add(r);
            });

        var orderedResults = ApplySort(results, q.Output.Sort);
        var (paged, appliedLimit, appliedOffset) = ApplyPaging(orderedResults, q.Output.HeadLimit, q.Output.Offset);

        return RgOutcome.Ok(paged, appliedLimit, appliedOffset);
    }

    /// <summary>
    /// 执行 --files 列文件模式。跳过正则编译与内容搜索，直接复用 CollectFiles 过滤链（gitignore/glob/type/二进制排除）→ 排序 → 分页。
    /// </summary>
    public static RgOutcome ListFiles(RgQuery q, CancellationToken ct) {
        ct.ThrowIfCancellationRequested();

        var files = CollectFiles(q, ct);
        if (files.Count == 0)
            return RgOutcome.Empty();

        var asResults = files.Select(f => new RgFileResult(f, 0, null)).ToList();
        var ordered = ApplySort(asResults, q.Output.Sort);
        var (paged, appliedLimit, appliedOffset) = ApplyPaging(ordered, q.Output.HeadLimit, q.Output.Offset);

        return RgOutcome.Ok(paged, appliedLimit, appliedOffset);
    }

    /// <summary>
    /// 编译正则。smart-case: 模式含大写则区分大小写，否则忽略。
    /// </summary>
    private static RegexCompileResult CompileRegex(RgQuery q) {
        return SearchRegexCompiler.Compile(
            q.Search.Pattern, q.Search.CaseInsensitive, q.Search.Multiline, q.Search.FixedStrings, q.Search.WordRegexp, q.Search.SmartCase);
    }

    /// <summary>
    /// 收集搜索文件。遵守 .gitignore（除非 NoIgnore）、排除 VCS、二进制扩展名。
    /// </summary>
    private static IReadOnlyList<string> CollectFiles(RgQuery q, CancellationToken ct) {
        var allFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var path in q.Search.Paths) {
            ct.ThrowIfCancellationRequested();

            if (File.Exists(path)) {
                var fullPath = Path.GetFullPath(path);
                if (ShouldIncludeFile(fullPath, q))
                    allFiles.Add(fullPath);
                continue;
            }

            if (!Directory.Exists(path))
                continue;

            foreach (var f in EnumerateFiles(path, q, ct))
                allFiles.Add(f);
        }

        return allFiles.ToList();
    }

    private static IEnumerable<string> EnumerateFiles(string root, RgQuery q, CancellationToken ct) {
        var enumeration = Directory.EnumerateFiles(root, "*", new EnumerationOptions {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            AttributesToSkip = q.Search.Hidden ? 0 : FileAttributes.Hidden,
        });

        foreach (var file in enumeration) {
            ct.ThrowIfCancellationRequested();

            if (!ShouldIncludeFile(file, q))
                continue;

            var rel = Path.GetRelativePath(root, file).Replace('\\', '/');

            if (VcsDirectoryExclusions.IsVcsPath(rel))
                continue;

            if (!q.Search.NoIgnore && IsGitIgnored(root, rel))
                continue;

            if (!MatchesGlob(rel, q.Search.Globs))
                continue;

            yield return file;
        }
    }

    private static bool IsGitIgnored(string root, string rel) {
        var snapshot = Volatile.Read(ref _gitignoreCache);
        if (!snapshot.TryGetValue(root, out var matcher)) {
            matcher = LoadGitignore(root);
            ImmutableInterlocked.Update(ref _gitignoreCache, d => d.ContainsKey(root) ? d : d.Add(root, matcher));
            matcher = Volatile.Read(ref _gitignoreCache)[root];
        }

        return matcher is not null && matcher.IsIgnored(rel);
    }

    /// <summary>检查文件是否匹配类型/排除类型/二进制过滤（不依赖相对路径的过滤）。</summary>
    private static bool ShouldIncludeFile(string file, RgQuery q) {
        if (!FileTypeExtensionMap.MatchesFileType(file, q.Search.FileType))
            return false;

        if (!string.IsNullOrEmpty(q.Search.TypeNot) && FileTypeExtensionMap.MatchesFileType(file, q.Search.TypeNot))
            return false;

        if (BinaryFileDetector.IsBinaryByExtension(file))
            return false;

        return true;
    }

    private static GitignoreMatcher? LoadGitignore(string root) {
        var gitignorePath = Path.Combine(root, ".gitignore");
        if (!File.Exists(gitignorePath))
            return null;
        try {
            return GitignoreMatcher.Parse(File.ReadAllText(gitignorePath));
        } catch (Exception ex) {
            Diag.WriteLine($"[RgEngine.IsGitIgnored] 读取 .gitignore 失败: {ex.Message}");
            return null;
        }
    }

    private static bool MatchesGlob(string rel, IReadOnlyList<string>? globs) {
        if (globs is null || globs.Count == 0)
            return true;

        foreach (var glob in globs) {
            var normalizedGlob = glob.Replace('\\', '/');
            if (normalizedGlob.StartsWith('!')) {
                var exclude = normalizedGlob[1..];
                if (SimpleGlobMatch(rel, exclude))
                    return false;
            } else if (!SimpleGlobMatch(rel, normalizedGlob)) {
                return false;
            }
        }
        return true;
    }

    private static bool SimpleGlobMatch(string path, string pattern) {
        if (pattern == "**/*" || pattern == "*")
            return true;

        if (pattern.Contains("**/")) {
            var suffix = pattern["**/".Length..];
            return path.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) ||
                   path.Contains($"/{suffix}", StringComparison.OrdinalIgnoreCase);
        }

        return GlobMatcher.IsMatch(path, pattern);
    }

    /// <summary>
    /// 搜索单个文件。大文件用 mmap 零拷贝，小文件用 ReadAllBytes。
    /// 统一 UTF-8 解码（ASCII 是 UTF-8 子集，UTF-8 解码 ASCII 内容正确）。
    /// </summary>
    private static RgFileResult? SearchFile(string path, Regex regex, RgQuery q, CancellationToken ct) {
        try {
            var fileInfo = new FileInfo(path);
            if (fileInfo.Length == 0)
                return null;

            if (q.Output.MaxFilesize is long maxSize && fileInfo.Length > maxSize)
                return null;

            byte[] bytes;
            if (fileInfo.Length >= MmapThresholdBytes) {
                using var reader = MappedFileReader.Open(path);
                bytes = reader.ToArray();
            } else {
                bytes = File.ReadAllBytes(path);
            }

            var bomLen = RgCore.DetectBom(bytes);
            var dataLen = bytes.Length - bomLen;
            if (dataLen <= 0)
                return null;

            var dataSpan = bytes.AsSpan(bomLen);
            if (RgCore.ContainsNullByte(dataSpan))
                return null;

            // 统一用 UTF-8 解码 — ASCII 是 UTF-8 子集，无需单独走 MemoryMarshal.Cast<byte,char> 快路径
            // （Cast 把 2 字节当 1 char，会损坏 ASCII 内容）
            var content = Encoding.UTF8.GetString(bytes, bomLen, dataLen);
            if (content.Length == 0)
                return null;
            return SearchContent(path, content.AsSpan(), regex, q, ct);
        } catch (OperationCanceledException) {
            throw;
        } catch (Exception ex) {
            System.Diagnostics.Debug.WriteLine($"[RgEngine.SearchFile] 读取/解码失败: {path} - {ex.Message}");
            return null;
        }
    }

    private static RgFileResult? SearchContent(string path, ReadOnlySpan<char> contentSpan, Regex regex, RgQuery q, CancellationToken ct) {
        var lineRanges = LineSpanIndexer.BuildLineRanges(contentSpan, ct);
        var normalizedPath = path.Replace('\\', '/');

        var matchedLines = new List<int>();
        if (q.Search.Multiline) {
            matchedLines = CollectMultilineMatches(contentSpan, regex, lineRanges, q);
        } else {
            matchedLines = CollectLineMatches(contentSpan, regex, lineRanges, q, ct);
        }

        if (matchedLines.Count == 0)
            return null;

        if (q.Output.OutputMode == SearchOutputMode.Files)
            return new RgFileResult(path, matchedLines.Count, null);

        if (q.Output.OutputMode == SearchOutputMode.Count)
            return new RgFileResult(path, matchedLines.Count, null);

        var contentLines = new List<string>();
        var context = q.Output.Context ?? 0;
        foreach (var index in matchedLines) {
            var start = Math.Max(0, index - (q.Output.Before ?? context));
            var end = Math.Min(lineRanges.Count, index + (q.Output.After ?? context) + 1);

            for (var current = start; current < end; current++) {
                var (ls, ll) = lineRanges[current];
                var lineSpan = contentSpan.Slice(ls, ll);
                string lineContent;
                if (lineSpan.Length > MaxContentLineLength)
                    lineContent = string.Concat(lineSpan.Slice(0, MaxContentLineLength), "...");
                else
                    lineContent = lineSpan.ToString();

                var prefix = q.Output.LineNumbers ? $"{normalizedPath}:{current + 1}:" : $"{normalizedPath}:";

                if (current == index && q.Search.OnlyMatching) {
                    var matches = regex.Matches(lineContent);
                    if (matches.Count > 0) {
                        foreach (Match m in matches)
                            contentLines.Add($"{prefix}{m.Value}");
                        continue;
                    }
                }

                string formatted;
                if (current == index && q.Search.Replace is not null)
                    formatted = regex.Replace(lineContent, q.Search.Replace);
                else
                    formatted = lineContent;

                contentLines.Add($"{prefix}{formatted}");
            }
        }

        return new RgFileResult(path, matchedLines.Count, contentLines);
    }

    private static List<int> CollectMultilineMatches(
        ReadOnlySpan<char> contentSpan, Regex regex,
        List<LineCharRange> lineRanges, RgQuery q) {
        var seen = new HashSet<int>();
        foreach (var m in regex.EnumerateMatches(contentSpan)) {
            var lineIdx = LineSpanIndexer.FindLineIndex(lineRanges, m.Index);
            if (lineIdx >= 0)
                seen.Add(lineIdx);
        }

        var result = new List<int>();
        if (!q.Search.InvertMatch) {
            foreach (var lineIdx in seen.OrderBy(x => x)) {
                result.Add(lineIdx);
                if (q.Output.MaxCount is int mc && result.Count >= mc)
                    break;
            }
            return result;
        }

        for (var i = 0; i < lineRanges.Count; i++) {
            if (seen.Contains(i) || lineRanges[i].Length == 0)
                continue;
            result.Add(i);
            if (q.Output.MaxCount is int mc && result.Count >= mc)
                break;
        }
        return result;
    }

    private const long LineParallelThresholdBytes = 1024 * 1024;
    private const int LineParallelThresholdLines = 1000;

    private static List<int> CollectLineMatches(
        ReadOnlySpan<char> contentSpan, Regex regex,
        List<LineCharRange> lineRanges, RgQuery q, CancellationToken ct) {
        if (contentSpan.Length >= LineParallelThresholdBytes && lineRanges.Count >= LineParallelThresholdLines)
            return CollectLineMatchesParallel(contentSpan, regex, lineRanges, q, ct);

        var matchedLines = new List<int>();
        var fastFixed = RgCore.CanUseFastFixedString(q.Search.FixedStrings, q.Search.CaseInsensitive, q.Search.WordRegexp, q.Search.SmartCase);
        var patternSpan = fastFixed ? q.Search.Pattern.AsSpan() : default;

        for (var i = 0; i < lineRanges.Count; i++) {
            ct.ThrowIfCancellationRequested();
            var (s, l) = lineRanges[i];
            if (l == 0)
                continue;

            if (RgCore.IsLineMatch(contentSpan.Slice(s, l), regex, patternSpan, fastFixed, q.Search.InvertMatch))
                matchedLines.Add(i);

            if (q.Output.MaxCount is int mc && matchedLines.Count >= mc)
                break;
        }
        return matchedLines;
    }

    private static List<int> CollectLineMatchesParallel(
        ReadOnlySpan<char> contentSpan, Regex regex,
        List<LineCharRange> lineRanges, RgQuery q, CancellationToken ct) {
        var content = contentSpan.ToString();
        var fastFixed = RgCore.CanUseFastFixedString(q.Search.FixedStrings, q.Search.CaseInsensitive, q.Search.WordRegexp, q.Search.SmartCase);
        var pattern = q.Search.Pattern;
        var degree = q.Output.Threads is > 0 ? q.Output.Threads.Value : Environment.ProcessorCount;
        var chunkSize = Math.Max(1000, lineRanges.Count / degree);

        var chunks = new List<(int Start, int End)>();
        for (var start = 0; start < lineRanges.Count; start += chunkSize)
            chunks.Add((start, Math.Min(start + chunkSize, lineRanges.Count)));

        var results = chunks
            .AsCpuParallel()
            .WithCancellation(ct)
            .WithDegreeOfParallelism(degree)
            .Select(chunk => {
                var chunkMatches = new List<int>();
                var span = content.AsSpan();
                var patternSpan = pattern.AsSpan();

                for (var i = chunk.Start; i < chunk.End; i++) {
                    var (s, l) = lineRanges[i];
                    if (l == 0)
                        continue;

                    if (RgCore.IsLineMatch(span.Slice(s, l), regex, patternSpan, fastFixed, q.Search.InvertMatch))
                        chunkMatches.Add(i);
                }

                return (chunk.Start, chunkMatches);
            })
            .OrderBy(r => r.Start)
            .ToList();

        var allMatches = results.SelectMany(r => r.chunkMatches).ToList();

        if (q.Output.MaxCount is int mc && allMatches.Count > mc)
            allMatches = allMatches.Take(mc).ToList();

        return allMatches;
    }

    private static List<RgFileResult> ApplySort(IEnumerable<RgFileResult> results, string? sort) {
        var list = results.ToList();
        if (string.IsNullOrEmpty(sort))
            return list;

        return sort switch {
            "path" => list.OrderBy(r => r.FilePath, StringComparer.Ordinal).ToList(),
            "modified" => list.OrderBy(r => File.GetLastWriteTime(r.FilePath)).ToList(),
            "accessed" => list.OrderBy(r => File.GetLastAccessTime(r.FilePath)).ToList(),
            "created" => list.OrderBy(r => File.GetCreationTime(r.FilePath)).ToList(),
            "rpath" => list.OrderByDescending(r => r.FilePath, StringComparer.Ordinal).ToList(),
            "rmodified" => list.OrderByDescending(r => File.GetLastWriteTime(r.FilePath)).ToList(),
            "raccessed" => list.OrderByDescending(r => File.GetLastAccessTime(r.FilePath)).ToList(),
            "rcreated" => list.OrderByDescending(r => File.GetCreationTime(r.FilePath)).ToList(),
            "none" => list,
            _ => list,
        };
    }

    private static (List<RgFileResult> Items, int? AppliedLimit, int? AppliedOffset) ApplyPaging(
        List<RgFileResult> items, int? headLimit, int? offset) {
        var offsetValue = offset ?? 0;
        var result = items.Skip(offsetValue).ToList();

        var limit = headLimit ?? 250;
        if (limit == 0)
            return (result, null, offsetValue > 0 ? offsetValue : null);

        var truncated = result.Count > limit;
        if (truncated)
            result = result.Take(limit).ToList();

        return (result, truncated ? limit : null, offsetValue > 0 ? offsetValue : null);
    }
}

/// <summary>搜索约束（rg 匹配相关参数）。</summary>
internal sealed record RgSearchSpec(
    string Pattern,
    IReadOnlyList<string> Paths,
    IReadOnlyList<string>? Globs,
    string? FileType,
    string? TypeNot,
    bool CaseInsensitive,
    bool SmartCase,
    bool WordRegexp,
    bool OnlyMatching,
    string? Replace,
    bool Multiline,
    bool FixedStrings,
    bool Hidden,
    bool NoIgnore,
    bool InvertMatch,
    bool LineRegexp);

/// <summary>输出与限制约束（rg 输出/分页相关参数）。</summary>
internal sealed record RgOutputSpec(
    bool Json,
    bool LineNumbers,
    int? Before,
    int? After,
    int? Context,
    int? HeadLimit,
    int? Offset,
    int TimeoutSeconds,
    SearchOutputMode OutputMode,
    string? Sort,
    int? MaxCount,
    int? Threads,
    long? MaxFilesize,
    bool ListFiles,
    bool TypeList,
    bool Stream);

/// <summary>搜索查询参数（搜索约束 + 输出约束）。</summary>
internal sealed record RgQuery(RgSearchSpec Search, RgOutputSpec Output);

/// <summary>单文件搜索结果</summary>
internal sealed record RgFileResult(string FilePath, int MatchCount, IReadOnlyList<string>? ContentLines);

/// <summary>搜索结果</summary>
internal sealed record RgOutcome(
    IReadOnlyList<RgFileResult> Results,
    int TotalMatches,
    int? AppliedLimit,
    int? AppliedOffset,
    bool Success,
    string? Error) {
    /// <summary>构造搜索成功结果，自动汇总所有文件的匹配总数。</summary>
    public static RgOutcome Ok(IReadOnlyList<RgFileResult> results, int? limit, int? offset)
        => new(results, results.Sum(r => r.MatchCount), limit, offset, true, null);

    /// <summary>构造空结果（无匹配文件），表示搜索成功但未命中。</summary>
    public static RgOutcome Empty()
        => new(Array.Empty<RgFileResult>(), 0, null, null, true, null);

    /// <summary>构造搜索失败结果，携带错误信息。</summary>
    public static RgOutcome Failure(string error)
        => new(Array.Empty<RgFileResult>(), 0, null, null, false, error);
}