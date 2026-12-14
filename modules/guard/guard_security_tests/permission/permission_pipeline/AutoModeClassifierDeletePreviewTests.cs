namespace Core.Tests.Security.PermissionPipeline;

/// <summary>
/// AutoModeClassifier 对 delete_path 只读预览的判定 — 预览只枚举与计量、不删任何东西，
/// 若按「敏感工具」要求审批，非交互场景下用户连「会删什么」都看不到。
/// 反向锁：真删除（dry_run=false）仍必须走审批。
/// </summary>
public sealed class AutoModeClassifierDeletePreviewTests {
    private readonly AutoModeClassifier _classifier = new();

    private static ClassificationRequest CreateRequest(bool dryRun) {
        var parameters = new Dictionary<string, JsonElement>(StringComparer.Ordinal) {
            ["path"] = JsonDocument.Parse("\"./probe-del\"").RootElement.Clone(),
            ["recursive"] = JsonDocument.Parse("true").RootElement.Clone(),
            ["reason"] = JsonDocument.Parse("\"走查专用测试目录\"").RootElement.Clone(),
            ["dry_run"] = JsonDocument.Parse(dryRun ? "true" : "false").RootElement.Clone(),
        };
        return new ClassificationRequest {
            ToolName = FileToolNameEnumConstants.DeletePath,
            Parameters = parameters,
            OperationType = OperationType.Delete,
        };
    }

    [Fact]
    public async Task DeletePathPreview_IsAutoApproved() {
        var result = await _classifier.ClassifyAsync(CreateRequest(dryRun: true));

        result.Action.Should().Be(SecurityAction.AutoApprove, "删除预览不产生删除，拦它等于让用户看不到删除清单");
        result.Classification.Should().Be(SecurityClassification.Safe);
    }

    [Fact]
    public async Task DeletePathWithoutDryRun_StillRequiresApproval() {
        var result = await _classifier.ClassifyAsync(CreateRequest(dryRun: false));

        result.Action.Should().NotBe(SecurityAction.AutoApprove, "真删除必须继续要审批");
        result.Reason.Should().NotContain("预览");
    }
}