namespace JccAuditCli;

/// <summary>
/// deadcode explain 子命令：解释单个符号的保护根、到根路径或死代码原因。
/// </summary>
internal static class DeadCodeExplainCommand {
    /// <summary>执行 explain 子命令。</summary>
    /// <param name="options">选项。</param>
    /// <returns>进程退出码。</returns>
    public static async Task<int> RunAsync(DeadCodeOptions options) {
        var result = await DeadCodeAuditEngine.RunAsync(options).ConfigureAwait(false);
        if (result is null) return DeadCodeExitCodes.UsageError;
        var node = DeadCodeGlobalAnalyzer.FindNode(result.Graph, options.Symbol ?? string.Empty);
        if (node is null) {
            Console.Error.WriteLine($"deadcode explain: 未找到符号: {options.Symbol}");
            return DeadCodeExitCodes.UsageError;
        }
        var explain = DeadCodeGlobalAnalyzer.BuildExplain(result, node);
        var json = JsonSerializer.Serialize(explain, DeadCodeJsonContext.Default.DeadCodeExplainResult);
        if (!string.IsNullOrWhiteSpace(options.Output)) {
            await WriteExplainFileAsync(json, options.Output).ConfigureAwait(false);
            return DeadCodeExitCodes.Ok;
        }
        if (options.Format == "json") Console.WriteLine(json);
        else PrintText(explain);
        return DeadCodeExitCodes.Ok;
    }

    private static async Task WriteExplainFileAsync(string json, string output) {
        var fullOutput = Path.GetFullPath(output);
        var directory = Path.GetDirectoryName(fullOutput);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
        await SafeFileIO.WriteAllTextAsync(fullOutput, json).ConfigureAwait(false);
        Console.WriteLine($"[deadcode] explain 已写入: {fullOutput}");
    }

    private static void PrintText(DeadCodeExplainResult explain) {
        Console.WriteLine($"符号: {explain.Symbol}");
        Console.WriteLine($"显示名: {explain.DisplayName}");
        Console.WriteLine($"判定: {explain.Verdict}");
        Console.WriteLine($"原因: {explain.Reason}");
        Console.WriteLine($"保护根: {explain.Root ?? "-"}");
        var pathText = explain.Path is null || explain.Path.Length == 0 ? "-" : string.Join(" -> ", explain.Path);
        Console.WriteLine($"路径: {pathText}");
    }
}