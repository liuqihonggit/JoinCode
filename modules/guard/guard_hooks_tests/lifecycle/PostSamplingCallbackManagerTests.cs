namespace Guard.Hooks.Tests;

public sealed class PostSamplingCallbackManagerTests {
    private sealed class StubCallback : IPostSamplingCallback {
        public string Name { get; }
        public int Calls { get; private set; }
        public StubCallback(string name) => Name = name;
        public Task OnPostSamplingAsync(PostSamplingContext context) {
            Calls++;
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task EnsureAutoRegistered_FromServiceProvider_RegistersAllCallbacksOnce() {
        var a = new StubCallback("a");
        var b = new StubCallback("b");
        var services = new ServiceCollection();
        services.AddSingleton<IPostSamplingCallback>(a);
        services.AddSingleton<IPostSamplingCallback>(b);
        services.AddSingleton<PostSamplingCallbackManager>();
        await using var sp = services.BuildServiceProvider();

        var manager = sp.GetRequiredService<PostSamplingCallbackManager>();
        manager.EnsureAutoRegistered();
        manager.EnsureAutoRegistered();

        manager.RegisteredCount.Should().Be(2);
    }

    [Fact]
    public async Task Register_SameInstanceTwice_DoesNotDuplicate() {
        await using var manager = new PostSamplingCallbackManager();
        var cb = new StubCallback("a");

        manager.Register(cb);
        manager.Register(cb);

        manager.RegisteredCount.Should().Be(1);
    }
}