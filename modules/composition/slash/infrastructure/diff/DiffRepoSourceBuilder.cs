namespace JoinCode.Cli;

/// <summary>
/// 多仓库 Diff 来源探测器 — 从工作区附加目录识别 Git 仓库并生成 Repo 来源
/// <para>非 Git 仓库、探测失败、与当前仓库同根的目录静默跳过；同一仓库根只保留一个来源</para>
/// </summary>
public static class DiffRepoSourceBuilder {
    /// <summary>
    /// 探测候选目录并生成 Repo 来源列表
    /// </summary>
    /// <param name="gitRunner">Git 命令执行器</param>
    /// <param name="fileSystem">文件系统抽象，用于校验候选目录存在性</param>
    /// <param name="currentDirectory">当前仓库目录，与之同根的仓库不重复加 tab</param>
    /// <param name="candidates">待探测的附加工作目录</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>识别出的 Repo 来源；每项标签已做重名区分</returns>
    public static async Task<IReadOnlyList<DiffSource.Repo>> BuildAsync(
        IGitCommandRunner gitRunner,
        IFileSystem fileSystem,
        DirectoryPath currentDirectory,
        IEnumerable<string> candidates,
        CancellationToken ct) {
        var detected = new List<(DirectoryPath Root, string Leaf)>();
        var seenRoots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var currentRootText = currentDirectory.Value;

        foreach (var candidate in candidates) {
            if (string.IsNullOrWhiteSpace(candidate)) continue;
            if (!fileSystem.DirectoryExists(candidate)) continue;

            DirectoryPath probeResult;
            try {
                var probe = await gitRunner.ExecuteAsync(
                    "rev-parse --show-toplevel", DirectoryPath.From(candidate), ct).ConfigureAwait(false);
                if (!probe.Success || string.IsNullOrWhiteSpace(probe.Output)) continue;
                probeResult = DirectoryPath.From(probe.Output.Trim().TrimEnd('\r', '\n'));
            } catch (OperationCanceledException) {
                throw;
            } catch {
                continue;
            }

            if (probeResult.IsEmpty) continue;
            if (string.Equals(probeResult.Value, currentRootText, StringComparison.OrdinalIgnoreCase)) continue;
            if (!seenRoots.Add(probeResult.Value)) continue;

            var leaf = PathNormalizer.GetLeafName(probeResult.Value);
            if (string.IsNullOrEmpty(leaf)) leaf = PathNormalizer.GetLeafName(candidate);
            detected.Add((probeResult, string.IsNullOrEmpty(leaf) ? probeResult.Value : leaf));
        }

        return WithDisambiguatedLabels(detected)
            .Select(item => new DiffSource.Repo(item.Root, item.Label))
            .ToList();
    }

    private static List<(DirectoryPath Root, string Label)> WithDisambiguatedLabels(
        List<(DirectoryPath Root, string Leaf)> detected) {
        var groups = detected.GroupBy(item => item.Leaf, StringComparer.OrdinalIgnoreCase);
        var result = new List<(DirectoryPath Root, string Label)>(detected.Count);
        foreach (var group in groups) {
            var disambiguate = group.Count() > 1;
            foreach (var item in group) {
                var label = item.Leaf;
                if (disambiguate) {
                    var trimmedRoot = PathNormalizer.TrimTrailingSeparators(item.Root.Value);
                    var lastSep = Math.Max(trimmedRoot.LastIndexOf('/'), trimmedRoot.LastIndexOf('\\'));
                    var parentLeaf = lastSep > 0 ? PathNormalizer.GetLeafName(trimmedRoot[..lastSep]) : string.Empty;
                    label = string.IsNullOrEmpty(parentLeaf) ? item.Leaf : $"{item.Leaf} ({parentLeaf})";
                }

                result.Add((item.Root, label));
            }
        }

        return result;
    }
}
