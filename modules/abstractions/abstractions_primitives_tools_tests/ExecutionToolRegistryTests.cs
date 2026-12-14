namespace CliNodes.Tests;

/// <summary>执行工具治理注册表测试 — ADR 0213。</summary>
public class ExecutionToolRegistryTests {
    [Fact]
    public void EmbeddedRegistry_ShouldContainKnownExecutionTools() {
        var registry = ExecutionToolRegistry.Default;

        registry.Tools.Count.Should().BeGreaterThan(10);
        registry.TryGet("bash").Should().NotBeNull();
        registry.IsDeletionCapable("bash").Should().BeTrue("bash 具备删除能力");
        registry.GetDeletionGuard("bash").Should().Be("shell-pipeline");
        registry.GetDeletionGuard("powershell_script").Should().Be("static-scan",
            "powershell_script 绕过 shell 管道，必须由脚本静态扫描补偿");
    }

    [Fact]
    public void Parse_DeletionCapableWithoutGuard_ShouldFailClosed() {
        const string yaml = """
            schema_version: 1
            tools:
              - id: bad
                category: shell
                channel: process
                deletion_capable: true
                deletion_guard: none
                default_permission: ask
                description: 裸奔通道
            """;

        var act = () => ExecutionToolRegistry.Parse(yaml, "test");

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*deletion_guard=none*");
    }

    [Fact]
    public void Parse_UnknownField_ShouldFail() {
        const string yaml = """
            schema_version: 1
            tools:
              - id: bash
                category: shell
                channel: process
                deletion_capable: true
                deletion_guard: shell-pipeline
                default_permission: ask
                description: 测试
                unknown_field: true
            """;

        var act = () => ExecutionToolRegistry.Parse(yaml, "test");

        act.Should().Throw<InvalidOperationException>().WithMessage("*未知字段*");
    }
}