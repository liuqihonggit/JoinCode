namespace Composition.Tests.Commands;

/// <summary>
/// /commit 敏感文件拦截表契约测试 — 守内嵌资源可用、条目规模与 fail-closed 行为。
/// </summary>
public sealed class CommitGuardDataTests {
    [Fact]
    public void Default_LoadsEmbeddedPatterns() {
        var data = JoinCode.ChatCommands.CommitGuardData.Default;

        Assert.Equal(6, data.SecretFilePatterns.Count);
        Assert.Contains(".env", (IEnumerable<string>)data.SecretFilePatterns);
        Assert.Contains("credentials", (IEnumerable<string>)data.SecretFilePatterns);
    }

    [Fact]
    public void Parse_EmptyList_Throws() {
        const string yaml = """
            secret_file_patterns: []
            """;

        var ex = Assert.Throws<InvalidOperationException>(
            () => JoinCode.ChatCommands.CommitGuardData.Parse(yaml, "unit"));
        Assert.Contains("secret_file_patterns", ex.Message);
    }
}
