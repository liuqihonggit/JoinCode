namespace Core.Security.DangerClassification;

/// <summary>
/// 命令映射表构建 — 委托给内嵌 yml（<c>resources/guard/danger_commands.yml</c>）解析
/// 5级分级: Safe(白灯只读自动通过) / Unknown(黄灯未知命令ask) / LightValidation(绿灯可撤回ask) / Execution(红灯不可撤回ask) / Dangerous(黑灯直接拒绝)
/// 命令定义在 yml 中，加载器 <see cref="DangerCommandData"/>
/// </summary>
public static partial class DangerousCommandCatalog {
    private static FrozenDictionary<string, CommandEntry> BuildCommands() => DangerCommandData.Default.Commands;
}
