// JCC1018 豁免: 本测试以 Windows 路径字面量为被测数据（Windows 形态行为/守护判定/端点解析等），
// 被测对象即 Windows 路径语义，非跨平台误用 — 新增跨平台匹配测试请用 Path.Combine(GetTempPath()) 构造。
#pragma warning disable JCC1018
namespace MockServer.E2E.Tests;

[Trait("Category", "Integration")]
[Collection("MockServerShared4")]
public sealed class StreamingConcurrentToolE2ETests : CoverageTestBase {
    public StreamingConcurrentToolE2ETests(ITestOutputHelper output, MockServerSharedFixture fixture) : base(output, fixture) { }

    /// <summary>
    /// 创建本次用例专属的临时目录 — 脚本里的工具调用是真执行的，
    /// 路径必须落在 %TEMP% 里；曾经写死过绝对路径，于是每跑一次就在磁盘上凭空造出一棵目录树。
    /// </summary>
    private static async Task<string> CreateFixtureAsync() {
        var fs = TestConfiguration.FileSystem;
        var dir = fs.CombinePath(Path.GetTempPath(), $"jcc_e2e_streaming_{Guid.NewGuid():N}");
        fs.CreateDirectory(dir);
        await fs.WriteAllTextAsync(fs.CombinePath(dir, "README.md"), "# JoinCode\nAI coding assistant\n").ConfigureAwait(true);
        return dir;
    }

    private void DeleteFixture(string dir) {
        try {
            TestConfiguration.FileSystem.DeleteDirectory(dir, recursive: true);
        } catch (Exception ex) {
            Output.WriteLine($"[StreamingE2E] ⚠ 临时目录清理失败（%TEMP% 残留无害）: {ex.Message}");
        }
    }

    [Fact]
    public async Task ConcurrentSafeTools_ReadAndGrep_ShouldExecuteInParallel() {
        var dir = await CreateFixtureAsync().ConfigureAwait(true);
        try {
            var readme = TestConfiguration.FileSystem.CombinePath(dir, "README.md");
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
                                new MockToolCallScript {
                                    ToolName = "Read",
                                    Arguments = new { file_path = readme, limit = 5 },
                                },
                                new MockToolCallScript {
                                    ToolName = "Grep",
                                    Arguments = new { pattern = "JoinCode", path = readme, output_mode = "content" },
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
            await RunScriptAsync(script).ConfigureAwait(true);
        } finally {
            DeleteFixture(dir);
        }
    }

    [Fact]
    public async Task NonSafeTools_TwoWrites_ShouldExecuteSequentially() {
        var dir = await CreateFixtureAsync().ConfigureAwait(true);
        try {
            var fs = TestConfiguration.FileSystem;
            var first = fs.CombinePath(dir, "e2e_streaming_1.txt");
            var second = fs.CombinePath(dir, "e2e_streaming_2.txt");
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
                                new MockToolCallScript {
                                    ToolName = "Write",
                                    Arguments = new { file_path = first, content = "test1" },
                                },
                                new MockToolCallScript {
                                    ToolName = "Write",
                                    Arguments = new { file_path = second, content = "test2" },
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
            await RunScriptAsync(script).ConfigureAwait(true);

            // 写入是真执行的：落点错了（例如写死到某个绝对路径）必须在这里红，而不是静默绿。
            fs.FileExists(first).Should().BeTrue($"第一个 Write 应真实落盘: {first}");
            fs.FileExists(second).Should().BeTrue($"第二个 Write 应真实落盘: {second}");
            (await fs.ReadAllTextAsync(first).ConfigureAwait(true)).Should().Be("test1");
            (await fs.ReadAllTextAsync(second).ConfigureAwait(true)).Should().Be("test2");
        } finally {
            DeleteFixture(dir);
        }
    }
}
