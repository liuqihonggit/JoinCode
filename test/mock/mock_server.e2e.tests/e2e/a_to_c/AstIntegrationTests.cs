namespace MockServer.E2E.Tests;

/// <summary>
/// AST/CodeIndex 集成 E2E 测试 — 验证 jcc 启动时构造 AST 的性能和查询链路
/// 前置: SessionInitStep 显式触发 CodeIndexService.StartAsync(方案B)
/// 验证: stderr 输出 [STEP] CodeIndexService.StartAsync done, elapsed=Xms (性能计时)
/// 验证: code_index_stats / code_index_search / code_index_find_references / code_index_get_callers 4 个工具链路
/// </summary>
[Collection("MockServerShared8")]
public sealed class AstIntegrationTests : CoverageTestBase {
    public AstIntegrationTests(ITestOutputHelper output, MockServerSharedFixture fixture) : base(output, fixture) { }

    /// <summary>
    /// AST 启动构造并验证查询链路 — 覆盖 stats/search/find_references/get_callers
    /// 使用包含少量 .cs 的临时 fixture 作为 WorkingDirectory：仍走完整
    /// CodeIndexService.StartAsync（JCC_SKIP_CODE_INDEX=0），但索引耗时从整仓 40s+ 降到秒级。
    /// </summary>
    [Fact]
    public async Task AstStartupAndQueryLinks_ShouldVerifyCodeIndexChain() {
        var fs = TestConfiguration.FileSystem;
        var fixtureDir = fs.CombinePath(Path.GetTempPath(), $"jcc_e2e_ast_{Guid.NewGuid():N}");
        fs.CreateDirectory(fixtureDir);
        await fs.WriteAllTextAsync(fs.CombinePath(fixtureDir, "CodeIndexer.cs"), CodeIndexerFixtureSource).ConfigureAwait(true);
        await fs.WriteAllTextAsync(fs.CombinePath(fixtureDir, "ChatService.cs"), ChatServiceFixtureSource).ConfigureAwait(true);

        AstIntegrationScripts.WorkingDirectoryOverride = fixtureDir;
        try {
            await RunScriptAsync(AstIntegrationScripts.AstStartupAndQueryLinks).ConfigureAwait(true);
        } finally {
            AstIntegrationScripts.WorkingDirectoryOverride = null;
            try {
                if (fs.DirectoryExists(fixtureDir))
                    fs.DeleteDirectory(fixtureDir, recursive: true);
            } catch (Exception ex) {
                Output.WriteLine($"[AST] ⚠ fixture 清理失败（%TEMP% 残留无害）: {ex.Message}");
            }
        }
    }

    /// <summary>fixture 源码 1 — 含 CodeIndexer/BuildIndexAsync，供 grep/glob 查询链路命中</summary>
    private const string CodeIndexerFixtureSource = """
        namespace CodeIndexFixture;

        /// <summary>fixture 索引器 — AST E2E 查询目标</summary>
        public sealed class CodeIndexer {
            /// <summary>构建索引</summary>
            public void BuildIndexAsync() { }
        }
        """;

    /// <summary>fixture 源码 2 — 含 Service 类名，供 class.*Service 正则命中</summary>
    private const string ChatServiceFixtureSource = """
        namespace CodeIndexFixture;

        /// <summary>fixture 服务 — AST E2E 查询目标</summary>
        public sealed class ChatService {
            /// <summary>返回问候语</summary>
            public string Greet() => "hello";
        }
        """;
}