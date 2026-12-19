namespace GitHubClient.Tests.Process;

/// <summary>
/// gh 日志/产物流水线策略加载测试 — 内嵌 YAML 严格解析、策略链双向对账、默认并行压满。
/// </summary>
public sealed class GhLogPipelinePolicyTests {
    private const string ValidYaml = """
        version: 1
        resolve:
          direct_id_min_digits: 10
        parallel:
          max_concurrency: 0
          artifact_workers: 0
        log_download:
          strategy_chain: [adaptive_direct, api_stream]
          adaptive_shard_threshold_bytes: 262144
          shard_max_threads: 16
          shard_min_chunk_bytes: 16384
        run_log_fetcher:
          strategy_chain: [parallel_jobs, zip]
        """;

    [Fact]
    public void Default_LoadsEmbeddedPolicy_WithMaxParallelDefaults() {
        var policy = GhLogPipelinePolicy.Default;

        policy.LogDownloadStrategyChain.Should().Equal("adaptive_direct", "api_stream");
        policy.RunLogFetcherChain.Should().Equal("parallel_jobs", "zip");
        policy.ResolveDirectIdMinDigits.Should().Be(10);
        policy.MaxConcurrency.Should().Be(0, "0 = 自动压满");
        policy.ResolveEffectiveMaxConcurrency().Should().BeGreaterThanOrEqualTo(32);
        policy.ArtifactWorkers.Should().Be(0, "0 = 全部 artifact 并行");
        policy.ResolveArtifactWorkers(7).Should().Be(7);
        policy.ShardMaxThreads.Should().Be(16);
        policy.ShardMinChunkBytes.Should().Be(16384);
        policy.AdaptiveShardThresholdBytes.Should().Be(262144);
    }

    [Fact]
    public void Parse_ChainOrder_IsDeclaredOrder() {
        var yaml = ValidYaml.Replace("[adaptive_direct, api_stream]", "[api_stream, adaptive_direct]", StringComparison.Ordinal);

        var policy = GhLogPipelinePolicy.Parse(yaml, "test");

        policy.LogDownloadStrategyChain.Should().Equal("api_stream", "adaptive_direct");
    }

    [Fact]
    public void Parse_UnknownTopLevelKey_Throws() {
        var yaml = ValidYaml + "\nextra: 1\n";

        var act = () => GhLogPipelinePolicy.Parse(yaml, "test");

        act.Should().Throw<InvalidOperationException>().WithMessage("*未知字段 'extra'*");
    }

    [Fact]
    public void Parse_UnknownStrategyId_Throws() {
        var yaml = ValidYaml.Replace("[adaptive_direct, api_stream]", "[adaptive_direct, unknown]", StringComparison.Ordinal);

        var act = () => GhLogPipelinePolicy.Parse(yaml, "test");

        act.Should().Throw<InvalidOperationException>().WithMessage("*未知策略 id 'unknown'*");
    }

    [Fact]
    public void Parse_MissingStrategyId_Throws() {
        var yaml = ValidYaml.Replace("[adaptive_direct, api_stream]", "[adaptive_direct]", StringComparison.Ordinal);

        var act = () => GhLogPipelinePolicy.Parse(yaml, "test");

        act.Should().Throw<InvalidOperationException>().WithMessage("*缺少策略 id 'api_stream'*");
    }

    [Fact]
    public void Parse_DuplicateStrategyId_Throws() {
        var yaml = ValidYaml.Replace("[adaptive_direct, api_stream]", "[adaptive_direct, adaptive_direct, api_stream]", StringComparison.Ordinal);

        var act = () => GhLogPipelinePolicy.Parse(yaml, "test");

        act.Should().Throw<InvalidOperationException>().WithMessage("*策略 id 重复*");
    }

    [Fact]
    public void Parse_NegativeMaxConcurrency_Throws() {
        var yaml = ValidYaml.Replace("max_concurrency: 0", "max_concurrency: -1", StringComparison.Ordinal);

        var act = () => GhLogPipelinePolicy.Parse(yaml, "test");

        act.Should().Throw<InvalidOperationException>().WithMessage("*max_concurrency*>= 0*");
    }

    [Fact]
    public void Parse_ExplicitMaxConcurrency_Wins() {
        var yaml = ValidYaml.Replace("max_concurrency: 0", "max_concurrency: 64", StringComparison.Ordinal);

        var policy = GhLogPipelinePolicy.Parse(yaml, "test");

        policy.ResolveEffectiveMaxConcurrency().Should().Be(64);
    }
}
