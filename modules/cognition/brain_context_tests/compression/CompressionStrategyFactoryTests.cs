
namespace Core.Tests.Context.Compression;

public class CompressionStrategyFactoryTests {
    private readonly CompressionStrategyFactory _factory = new();

    [Fact]
    public void Constructor_ShouldRegisterDefaultStrategies() {
        var strategies = _factory.GetAllStrategies().ToList();

        strategies.Should().Contain(s => s.Name == "CodeContentCompressor");
        strategies.Should().Contain(s => s.Name == "DialogueCompressor");
        strategies.Should().Contain(s => s.Name == "ReferenceIndexCompressor");
    }

    [Fact]
    public void HasStrategyFor_CodeType_ShouldReturnTrue() {
        _factory.HasStrategyFor(ContentType.Code).Should().BeTrue();
    }

    [Fact]
    public void HasStrategyFor_DialogueType_ShouldReturnTrue() {
        _factory.HasStrategyFor(ContentType.Dialogue).Should().BeTrue();
    }

    [Fact]
    public void HasStrategyFor_ReferenceIndexType_ShouldReturnTrue() {
        _factory.HasStrategyFor(ContentType.ReferenceIndex).Should().BeTrue();
    }

    [Fact]
    public void HasStrategyFor_TextType_ShouldReturnFalse() {
        _factory.HasStrategyFor(ContentType.Text).Should().BeFalse();
    }

    [Fact]
    public void TryGetStrategy_CodeContent_ShouldReturnCodeCompressor() {
        var code = "public class Test { public void Method() { var x = 1; Console.WriteLine(x); } }";
        Assert.True(_factory.TryGetStrategy(code, ContentType.Code, out var strategy));
        var selected = strategy ?? throw new InvalidOperationException("Code 策略应已注册");
        selected.Name.Should().Be("CodeContentCompressor");
    }

    [Fact]
    public void TryGetStrategy_DialogueContent_ShouldReturnDialogueCompressor() {
        var dialogue = @"User: Hello, how are you today?
Assistant: Hi! I'm doing great, thank you for asking.
User: Can you help me with a coding problem?
Assistant: Of course! I'd be happy to help. What do you need assistance with?";
        Assert.True(_factory.TryGetStrategy(dialogue, ContentType.Dialogue, out var strategy));
        var selected = strategy ?? throw new InvalidOperationException("Dialogue 策略应已注册");
        selected.Name.Should().Be("DialogueCompressor");
    }

    [Fact]
    public void TryGetStrategy_ReferenceIndexContent_ShouldReturnReferenceCompressor() {
        var content = @"文件: Test.cs
class Test
method Method1

文件: Another.cs
class Another
method AnotherMethod";
        Assert.True(_factory.TryGetStrategy(content, ContentType.ReferenceIndex, out var strategy));
        var selected = strategy ?? throw new InvalidOperationException("ReferenceIndex 策略应已注册");
        selected.Name.Should().Be("ReferenceIndexCompressor");
    }

    [Fact]
    public void TryGetStrategy_NoMatchingStrategy_ShouldReturnFalse() {
        var content = "Some content";
        _factory.TryGetStrategy(content, ContentType.Text, out var strategy).Should().BeFalse();

        strategy.Should().BeNull();
    }

    [Fact]
    public void GetStrategiesForType_CodeType_ShouldReturnCodeCompressor() {
        var strategies = _factory.GetStrategiesForType(ContentType.Code).ToList();

        strategies.Should().Contain(s => s.Name == "CodeContentCompressor");
    }

    [Fact]
    public void GetStrategiesForType_ShouldReturnOrderedByPriority() {
        var strategies = _factory.GetStrategiesForType(ContentType.Code).ToList();

        for (var i = 1; i < strategies.Count; i++) {
            strategies[i - 1].Priority.Should().BeGreaterThanOrEqualTo(strategies[i].Priority);
        }
    }

    [Fact]
    public void RegisterStrategy_NewStrategy_ShouldSucceed() {
        var customStrategy = new TestCompressionStrategy();

        _factory.RegisterStrategy(customStrategy);

        _factory.HasStrategy("TestStrategy").Should().BeTrue();
    }

    [Fact]
    public void RegisterStrategy_DuplicateName_ShouldThrowException() {
        var customStrategy = new TestCompressionStrategy();
        _factory.RegisterStrategy(customStrategy);

        Action act = () => _factory.RegisterStrategy(customStrategy);

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*already registered*");
    }

    [Fact]
    public void UnregisterStrategy_ExistingStrategy_ShouldReturnTrue() {
        var customStrategy = new TestCompressionStrategy();
        _factory.RegisterStrategy(customStrategy);

        var result = _factory.UnregisterStrategy("TestStrategy");

        result.Should().BeTrue();
        _factory.HasStrategy("TestStrategy").Should().BeFalse();
    }

    [Fact]
    public void UnregisterStrategy_NonExistingStrategy_ShouldReturnFalse() {
        var result = _factory.UnregisterStrategy("NonExistingStrategy");

        result.Should().BeFalse();
    }

    [Fact]
    public void GetAllStrategies_ShouldReturnAllRegisteredStrategies() {
        var strategies = _factory.GetAllStrategies().ToList();

        strategies.Should().HaveCountGreaterThanOrEqualTo(3);
    }

    [Fact]
    public async Task RegisterStrategies_MultipleStrategies_ShouldRegisterAll() {
        await using var factory = new CompressionStrategyFactory();
        var strategies = new[]
        {
            new TestCompressionStrategy("Strategy1"),
            new TestCompressionStrategy("Strategy2")
        };

        factory.RegisterStrategies(strategies);

        factory.HasStrategy("Strategy1").Should().BeTrue();
        factory.HasStrategy("Strategy2").Should().BeTrue();
    }

    [Fact]
    public void GetBestStrategyForType_CodeType_ShouldReturnCodeCompressor() {
        var strategy = _factory.GetBestStrategyForType(ContentType.Code);

        strategy.Should().NotBeNull();
        strategy!.Name.Should().Be("CodeContentCompressor");
    }

    [Fact]
    public void GetBestStrategyForType_NoStrategy_ShouldReturnNull() {
        var strategy = _factory.GetBestStrategyForType(ContentType.Log);

        strategy.Should().BeNull();
    }

    [Fact]
    public void HasStrategy_ExistingStrategy_ShouldReturnTrue() {
        _factory.HasStrategy("CodeContentCompressor").Should().BeTrue();
    }

    [Fact]
    public void HasStrategy_NonExistingStrategy_ShouldReturnFalse() {
        _factory.HasStrategy("NonExistingStrategy").Should().BeFalse();
    }

    [Fact]
    public void HasStrategy_CaseInsensitive_ShouldReturnTrue() {
        _factory.HasStrategy("codecontentcompressor").Should().BeTrue();
        _factory.HasStrategy("CODECONTENTCOMPRESSOR").Should().BeTrue();
    }

    [Fact]
    public void StrategyData_Default_LoadsYamlOrderWeightsAndChain() {
        var data = CompressionStrategyData.Default;

        data.PriorityWeight.Should().Be(10);
        data.RatioWeight.Should().Be(100);
        data.StrategyOrder.Should().Equal("CodeContentCompressor", "DialogueCompressor", "ReferenceIndexCompressor");
        data.ScoringChain.Should().Equal("priority", "ratio");
    }

    [Fact]
    public void StrategyData_Parse_InvalidConfigs_FailFast() {
        var valid = "schema_version: 1\npriority_weight: 10\nratio_weight: 100\nstrategy_order:\n  - CodeContentCompressor\n  - DialogueCompressor\n  - ReferenceIndexCompressor\nscoring_chain:\n  - priority\n  - ratio\n";
        var cases = new[] {
            valid.Replace("schema_version: 1", "schema_version: 2"),
            valid.Replace("priority_weight: 10", "priority_weight: -1"),
            valid.Replace("ratio_weight: 100", "ratio_weight: NaN"),
            valid.Replace("  - DialogueCompressor\n", "  - DialogueCompressor\n  - DialogueCompressor\n"),
            valid.Replace("  - DialogueCompressor\n", "  - UnknownStrategy\n"),
            valid.Replace("  - ratio\n", ""),
            valid.Replace("  - ratio\n", "  - ratio\n  - ratio\n"),
            valid.Replace("  - ratio\n", "  - magic\n"),
        };
        foreach (var yaml in cases) {
            Action act = () => CompressionStrategyData.Parse(yaml, "test");
            act.Should().Throw<InvalidOperationException>();
        }
    }

    [Fact]
    public async Task StrategyData_OrderSubset_ControlsDefaultRegistration() {
        var yaml = "schema_version: 1\npriority_weight: 10\nratio_weight: 100\nstrategy_order:\n  - DialogueCompressor\nscoring_chain:\n  - priority\n  - ratio\n";
        var data = CompressionStrategyData.Parse(yaml, "test");
        await using var factory = new CompressionStrategyFactory(null, null, data);

        factory.GetAllStrategies().Select(s => s.Name).Should().Equal("DialogueCompressor");
    }

    [Fact]
    public async Task TryGetStrategy_EmitsScoringTraceInChainOrder() {
        await using var factory = new CompressionStrategyFactory();
        factory.RegisterStrategy(new TestCompressionStrategy("High", ratio: 0.9));
        factory.RegisterStrategy(new TestCompressionStrategy("Low", ratio: 0.1));
        var content = "plain text";

        Assert.True(factory.TryGetStrategy(content, ContentType.Text, out var strategy, out var trace));
        var selected = strategy ?? throw new InvalidOperationException("应选出策略");
        selected.Name.Should().Be("Low");
        trace.Where(t => t.Strategy == "Low").Select(t => t.Layer).Should().Equal("priority", "ratio");
        trace.Where(t => t.Strategy == "High").Should().OnlyContain(t => !t.Failed);
    }

    [Fact]
    public async Task TryGetStrategy_EstimateThrows_RecordsFailedTraceInsteadOfSilentSkip() {
        await using var factory = new CompressionStrategyFactory();
        factory.RegisterStrategy(new TestCompressionStrategy("Broken", ratio: double.NaN));
        factory.RegisterStrategy(new TestCompressionStrategy("Healthy", ratio: 0.5));
        var content = "plain text";

        Assert.True(factory.TryGetStrategy(content, ContentType.Text, out var strategy, out var trace));
        (strategy ?? throw new InvalidOperationException("应选出策略")).Name.Should().Be("Healthy");
        var failed = trace.Single(t => t.Strategy == "Broken" && t.Layer == "ratio");
        failed.Failed.Should().BeTrue();
        failed.Reason.Should().NotBeNullOrWhiteSpace();
    }

    private class TestCompressionStrategy : ICompressionStrategy {
        private readonly string _name;
        private readonly double _ratio;

        public TestCompressionStrategy(string name = "TestStrategy", double ratio = 0.5) {
            _name = name;
            _ratio = ratio;
        }

        public string Name => _name;
        public string Description => "Test compression strategy";
        public IReadOnlySet<ContentType> SupportedContentTypes { get; } = new HashSet<ContentType> { ContentType.Text };
        public int Priority => 50;

        public Task<string> CompressAsync(string content, CompressionOptions options, CancellationToken cancellationToken = default) {
            return Task.FromResult(content);
        }

        public bool CanHandle(string content, ContentType contentType) {
            return SupportedContentTypes.Contains(contentType);
        }

        public double EstimateCompressionRatio(string content, CompressionOptions options) {
            if (double.IsNaN(_ratio)) throw new InvalidOperationException("ratio unavailable");
            return _ratio;
        }
    }
}