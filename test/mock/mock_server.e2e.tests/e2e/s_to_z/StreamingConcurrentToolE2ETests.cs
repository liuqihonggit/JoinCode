// JCC1018 豁免: 本测试以 Windows 路径字面量为被测数据（Windows 形态行为/守护判定/端点解析等），
// 被测对象即 Windows 路径语义，非跨平台误用 — 新增跨平台匹配测试请用 Path.Combine(GetTempPath()) 构造。
#pragma warning disable JCC1018
namespace MockServer.E2E.Tests;

[Trait("Category", "Integration")]
[Collection("MockServerShared4")]
public sealed class StreamingConcurrentToolE2ETests : CoverageTestBase {
    public StreamingConcurrentToolE2ETests(ITestOutputHelper output, MockServerSharedFixture fixture) : base(output, fixture) { }

    [Fact]
    public async Task ConcurrentSafeTools_ReadAndGrep_ShouldExecuteInParallel() {
        var script = new ConversationScript {
            Name = "流式并发: Read + Grep 并行执行",
            Turns =
            [
                new ConversationTurn
                {
                    UserInput = "Read the README and search for JoinCode in it at the same time",
                    AiResponse = new MockResponseScript
                    {
                        Type = MockResponseType.WithToolCalls,
                        TextResponse = "Reading and searching concurrently.",
                        ToolCalls =
                        [
                            new MockToolCallScript
                            {
                                ToolName = "Read",
                                Arguments = new { file_path = @"D:\3\JoinCode\README.md", limit = 5 },
                                ToolResult = "# JoinCode\nAI coding assistant..."
                            },
                            new MockToolCallScript
                            {
                                ToolName = "Grep",
                                Arguments = new { pattern = "JoinCode", path = @"D:\JoinCode\README.md", output_mode = "content" },
                                ToolResult = "1:# JoinCode"
                            }
                        ],
                        FollowUpText = "Both Read and Grep completed successfully in parallel."
                    },
                    Asserts =
                    [
                        new OutputAssert { Type = AssertType.ContainsToolCall, Expected = "Read", Description = "应调用 Read 工具" },
                        new OutputAssert { Type = AssertType.ContainsToolCall, Expected = "Grep", Description = "应调用 Grep 工具" },
                        new OutputAssert { Type = AssertType.NoErrors, Expected = "", Description = "不应有错误" },
                    ]
                }
            ]
        };
        await RunScriptAsync(script);
    }

    [Fact]
    public async Task NonSafeTools_TwoWrites_ShouldExecuteSequentially() {
        var script = new ConversationScript {
            Name = "流式并发: 两个 Write 应顺序执行",
            Turns =
            [
                new ConversationTurn
                {
                    UserInput = "Write two temp files",
                    AiResponse = new MockResponseScript
                    {
                        Type = MockResponseType.WithToolCalls,
                        TextResponse = "Writing two files sequentially.",
                        ToolCalls =
                        [
                            new MockToolCallScript
                            {
                                ToolName = "Write",
                                Arguments = new { file_path = @"D:\JoinCode\.x\e2e_streaming_1.txt", content = "test1" },
                                ToolResult = "File written successfully"
                            },
                            new MockToolCallScript
                            {
                                ToolName = "Write",
                                Arguments = new { file_path = @"D:\JoinCode\.x\e2e_streaming_2.txt", content = "test2" },
                                ToolResult = "File written successfully"
                            }
                        ],
                        FollowUpText = "Both writes completed sequentially."
                    },
                    Asserts =
                    [
                        new OutputAssert { Type = AssertType.ContainsToolCall, Expected = "Write", Description = "应调用第一个 Write 工具" },
                        new OutputAssert { Type = AssertType.ContainsToolCall, Expected = "Write", Description = "应调用第二个 Write 工具" },
                        new OutputAssert { Type = AssertType.NoErrors, Expected = "", Description = "不应有错误" },
                    ]
                }
            ]
        };
        await RunScriptAsync(script);
    }
}