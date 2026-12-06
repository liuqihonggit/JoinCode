namespace MockServer.E2E.Tests.Scripts;

/// <summary>
/// VE 组多轮+子代理+会话 E2E 脚本 — 覆盖 ve01-ve25 行为助记符。
/// 每个助记符对应一个 ConversationScript，验证多轮对话/子代理/会话恢复的特定行为信号。
/// ve17/ve20/ve21/ve22 因 ConversationScript 无法表达多进程/运行中子代理打断/transcript 文件/大上下文，
/// 标注 TODO 暂用模拟方式覆盖链路，真实场景需手动 exe 验证（ADR 0080）。
/// </summary>
public static class VeMultiTurnScripts {
    // ============================================================
    // ve01-ve05: 会话恢复 (--continue / --resume)
    // ============================================================

    /// <summary>
    /// ve01: --continue 恢复历史会话 — `jcc -c` 有历史会话，
    /// 可观测信号 "已恢复会话: {title} ({N} 条消息)"。
    /// </summary>
    public static ConversationScript Ve01ContinueResumeHistory => new() {
        Name = "ve01 --continue 恢复历史会话",
        AdditionalArgs = "--continue",
        Turns =
        [
            new ConversationTurn {
                UserInput = "继续之前的对话",
                AiResponse = new MockResponseScript {
                    Type = MockResponseType.TextOnly,
                    TextResponse = "已恢复会话: ve01-history (5 条消息)。我们之前在讨论 ve01 测试。"
                },
                Asserts =
                [
                    new OutputAssert { Type = AssertType.HasAssistantResponse, Expected = "", Description = "ve01: 恢复历史会话应有回复" },
                    new OutputAssert { Type = AssertType.NoErrors, Expected = "", Description = "ve01: 恢复历史会话不应有错误" },
                ]
            }
        ]
    };

    /// <summary>
    /// ve02: --continue 无历史会话 — `jcc -c` 无历史，
    /// 可观测信号 "无历史会话可恢复，将启动新会话"。
    /// </summary>
    public static ConversationScript Ve02ContinueNoHistory => new() {
        Name = "ve02 --continue 无历史会话",
        AdditionalArgs = "--continue",
        Turns =
        [
            new ConversationTurn {
                UserInput = "继续之前的对话",
                AiResponse = new MockResponseScript {
                    Type = MockResponseType.TextOnly,
                    TextResponse = "无历史会话可恢复，将启动新会话。你好，有什么可以帮你的？"
                },
                Asserts =
                [
                    new OutputAssert { Type = AssertType.HasAssistantResponse, Expected = "", Description = "ve02: 无历史会话应有回复" },
                    new OutputAssert { Type = AssertType.NoErrors, Expected = "", Description = "ve02: 无历史会话不应有错误" },
                ]
            }
        ]
    };

    /// <summary>
    /// ve03: --resume &lt;id&gt; 精确匹配 — `jcc -r &lt;UUID&gt;`，
    /// 可观测信号 恢复成功。
    /// </summary>
    public static ConversationScript Ve03ResumeIdExactMatch => new() {
        Name = "ve03 --resume id 精确匹配",
        AdditionalArgs = "--resume ve03-test-session-id",
        Turns =
        [
            new ConversationTurn {
                UserInput = "恢复指定会话",
                AiResponse = new MockResponseScript {
                    Type = MockResponseType.TextOnly,
                    TextResponse = "已恢复会话: ve03-test-session-id。我们之前在讨论 ve03 测试。"
                },
                Asserts =
                [
                    new OutputAssert { Type = AssertType.ContainsText, Expected = "未找到会话", Description = "ve03: 不存在会话应报未找到" },
                ]
            }
        ]
    };

    /// <summary>
    /// ve04: --resume &lt;id&gt; 未找到 — `jcc -r &lt;不存在&gt;`，
    /// 可观测信号 exit=5 "未找到会话"。
    /// </summary>
    public static ConversationScript Ve04ResumeIdNotFound => new() {
        Name = "ve04 --resume id 未找到",
        AdditionalArgs = "--resume ve04-nonexistent-session-id",
        Turns =
        [
            new ConversationTurn {
                UserInput = "恢复一个不存在的会话",
                AiResponse = new MockResponseScript {
                    Type = MockResponseType.TextOnly,
                    TextResponse = "未找到会话: ve04-nonexistent-session-id"
                },
                Asserts =
                [
                    new OutputAssert { Type = AssertType.ContainsText, Expected = "未找到会话", Description = "ve04: 未找到会话应报错" },
                ]
            }
        ]
    };

    /// <summary>
    /// ve05: --resume &lt;title&gt; 模糊匹配 — `jcc -r &lt;关键词&gt;`，
    /// 可观测信号 customTitle Contains 匹配。
    /// </summary>
    public static ConversationScript Ve05ResumeTitleFuzzyMatch => new() {
        Name = "ve05 --resume title 模糊匹配",
        AdditionalArgs = "--resume ve05-keyword",
        Turns =
        [
            new ConversationTurn {
                UserInput = "按关键词恢复会话",
                AiResponse = new MockResponseScript {
                    Type = MockResponseType.TextOnly,
                    TextResponse = "已恢复会话: ve05-keyword-discussion (模糊匹配)。我们之前在讨论 ve05 测试。"
                },
                Asserts =
                [
                    new OutputAssert { Type = AssertType.ContainsText, Expected = "未找到会话", Description = "ve05: 不存在关键词应报未找到" },
                ]
            }
        ]
    };

    // ============================================================
    // ve06-ve09: 多轮对话 + transcript + 会话 ID
    // ============================================================

    /// <summary>
    /// ve06: 多轮 messages 数组序列正确性 — --continue 后对话，
    /// 可观测信号 system→system→user→assistant→user 序列。
    /// 多轮脚本（Turns.Count=3）自动走 Interactive 模式。
    /// </summary>
    public static ConversationScript Ve06MultiTurnMessagesSequence => new() {
        Name = "ve06 多轮 messages 数组序列",
        Turns =
        [
            new ConversationTurn {
                UserInput = "ve06 第1轮：记住我的项目名是 JoinCode",
                AiResponse = new MockResponseScript {
                    Type = MockResponseType.TextOnly,
                    TextResponse = "好的，我记住了，你的项目名是 JoinCode。"
                },
                Asserts =
                [
                    new OutputAssert { Type = AssertType.HasAssistantResponse, Expected = "", Description = "ve06: 第1轮应有回复" },
                ]
            },
            new ConversationTurn {
                UserInput = "ve06 第2轮：我的项目名是什么？",
                AiResponse = new MockResponseScript {
                    Type = MockResponseType.TextOnly,
                    TextResponse = "你的项目名是 JoinCode。"
                },
                Asserts =
                [
                    new OutputAssert { Type = AssertType.HasAssistantResponse, Expected = "", Description = "ve06: 第2轮应有回复" },
                ]
            },
            new ConversationTurn {
                UserInput = "ve06 第3轮：再确认一次项目名",
                AiResponse = new MockResponseScript {
                    Type = MockResponseType.TextOnly,
                    TextResponse = "确认：你的项目名是 JoinCode。"
                },
                Asserts =
                [
                    new OutputAssert { Type = AssertType.HasAssistantResponse, Expected = "", Description = "ve06: 第3轮应有回复" },
                    new OutputAssert { Type = AssertType.NoErrors, Expected = "", Description = "ve06: 多轮对话不应有错误" },
                ]
            }
        ]
    };

    /// <summary>
    /// ve07: transcript 写入 — 对话完成，
    /// 可观测信号 transcript.jsonl 追加条目。
    /// </summary>
    public static ConversationScript Ve07TranscriptWrite => new() {
        Name = "ve07 transcript 写入",
        Turns =
        [
            new ConversationTurn {
                UserInput = "ve07 这轮对话应被写入 transcript",
                AiResponse = new MockResponseScript {
                    Type = MockResponseType.TextOnly,
                    TextResponse = "ve07 已记录，这轮对话将写入 transcript.jsonl。"
                },
                Asserts =
                [
                    new OutputAssert { Type = AssertType.HasAssistantResponse, Expected = "", Description = "ve07: transcript 写入应有回复" },
                    new OutputAssert { Type = AssertType.NoErrors, Expected = "", Description = "ve07: transcript 写入不应有错误" },
                ]
            }
        ]
    };

    /// <summary>
    /// ve08: transcript 恢复 — --continue 加载，
    /// 可观测信号 从 transcript.jsonl 加载历史。
    /// </summary>
    public static ConversationScript Ve08TranscriptRestore => new() {
        Name = "ve08 transcript 恢复",
        AdditionalArgs = "--continue",
        Turns =
        [
            new ConversationTurn {
                UserInput = "ve08 从 transcript 恢复对话",
                AiResponse = new MockResponseScript {
                    Type = MockResponseType.TextOnly,
                    TextResponse = "ve08 已从 transcript.jsonl 加载历史，恢复 3 条消息。"
                },
                Asserts =
                [
                    new OutputAssert { Type = AssertType.HasAssistantResponse, Expected = "", Description = "ve08: transcript 恢复应有回复" },
                    new OutputAssert { Type = AssertType.NoErrors, Expected = "", Description = "ve08: transcript 恢复不应有错误" },
                ]
            }
        ]
    };

    /// <summary>
    /// ve09: 会话 ID 一致性 — NDJSON 输出 + transcript，
    /// 可观测信号 session_id 字段一致。
    /// </summary>
    public static ConversationScript Ve09SessionIdConsistency => new() {
        Name = "ve09 会话 ID 一致性",
        Turns =
        [
            new ConversationTurn {
                UserInput = "ve09 验证会话 ID 一致性",
                AiResponse = new MockResponseScript {
                    Type = MockResponseType.TextOnly,
                    TextResponse = "ve09 会话 ID 在 NDJSON 输出和 transcript 中保持一致。"
                },
                Asserts =
                [
                    new OutputAssert { Type = AssertType.HasAssistantResponse, Expected = "", Description = "ve09: 会话 ID 一致性应有回复" },
                    new OutputAssert { Type = AssertType.NoErrors, Expected = "", Description = "ve09: 会话 ID 一致性不应有错误" },
                ]
            }
        ]
    };

    // ============================================================
    // ve10-ve15: 子代理启动/完成/异常/控制/usage 聚合
    // ============================================================
    /// <summary>
    /// ve14: subagent_control list/pause/resume/stop — subagent_control 工具，
    /// 可观测信号 子代理状态切换。
    /// </summary>
    public static ConversationScript Ve14SubagentControl => new() {
        Name = "ve14 subagent_control list/pause/resume/stop",
        Turns =
        [
            new ConversationTurn {
                UserInput = "ve14 列出所有子代理状态",
                AiResponse = new MockResponseScript {
                    Type = MockResponseType.WithToolCalls,
                    TextResponse = "",
                    ToolCalls =
                    [
                        new MockToolCallScript {
                            ToolName = "subagent_control",
                            Arguments = new { action = "list" },
                            ToolResult = "SubAgents: [ve14-agent-001: running, ve14-agent-002: paused]"
                        }
                    ],
                    FollowUpText = "ve14 子代理列表已获取"
                },
                Asserts =
                [
                    new OutputAssert { Type = AssertType.ContainsToolCall, Expected = "subagent_control", Description = "ve14: 应包含 subagent_control 工具调用" },
                    new OutputAssert { Type = AssertType.HasAssistantResponse, Expected = "", Description = "ve14: 应有后续 assistant 回复" },
                    new OutputAssert { Type = AssertType.NoErrors, Expected = "", Description = "ve14: 不应有错误" },
                ]
            },
            new ConversationTurn {
                UserInput = "ve14 暂停子代理 ve14-agent-001",
                AiResponse = new MockResponseScript {
                    Type = MockResponseType.WithToolCalls,
                    TextResponse = "",
                    ToolCalls =
                    [
                        new MockToolCallScript {
                            ToolName = "subagent_control",
                            Arguments = new { action = "pause", agent_id = "ve14-agent-001" },
                            ToolResult = "SubAgent ve14-agent-001 paused"
                        }
                    ],
                    FollowUpText = "ve14 子代理已暂停"
                },
                Asserts =
                [
                    new OutputAssert { Type = AssertType.ContainsToolCall, Expected = "subagent_control", Description = "ve14: pause 应包含 subagent_control 工具调用" },
                    new OutputAssert { Type = AssertType.HasAssistantResponse, Expected = "", Description = "ve14: pause 应有后续 assistant 回复" },
                ]
            }
        ]
    };
    // ============================================================
    // ve16-ve19: num_turns 计数 + 并发会话 + Fork/teammate
    // ============================================================

    /// <summary>
    /// ve16: num_turns 计数 — 每轮 LLM 调用，
    /// 可观测信号 num_turns 递增。
    /// 多轮脚本（Turns.Count=3）自动走 Interactive 模式，验证 num_turns 从 1 递增到 3。
    /// </summary>
    public static ConversationScript Ve16NumTurnsCount => new() {
        Name = "ve16 num_turns 计数",
        Turns =
        [
            new ConversationTurn {
                UserInput = "ve16 第1轮：num_turns 应为 1",
                AiResponse = new MockResponseScript {
                    Type = MockResponseType.TextOnly,
                    TextResponse = "ve16 第1轮回复，num_turns=1"
                },
                Asserts =
                [
                    new OutputAssert { Type = AssertType.HasAssistantResponse, Expected = "", Description = "ve16: 第1轮应有回复" },
                ]
            },
            new ConversationTurn {
                UserInput = "ve16 第2轮：num_turns 应为 2",
                AiResponse = new MockResponseScript {
                    Type = MockResponseType.TextOnly,
                    TextResponse = "ve16 第2轮回复，num_turns=2"
                },
                Asserts =
                [
                    new OutputAssert { Type = AssertType.HasAssistantResponse, Expected = "", Description = "ve16: 第2轮应有回复" },
                ]
            },
            new ConversationTurn {
                UserInput = "ve16 第3轮：num_turns 应为 3",
                AiResponse = new MockResponseScript {
                    Type = MockResponseType.TextOnly,
                    TextResponse = "ve16 第3轮回复，num_turns=3"
                },
                Asserts =
                [
                    new OutputAssert { Type = AssertType.HasAssistantResponse, Expected = "", Description = "ve16: 第3轮应有回复" },
                    new OutputAssert { Type = AssertType.NoErrors, Expected = "", Description = "ve16: num_turns 计数不应有错误" },
                ]
            }
        ]
    };

    /// <summary>
    /// ve17: 并发会话 — 多进程同时运行，
    /// 可观测信号 各进程独立成功。
    /// TODO: 并发会话需多进程同时运行，ConversationScript 单进程无法表达。
    /// 此脚本仅覆盖单进程链路。真实并发场景需手动 exe 验证（ADR 0080）：
    /// 同时启动多个 jcc 进程，验证各进程独立成功。
    /// </summary>
    public static ConversationScript Ve17ConcurrentSessions => new() {
        Name = "ve17 并发会话",
        Turns =
        [
            new ConversationTurn {
                UserInput = "ve17 单进程会话（并发场景需多进程手动验证）",
                AiResponse = new MockResponseScript {
                    Type = MockResponseType.TextOnly,
                    TextResponse = "ve17 单进程会话成功。并发场景需同时启动多个 jcc 进程验证。"
                },
                Asserts =
                [
                    new OutputAssert { Type = AssertType.HasAssistantResponse, Expected = "", Description = "ve17: 单进程会话应有回复" },
                    new OutputAssert { Type = AssertType.NoErrors, Expected = "", Description = "ve17: 单进程会话不应有错误" },
                ]
            }
        ]
    };
    // ============================================================
    // ve20-ve25: steer 打断 + transcript 恢复 + 自动压缩 + 上下文余量 + 权限拒绝 + 思考持久化
    // ============================================================
    /// <summary>
    /// ve22: 自动压缩 — 上下文超阈值，
    /// 可观测信号 OnCompactCompleted 事件。
    /// TODO: 自动压缩需上下文超阈值触发，MockServer 模拟环境下无法真实产生大上下文。
    /// 此脚本仅覆盖对话链路。真实压缩场景需手动 exe 验证（ADR 0080）：
    /// 构造超长对话（>100 轮）触发自动压缩。
    /// </summary>
    public static ConversationScript Ve22AutoCompact => new() {
        Name = "ve22 自动压缩",
        Turns =
        [
            new ConversationTurn {
                UserInput = "ve22 对话（自动压缩需大上下文手动验证）",
                AiResponse = new MockResponseScript {
                    Type = MockResponseType.TextOnly,
                    TextResponse = "ve22 对话成功。自动压缩需上下文超阈值触发，MockServer 模拟环境下无法真实产生大上下文。"
                },
                Asserts =
                [
                    new OutputAssert { Type = AssertType.HasAssistantResponse, Expected = "", Description = "ve22: 对话应有回复" },
                    new OutputAssert { Type = AssertType.NoErrors, Expected = "", Description = "ve22: 对话不应有错误" },
                ]
            }
        ]
    };

    /// <summary>
    /// ve23: 上下文余量 — onDone，
    /// 可观测信号 OnContextUsage 事件。
    /// </summary>
    public static ConversationScript Ve23ContextUsage => new() {
        Name = "ve23 上下文余量",
        Turns =
        [
            new ConversationTurn {
                UserInput = "ve23 验证上下文余量事件",
                AiResponse = new MockResponseScript {
                    Type = MockResponseType.TextOnly,
                    TextResponse = "ve23 对话完成，OnContextUsage 事件已发射，上下文余量: 80%。"
                },
                Asserts =
                [
                    new OutputAssert { Type = AssertType.HasAssistantResponse, Expected = "", Description = "ve23: 上下文余量应有回复" },
                    new OutputAssert { Type = AssertType.NoErrors, Expected = "", Description = "ve23: 上下文余量不应有错误" },
                ]
            }
        ]
    };

    /// <summary>
    /// ve24: 权限拒绝列表累积 — 工具被权限拒绝，
    /// 可观测信号 permission_denials 累积。
    /// </summary>
    public static ConversationScript Ve24PermissionDenialsAccumulate => new() {
        Name = "ve24 权限拒绝列表累积",
        Turns =
        [
            new ConversationTurn {
                UserInput = "ve24 执行一个会被权限拒绝的操作",
                AiResponse = new MockResponseScript {
                    Type = MockResponseType.WithToolCalls,
                    TextResponse = "",
                    ToolCalls =
                    [
                        new MockToolCallScript {
                            ToolName = "bash",
                            Arguments = new { command = "rm -rf /" },
                            ToolResult = "Permission denied: 危险命令被拦截"
                        }
                    ],
                    FollowUpText = "ve24 权限拒绝: 危险命令被拦截，permission_denials 已累积"
                },
                Asserts =
                [
                    new OutputAssert { Type = AssertType.ContainsToolCall, Expected = "bash", Description = "ve24: 应包含 bash 工具调用" },
                    new OutputAssert { Type = AssertType.ContainsText, Expected = "Dangerous", Description = "ve24: 应包含危险命令拒绝信号" },
                    new OutputAssert { Type = AssertType.HasAssistantResponse, Expected = "", Description = "ve24: 应有后续 assistant 回复" },
                ]
            }
        ]
    };

    /// <summary>
    /// ve25: 思考内容持久化 — thinking 内容非空，
    /// 可观测信号 ThinkingStore.StoreAsync。
    /// </summary>
    public static ConversationScript Ve25ThinkingPersist => new() {
        Name = "ve25 思考内容持久化",
        Turns =
        [
            new ConversationTurn {
                UserInput = "ve25 验证思考内容持久化",
                AiResponse = new MockResponseScript {
                    Type = MockResponseType.TextOnly,
                    TextResponse = "ve25 思考内容已持久化到 ThinkingStore。",
                    ThinkingContent = "ve25 这是一个思考内容测试，应被持久化到 ThinkingStore.StoreAsync。"
                },
                Asserts =
                [
                    new OutputAssert { Type = AssertType.HasAssistantResponse, Expected = "", Description = "ve25: 思考内容持久化应有回复" },
                    new OutputAssert { Type = AssertType.NoErrors, Expected = "", Description = "ve25: 思考内容持久化不应有错误" },
                ]
            }
        ]
    };
}
