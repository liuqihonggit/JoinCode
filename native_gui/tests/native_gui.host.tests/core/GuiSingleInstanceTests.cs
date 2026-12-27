namespace JoinCode.Gui.Tests.Hosting;

/// <summary>
/// 桌面主程序单实例门（TASK374）：重复启动必须唤起已运行实例并退出，首实例释放后才允许新实例接管。
/// </summary>
public sealed class GuiSingleInstanceTests {
    [Fact]
    public async Task SecondInstance_SignalsFirst_AndReturnsNull() {
        var scope = $"JoinCode.Gui.Test.{Guid.NewGuid():N}";
        using var first = GuiSingleInstance.TryAcquire(scope);
        first.Should().NotBeNull();
        var activated = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        first!.Listen(() => activated.TrySetResult());

        using var second = GuiSingleInstance.TryAcquire(scope);

        second.Should().BeNull();
        await activated.Task.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public void AfterFirstDisposed_NewInstanceCanAcquire() {
        var scope = $"JoinCode.Gui.Test.{Guid.NewGuid():N}";
        using (var first = GuiSingleInstance.TryAcquire(scope)) {
            first.Should().NotBeNull();
        }

        using var next = GuiSingleInstance.TryAcquire(scope);

        next.Should().NotBeNull("首实例退出（句柄关闭）后新启动必须成为唯一实例");
    }
}
