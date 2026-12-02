namespace MockServer.E2E.Tests.Scripts;

/// <summary>
/// 托管工具任务可见性脚本（ADR 0173 P5d）— backend 工具被托管后，
/// 同一次用户输入里的下一次 <c>shell_background_list</c> 必须能看见它和按组计数。
/// <para>为什么必须真机：`Managed tool tasks` 小节的数据来自 <c>IToolTaskHost</c>，
/// 只有真正经历过一次 `backend` 分流才有内容 —— 单元测试证明格式，只有这条能证明"接线通了"。</para>
/// </summary>
public static class ToolTaskScripts {
    /// <summary>脚本耗尽后的兜底文本 — 唤醒可能额外触发一次请求，给它一个无害回答</summary>
    private const string ScriptExhaustedText = "（脚本已耗尽）";

    /// <summary>
    /// 先让一个 backend 工具被托管（<c>graph_load</c> 指向不存在的文件，无害且必然返回错误），
    /// 再调 <c>shell_background_list</c> 检查托管任务与按组计数都出现了。
    /// </summary>
    public static ConversationScript ManagedTaskVisibleInUnifiedList => new() {
        Name = "P5d 托管任务进统一 list 视图",
        Turns =
        [
            new ConversationTurn {
                UserInput = "把这个不存在的图文件加载一下，然后看看后台在跑什么",
                AiResponse = new MockResponseScript {
                    Type = MockResponseType.WithToolCalls,
                    TextResponse = "",
                    ToolCalls =
                    [
                        new() { ToolName = "graph_load", Arguments = new { path = "p5d_no_such_graph.json" } },
                    ],
                },
                Asserts =
                [
                    new() { Type = AssertType.ContainsToolCall, Expected = "graph_load", Description = "第一步应调用 backend 工具" },
                    new() { Type = AssertType.ContainsToolCall, Expected = "shell_background_list", Description = "第二步应在同一轮里列举后台任务" },
                    new() {
                        Type = AssertType.Custom,
                        Expected = "Managed tool tasks 小节",
                        CustomPredicate = raw => Regex.IsMatch(raw, @"Managed tool tasks \(\d+\)"),
                        Description = "list 视图必须列出托管任务小节",
                    },
                    new() {
                        Type = AssertType.Custom,
                        Expected = "托管任务行（句柄 + 状态词）",
                        // 句柄在 Pending 结果里也会出现，所以必须要求它落在 Managed tool tasks 小节之内，
                        // 且后面紧跟面板同一套状态词 —— 否则"任务被托管了"和"列表里看得见"会被混为一谈
                        CustomPredicate = raw => Regex.IsMatch(raw,
                            @"Managed tool tasks \(\d+\)[\s\S]{0,600}\[tooltask-[0-9a-f]{12}\]\s+\S+\s+(running|completed|failed|killed)"),
                        Description = "托管任务必须出现在 list 小节的独立行里，并带句柄与状态词",
                    },
                    new() {
                        Type = AssertType.Custom,
                        Expected = "托管计入全局计数",
                        // 正样本：backend 直返必须记进全局 tool_offloaded —— 与下面的负样本合起来才说明
                        // "记了该记的、没记不该记的"，单看任何一个都能被常量输出蒙过去
                        CustomPredicate = raw => Regex.IsMatch(raw, @"Background events:[^\r\n]*tool_offloaded=[1-9]\d*"),
                        Description = "backend 直返必须记一次全局托管",
                    },
                    new() {
                        Type = AssertType.Custom,
                        Expected = "按组超预算率不含 backend",
                        // graph_load 是 backend（起即后台、不等预算）：它不该让 search 组出现在超预算率里。
                        // 一旦出现（旧口径是 search=1/1），就会把"从不等预算"误读成"预算偏紧"。
                        CustomPredicate = raw => Regex.IsMatch(raw, @"Tool groups \(over-budget/bounded, avg-wait\): none"),
                        Description = "分母只数 bounded 调用，backend 不该凭空造出组行",
                    },
                ],
            },
        ],
        // 一次用户输入会产生多次 LLM 请求：第 2 次要列举后台任务，第 3 次收尾
        MockServerExtraTurns =
        [
            new ConversationTurn {
                UserInput = string.Empty,
                AiResponse = new MockResponseScript {
                    Type = MockResponseType.WithToolCalls,
                    TextResponse = "",
                    ToolCalls = [new() { ToolName = "shell_background_list", Arguments = new { } }],
                },
            },
            new ConversationTurn {
                UserInput = string.Empty,
                AiResponse = new MockResponseScript {
                    Type = MockResponseType.TextOnly,
                    TextResponse = ScriptExhaustedText,
                },
            },
        ],
    };
}
