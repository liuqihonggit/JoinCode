namespace Guard.Tests.Security.Sandbox;

/// <summary>
/// TASK320 P1-1：沙箱降级链与包装降级必须共用 profile 顺序，包装失败逐个尝试直到成功。
/// </summary>
public class SandboxProviderFallbackTests {
    private static ISandboxProvider Provider(SandboxType type, bool supportsWrap = false, Func<SandboxWrapRequest, SandboxWrappedCommand?>? wrap = null) {
        var mock = new Mock<ISandboxProvider>();
        mock.SetupGet(p => p.SandboxType).Returns(type);
        mock.SetupGet(p => p.IsAvailable).Returns(true);
        mock.SetupGet(p => p.Capabilities).Returns(supportsWrap ? SandboxCapabilities.FullIsolation : SandboxCapabilities.PathRedirection);
        mock.SetupGet(p => p.SupportsCommandWrapping).Returns(supportsWrap);
        mock.Setup(p => p.CreateSandboxAsync(It.IsAny<SandboxOptions>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((SandboxOptions options, CancellationToken _) => new SandboxInfo {
                Type = type,
                SandboxId = JoinCode.Abstractions.Ids.SandboxId.From(type.ToValue()),
                RootPath = Path.GetTempPath(),
                EnteredAt = DateTime.UtcNow,
                IsRestricted = false,
            });
        if (supportsWrap) {
            mock.Setup(p => p.TryWrapCommand(It.IsAny<SandboxWrapRequest>(), out It.Ref<SandboxWrappedCommand?>.IsAny))
                .Returns((SandboxWrapRequest request, out SandboxWrappedCommand? wrapped) => {
                    wrapped = wrap?.Invoke(request);
                    return wrapped is not null;
                });
        }
        return mock.Object;
    }

    [Fact]
    public async Task Actor_RequestedBubblewrap_Unavailable_FallsBackInGivenOrder_NotHardcodedSoft() {
        var soft = Provider(SandboxType.Soft);
        var process = Provider(SandboxType.Process);
        var providers = Structura.Collections.ImmutableHamT<SandboxType, ISandboxProvider>.Empty
            .Add(soft.SandboxType, soft)
            .Add(process.SandboxType, process);

        await using var actor = new SandboxLifecycleActor(providers, [SandboxType.Process, SandboxType.Soft], logger: null);
        var info = await actor.EnterAsync(new SandboxOptions { Type = SandboxType.Bubblewrap }, CancellationToken.None);

        info.Type.Should().Be(SandboxType.Process, "降级必须使用调用方传入的 profile 顺序，而不是硬编码 Soft 优先");
    }

    [Fact]
    public void Resolve_RequestedUnavailable_UsesFallbackOrder() {
        var soft = Provider(SandboxType.Soft);
        var process = Provider(SandboxType.Process);
        var providers = Structura.Collections.ImmutableHamT<SandboxType, ISandboxProvider>.Empty
            .Add(soft.SandboxType, soft)
            .Add(process.SandboxType, process);

        var resolved = SandboxProviderFallback.Resolve(providers, SandboxType.Bubblewrap, [SandboxType.Process, SandboxType.Soft], logger: null, "test");

        resolved.FallbackUsed.Should().BeTrue();
        resolved.Provider.SandboxType.Should().Be(SandboxType.Process);
    }

    [Fact]
    public async Task TryWrap_FirstWrappingProviderThrows_FallsBackToNextCapableProvider() {
        await using var bubblewrap = Provider(
            SandboxType.Bubblewrap,
            supportsWrap: true,
            wrap: _ => throw new InvalidOperationException("bwrap broken"));
        await using var docker = Provider(
            SandboxType.Docker,
            supportsWrap: true,
            wrap: req => new SandboxWrappedCommand {
                Command = $"docker-wrap {req.Command}",
                ProviderType = SandboxType.Docker,
            });
        var fs = new Mock<IFileSystem>();
        // 无 profile：Windows 回退顺序 [Process, Soft]；mock 的 Bubblewrap/Docker 不在顺序内，
        // 按类型名稳定追加 → bubblewrap 先于 docker。
        await using var manager = new SandboxManager([bubblewrap, docker], fs.Object);
        var request = new SandboxWrapRequest {
            Command = "echo hi",
            WorkingDirectory = Environment.CurrentDirectory,
        };

        var ok = manager.TryWrapCommandForSandbox(request, out var wrapped);

        ok.Should().BeTrue("首个包装 provider 抛错后应尝试下一个具备真隔离+包装能力的 provider");
        var wrappedCommand = wrapped ?? throw new Xunit.Sdk.XunitException("期望回退到 Docker provider");
        wrappedCommand.ProviderType.Should().Be(SandboxType.Docker);
        wrappedCommand.Command.Should().Be("docker-wrap echo hi");
    }
}