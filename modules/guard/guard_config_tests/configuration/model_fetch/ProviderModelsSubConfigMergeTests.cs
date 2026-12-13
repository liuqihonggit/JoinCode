namespace Core.Tests.Configuration.ModelFetch;

/// <summary>
/// 供应商子文件与 settings.yml 内联 vendor 的合并测试（真实文件系统）。
/// <para>复现场景：settings.yml 内联声明了 vendor（用户手写 / 环境变量落盘），
/// providers_llm/{vendor}/config.yml + models.yml 由启动拉取或 Hub 写入 —— 两者必须字段级合并，
/// 且 models.yml 里的模型不能被内联的空列表吞掉（否则「拉取成功」但 /model 里一个模型都看不到）。</para>
/// </summary>
public sealed class ProviderModelsSubConfigMergeTests : IDisposable {
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "jcc-vendor-merge-" + Guid.NewGuid().ToString("N"));
    private readonly IFileSystem _fs = new PhysicalFileSystem();
    private bool _disposed;

    /// <summary>搭出「内联 vendor + providers_llm 子文件」的过渡布局。</summary>
    public ProviderModelsSubConfigMergeTests() {
        _fs.CreateDirectory(_dir);
        _fs.CreateDirectory(Path.Combine(_dir, "providers_llm", "openai"));

        Write("settings.yml", """
            vendor:
              openai:
                provider: openai
                protocol: openai-compatible
                model: gpt-4o
                endpoint: "http://localhost:9901"
                models: []
            current:
              profile: openai
            """);
        Write(Path.Combine("providers_llm", "openai", "config.yml"), """
            provider: openai
            protocol: openai-compatible
            model: gpt-4o
            endpoint: "http://localhost:9901"
            modelsEndpoint: models
            """);
        Write(Path.Combine("providers_llm", "openai", "models.yml"), """
            models:
              - id: gpt-4o
              - id: gpt-4o-mini
            """);
    }

    /// <inheritdoc />
    public void Dispose() {
        if (_disposed) return;
        _disposed = true;
        try {
            if (_fs.DirectoryExists(_dir)) {
                _fs.DeleteDirectory(_dir, recursive: true);
            }
        } catch (IOException ex) {
            System.Diagnostics.Debug.WriteLine($"[ProviderModelsSubConfigMergeTests] 清理临时目录失败: {ex.Message}");
        }
    }

    /// <summary>合并结果 — 子文件模型生效，且不因内联空列表触发空引用。</summary>
    [Fact]
    [Trait("Category", "Deterministic")]
    public async Task Load_InlineVendorPlusSubConfig_MergesModelsWithoutThrowing() {
        var settings = await SettingsLoader.LoadUserSettingsFromDirAsync(_fs, _dir, CancellationToken.None);
        var loaded = settings ?? throw new InvalidOperationException("settings.yml 存在时不应返回 null");

        loaded.Vendor.Should().ContainKey("openai");
        var openai = loaded.Vendor["openai"];
        openai.Models.Should().HaveCount(2, "providers_llm models.yml 的模型必须合并进内联 vendor，否则拉取结果看不见");
        openai.Models.Should().Contain(item => item.Id == "gpt-4o-mini");
        openai.ModelsEndpoint.Should().Be("models", "子文件里的 modelsEndpoint 不应丢失");
        openai.Endpoint.Should().Be("http://localhost:9901");
    }

    private void Write(string relativePath, string content)
        => _fs.WriteAllText(Path.Combine(_dir, relativePath), content).AsTask().GetAwaiter().GetResult();

    /// <summary>
    /// 只有 models.yml、没有 config.yml 的供应商目录（启动拉取先落模型清单的形态）——
    /// 只要 settings.yml 内联声明了该供应商，模型清单就必须被读回来，否则「拉取成功」但 /model 里空无一物。
    /// </summary>
    [Fact]
    [Trait("Category", "Deterministic")]
    public async Task Load_ModelsYmlWithoutConfigYml_InheritsInlineVendorAndReadsModels() {
        var dir = Path.Combine(Path.GetTempPath(), "jcc-models-only-" + Guid.NewGuid().ToString("N"));
        _fs.CreateDirectory(Path.Combine(dir, "providers_llm", "openai"));
        try {
            await _fs.WriteAllTextAsync(Path.Combine(dir, "settings.yml"), """
                vendor:
                  openai:
                    provider: openai
                    protocol: openai-compatible
                    model: gpt-4o
                    endpoint: "http://localhost:9901"
                current:
                  profile: openai
                """);
            await _fs.WriteAllTextAsync(Path.Combine(dir, "providers_llm", "openai", "models.yml"), """
                models:
                  - id: gpt-4o
                  - id: o3-mock
                """);

            var settings = await SettingsLoader.LoadUserSettingsFromDirAsync(_fs, dir, CancellationToken.None);
            var loaded = settings ?? throw new InvalidOperationException("settings.yml 存在时不应返回 null");
            var openai = loaded.Vendor["openai"];

            openai.Models.Should().HaveCount(2, "仅有 models.yml 时也要把模型合并到内联供应商");
            openai.Provider.Should().Be("openai", "身份字段沿用 settings.yml 内联值");
            openai.Endpoint.Should().Be("http://localhost:9901");
        } finally {
            if (_fs.DirectoryExists(dir)) _fs.DeleteDirectory(dir, recursive: true);
        }
    }
}
