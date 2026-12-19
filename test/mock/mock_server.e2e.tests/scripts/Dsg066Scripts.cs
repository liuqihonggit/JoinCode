namespace MockServer.E2E.Tests.Scripts;

/// <summary>
/// DSG066 工具调用协议 v1 真机脚本 — 合法控制键被剥离后工具正常执行，非法控制键直接返回协议错误而不执行工具。
/// </summary>
public static class Dsg066Scripts {
    public static ConversationScript ControlKeys_StripValidAndRejectInvalid => new() {
        Name = "DSG066 协议控制键剥离与非法拒绝",
        WorkingDirectory = ResolveRepoRoot(),
        Turns =
        [
            new ConversationTurn {
                UserInput = "读取 docs/README.md，并用非法控制键再试一次",
                AiResponse = new MockResponseScript {
                    Type = MockResponseType.WithToolCalls,
                    TextResponse = string.Empty,
                    ToolCalls =
                    [
                        new() {
                            ToolName = "read",
                            Arguments = new { path = "docs/README.md", _retry = "none", _retry_max_attempts = 2 },
                        },
                    ],
                },
                Asserts =
                [
                    new() { Type = AssertType.ContainsToolCall, Expected = "read", Description = "应发起 read 调用" },
                    new() { Type = AssertType.ToolCallSucceeded, Expected = "read", Description = "合法控制键应被剥离，read 正常执行成功" },
                    new() { Type = AssertType.ToolCallFailed, Expected = "read", Description = "非法控制键应返回协议错误" },
                    new() { Type = AssertType.ContainsText, Expected = "取值非法", Description = "协议错误文案应指出 _retry 取值非法" },
                ],
            },
        ],
        MockServerExtraTurns =
        [
            new ConversationTurn {
                UserInput = string.Empty,
                AiResponse = new MockResponseScript {
                    Type = MockResponseType.WithToolCalls,
                    TextResponse = string.Empty,
                    ToolCalls =
                    [
                        new() { ToolName = "read", Arguments = new { path = "docs/README.md", _retry = "bogus" } },
                    ],
                },
            },
            new ConversationTurn {
                UserInput = string.Empty,
                AiResponse = new MockResponseScript {
                    Type = MockResponseType.TextOnly,
                    TextResponse = "已完成协议控制键验证。",
                },
            },
        ],
    };

    private static string ResolveRepoRoot() {
        var fs = TestConfiguration.FileSystem;
        var dir = AppContext.BaseDirectory;
        while (!string.IsNullOrEmpty(dir)) {
            if (fs.FileExists(fs.CombinePath(dir, "JoinCode.slnx"))) return dir;
            var parent = fs.GetParentPath(dir);
            if (string.IsNullOrEmpty(parent) || parent == dir) break;
            dir = parent;
        }
        return fs.GetCurrentDirectory();
    }
}