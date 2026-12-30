// HANDCRAFTED — DO NOT OVERWRITE BY GENERATOR


namespace JoinCode.CliNode.File;

/// <summary>
/// file 分组独立 CLI.exe — 11 个文件工具全部本地实现（纯 BCL + <c>JoinCode.ToolCore.File</c>）。
/// <para>-h 文本来自现有 [McpTool] 特性；入口逻辑统一在 CliNodeRunner，本文件只声明身份。</para>
/// </summary>
internal static class Program {
    private static Task<int> Main(string[] args) => CliNodeRunner.RunAsync(new CliNodeDefinition {
        GroupId = "file",
        Title = "file 分组",
        HelpResource = "JoinCode.CliNodes.Groups.file.help.txt",
        Resolve = FileCommands.Find,
        LocalToolIds = () => FileCommands.LocalToolIds,
        HostReason = "file 组全部本地实现，正常不会走到非本地工具提示。"
    }, args);
}
