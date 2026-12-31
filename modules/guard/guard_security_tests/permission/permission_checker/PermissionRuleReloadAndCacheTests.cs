namespace Core.Tests.Permission;

/// <summary>
/// TASK160 — 权限规则热加载撤回与缓存一致性测试：
/// settings.json 删除规则必须撤回、规则变更必须失效权限缓存、WebFetch 缓存键必须区分 URL。
/// </summary>
[Collection("permission-mode-env")]
public sealed class PermissionRuleReloadAndCacheTests {
    private const string WebFetchTool = "WebFetch";

    private static MiddlewarePipeline<PermissionCheckContext> RulePipeline() =>
        new([new ToolListPermissionMiddleware(), new WebFetchPermissionMiddleware()]);

    private static PermissionConfig CreateConfig() => PermissionConfig.CreateDefault();

    private static PermissionChecker CreateChecker(
        PermissionConfig config,
        IFileSystem fs) =>
        new(RulePipeline(), Options.Create(config), fs);

    private static async Task WriteSettingsAsync(IFileSystem fs, string settingsJson) {
        await fs.WriteAllTextAsync(SettingsLoader.GetUserSettingsPath(), settingsJson);
    }

    private static PermissionRequest WebFetchRequest(string url) {
        var arguments = new Dictionary<string, JsonElement> {
            ["url"] = JsonDocument.Parse($"\"{url}\"").RootElement.Clone(),
        };
        return new PermissionRequest(ToolName.Parse(WebFetchTool), arguments);
    }

    private static PermissionRequest BashRequest(string command) {
        var arguments = new Dictionary<string, JsonElement> {
            ["command"] = JsonDocument.Parse($"\"{command}\"").RootElement.Clone(),
        };
        return new PermissionRequest(ToolName.Parse("Bash"), arguments);
    }

    /// <summary>删除 settings.json 中的 allow 规则后，热加载必须撤回，而不是继续放行。</summary>
    [Fact]
    public async Task CheckPermissionAsync_SettingsAllowDeleted_RevokesRule() {
        await using var fs = new InMemoryFileSystem();
        var config = CreateConfig();
        await using var checker = CreateChecker(config, fs);
        await WriteSettingsAsync(fs, "{\"current\": {\"permissions\": {\"allow\": [\"HotTool\"]}}}");

        var before = await checker.CheckPermissionAsync("HotTool");
        before.IsApproved.Should().BeTrue("settings.json 中的 allow 规则应生效");

        await Task.Delay(40);
        await WriteSettingsAsync(fs, "{\"current\": {\"permissions\": {\"allow\": []}}}");

        var after = await checker.CheckPermissionAsync("HotTool");
        after.IsApproved.Should().BeFalse("删除 allow 规则后必须撤回，不能沿用内存中的旧规则");
    }

    /// <summary>撤回 settings 规则时不得误删非 settings 基线规则（如 CLI/内置工具级规则）。</summary>
    [Fact]
    public async Task CheckPermissionAsync_SettingsAllowDeleted_KeepsBaselineRule() {
        await using var fs = new InMemoryFileSystem();
        var config = CreateConfig();
        config.AutoApprovedTools = config.AutoApprovedTools.Upsert(
            new ToolPermissionRule { ToolName = "Bash", Description = "Baseline" });
        await using var checker = CreateChecker(config, fs);
        await WriteSettingsAsync(fs, "{\"current\": {\"permissions\": {\"allow\": [\"HotTool\"]}}}");

        (await checker.CheckPermissionAsync("Bash")).IsApproved.Should().BeTrue("基线规则不受 settings 加载影响");
        (await checker.CheckPermissionAsync("HotTool")).IsApproved.Should().BeTrue("settings 规则应临时叠加在基线之上");

        await Task.Delay(40);
        await WriteSettingsAsync(fs, "{\"current\": {\"permissions\": {\"allow\": []}}}");

        (await checker.CheckPermissionAsync("HotTool")).IsApproved.Should().BeFalse("settings 规则被删除后必须撤回");
        (await checker.CheckPermissionAsync("Bash")).IsApproved.Should().BeTrue("非 settings 基线规则必须保留");
    }

    /// <summary>settings.json 重复触发重载时，ask 规则不得成倍累积。</summary>
    [Fact]
    public async Task CheckPermissionAsync_SettingsAskReload_DoesNotDuplicateRules() {
        await using var fs = new InMemoryFileSystem();
        var config = CreateConfig();
        await using var checker = CreateChecker(config, fs);
        await WriteSettingsAsync(fs, "{\"current\": {\"permissions\": {\"ask\": [\"Bash(npm run:*)\"]}}}");

        await checker.CheckPermissionAsync("Bash", new Dictionary<string, JsonElement> {
            ["command"] = JsonDocument.Parse("\"npm run build\"").RootElement.Clone(),
        });
        config.AskRules.Should().HaveCount(1);

        await Task.Delay(40);
        await WriteSettingsAsync(fs, "{\"current\": {\"permissions\": {\"allow\": [\"HotTool\"], \"ask\": [\"Bash(npm run:*)\"]}}}");
        await checker.CheckPermissionAsync("HotTool");

        config.AskRules.Should().HaveCount(1, "热加载必须重建 settings ask 段，禁止重复追加");
    }

    /// <summary>WebFetch 权限缓存必须按 URL 隔离，不能因同工具而跨域名复用。</summary>
    [Fact]
    public async Task CheckPermissionAsync_WebFetchDifferentUrls_DoNotShareCache() {
        await using var fs = new InMemoryFileSystem();
        var config = CreateConfig();
        config.AutoApprovedTools = config.AutoApprovedTools.Upsert(
            new ToolPermissionRule { ToolName = WebFetchTool, RuleContent = "domain:example.com" });
        await using var checker = CreateChecker(config, fs);
        await using var manager = new PermissionManager(checker, Options.Create(config), fs: fs);

        var sessionId = new ObjectId(ObjectType.Session);
        using var sessionScope = SessionContext.EnterScope(sessionId);
        try {
            var allowed = await manager.CheckPermissionAsync(WebFetchRequest("https://example.com/a"));
            allowed.IsGranted.Should().BeTrue("domain:example.com 规则应放行该域名");

            var otherDomain = await manager.CheckPermissionAsync(WebFetchRequest("https://evil.com/a"));
            otherDomain.RequiresConfirmation.Should().BeTrue(
                "另一个域名的首次请求不能被 example.com 的缓存命中放行");
        } finally {
            await SessionRouter.RemoveScopeAsync(sessionId);
        }
    }

    /// <summary>TASK162 — 同一工具的多条 settings 规则必须全部生效，不能被“工具名 → 单规则”折叠。</summary>
    [Fact]
    public async Task CheckPermissionAsync_SameToolMultipleAllowRules_AllEffective() {
        await using var fs = new InMemoryFileSystem();
        var config = CreateConfig();
        await using var checker = CreateChecker(config, fs);
        await WriteSettingsAsync(fs,
            "{\"current\": {\"permissions\": {\"allow\": [\"Bash(npm run:*)\", \"Bash(npm test:*)\"]}}}");

        var run = await checker.CheckPermissionAsync("Bash", new Dictionary<string, JsonElement> {
            ["command"] = JsonDocument.Parse("\"npm run build\"").RootElement.Clone(),
        });
        var test = await checker.CheckPermissionAsync("Bash", new Dictionary<string, JsonElement> {
            ["command"] = JsonDocument.Parse("\"npm test\"").RootElement.Clone(),
        });

        run.IsApproved.Should().BeTrue("Bash(npm run:*) 必须生效");
        test.IsApproved.Should().BeTrue("Bash(npm test:*) 不能被同工具的另一条规则覆盖");
    }

    /// <summary>settings.json 新增 deny 后，旧的 allow 缓存必须失效，deny 立即生效。</summary>
    [Fact]
    public async Task CheckPermissionAsync_DenyRuleAfterCachedAllow_InvalidatesCache() {
        await using var fs = new InMemoryFileSystem();
        var config = CreateConfig();
        await using var checker = CreateChecker(config, fs);
        await using var manager = new PermissionManager(checker, Options.Create(config), fs: fs);
        await WriteSettingsAsync(fs, "{\"current\": {\"permissions\": {\"allow\": [\"WebFetch(domain:example.com)\"]}}}");

        var sessionId = new ObjectId(ObjectType.Session);
        using var sessionScope = SessionContext.EnterScope(sessionId);
        try {
            var allowed = await manager.CheckPermissionAsync(WebFetchRequest("https://example.com/a"));
            allowed.IsGranted.Should().BeTrue("初始 allow 规则应放行");

            await Task.Delay(40);
            await WriteSettingsAsync(fs, "{\"current\": {\"permissions\": {\"deny\": [\"WebFetch(domain:example.com)\"]}}}");

            var denied = await manager.CheckPermissionAsync(WebFetchRequest("https://example.com/a"));
            denied.IsGranted.Should().BeFalse("新增 deny 后旧 allow 缓存必须失效");
            denied.RequiresConfirmation.Should().BeFalse("deny 是硬拒绝，不能落确认");
            denied.DenyReason.Should().NotBeNull("deny 必须给出拒绝原因");
        } finally {
            await SessionRouter.RemoveScopeAsync(sessionId);
        }
    }

    /// <summary>/add-dir --remember 写入的 additionalDirectories 必须在启动/热加载时进入权限配置，删除即撤回。</summary>
    [Fact]
    public async Task LoadAsync_SettingsAdditionalDirectories_ApplyAndRevoke() {
        await using var fs = new InMemoryFileSystem();
        var config = CreateConfig();
        var extra = Path.Combine(Path.GetTempPath(), "perm-extra-dir");
        var root = new System.Text.Json.Nodes.JsonObject {
            ["current"] = new System.Text.Json.Nodes.JsonObject {
                ["permissions"] = new System.Text.Json.Nodes.JsonObject {
                    ["additionalDirectories"] = new System.Text.Json.Nodes.JsonArray(extra),
                },
            },
        };
        await WriteSettingsAsync(fs, root.ToJsonString());

        (await PermissionRulesFileLoader.LoadAsync(config, fs)).Should().BeTrue();
        config.AdditionalDirectories.Should().ContainSingle().Which.Should().Be(extra,
            "--remember 保存的目录必须进入权限配置，否则持久化后永远不生效");

        await WriteSettingsAsync(fs, "{\"current\": {\"permissions\": {}}}");
        (await PermissionRulesFileLoader.LoadAsync(config, fs)).Should().BeTrue();
        config.AdditionalDirectories.Should().BeEmpty("删除 additionalDirectories 后必须撤回，不能沿用旧目录");
    }
}
