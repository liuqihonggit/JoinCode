
namespace Core.Scheduling;

/// <summary>
/// 结构化任务 Markdown 写入器 — 将任务上下文序列化为 Markdown 格式字符串
/// </summary>
public sealed class StructuredTaskMarkdownWriter {
    /// <summary>
    /// 将任务上下文转换为 Markdown 格式字符串
    /// </summary>
    /// <param name="context">任务上下文</param>
    /// <returns>Markdown 格式的任务字符串</returns>
    public static async Task<string> ToMarkdownAsync(IAgentTaskContext context) {
        var sb = new StringBuilder();

        AppendHeader(sb, context);

        var tasks = await context.GetStructuredTasksAsync().ConfigureAwait(false);
        if (tasks.Count > 0) {
            sb.AppendLine(L.T(StringKey.StructuredTaskCount, tasks.Count));
            sb.AppendLine();

            foreach (var task in tasks.OrderBy(t => t.Order)) {
                AppendTaskEntry(sb, task);
            }
        }

        return sb.ToString();
    }

    private static void AppendHeader(StringBuilder sb, IAgentTaskContext context) {
        sb.AppendLine(L.T(StringKey.TaskHeader, context.TaskName));
        sb.AppendLine();
        sb.AppendLine($"- **ID**: {context.TaskId}");
        sb.AppendLine(L.T(StringKey.LabelPriority, context.Priority));
        sb.AppendLine(L.T(StringKey.LabelCreatedAt, context.CreatedAt.ToString("yyyy-MM-dd HH:mm:ss")));
        sb.AppendLine(L.T(StringKey.LabelWorkScope, context.WorkScope));

        if (context.ParentTaskId is { IsEmpty: false } parentTaskId) {
            sb.AppendLine(L.T(StringKey.LabelParentTask, parentTaskId.Value));
        }

        sb.AppendLine();
        sb.AppendLine(L.T(StringKey.SectionDescription));
        sb.AppendLine();
        sb.AppendLine(context.Description);
        sb.AppendLine();
    }

    private static void AppendTaskEntry(StringBuilder sb, StructuredTaskEntry task) {
        var statusIcon = task.Status switch {
            TaskExecutionStatusEnumConstants.Completed => "[x]",
            TaskExecutionStatusEnumConstants.Running => "[>]",
            TaskExecutionStatusEnumConstants.Failed => "[!]",
            _ => "[ ]"
        };

        sb.AppendLine(L.T(StringKey.TaskOrderDescription, statusIcon, task.Order, task.Description));
        sb.AppendLine();
        sb.AppendLine(L.T(StringKey.LabelTaskStatus, task.Status));

        if (!string.IsNullOrEmpty(task.Result)) {
            sb.AppendLine(L.T(StringKey.LabelTaskResult, task.Result));
        }

        if (task.Possibilities.Count > 0) {
            sb.AppendLine();
            sb.AppendLine(L.T(StringKey.LabelPossibilities));
            sb.AppendLine();

            for (var i = 0; i < task.Possibilities.Count; i++) {
                var p = task.Possibilities[i];
                var excludePrefix = p.Excluded ? "~~" : "";
                var excludeSuffix = p.Excluded ? "~~" : "";
                var reasonSuffix = p.Excluded && !string.IsNullOrEmpty(p.ExclusionReason)
                    ? L.T(StringKey.ExclusionReasonSuffix, p.ExclusionReason)
                    : "";

                sb.AppendLine($"  {i + 1}. {excludePrefix}{p.Description}{excludeSuffix}{reasonSuffix}");
            }
        }

        sb.AppendLine();
    }
}

/// <summary>
/// 结构化任务 Markdown 读取器 — 从 Markdown 文本解析出结构化任务条目列表
/// </summary>
public sealed class StructuredTaskMarkdownReader {
    private static readonly string[] StatusPrefixes = new[] { "- **Status**: ", "- **状态**: " };
    private static readonly string[] ResultPrefixes = new[] { "- **Result**: ", "- **结果**: " };
    private static readonly string[] ExclusionReasonPrefixes = new[] { "← Exclusion reason: ", "← 排除原因: " };

    /// <summary>
    /// 从 Markdown 文本解析结构化任务条目列表
    /// </summary>
    /// <param name="markdown">Markdown 格式文本</param>
    /// <returns>解析得到的结构化任务条目列表</returns>
    public static List<StructuredTaskEntry> ParseTasks(string markdown) {
        var tasks = new List<StructuredTaskEntry>();
        if (string.IsNullOrWhiteSpace(markdown)) return tasks;

        var lines = markdown.Split('\n');
        StructuredTaskEntry? currentTask = null;
        var currentPossibilities = new List<TaskPossibility>();

        foreach (var rawLine in lines) {
            var line = rawLine.TrimEnd();

            if (line.StartsWith("### ")) {
                FlushCurrentTask(tasks, currentTask, currentPossibilities);

                var headerSpan = line.AsSpan(4);
                currentTask = new StructuredTaskEntry {
                    Order = ExtractOrder(headerSpan),
                    Description = ExtractDescription(headerSpan)
                };
                currentPossibilities = [];
            } else if (currentTask != null && line.StartsWith("- **")) {
                currentTask = ApplyPrefixedField(currentTask, line);
            } else if (currentTask != null) {
                var possibility = ParsePossibility(line);
                if (possibility is not null) {
                    currentPossibilities.Add(possibility);
                }
            }
        }

        FlushCurrentTask(tasks, currentTask, currentPossibilities);

        return tasks;
    }

    private static void FlushCurrentTask(
        List<StructuredTaskEntry> tasks, StructuredTaskEntry? currentTask, List<TaskPossibility> currentPossibilities) {
        if (currentTask is null) return;
        tasks.Add(currentTask with {
            Possibilities = currentPossibilities.ToList()
        });
    }

    private static StructuredTaskEntry ApplyPrefixedField(StructuredTaskEntry task, string line) {
        var statusVal = TryExtractPrefixed(line, StatusPrefixes);
        if (statusVal != null) {
            return task with { Status = statusVal };
        }

        var resultVal = TryExtractPrefixed(line, ResultPrefixes);
        return resultVal is not null ? task with { Result = resultVal } : task;
    }

    private static TaskPossibility? ParsePossibility(string line) {
        var trimmed = line.AsSpan().TrimStart();
        if (trimmed.Length <= 2 || !char.IsDigit(trimmed[0]) || !line.Contains('.')) return null;

        var dotIdx = trimmed.IndexOf('.');
        if (dotIdx < 0) return null;

        var contentSpan = trimmed[(dotIdx + 1)..].TrimStart();
        var excluded = contentSpan.StartsWith("~~");
        var exclusionReason = TryExtractExclusionReason(contentSpan, excluded);

        string desc;
        if (excluded) {
            var endIdx = contentSpan[2..].IndexOf("~~".AsSpan(), StringComparison.Ordinal);
            desc = endIdx >= 0
                ? contentSpan[2..(endIdx + 2)].Trim().ToString()
                : contentSpan.Trim().ToString();
        } else {
            desc = contentSpan.Trim().ToString();
        }

        return new TaskPossibility {
            Description = desc,
            Excluded = excluded,
            ExclusionReason = exclusionReason
        };
    }

    private static string? TryExtractPrefixed(string line, string[] prefixes) {
        var lineSpan = line.AsSpan();
        foreach (var prefix in prefixes) {
            if (lineSpan.StartsWith(prefix.AsSpan(), StringComparison.Ordinal)) {
                return lineSpan[prefix.Length..].Trim().ToString();
            }
        }
        return null;
    }

    private static int ExtractOrder(ReadOnlySpan<char> header) {
        var colonIdx = header.IndexOf(':');
        if (colonIdx < 0) return 0;

        var beforeColon = header[..colonIdx];
        var spaceIdx = beforeColon.LastIndexOf(' ');
        var orderSpan = spaceIdx >= 0 ? beforeColon[(spaceIdx + 1)..] : beforeColon;

        return int.TryParse(orderSpan, out var order) ? order : 0;
    }

    private static string ExtractDescription(ReadOnlySpan<char> header) {
        var colonIdx = header.IndexOf(':');
        return colonIdx >= 0 ? header[(colonIdx + 1)..].Trim().ToString() : header.Trim().ToString();
    }

    private static string? TryExtractExclusionReason(ReadOnlySpan<char> contentSpan, bool excluded) {
        if (!excluded) return null;
        var endIdx = contentSpan[2..].IndexOf("~~".AsSpan(), StringComparison.Ordinal);
        if (endIdx < 0) return null;
        endIdx += 2;
        var afterStrike = contentSpan[(endIdx + 2)..].TrimStart();
        return TryExtractPrefixedSpan(afterStrike, ExclusionReasonPrefixes);
    }

    private static string? TryExtractPrefixedSpan(ReadOnlySpan<char> line, string[] prefixes) {
        foreach (var prefix in prefixes) {
            if (line.StartsWith(prefix.AsSpan(), StringComparison.Ordinal)) {
                return line[prefix.Length..].Trim().ToString();
            }
        }
        return null;
    }
}