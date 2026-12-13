namespace MockServer.Core.Tests;

/// <summary>
/// 模型清单端点测试 — 客户端启动拉取 <c>{endpoint}/models</c> 的链路只有在 MockServer 提供 GET 时才能验证。
/// 未配置 Models 时必须保持「只有 POST 通配」的既有行为（405），否则会改变其他用例的预期。
/// </summary>
public sealed class MockModelsEndpointTests {
    private static KestrelMockServer CreateServer(params string[] models) {
        var strategy = new OpenAIResponseStrategy(turns: null, "default mock response");
        var cache = new PrefixCacheSimulator(
            TokenEstimator.ExtractConversationPrefix,
            TokenEstimator.EstimateFromMessages);
        return new KestrelMockServer(strategy, cache, port: 0, serverName: "ModelsHttp") { Models = models };
    }

    [Theory]
    [InlineData("/models")]
    [InlineData("/v1/models")]
    public async Task Get_ModelsConfigured_ReturnsOpenAiCompatibleList(string path) {
        var server = CreateServer("gpt-4o", "gpt-4o-mini");
        await server.StartAsync();
        using var client = new HttpClient { BaseAddress = new Uri(server.Url) };
        try {
            using var resp = await client.GetAsync(path);
            resp.IsSuccessStatusCode.Should().BeTrue($"配置了模型清单后 {path} 应可达，实际 {(int)resp.StatusCode}");

            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
            doc.RootElement.GetProperty("object").GetString().Should().Be("list");
            var data = doc.RootElement.GetProperty("data");
            data.GetArrayLength().Should().Be(2);
            data[0].GetProperty("id").GetString().Should().Be("gpt-4o");
            data[0].GetProperty("object").GetString().Should().Be("model");
        } finally {
            await server.StopAsync();
            await server.DisposeAsync();
        }
    }

    [Fact]
    public async Task Get_NoModelsConfigured_KeepsMethodNotAllowed() {
        var server = CreateServer();
        await server.StartAsync();
        using var client = new HttpClient { BaseAddress = new Uri(server.Url) };
        try {
            using var resp = await client.GetAsync("/v1/models");
            ((int)resp.StatusCode).Should().Be(405, "未配置模型清单时不该凭空多出端点（既有测试依赖只有 POST 通配）");
        } finally {
            await server.StopAsync();
            await server.DisposeAsync();
        }
    }
}
