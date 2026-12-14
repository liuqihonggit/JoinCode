
namespace Core.Permission;

/// <summary>
/// 删除操作风险处理器基类 — 提供路径感知的拒绝/确认消息，引导移动到归档目录（.xxx，见 TrashDirectoryCatalog）
/// </summary>
public abstract class DeletionRiskHandlerBase : ICommandRiskHandler {
    /// <inheritdoc />
    public abstract CommandRisk RiskType { get; }

    /// <summary>
    /// 操作名称（如"文件删除"、"目录删除"）
    /// </summary>
    protected abstract string OperationName { get; }

    /// <summary>
    /// 构建回收路径 — 子类可覆盖以自定义路径格式
    /// </summary>
    protected abstract string BuildTrashPath(string originalPath);

    /// <inheritdoc />
    public string BuildRejectionMessage(CommandRiskContext context) {
        var targetPath = context.ReferencedPaths.FirstOrDefault();

        // 旧文案「请使用 Shell 工具移…」有两个坑：用户在 PowerShell 工具里被拦时，那句「Shell 工具」指的就是他自己；
        // 而真正能走通的第二条路（交互确认）从没被提到，用户只能反复重试同一条被拒的路。
        if (targetPath is not null) {
            var trashPath = BuildTrashPath(targetPath);
            return $"{OperationName}已被阻止（{context.Details}）。{BuildAdvice(targetPath, trashPath)}";
        }

        return $"{OperationName}已被阻止（{context.Details}）。{BuildAdvice(null, null)}";
    }

    /// <inheritdoc />
    public string BuildConfirmationMessage(CommandRiskContext context) {
        var targetPath = context.ReferencedPaths.FirstOrDefault();
        // 确认框已经点名了工具（工具 'delete_path'），再拼一次「（delete_path 工具）」只是噪音
        var source = string.Equals(context.Details, $"{context.ToolName} 工具", StringComparison.OrdinalIgnoreCase)
            ? string.Empty
            : $"（{context.Details}）";

        if (targetPath is not null) {
            return $"工具 '{context.ToolName}' 请求{OperationName} '{targetPath}'{source}。建议移动到 {TrashDirectoryCatalog.Name}/ 目录而非直接删除。是否允许删除？";
        }

        return $"工具 '{context.ToolName}' 请求{OperationName}{source}。建议移动到 {TrashDirectoryCatalog.Name}/ 目录而非直接删除。是否允许删除？";
    }

    /// <summary>
    /// 拒绝后的可行动建议 — 只给两条真能走通的路：移动（等价软删、可回滚）、换模式由本人确认。
    /// </summary>
    private static string BuildAdvice(string? targetPath, string? trashPath) {
        var sb = new StringBuilder();
        if (targetPath is not null && trashPath is not null) {
            sb.Append(Environment.NewLine)
              .Append($"- 保留可回滚: Move-Item '{targetPath}' '{trashPath}'（移动到 {TrashDirectoryCatalog.Name}/ 而不是删除）");
        } else {
            sb.Append(Environment.NewLine)
              .Append($"- 保留可回滚: 用 Move-Item 把目标移动到 {TrashDirectoryCatalog.Name}/ 而不是删除");
        }

        sb.Append(Environment.NewLine)
          .Append("- 真要删除: 用 jcc --permission-mode ask 启动后重试，确认框里由你本人批准");

        return sb.ToString();
    }

    /// <summary>
    /// 构建带时间戳的回收文件名
    /// </summary>
    protected static string BuildTimestampedTrashPath(string originalPath, string trashDir) {
        var fileName = Path.GetFileName(originalPath);
        var timestamp = DateTimeOffset.UtcNow.ToString("yyyyMMddHHmmss");
        var dotIndex = fileName.IndexOf('.', StringComparison.Ordinal);

        var trashFileName = dotIndex > 0
            ? $"{fileName[..dotIndex]}.{fileName[(dotIndex + 1)..]}.{timestamp}.del"
            : $"{fileName}.{timestamp}.del";

        return Path.Combine(trashDir, trashFileName);
    }
}