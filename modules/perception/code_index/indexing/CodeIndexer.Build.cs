namespace JoinCode.CodeIndex;

public sealed partial class CodeIndexer {
    /// <summary>
    /// 构建工作区索引 — 索引项目依赖 → 扫描 .cs 文件 → 并行读+哈希 → 并行提取符号 → 批量写入 → 删除已移除文件
    /// </summary>
    /// <param name="options">索引选项，含工作区根和排除模式</param>
    /// <param name="ct">取消令牌</param>
    /// <param name="progress">可选进度报告器</param>
    /// <returns>构建结果，含更新/跳过/删除计数</returns>
    public async Task<BuildIndexResult> BuildIndexAsync(CodeIndexOptions options, CancellationToken ct, IProgress<IndexProgress>? progress = null) {
        ArgumentNullException.ThrowIfNull(options);
        ObjectDisposedException.ThrowIf(_disposed != 0, this);
        EnsureEmbeddingIndexLazy();

        var totalSw = Stopwatch.StartNew();
        var phaseSw = Stopwatch.StartNew();

        // Phase A: 索引项目依赖(.slnx/.sln/.csproj)
        await IndexProjectsAsync(options.WorkspaceRoot, ct).ConfigureAwait(false);

        // Phase B: 扫描 .cs 文件(跳过 bin/obj)
        var csFiles = _scanner.CollectCsFiles(options.WorkspaceRoot, options.ExcludePatterns);
        var trackedFiles = _scanner.GetTrackedFilesInWorkspace(options.WorkspaceRoot);
        LogPhase($"[code-index] 扫描: {csFiles.Count} 文件 ({phaseSw.ElapsedMilliseconds}ms)");
        phaseSw.Restart();

        // Phase C: 并行读文件+哈希(Task.WhenAll,对齐 IncrementalUpdater 模式)
        var phaseCSw = Stopwatch.StartNew();
        var storedHashes = _scanner.BatchGetStoredHashes(csFiles);

        var updatedCount = 0;
        var skippedCount = 0;
        var deletedCount = 0;
        var total = csFiles.Count;

        var existingFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var filesToIndex = new List<(string FilePath, string SourceCode, string Hash)>();

        // 并行 IO: 一次性启动所有读+哈希任务,Task.WhenAll 等待全部完成
        // (IncrementalUpdater.UpdateDirectoryAsync 已验证此模式,OS 处理 IO 并发)
        // 大文件(>1MB)用 mmap 零拷贝读取，小文件用 ReadAllTextAsync
        var MmapThreshold = FeatureFlagCatalog.GetLong("CodeIndexer.MmapThresholdBytes"); // yaml默认 1048576
        var readTasks = csFiles.Select(async filePath => {
            ct.ThrowIfCancellationRequested();
            if (_fs.GetFileLength(filePath) > MmapThreshold) {
                var mapped = await HashUtility.ReadFileAndComputeHashMappedAsync(filePath, ct).ConfigureAwait(false);
                return (FilePath: filePath, SourceCode: mapped.Content, Hash: mapped.Hash);
            }
            var (sourceCode, currentHash) = await HashUtility.ReadFileAndComputeHashAsync(filePath, _fs, ct).ConfigureAwait(false);
            return (FilePath: filePath, SourceCode: sourceCode, Hash: currentHash);
        }).ToArray();

        var readResults = await Task.WhenAll(readTasks).ConfigureAwait(false);

        foreach (var r in readResults) {
            if (!options.Force && storedHashes.TryGetValue(r.FilePath, out var storedHash) && storedHash == r.Hash) {
                skippedCount++;
            } else {
                filesToIndex.Add((r.FilePath, r.SourceCode, r.Hash));
            }
            existingFiles.Add(r.FilePath);
        }

        progress?.Report(new IndexProgress { Current = total, Total = total });
        phaseCSw.Stop();
        LogPhase($"[code-index] Phase C 读+哈希: {csFiles.Count} 文件 ({phaseCSw.ElapsedMilliseconds}ms)");

        // Phase D: 并行提取符号
        var phaseDSw = Stopwatch.StartNew();
        var extractionResults = await ParallelExtractAllAsync(filesToIndex, ct).ConfigureAwait(false);
        phaseDSw.Stop();
        LogPhase($"[code-index] Phase D 提取: {filesToIndex.Count} 文件 ({phaseDSw.ElapsedMilliseconds}ms)");

        // Phase E: 批量索引写入
        var phaseESw = Stopwatch.StartNew();
        var batch = new List<CodeIndexBatchFile>(filesToIndex.Count);
        for (var i = 0; i < filesToIndex.Count; i++) {
            var (filePath, sourceCode, hash) = filesToIndex[i];
            batch.Add(new CodeIndexBatchFile(filePath, sourceCode, hash, extractionResults[i]));
        }
        await _components.SymbolIndex.IndexFilesBatchAsync(batch, ct).ConfigureAwait(false);
        phaseESw.Stop();
        updatedCount = batch.Count;
        LogPhase($"[code-index] Phase E 写入: {updatedCount} 文件 ({phaseESw.ElapsedMilliseconds}ms)");
        phaseSw.Restart();

        // Phase E2: 向量嵌入
        if (_embedding.Index is not null) {
            foreach (var b in batch) {
                await _embedding.Index.RemoveFileAsync(b.FilePath, ct).ConfigureAwait(false);
            }
            var allChunks = new List<ChunkInfo>();
            foreach (var b in batch) {
                var parentLocations = b.Extraction.Symbols
                    .Where(s => IsParentDocumentKind(s.Kind))
                    .Select(s => new LineBasedChunkExtractor.ParentLocation(b.FilePath, s.StartLine, s.EndLine, s.FullyQualifiedName))
                    .ToList();
                allChunks.AddRange(LineBasedChunkExtractor.Extract(
                    b.FilePath, b.SourceCode, b.Extraction.Symbols, parentLocations,
                    chunkSize: _hyperParams.ChunkSize, overlap: _hyperParams.Overlap));
            }
            if (allChunks.Count > 0) {
                await _embedding.Index.IndexChunksAsync(allChunks, ct).ConfigureAwait(false);
            }
            LogPhase($"[code-index] Phase E2 嵌入: {allChunks.Count} 块 ({phaseSw.ElapsedMilliseconds}ms)");
        }
        phaseSw.Restart();

        // Phase F: 删除已移除文件
        var phaseFSw = Stopwatch.StartNew();
        foreach (var trackedFile in trackedFiles) {
            if (!existingFiles.Contains(trackedFile)) {
                await _components.SymbolIndex.RemoveFileAsync(trackedFile, ct).ConfigureAwait(false);
                if (_embedding.Index is not null) {
                    await _embedding.Index.RemoveFileAsync(trackedFile, ct).ConfigureAwait(false);
                }
                deletedCount++;
            }
        }
        phaseFSw.Stop();
        LogPhase($"[code-index] Phase F 删除: {deletedCount} 文件 ({phaseFSw.ElapsedMilliseconds}ms)");

        // Phase G: 失效图缓存
        var phaseGSw = Stopwatch.StartNew();
        InvalidateGraphCaches();
        phaseGSw.Stop();
        LogPhase($"[code-index] Phase G 失效缓存: ({phaseGSw.ElapsedMilliseconds}ms)");

        // Phase H: 统一持久化所有 IIndexStore — 并行保存（CLI 单次调用模式跨进程恢复）
        _embedding.LastVectorIndexDir = Path.Combine(options.WorkspaceRoot, ".jcc", "code-index");
        var saveTasks = _indexStores.Select(async store => {
            try {
                await store.SaveAsync(_embedding.LastVectorIndexDir, ct).ConfigureAwait(false);
            } catch (Exception ex) {
                _logger?.LogWarning(ex, "{Kind}索引持久化失败（内存索引仍可用）", store.Kind);
            }
        }).ToArray();
        await Task.WhenAll(saveTasks).ConfigureAwait(false);
        LogPhase($"[code-index] 持久化: {phaseSw.ElapsedMilliseconds}ms");
        phaseSw.Restart();

        totalSw.Stop();
        LogPhase($"[code-index] 总计: {totalSw.ElapsedMilliseconds}ms");

        return new BuildIndexResult {
            UpdatedCount = updatedCount,
            SkippedCount = skippedCount,
            DeletedCount = deletedCount,
            VectorChunkCount = _embedding.Index?.ChunkCount ?? 0
        };
    }

    /// <summary>
    /// 输出分阶段耗时 — 属于实现诊断，默认不写入终端；JCC_DEBUGLOG=1 时由 Debug 日志承接。
    /// 直接 Console.Error.WriteLine 会在 /code-index 的友好摘要前刷出 9 行内部 Phase。
    /// </summary>
    /// <param name="message">已格式化的一行阶段信息。</param>
    private void LogPhase(string message) => _logger?.LogDebug("{CodeIndexPhase}", message);

    private async Task IndexProjectsAsync(string workspaceRoot, CancellationToken ct) {
        var solutionFiles = _scanner.CollectFiles(workspaceRoot, "*.slnx")
            .Concat(_scanner.CollectFiles(workspaceRoot, "*.sln"))
            .ToList();

        foreach (var slnFile in solutionFiles) {
            ct.ThrowIfCancellationRequested();
            try {
                await _components.ProjectIndex.IndexSolutionAsync(slnFile, ct).ConfigureAwait(false);
            } catch (Exception ex) {
                _logger?.LogWarning(ex, "CodeIndexer: 解析 solution 文件失败,跳过: {File}", slnFile);
            }
        }

        if (solutionFiles.Count == 0) {
            var csprojFiles = _scanner.CollectFiles(workspaceRoot, "*.csproj");
            foreach (var csprojFile in csprojFiles) {
                ct.ThrowIfCancellationRequested();
                try {
                    await _components.ProjectIndex.IndexProjectAsync(csprojFile, workspaceRoot, ct).ConfigureAwait(false);
                } catch (Exception ex) {
                    _logger?.LogWarning(ex, "CodeIndexer: 解析项目文件失败,跳过: {File}", csprojFile);
                }
            }
        }

        _components.ProjectDependencyGraph.InvalidateCache();
    }

    private async Task<List<ExtractionResult>> ParallelExtractAllAsync(
        List<(string FilePath, string SourceCode, string Hash)> files, CancellationToken ct) {
        if (files.Count == 0) return [];

        // 优化: 手动范围分区 + 每线程复用 parser/extractor(工作窃取)
        // 优势: 1) 动态工作分区,大文件不阻塞小文件(固定 16-chunk 会因文件大小不均导致线程空闲)
        //      2) 每线程一套 parser+extractor,跨 range 复用(原每 range 创建,98 ranges→16 套)
        //      3) parallelism = ProcessorCount 充分利用多核
        var parallelism = Math.Min(files.Count, CpuParallelism.GetDegree());
        var results = new ExtractionResult[files.Count];

        // 范围大小 64: 6215 files → 98 ranges,16 线程平均每线程 ~6 ranges
        // 大文件只阻塞其所在 64-文件范围,不影响其他范围
        var ranges = new List<(int Start, int End)>();
        for (var start = 0; start < files.Count; start += 64)
            ranges.Add((start, Math.Min(start + 64, files.Count)));

        LogPhase($"[code-index] Phase D 并行: degree={parallelism}, ranges={ranges.Count}, cpu={Environment.ProcessorCount}");

        // 每线程一套 parser/extractor,工作窃取跨 range 复用
        // 原: 98 ranges 各创建一套(98 套 parser+extractor+cache)
        // 现: 16 线程各创建一套(16 套),省 82 次创建
        var rangeIndex = 0;
        var rangeCount = ranges.Count;
        var tasks = new Task[parallelism];
        for (var t = 0; t < parallelism; t++) {
            tasks[t] = Task.Run(() => {
                using var parser = TreeSitterParserPool.CreateDisposable();
                using var extractor = new CSharpSymbolExtractor(parser);
                var mdExtractor = new MarkdownChunkExtractor();

                int ri;
                while ((ri = Interlocked.Increment(ref rangeIndex) - 1) < rangeCount) {
                    var range = ranges[ri];
                    for (var i = range.Start; i < range.End; i++) {
                        ct.ThrowIfCancellationRequested();
                        var f = files[i];
                        results[i] = f.FilePath.EndsWith(".md", StringComparison.OrdinalIgnoreCase)
                            ? mdExtractor.ExtractAll(f.SourceCode, f.FilePath)
                            : extractor.ExtractAll(f.SourceCode, f.FilePath);
                    }
                }
            }, ct);
        }
        await Task.WhenAll(tasks).ConfigureAwait(false);

        return [.. results];
    }

    /// <summary>处理一批文件 — 符号写入和向量嵌入并行</summary>
    private async Task ProcessBatchAsync(
        List<(string FilePath, string SourceCode, string Hash)> files,
        List<ExtractionResult> extractionResults,
        CancellationToken ct) {
        var batch = new List<CodeIndexBatchFile>(files.Count);
        for (var i = 0; i < files.Count; i++) {
            var (filePath, sourceCode, hash) = files[i];
            batch.Add(new CodeIndexBatchFile(filePath, sourceCode, hash, extractionResults[i]));
        }

        var symbolTask = _components.SymbolIndex.IndexFilesBatchAsync(batch, ct);

        var embeddingTask = Task.Run(async () => {
            if (_embedding.Index is null) return;
            foreach (var b in batch) {
                await _embedding.Index.RemoveFileAsync(b.FilePath, ct).ConfigureAwait(false);
            }
            var allChunks = new List<ChunkInfo>();
            foreach (var b in batch) {
                var parentLocations = b.Extraction.Symbols
                    .Where(s => IsParentDocumentKind(s.Kind))
                    .Select(s => new LineBasedChunkExtractor.ParentLocation(b.FilePath, s.StartLine, s.EndLine, s.FullyQualifiedName))
                    .ToList();
                allChunks.AddRange(LineBasedChunkExtractor.Extract(
                    b.FilePath, b.SourceCode, b.Extraction.Symbols, parentLocations,
                    chunkSize: _hyperParams.ChunkSize, overlap: _hyperParams.Overlap));
            }
            if (allChunks.Count > 0) {
                await _embedding.Index.IndexChunksAsync(allChunks, ct).ConfigureAwait(false);
            }
        }, ct);

        await Task.WhenAll(symbolTask, embeddingTask).ConfigureAwait(false);
    }

}
