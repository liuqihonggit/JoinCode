namespace JoinCode.Abstractions.Commands;

/// <summary>
/// 添加计划步骤命令
/// </summary>
public sealed record AddPlanStepCommand(
    [Required(ErrorMessage = "description 不能为空")]
    [StringLength(500, ErrorMessage = "步骤描述过长")]
    string Description,
    [StringLength(100, ErrorMessage = "工具名称过长")]
    string? ToolName,
    Dictionary<string, JsonElement>? Parameters);
