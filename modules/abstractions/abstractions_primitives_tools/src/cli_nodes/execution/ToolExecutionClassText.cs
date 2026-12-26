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

    /// <summary>模型可见描述的统一定语 —— 摘要讲“做什么”，后缀讲“会不会等、失败会不会自动重试”。</summary>
    /// <param name="resolution">执行语义解析结果。</param>
    /// <returns>形如 <c>\n执行位：bounded 2m｜…\n重试：…</c>。</returns>
    public static string DescriptionSuffix(ToolExecutionResolution resolution) =>
        "\n执行位：" + ModelLabelForCurrentMode(resolution) + "\n重试：" + RetryLabel(resolution)
        + (resolution.Retry == ToolRetryPolicy.Transient ? "\n可控：" + RetryControlHint : string.Empty)
        + ExecutionModeHint();

    /// <summary>按当前执行模式渲染执行位说明：全前台时业务工具不再声称「超时转后台并返回 task_id」（ADR 0253）。</summary>
    /// <param name="resolution">执行语义解析结果。</param>
    /// <returns>执行位短句。</returns>
    private static string ModelLabelForCurrentMode(ToolExecutionResolution resolution) =>
        JccExecutionMode.ForegroundTools && resolution.Execution is not ToolExecutionClass.Control
            ? $"本轮全前台｜同步等待并直接返回结果（登记位 {Token(resolution.Execution)} 仅作预期耗时参考，不返回 task_id）"
            : ModelLabel(resolution);

    /// <summary>
    /// 协议控制键速查（DSG066 工具调用协议 v1）— L1/L2/L3 共用同一措辞，避免各工具自说自话。
    /// </summary>
    public static string RetryControlHint =>
        "可加控制参数 _retry=\"none\" 关闭本次自动重试，"
        + $"或 _retry_max_attempts=1~{Math.Max(1, FeatureFlagCatalog.GetInt("ToolTaskRetry.MaxOverrideAttempts"))} 调整本次尝试上限"
        + "（控制键由协议层剥离，不会传给工具）";

    /// <summary>
    /// 托管重试说明（DSG066 L1）— 与 <c>tool_execution.yaml</c> 的 <c>retry</c> 字段同源：不让模型猜"会不会自动重试"。
    /// </summary>
    /// <param name="resolution">执行语义解析结果。</param>
    /// <returns>声明 transient 时形如「瞬态失败自动重试（最多 3 次，任务保持运行，无需重发）」；否则「不自动重试」。</returns>
    public static string RetryLabel(ToolExecutionResolution resolution) {
        ArgumentNullException.ThrowIfNull(resolution);
        return resolution.Retry == ToolRetryPolicy.Transient
            ? $"瞬态失败自动重试（最多 {RetryMaxAttempts} 次，任务保持运行，无需重发）"
            : "不自动重试";
    }

    /// <summary>紧凑重试记号 — 只给声明 transient 的工具打 <c>〔重试〕</c>，其余不占版面。</summary>
    /// <param name="resolution">执行语义解析结果。</param>
    /// <returns>形如 <c>〔重试〕</c> 或空串。</returns>
    public static string RetryInlineTag(ToolExecutionResolution resolution) {
        ArgumentNullException.ThrowIfNull(resolution);
        return resolution.Retry == ToolRetryPolicy.Transient ? "〔重试〕" : string.Empty;
    }

    /// <summary>重试次数上限 — 与 <c>ToolTaskRetry.</c> 参数同源（N 动态渲染，避免文案与参数漂移）。</summary>
    private static int RetryMaxAttempts => Math.Max(1, FeatureFlagCatalog.GetInt("ToolTaskRetry.MaxAttempts"));

    /// <summary>执行方式提示 — 全前台优先（ADR 0253）；全前台关闭时回退全后台提示；都关闭时为空串。</summary>
    /// <returns>全前台 / 全后台时返回提示；否则为空串。</returns>
    public static string ExecutionModeHint() {
        if (JccExecutionMode.ForegroundTools)
            return "\n启动方式：前台（同步等待并直接返回结果，不返回 task_id）";
        return FeatureFlagCatalog.GetBool(JccFeatureFlag.AllBackground)
            ? "\n启动方式：后台（先启动；短窗口内完成则直接返回结果，否则返回 task_id；需要结果用 tool_task_wait，不会无限阻塞）"
            : string.Empty;
    }

    /// <summary>把执行语义后缀追加到已有描述，供基础工具和动态 MCP 工具共用。</summary>
    /// <param name="description">原描述，可空。</param>
    /// <param name="resolution">执行语义解析结果。</param>
    /// <returns>带执行位后缀的描述。</returns>
    public static string AppendToDescription(string? description, ToolExecutionResolution resolution) =>
        (description ?? string.Empty) + DescriptionSuffix(resolution);

    /// <summary>把已渲染的执行位标签追加到已有描述，供宿主/GUI/ToolInfo 消费。</summary>
    /// <param name="description">原描述，可空。</param>
    /// <param name="executionLabel">完整执行位标签；空值时原样返回。</param>
    /// <param name="retryLabel">托管重试标签（可选；空值时不写重试行）。</param>
    /// <returns>带执行位后缀的描述。</returns>
    public static string AppendLabelToDescription(string? description, string? executionLabel, string? retryLabel = null) {
        if (string.IsNullOrWhiteSpace(executionLabel))
            return description ?? string.Empty;
        var retryLine = string.IsNullOrWhiteSpace(retryLabel) ? string.Empty : "\n重试：" + retryLabel;
        return (description ?? string.Empty) + "\n执行位：" + executionLabel + retryLine + ExecutionModeHint();
    }
}
