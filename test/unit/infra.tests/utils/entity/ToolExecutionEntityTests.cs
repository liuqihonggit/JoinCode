namespace Infra.Tests.EntityTests;

public sealed class ToolExecutionEntityTests {
    [Fact]
    public async Task Constructor_SetsToolNameAndRegistersToRegistry() {
        await using var entity = new ToolExecutionEntity("read_file");
        entity.ToolName.Should().Be("read_file");
        entity.ObjectId.Type.Should().Be(ObjectType.Tool);
        entity.LifecycleState.Should().Be(EntityLifecycle.Created);
        ToolExecutionEntity.Registry.Get(entity.ObjectId).Should().BeSameAs(entity);

    }

    [Fact]
    public async Task Constructor_WithOptionalFields_SetsAllProperties() {
        await using var entity = new ToolExecutionEntity("bash", toolUseId: ToolUseId.From("tu_123"), spanId: SpanId.From("span_456"), displayName: "my bash");
        entity.ToolName.Should().Be("bash");
        entity.ToolUseId.Should().Be(ToolUseId.From("tu_123"));
        entity.SpanId.Should().Be(SpanId.From("span_456"));
        entity.DisplayName.Should().Be("my bash");

    }

    [Fact]
    public async Task Constructor_DefaultDisplayName_IsToolName() {
        await using var entity = new ToolExecutionEntity("grep");
        entity.DisplayName.Should().Be("grep");
    }

    [Fact]
    public async Task Dispose_RemovesFromRegistry() {
        await using var entity = new ToolExecutionEntity("test");
        var objectId = entity.ObjectId;
        ToolExecutionEntity.Registry.Get(objectId).Should().BeSameAs(entity);
        await entity.DisposeAsync();
        ToolExecutionEntity.Registry.Get(objectId).Should().BeNull();
    }

    [Fact]
    public async Task Dispose_SetsLifecycleToDisposed() {
        await using var entity = new ToolExecutionEntity("test");
        entity.LifecycleState = EntityLifecycle.Active;
        await entity.DisposeAsync();
        entity.LifecycleState.Should().Be(EntityLifecycle.Disposed);
    }

    [Fact]
    public async Task LifecycleTransition_CreatedToActiveToCompleted() {
        await using var entity = new ToolExecutionEntity("test");
        entity.LifecycleState.Should().Be(EntityLifecycle.Created);
        entity.LifecycleState = EntityLifecycle.Active;
        entity.StartedAt = DateTime.UtcNow;
        entity.LifecycleState.Should().Be(EntityLifecycle.Active);
        entity.LifecycleState = EntityLifecycle.Completed;
        entity.CompletedAt = DateTime.UtcNow;
        entity.LifecycleState.Should().Be(EntityLifecycle.Completed);

    }

    [Fact]
    public async Task ResultSummary_CanBeSetAfterCompletion() {
        await using var entity = new ToolExecutionEntity("test");
        entity.ResultSummary.Should().BeNull();
        entity.ResultSummary = "file content read successfully";
        entity.ResultSummary.Should().Be("file content read successfully");

    }

    [Fact]
    public async Task IsError_CanBeSet() {
        await using var entity = new ToolExecutionEntity("test");
        entity.IsError.Should().BeFalse();
        entity.IsError = true;
        entity.IsError.Should().BeTrue();

    }

    [Fact]
    public async Task TraceId_CapturedFromActivityCurrent() {
        using var activity = new System.Diagnostics.Activity("test-activity");
        activity.Start();
        await using var entity = new ToolExecutionEntity("test");
        entity.TraceId.Should().NotBeNull();
    }

    [Fact]
    public async Task TraceId_NullWhenNoActivity() {
        await using var entity = new ToolExecutionEntity("test");
        entity.TraceId.Should().BeNull();
    }

    [Fact]
    public async Task Subclass_BashProcessEntity_RegistersToBaseRegistry() {
        await using var entity = new BashProcessEntity(command: "dotnet build");
        entity.ToolName.Should().Be("bash");
        entity.Command.Should().Be("dotnet build");
        entity.ObjectId.Type.Should().Be(ObjectType.ShellCommand);
        ToolExecutionEntity.Registry.Get(entity.ObjectId).Should().BeSameAs(entity);

    }

    [Fact]
    public async Task Subclass_BashProcessEntity_CanReclaim_RequiresExitCode() {
        await using var entity = new BashProcessEntity();
        entity.LifecycleState = EntityLifecycle.Completed;
        entity.CompletedAt = DateTime.UtcNow;
        entity.MarkPersisted();
        entity.CanReclaim().Should().BeFalse();
        entity.ExitCode = 0;
        entity.CanReclaim().Should().BeTrue();

    }
}