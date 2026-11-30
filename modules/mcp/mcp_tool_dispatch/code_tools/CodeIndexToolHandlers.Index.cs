namespace McpToolDispatch;

/// <summary>CodeIndexToolHandlers — Index 子命令（partial）。</summary>
public sealed partial class CodeIndexToolHandlers {
    /// <summary>
    /// 重建代码索引
    /// </summary>
    /// <param name="workspace_root">工作区根目录路径</param>
    /// <param name="force">是否强制全量重建（跳过 hash 检查）</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>包含重建统计信息的工具结果</returns>
    [McpTool(CodeToolNameEnumConstants.CodeIndexRebuild, "Rebuild the code index", "code_index")]
    public async Task<ToolResult> RebuildAsync(
        [McpToolParameter("Workspace root directory path")] string workspace_root,
        [McpToolParameter("Force full rebuild, skip hash check")] bool force = false,
        CancellationToken cancellationToken = default) {
        if (string.IsNullOrWhiteSpace(workspace_root)) {
            return ToolResultBuilder.Error().WithText(L.T(StringKey.WorkspaceRootCannotBeEmpty)).Build();
        }

        try {
            var prevPriority = System.Diagnostics.Process.GetCurrentProcess().PriorityClass;
            System.Diagnostics.Process.GetCurrentProcess().PriorityClass = System.Diagnostics.ProcessPriorityClass.BelowNormal;
            try {
                var persistDir = Path.Combine(workspace_root, ".jcc", "code-index");
                if (!force) {
                    await _indexer.EnsureIndexLoadedAsync(cancellationToken, persistDir).ConfigureAwait(false);
                }
                var options = new CodeIndexOptions { WorkspaceRoot = workspace_root, Force = force };
                var result = await _indexer.BuildIndexAsync(options, cancellationToken).ConfigureAwait(false);
            var sb = new System.Text.StringBuilder();
            sb.AppendLine(L.T(StringKey.IndexRebuildComplete));
            sb.AppendLine(L.T(StringKey.UpdatedFiles, result.UpdatedCount));
            sb.AppendLine(L.T(StringKey.SkippedFiles, result.SkippedCount));
            sb.AppendLine(L.T(StringKey.DeletedFiles, result.DeletedCount));
            sb.AppendLine($"持久化目录: {persistDir.Replace('\\', '/')}");
            sb.AppendLine($"  ✅ 符号索引: KV store ({_indexer.Persistence.Count} 个符号)");
            if (result.VectorChunkCount > 0) {
                sb.AppendLine($"  ✅ 向量索引: kvstore/LSM-Tree ({result.VectorChunkCount} 个块)");
            } else {
                sb.AppendLine($"  ⚠ 向量索引: 未建立（模型文件不存在，语义搜索不可用）");
            }

            return ToolResultBuilder.Success().WithText(sb.ToString()).Build();
            } finally {
                System.Diagnostics.Process.GetCurrentProcess().PriorityClass = prevPriority;
            }
        } catch (Exception ex) {
            return ToolResultBuilder.Error().WithText(L.T(StringKey.IndexRebuildFailed, ex.Message)).Build();
        }
    }
    /// <summary>
    /// 增量更新单个文件的索引 — 只重新提取该文件的符号/调用/依赖，不扫描全部文件。
    /// <para>适用于：编辑少量文件后快速更新索引，无需全量重建。</para>
    /// <para>文件被删除时自动从索引中移除。</para>
    /// </summary>
    /// <param name="file_path">要更新的文件路径（绝对路径或相对工作区根的路径）</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>包含更新结果的工具结果</returns>
    [McpTool(CodeToolNameEnumConstants.CodeIndexUpdateFile, "Incrementally update index for a single file. Much faster than full rebuild when only a few files changed.", "code_index")]
    public async Task<ToolResult> UpdateFileAsync(
        [McpToolParameter("File path to update (absolute or relative to workspace root)")] string file_path,
        CancellationToken cancellationToken = default) {
        if (string.IsNullOrWhiteSpace(file_path)) {
            return ToolResultBuilder.Error().WithText("file_path cannot be empty.").Build();
        }

        try {
            await EnsureLoadedAsync(cancellationToken).ConfigureAwait(false);
            await _indexer.UpdateFileAsync(file_path, cancellationToken).ConfigureAwait(false);
            var stats = await _indexer.GetStatsAsync(cancellationToken).ConfigureAwait(false);
            return ToolResultBuilder.Success().WithText(
                $"已增量更新: {file_path.Replace('\\', '/')}\n" +
                $"当前索引: {stats.SymbolCount} 个符号, {stats.FileCount} 个文件" +
                $"（{stats.LastUpdated:yyyy-MM-dd HH:mm} 更新）").Build();
        } catch (Exception ex) {
            return ToolResultBuilder.Error().WithText($"增量更新失败: {ex.Message}").Build();
        }
    }
    /// <summary>
    /// 获取代码索引统计信息
    /// </summary>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>包含索引统计信息的工具结果</returns>
    [McpTool(CodeToolNameEnumConstants.CodeIndexStats, "Get code index statistics", "code_index")]
    public async Task<ToolResult> GetStatsAsync(
        CancellationToken cancellationToken = default) {
        try {
            await EnsureLoadedAsync(cancellationToken).ConfigureAwait(false);
            var stats = await _indexer.GetStatsAsync(cancellationToken).ConfigureAwait(false);

            var sb = new System.Text.StringBuilder();
            sb.AppendLine(L.T(StringKey.CodeIndexStats));
            sb.AppendLine(L.T(StringKey.StatsFileCount, stats.FileCount));
            sb.AppendLine(L.T(StringKey.StatsSymbolCount, stats.SymbolCount));
            sb.AppendLine(L.T(StringKey.StatsCallEdgeCount, stats.CallEdgeCount));
            sb.AppendLine(L.T(StringKey.StatsDependencyEdgeCount, stats.DependencyEdgeCount));
            sb.AppendLine(L.T(StringKey.StatsProjectCount, stats.ProjectCount));
            sb.AppendLine(L.T(StringKey.StatsLastUpdated, stats.LastUpdated.ToString("yyyy-MM-dd HH:mm:ss")));

            return ToolResultBuilder.Success().WithText(sb.ToString()).Build();
        } catch (Exception ex) {
            return ToolResultBuilder.Error().WithText(L.T(StringKey.GetStatsFailed, ex.Message)).Build();
        }
    }
}
