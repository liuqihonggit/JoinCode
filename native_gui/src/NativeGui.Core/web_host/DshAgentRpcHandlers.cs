namespace JoinCode.Gui.WebHost;

/// <summary>
/// skills / subagents / agentPresets 相关的一元 RPC 处理器。
/// <para>从 <see cref="DshRpcDispatcher"/> 拆出的独立职责，Dispatcher 只保留路由表与构造。</para>
/// </summary>
internal sealed class DshAgentRpcHandlers {
    private readonly DshHostServices _services;

    /// <summary>构造代理处理器。</summary>
    public DshAgentRpcHandlers(DshHostServices services) {
        _services = services;
    }

    /// <summary>skills/list：技能清单（依赖引擎技能服务）</summary>
    public async Task<DshRpcResult> SkillsList(JsonElement args, CancellationToken cancellationToken) {
        var request = args.Deserialize(DshJsonContext.Default.DshRequestEnvelopeDshSkillListArgs)?.Request;
        if (request is null || string.IsNullOrWhiteSpace(request.SessionId)) {
            return DshRpcResults.Fail("gateway/bad-request",
                $"skills/list 需要 request.sessionId（当前打开的会话 ID）；收到 args={Describe(args)}。示例：{{request:{{sessionId:\"<会话ID>\"}}}}");
        }
        if (_services.Engine is not { } engine) {
            return DshRpcResults.Fail("session/not-ready", "技能列表依赖引擎技能服务；引擎仍在组装中，稍后重试（进度见 dumps/startup_timing.log）。");
        }
        var skills = await engine.GetAvailableSkillsAsync(cancellationToken);
        return Ok(new DshSkillList {
            Skills = [.. skills.Select(skill => new DshSkillItem {
                Name = skill.Name,
                Description = skill.Description,
                ModelInvocable = skill.ModelInvocable,
                Path = skill.Path,
            })],
        });
    }

    /// <summary>
    /// subagents/prompt：向运行中的子代理投递一条用户消息（TASK066 C6）。
    /// 引擎侧对应 ForwardInputToSubAgentAsync（teammate 队列投递）；messageId 回显 requestId，
    /// 让前端把乐观条目与后续事件对齐。image 内容块与引擎纯文本通道不符，显式拒绝并给出替代做法。
    /// </summary>
    public async Task<DshRpcResult> SubagentPrompt(JsonElement args, CancellationToken cancellationToken) {
        var request = args.Deserialize(DshJsonContext.Default.DshRequestEnvelopeDshSubagentPromptRequest)?.Request;
        if (request is null || string.IsNullOrWhiteSpace(request.RequestId)) {
            return DshRpcResults.Fail("gateway/bad-request",
                $"subagents/prompt 需要 request.requestId（客户端消息 ID，宿主原样回显为 messageId）；收到 args={Describe(args)}");
        }
        if (string.IsNullOrWhiteSpace(request.ChildSessionId)) {
            return DshRpcResults.Fail("gateway/bad-request",
                $"subagents/prompt 需要 request.childSessionId（目标子代理会话 ID，可从 session/projections 的子代理列表获取）；收到 args={Describe(args)}");
        }
        if (request.Mode.Length > 0 && !string.Equals(request.Mode, "continuable", StringComparison.Ordinal)) {
            return DshRpcResults.Fail("gateway/bad-request",
                $"subagents/prompt 只支持 mode=continuable（可续对话子代理）；收到 mode={request.Mode}。one-shot 子代理无法接收轮外输入。");
        }
        if (request.Delivery.Length > 0
            && !string.Equals(request.Delivery, "queue", StringComparison.Ordinal)
            && !string.Equals(request.Delivery, "steer", StringComparison.Ordinal)) {
            return DshRpcResults.Fail("gateway/bad-request",
                $"subagents/prompt 的 delivery 只能是 queue 或 steer；收到 delivery={request.Delivery}");
        }
        if (request.Content.Any(part => string.Equals(part.Type, "image", StringComparison.OrdinalIgnoreCase))) {
            return DshRpcResults.Fail("session/rejected",
                "subagents/prompt 暂不支持 image 内容块：引擎子代理投递通道（ForwardUserInputToAgentAsync）只接受纯文本。"
                + "请先把图片保存到会话工作区，再用 text 块给出文件路径让子代理自行读取。");
        }
        var text = string.Join("\n", request.Content
            .Where(part => string.Equals(part.Type, "text", StringComparison.OrdinalIgnoreCase))
            .Select(part => part.Text)
            .Where(part => !string.IsNullOrWhiteSpace(part)));
        if (text.Length == 0) {
            return DshRpcResults.Fail("gateway/bad-request",
                "subagents/prompt 的 content 至少要有一个非空 text 块；收到空内容，子代理不会收到任何输入。");
        }
        if (_services.Engine is not { } engine) {
            return DshRpcResults.Fail("session/not-ready", "子代理投递依赖引擎；引擎仍在组装中，稍后重试（进度见 dumps/startup_timing.log）。");
        }
        var forwarded = await engine.ForwardInputToSubAgentAsync(request.ChildSessionId, text, cancellationToken);
        return forwarded
            ? Ok(new DshSubagentPromptReceipt { MessageId = request.RequestId })
            : DshRpcResults.Fail("subagent/not-found",
                $"子代理 {request.ChildSessionId} 不在运行中或已结束，消息未投递。请先在界面上刷新子代理列表，选择仍在运行的子代理（continuable）再发送。");
    }

    /// <summary>
    /// subagents/interruptByParent：父会话中断子代理当前工作（非终止）。引擎侧对应
    /// InterruptSubAgentAsync（teammate 进 idle，可再投递 prompt 恢复）。
    /// </summary>
    public async Task<DshRpcResult> SubagentInterruptByParent(JsonElement args, CancellationToken cancellationToken) {
        var request = args.Deserialize(DshJsonContext.Default.DshSubagentInterruptArgs);
        if (request is null || string.IsNullOrWhiteSpace(request.ChildSessionId)) {
            return DshRpcResults.Fail("gateway/bad-request",
                $"subagents/interruptByParent 需要 childSessionId（目标子代理会话 ID）；收到 args={Describe(args)}");
        }
        if (_services.Engine is not { } engine) {
            return DshRpcResults.Fail("session/not-ready", "子代理中断依赖引擎；引擎仍在组装中，稍后重试（进度见 dumps/startup_timing.log）。");
        }
        var accepted = await engine.InterruptSubAgentAsync(request.ChildSessionId, cancellationToken);
        return accepted
            ? Ok(new DshSubagentInterruptReceipt())
            : DshRpcResults.Fail("subagent/not-found",
                $"子代理 {request.ChildSessionId} 不在运行中或已结束，未发生中断。请刷新子代理列表后重试。");
    }

    /// <summary>agentPresets/list：宿主内置标准代理（默认项来自 agent-preset-registry 设置）</summary>
    public async Task<DshRpcResult> AgentPresetsList(JsonElement args, CancellationToken cancellationToken) {
        await _services.Settings.InitializeAsync(cancellationToken);
        var selected = _services.Settings.ReadString("agent-preset-registry", "selectedDefault");
        var isDefault = string.IsNullOrEmpty(selected)
            || string.Equals(selected, DshSessionStore.DefaultAgentPreset, StringComparison.Ordinal);
        return Ok(new DshAgentPresetList {
            Presets = [
                new DshAgentPreset {
                    Id = DshSessionStore.DefaultAgentPreset,
                    IsDefault = isDefault,
                    Name = "标准代理",
                    Description = "宿主内置标准代理，与引擎 TUI 默认行为一致（无额外系统提示词注入）",
                },
            ],
        });
    }

    /// <summary>agentPresets/read：读取预设正文（参数是裸 JSON 字符串 agentPreset）</summary>
    public static DshRpcResult AgentPresetsRead(JsonElement args) {
        var presetId = args.ValueKind == JsonValueKind.String ? args.GetString() : null;
        if (string.IsNullOrWhiteSpace(presetId)) {
            return DshRpcResults.Fail("gateway/bad-request",
                $"agentPresets/read 的参数是预设 ID 字符串（例如 \"standard\"）；收到 args={Describe(args)}。");
        }
        if (!string.Equals(presetId, DshSessionStore.DefaultAgentPreset, StringComparison.Ordinal)) {
            return DshRpcResults.Fail("agentPreset/not-found",
                $"agentPresets/read 找不到预设 \"{presetId}\"；当前只公布 \"{DshSessionStore.DefaultAgentPreset}\"，请先调 agentPresets/list 取 ID。");
        }
        return Ok(new DshAgentPresetReadResult {
            AgentPreset = presetId,
            Content = "Standard preset: no additional instructions are injected. Tool policy, permission mode, and model selection follow the session settings.",
            Name = "标准代理",
            Description = "宿主内置标准代理，与引擎 TUI 默认行为一致",
        });
    }

    /// <summary>agentPresets/select：切换代理预设（当前仅 standard；返回实际生效值）</summary>
    public static DshRpcResult AgentPresetsSelect(JsonElement args) {
        var request = args.Deserialize(DshJsonContext.Default.DshAgentPresetSelectArgs);
        if (request is null || string.IsNullOrWhiteSpace(request.AgentId) || string.IsNullOrWhiteSpace(request.AgentPreset)) {
            return DshRpcResults.Fail("gateway/bad-request",
                $"agentPresets/select 需要 {{agentId, agentPreset}}；收到 args={Describe(args)}。");
        }
        if (!string.Equals(request.AgentPreset, DshSessionStore.DefaultAgentPreset, StringComparison.Ordinal)) {
            return DshRpcResults.Fail("agentPreset/not-found",
                $"agentPresets/select 找不到预设 \"{request.AgentPreset}\"；当前只公布 \"{DshSessionStore.DefaultAgentPreset}\"，请先调 agentPresets/list 取 ID。");
        }
        return DshRpcResults.Ok(JsonSerializer.SerializeToElement(request.AgentPreset, DshJsonContext.Default.String));
    }

    private static DshRpcResult Ok(DshSkillList value) =>
        DshRpcResults.Ok(JsonSerializer.SerializeToElement(value, DshJsonContext.Default.DshSkillList));

    private static DshRpcResult Ok(DshSubagentPromptReceipt value) =>
        DshRpcResults.Ok(JsonSerializer.SerializeToElement(value, DshJsonContext.Default.DshSubagentPromptReceipt));

    private static DshRpcResult Ok(DshSubagentInterruptReceipt value) =>
        DshRpcResults.Ok(JsonSerializer.SerializeToElement(value, DshJsonContext.Default.DshSubagentInterruptReceipt));

    private static DshRpcResult Ok(DshAgentPresetList value) =>
        DshRpcResults.Ok(JsonSerializer.SerializeToElement(value, DshJsonContext.Default.DshAgentPresetList));

    private static DshRpcResult Ok(DshAgentPresetReadResult value) =>
        DshRpcResults.Ok(JsonSerializer.SerializeToElement(value, DshJsonContext.Default.DshAgentPresetReadResult));

    /// <summary>把收到的 args 原样摘出（截断），供拒绝提示里指认到底传了什么</summary>
    private static string Describe(JsonElement args) {
        if (args.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null) {
            return "(空)";
        }
        var raw = args.GetRawText();
        return raw.Length <= 200 ? raw : raw[..200] + "…";
    }
}