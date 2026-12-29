namespace CliNodes.Tests;

/// <summary>
/// 工具目录统一入口开关的分级语义 — 子开关（相近建议）必须受父开关（统一入口）约束，
/// 与 ADR 0243 D2 的真机二值验收使用同一组环境变量。
/// </summary>
public sealed class ToolCatalogFeatureFlagTests {
    private const string UnifiedEnv = "JCC_TOOL_CATALOG_UNIFIED";
    private const string SuggestionsEnv = "JCC_TOOL_CATALOG_SUGGESTIONS";

    [Fact]
    public void ChildSwitch_IsDisabledWhenParentIsOff() {
        var previousParent = Environment.GetEnvironmentVariable(UnifiedEnv);
        var previousChild = Environment.GetEnvironmentVariable(SuggestionsEnv);
        try {
            Environment.SetEnvironmentVariable(UnifiedEnv, "false");
            Environment.SetEnvironmentVariable(SuggestionsEnv, "true");

            Assert.False(FeatureFlagCatalog.GetBool("ToolCatalogUnified"));
            Assert.False(FeatureFlagCatalog.GetBool("ToolCatalogSuggestions"));
        } finally {
            Environment.SetEnvironmentVariable(UnifiedEnv, previousParent);
            Environment.SetEnvironmentVariable(SuggestionsEnv, previousChild);
        }
    }

    [Fact]
    public void ChildSwitch_CanBeTurnedOffIndependently() {
        var previousParent = Environment.GetEnvironmentVariable(UnifiedEnv);
        var previousChild = Environment.GetEnvironmentVariable(SuggestionsEnv);
        try {
            Environment.SetEnvironmentVariable(UnifiedEnv, "true");
            Environment.SetEnvironmentVariable(SuggestionsEnv, "false");

            Assert.True(FeatureFlagCatalog.GetBool("ToolCatalogUnified"));
            Assert.False(FeatureFlagCatalog.GetBool("ToolCatalogSuggestions"));
        } finally {
            Environment.SetEnvironmentVariable(UnifiedEnv, previousParent);
            Environment.SetEnvironmentVariable(SuggestionsEnv, previousChild);
        }
    }
}
