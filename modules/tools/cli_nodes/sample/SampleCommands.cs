namespace JoinCode.CliNode.Sample;

/// <summary>最小本地命令表 — 演示 <see cref="CliNodeHandler"/> 的入参字典与退出码约定。</summary>
internal static class SampleCommands {
    /// <summary>本 exe 注册的本地工具 ID，供 <c>--list-local</c> 自报。</summary>
    public static readonly string[] LocalToolIds = ["sample_echo"];

    /// <summary>按规范工具 ID 取本地实现；返回 null 表示该工具不在本组。</summary>
    public static CliNodeHandler? Find(string toolId) =>
        toolId == "sample_echo" ? Echo : null;

    private static Task<int> Echo(IReadOnlyDictionary<string, string> options, CancellationToken ct) {
        ct.ThrowIfCancellationRequested();
        var text = options.TryGetValue("text", out var value) ? value : string.Empty;
        Console.Out.WriteLine(text);
        return Task.FromResult(0);
    }
}
