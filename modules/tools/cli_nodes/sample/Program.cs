namespace JoinCode.CliNode.Sample;

/// <summary>
/// 独立工具分组最小样板 — ADR 0267 现行架构。
/// <para>只声明身份与本地实现表；<c>-h</c> / 参数归一化 / 集中授权 / 退出码统一由 <see cref="CliNodeRunner"/> 提供。
/// 新增独立工具组照本目录复制：Program.cs + SampleCommands.cs + help.txt + node.yaml + csproj（嵌入 help.txt），
/// 再在 <c>resources/tools/tool_exposure.yaml</c> 与 <c>resources/tools/policies/&lt;组&gt;.yaml</c> 登记。</para>
/// </summary>
internal static class Program {
    private static Task<int> Main(string[] args) => CliNodeRunner.RunAsync(new CliNodeDefinition {
        GroupId = "sample",
        Title = "sample 分组",
        HelpResource = "JoinCode.CliNodes.Groups.sample.help.txt",
        Resolve = SampleCommands.Find,
        LocalToolIds = () => SampleCommands.LocalToolIds,
        HostReason = "sample 组全部本地实现，正常不会走到非本地工具提示。",
    }, args);
}
