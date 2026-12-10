namespace JoinCode.Abstractions.Models.Notebook;

/// <summary>
/// Notebook单元格输出类型
/// </summary>
public enum OutputType {
    [EnumValue("execute_result")] ExecuteResult,
    [EnumValue("display_data")] DisplayData,
    [EnumValue("stream")] Stream,
    [EnumValue("error")] Error
}
