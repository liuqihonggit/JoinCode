namespace Host.Tests.Configuration;

/// <summary>
/// ConfigurationService.RemoveAsync 成功语义 — 只有真实存在且落盘删除成功才回 true，
/// 否则 /config remove 会对不存在的键报「已移除」。
/// </summary>
public sealed class ConfigurationServiceTests {
    [Fact]
    public async Task RemoveAsync_NonexistentKey_ReturnsFalse() {
        await using var service = new Core.Configuration.ConfigurationService(TestFileSystem.Current);

        var removed = await service.RemoveAsync("model");

        removed.Should().BeFalse("不存在的键删除必须回报失败，命令层据此提示「配置项不存在」");
    }

}
