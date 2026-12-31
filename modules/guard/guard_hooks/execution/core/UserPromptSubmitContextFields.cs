namespace Core.Hooks;

/// <summary>UserPromptSubmit hook 载荷的附件与运行上下文（model / context_window.context_window_size）— 对齐 Claude Code 2.1.348 / 2.1.345</summary>
public static class UserPromptSubmitContextFields {
    /// <summary>向载荷附加附件（受总开关与附件子开关控制）与 model / context_window（受总开关与运行上下文子开关控制）。</summary>
    /// <param name="payload">已含 prompt / session_id 的载荷字典。</param>
    /// <param name="attachments">随 prompt 发送的图片 / 文档。</param>
    /// <param name="engineName">当前模型名。</param>
    /// <param name="windowSpan">上下文窗口大小（token）。</param>
    public static void Append(
        Dictionary<string, JsonElement> payload,
        IReadOnlyList<HookPromptAttachment>? attachments,
        string? engineName,
        int? windowSpan) {
        if (!JccFeatureFlags.UserPromptSubmitContextEnabled) return;
        if (JccFeatureFlags.UserPromptSubmitAttachmentsEnabled && attachments is { Count: > 0 }) {
            payload["attachments"] = JsonSerializer.SerializeToElement(attachments.ToList(), Configuration.HooksJsonContext.Default.ListHookPromptAttachment);
        }
        if (!JccFeatureFlags.UserPromptSubmitRuntimeEnabled) return;
        if (!string.IsNullOrWhiteSpace(engineName)) {
            payload["model"] = JsonElementHelper.FromString(engineName);
        }
        if (windowSpan is > 0) {
            payload["context_window"] = JsonSerializer.SerializeToElement(
                new Dictionary<string, JsonElement> { ["context_window_size"] = JsonElementHelper.FromInt32(windowSpan.Value) },
                Configuration.HooksJsonContext.Default.DictionaryStringJsonElement);
        }
    }
}
