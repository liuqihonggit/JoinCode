namespace JoinCode.Abstractions.Tools;

/// <summary>
/// 执行位的唯一文本渲染 —— 提示词、基础工具描述、宿主展示共用同一份措辞（ADR 0220）。
/// <para>存在理由：模型看到的"会不会卡住"与宿主展示的"这是后台工具"必须是同一句话；
/// 各处自己拼字符串，迟早出现"提示词说 sync、面板说后台"的自相矛盾。</para>
/// </summary>
public static class ToolExecutionClassText {
    /// <summary>注册表里使用的档位记号（control / sync / bounded / backend）。</summary>
    /// <param name="execution">执行位。</param>
    /// <returns>小写记号。</returns>
    public static string Token(ToolExecutionClass execution) => execution switch {
        ToolExecutionClass.Control => "control",
        ToolExecutionClass.Sync => "sync",
        ToolExecutionClass.Bounded => "bounded",
        _ => "backend"
    };

    /// <summary>
    /// 面向模型的一句话说明 —— 直接回答"这次调用会不会让我卡住"。
    /// </summary>
    /// <param name="resolution">解析结果（含预算）。</param>
    /// <returns>形如 <c>sync｜前台等待，结果立即可用</c> 的短句。</returns>
    public static string ModelLabel(ToolExecutionResolution resolution) {
        ArgumentNullException.ThrowIfNull(resolution);
        return resolution.Execution switch {
            ToolExecutionClass.Control => "control｜毫秒级控制面，可连续调用",
            ToolExecutionClass.Sync => "sync｜前台等待，结果立即可用",
            ToolExecutionClass.Bounded => $"bounded {Seconds(resolution.SyncBudget)}｜前台最多等这么久，超时转后台并返回 task_id",
            _ => "backend｜立即返回 task_id，结果稍后自动送回"
        };
    }

    /// <summary>渲染预算秒数（整分钟用 m 表达，减少提示词体积）。</summary>
    /// <param name="budget">预算。</param>
    /// <returns>形如 <c>60s</c> / <c>2m</c> / <c>1m30s</c>。</returns>
    public static string Seconds(TimeSpan budget) {
        var total = (int)Math.Round(budget.TotalSeconds, MidpointRounding.AwayFromZero);
        if (total <= 0) {
            return "0s";
        }
        if (total % 60 == 0) {
            return $"{total / 60}m";
        }
        return total < 60 ? $"{total}s" : $"{total / 60}m{total % 60}s";
    }

    /// <summary>提示词/帮助里的紧凑标签 —— 只讲档位，bounded 额外带预算，避免每行重复长文案。</summary>
    /// <param name="resolution">执行语义解析结果。</param>
    /// <returns>形如 <c>〔bounded 2m〕</c> / <c>〔sync〕</c>。</returns>
    public static string InlineTag(ToolExecutionResolution resolution) {
        ArgumentNullException.ThrowIfNull(resolution);
        var value = resolution.Execution is ToolExecutionClass.Bounded
            ? $"bounded {Seconds(resolution.SyncBudget)}"
            : Token(resolution.Execution);
        return $"〔{value}〕";
    }

    /// <summary>模型可见描述的统一定语 —— 摘要讲“做什么”，后缀讲“会不会等”。</summary>
    /// <param name="resolution">执行语义解析结果。</param>
    /// <returns>形如 <c>\n执行位：bounded 2m｜…</c>。</returns>
    public static string DescriptionSuffix(ToolExecutionResolution resolution) =>
        "\n执行位：" + ModelLabel(resolution) + AllBackgroundHint();

    /// <summary>全后台模式的启动方式提示 —— 静态执行位只作为等待建议，不改变后台启动事实。</summary>
    /// <returns>全后台时返回提示；关闭时为空串。</returns>
    public static string AllBackgroundHint() =>
        FeatureFlagCatalog.GetBool("AllBackground")
            ? "\n启动方式：后台（先启动；短窗口内完成则直接返回结果，否则返回 task_id；需要结果用 tool_task_wait，不会无限阻塞）"
            : string.Empty;

    /// <summary>把执行语义后缀追加到已有描述，供基础工具和动态 MCP 工具共用。</summary>
    /// <param name="description">原描述，可空。</param>
    /// <param name="resolution">执行语义解析结果。</param>
    /// <returns>带执行位后缀的描述。</returns>
    public static string AppendToDescription(string? description, ToolExecutionResolution resolution) =>
        (description ?? string.Empty) + DescriptionSuffix(resolution);

    /// <summary>把已渲染的执行位标签追加到已有描述，供宿主/GUI/ToolInfo 消费。</summary>
    /// <param name="description">原描述，可空。</param>
    /// <param name="executionLabel">完整执行位标签；空值时原样返回。</param>
    /// <returns>带执行位后缀的描述。</returns>
    public static string AppendLabelToDescription(string? description, string? executionLabel) =>
        string.IsNullOrWhiteSpace(executionLabel)
            ? description ?? string.Empty
            : (description ?? string.Empty) + "\n执行位：" + executionLabel + AllBackgroundHint();
}
