namespace JoinCode.Abstractions.Prompts.ToolPrompts;

/// <summary>
/// 文件读取工具提示词
/// </summary>
[ToolPrompt(ToolName = FileToolName.FileRead, Category = ToolPromptCategory.File)]
public static class FileReadToolPrompt {
    /// <summary>默认从文件开头读取的最大行数（来自 resources/config/feature_flags/ 参数目录，可被环境变量覆盖）。</summary>
    public static readonly int MaxLinesToRead = FeatureFlagCatalog.GetInt("FileReadToolPrompt.MaxLinesToRead"); // yaml默认 2000

    /// <summary>获取文件读取工具描述。</summary>
    public static string GetDescription() => $"""
        从本地文件系统读取文件。您可以直接访问任何文件。

        使用方法：
        - file_path参数必须是绝对路径，不是相对路径
        - 默认从文件开头读取最多{MaxLinesToRead}行
        - 可以使用offset和limit参数读取文件的特定部分（对于大文件很有用）
        - 结果每行带行号前缀，行号从1开始。紧凑模式：行号+制表符+内容；宽模式：空格填充+行号+→+内容（取决于配置）

        重要提示：
        - 如果文件不存在，读取会返回错误
        - 此工具可以读取图像文件（如PNG、JPG等），以视觉方式呈现
        - 此工具可以读取Jupyter notebooks（.ipynb文件），返回所有单元格及其输出
        - 此工具只能读取文件，不能读取目录。读取目录使用{ShellToolNameEnumConstants.Bash}工具的ls命令
        - 您可能需要定期阅读截图。如果用户提供截图路径，始终使用此工具查看
        - 如果文件存在但为空，您将收到系统提醒警告
        """;
}