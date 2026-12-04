namespace Host.Tests.Cli;

/// <summary>
/// ConsoleActor 排空契约 — Actor 的写入是发完即走，进程退出前必须能同步等到此前的写入落盘。
/// 回归背景：真实终端里 jcc --version 与 jcc -h 退出码 0 却一个字都不打印（重定向路径是同步写，CI 发现不了）。
/// </summary>
[Collection("ConsoleOutput")]
public sealed class ConsoleActorDrainTests {
    [Fact]
    public async Task TryDrain_AfterWrites_AllWritesAreVisible() {
        var sink = new StringWriter();
        await using var actor = new JoinCode.Cli.Display.ConsoleActor(sink);
        actor.WriteLine("first");
        actor.WriteRaw("raw");
        actor.WriteLine("last");

        actor.TryDrain(TimeSpan.FromSeconds(5)).Should().BeTrue("Consumer 在运行，屏障应被及时处理");
        var text = sink.ToString();
        text.Should().Contain("first");
        text.Should().Contain("raw");
        text.Should().Contain("last");
        text.Should().HaveLength(sink.ToString().Length, "排空后不应再追加输出");
    }

    [Fact]
    public async Task TryDrain_AfterDispose_ReturnsFalseQuickly() {
        var actor = new JoinCode.Cli.Display.ConsoleActor(new StringWriter());
        await actor.DisposeAsync();

        var sw = System.Diagnostics.Stopwatch.StartNew();
        var drained = actor.TryDrain(TimeSpan.FromSeconds(30));

        drained.Should().BeFalse("通道已关闭，没有可排空的东西");
        sw.ElapsedMilliseconds.Should().BeLessThan(2000, "Consumer 已停止时不得干等满超时");
    }
}
