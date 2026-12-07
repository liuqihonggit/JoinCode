namespace MockServer.E2E.Tests.Core;

public enum ConversationMode {
    Interactive,
    NonInteractive
}

public enum MockResponseType {
    TextOnly,
    WithToolCalls,
    ToolCallOnly
}

public enum AssertType {
    ContainsText,
    NotContainsText,
    ContainsToolCall,
    ToolCallSucceeded,
    ToolCallFailed,
    HasAssistantResponse,
    NoErrors,
    Custom
}

public sealed class ConversationScript {
    public required string Name { get; init; }
    public required IReadOnlyList<ConversationTurn> Turns { get; init; }

    /// <summary>
    /// 对话模式 — 根据 Turns 数量自动推断，不可手动设置。
    /// 单轮(Turns.Count==1) → NonInteractive：用 -p 参数直接传命令，避免 stdin 管道竞争条件。
    /// 多轮(Turns.Count>1) → Interactive：用 --force-interactive 进入 REPL 循环，逐轮通过 stdin 发送。
    /// 此属性为计算属性，从架构层面消除模式误用导致的卡死/数据丢失问题。
    /// </summary>
    public ConversationMode Mode => Turns.Count == 1
        ? ConversationMode.NonInteractive
        : ConversationMode.Interactive;

    public string? AdditionalArgs { get; init; }
    public Dictionary<string, string> ExtraEnvVars { get; init; } = [];
    public bool DumpMessages { get; init; }

    /// <summary>
    /// 额外 MockServer 脚本轮次 — 用于子进程（如 subagent）的 LLM 调用
    /// </summary>
    public IReadOnlyList<ConversationTurn> MockServerExtraTurns { get; init; } = [];

    /// <summary>
    /// 简单额外文本响应 — 便捷方式添加子进程用轮次
    /// 每个字符串作为一个纯文本 MockServer 轮次
    /// </summary>
    public IReadOnlyList<string> MockServerExtraTextResponses { get; init; } = [];

    /// <summary>
    /// 是否需要启动 Mcp.MockServer（用于测试 jcc 连接外部 MCP 服务器并调用工具的正向链路）
    /// 启动后可通过 mcp_connect 连接 http://localhost:{McpMockServerPort}/mcp
    /// </summary>
    public bool RequiresMcpMockServer { get; init; }

    /// <summary>
    /// Mcp.MockServer 使用的端口（0 = 自动分配可用端口）
    /// 仅在 RequiresMcpMockServer=true 时有效
    /// </summary>
    public int McpMockServerPort { get; init; }

    /// <summary>
    /// jcc.exe 进程的工作目录 — null 时默认使用 exe 文件所在目录
    /// 用于 AST/CodeIndex E2E 测试: 设置为有 .cs 文件的目录(如仓库根目录)使 AST 能扫描到真实代码
    /// </summary>
    public string? WorkingDirectory { get; init; }

    /// <summary>
    /// 子代理输出 token 预算（写入 settings.json 的 <c>current.subAgent.fallbackOutputTokenBudget</c>）。
    /// <para>null = 用产品默认 5 万；设成个位数可让任意子代理输出都超限，从而在真实 exe 里验证
    /// L0 包装 + L3 落盘 + 归档保留期清理（AGT007）。</para>
    /// <para>非 null 时会同时关掉 L2 自摘要（<c>summary.auto=false</c>），否则摘要成功会短路 L3。</para>
    /// </summary>
    public int? SubAgentOutputTokenBudget { get; init; }
}

public sealed class ConversationTurn {
    public required string UserInput { get; init; }
    public required MockResponseScript AiResponse { get; init; }
    public IReadOnlyList<OutputAssert> Asserts { get; init; } = [];
    public TimeSpan ResponseTimeout { get; init; } = TimeSpan.FromSeconds(60);
}

public sealed class MockResponseScript {
    public MockResponseType Type { get; init; } = MockResponseType.TextOnly;
    public required string TextResponse { get; init; }
    public IReadOnlyList<MockToolCallScript> ToolCalls { get; init; } = [];
    public string? ThinkingContent { get; init; }
    public bool IsStreaming { get; init; } = true;
    public string? FollowUpText { get; init; }

    /// <summary>
    /// HTTP 状态码覆盖 — 非空时 MockServer 返回指定错误码（如 429/500/503），用于测试错误恢复
    /// </summary>
    public int? HttpStatusCode { get; init; }
}

public sealed class MockToolCallScript {
    public required string ToolName { get; init; }
    /// <summary>工具参数 — 优先用匿名对象（类型安全），向后兼容手写 JSON 字符串</summary>
    public required object Arguments { get; init; }

    /// <summary>将 Arguments 序列化为 JSON 字符串。string 直接用，其他类型用 JsonSerializer。</summary>
    public string ArgumentsToJson() => Arguments switch {
        null => "{}",
        string s => s,
        _ => System.Text.Json.JsonSerializer.Serialize(Arguments)
    };
}

public sealed class OutputAssert {
    public required AssertType Type { get; init; }
    public required string Expected { get; init; }
    public string? Description { get; init; }
    public Func<string, bool>? CustomPredicate { get; init; }
}