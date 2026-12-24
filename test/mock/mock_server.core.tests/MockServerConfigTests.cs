namespace MockServer.Core.Tests;

public sealed class MockServerConfigTests : IDisposable {
    private readonly string _tempDir;

    public MockServerConfigTests() {
        _tempDir = Path.Combine(Path.GetTempPath(), $"mockserver_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose() {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, true);
    }

    #region LoadFromFile Tests

    [Fact]
    public async Task LoadFromFile_NullPath_ThrowsArgumentException() {
        var act = () => MockServerConfig.LoadFromFile(null!);
        await act.Should().ThrowAsync<ArgumentException>();
    }

    [Fact]
    public async Task LoadFromFile_EmptyPath_ThrowsArgumentException() {
        var act = () => MockServerConfig.LoadFromFile("");
        await act.Should().ThrowAsync<ArgumentException>();
    }

    [Fact]
    public async Task LoadFromFile_NonexistentFile_ThrowsFileNotFoundException() {
        var path = Path.Combine(_tempDir, "nonexistent.json");
        var act = () => MockServerConfig.LoadFromFile(path);
        await act.Should().ThrowAsync<FileNotFoundException>();
    }

    [Fact]
    public async Task LoadFromFile_ValidJson_LoadsConfigCorrectly() {
        var json = """
            {
              "port": 9999,
              "default_response": "custom default",
              "scripted_turns": [
                {
                  "text_response": "hello",
                  "thinking_content": "thinking..."
                },
                {
                  "tool_calls": [
                    {
                      "tool_name": "read",
                      "arguments": "{\"file_path\":\"test.txt\"}",
                      "tool_call_id": "call_123"
                    }
                  ],
                  "follow_up_text": "done reading"
                }
              ]
            }
            """;
        var path = Path.Combine(_tempDir, "config.json");
        await IO.FileSystem.SafeFileIO.WriteAllText(path, json);

        var config = await MockServerConfig.LoadFromFile(path);

        config.Port.Should().Be(9999);
        config.DefaultResponse.Should().Be("custom default");
        config.ScriptedTurns.Should().HaveCount(2);
        config.ScriptedTurns[0].TextResponse.Should().Be("hello");
        config.ScriptedTurns[0].ThinkingContent.Should().Be("thinking...");
        config.ScriptedTurns[1].ToolCalls.Should().HaveCount(1);
        config.ScriptedTurns[1].ToolCalls![0].ToolName.Should().Be("read");
        config.ScriptedTurns[1].ToolCalls![0].Arguments.Should().Be("{\"file_path\":\"test.txt\"}");
        config.ScriptedTurns[1].ToolCalls![0].ToolCallId!.Value.Should().Be("call_123");
        config.ScriptedTurns[1].FollowUpText.Should().Be("done reading");
    }

    /// <summary>delay_ms 回合 — 响应前延迟（TASK149 真机验收 30s 操作超时 → 重试动画的数据源）。</summary>
    [Fact]
    public async Task LoadFromFile_TurnWithDelayMs_LoadsDelay() {
        var path = Path.Combine(_tempDir, "delay.json");
        await IO.FileSystem.SafeFileIO.WriteAllText(path, """
            {
              "scripted_turns": [
                { "text_response": "slow", "delay_ms": 35000 }
              ]
            }
            """);

        var config = await MockServerConfig.LoadFromFile(path);

        config.ScriptedTurns[0].DelayMs.Should().Be(35000);
    }

    [Fact]
    public async Task LoadFromFile_InvalidJson_ThrowsJsonException() {
        var path = Path.Combine(_tempDir, "bad.json");
        await IO.FileSystem.SafeFileIO.WriteAllText(path, "not valid json{{{");

        var act = () => MockServerConfig.LoadFromFile(path);
        await act.Should().ThrowAsync<System.Text.Json.JsonException>();
    }

    [Fact]
    public async Task LoadFromFile_DeserializesToNull_ThrowsInvalidOperationException() {
        var path = Path.Combine(_tempDir, "null.json");
        await IO.FileSystem.SafeFileIO.WriteAllText(path, "null");

        var act = () => MockServerConfig.LoadFromFile(path);
        await act.Should().ThrowAsync<InvalidOperationException>();
    }

    #endregion

    #region LoadFromFileOrDefault Tests

    [Fact]
    public async Task LoadFromFileOrDefault_NonexistentFile_ReturnsDefaultConfig() {
        var path = Path.Combine(_tempDir, "missing.json");

        var config = await MockServerConfig.LoadFromFileOrDefault(path);

        config.Should().NotBeNull();
        config.Port.Should().Be(0);
        config.DefaultResponse.Should().Be("Mock response (script exhausted).");
        config.ScriptedTurns.Should().BeEmpty();
    }

    [Fact]
    public async Task LoadFromFileOrDefault_ExistingFile_LoadsConfig() {
        var json = """{ "port": 8080 }""";
        var path = Path.Combine(_tempDir, "cfg.json");
        await IO.FileSystem.SafeFileIO.WriteAllText(path, json);

        var config = await MockServerConfig.LoadFromFileOrDefault(path);

        config.Port.Should().Be(8080);
    }

    [Fact]
    public async Task LoadFromFileOrDefault_InvalidJson_ReturnsDefaultConfig() {
        var path = Path.Combine(_tempDir, "broken.json");
        await IO.FileSystem.SafeFileIO.WriteAllText(path, "{bad json");

        var config = await MockServerConfig.LoadFromFileOrDefault(path);

        config.Should().NotBeNull();
        config.Port.Should().Be(0);
        config.ScriptedTurns.Should().BeEmpty();
    }

    [Fact]
    public async Task LoadFromFileOrDefault_RelativePathFallbackToBaseDirectory_WhenFileNotInCwd() {
        var fileName = $"mockserver_fallback_{Guid.NewGuid():N}.json";
        var baseDirFile = Path.Combine(AppContext.BaseDirectory, fileName);
        try {
            await IO.FileSystem.SafeFileIO.WriteAllText(baseDirFile, """{ "port": 7777, "default_response": "from basedir" }""");

            var config = await MockServerConfig.LoadFromFileOrDefault(fileName);

            config.Port.Should().Be(7777);
            config.DefaultResponse.Should().Be("from basedir");
        } finally {
            if (File.Exists(baseDirFile))
                File.Delete(baseDirFile);
        }
    }

    [Fact]
    public async Task LoadFromFileOrDefault_SpecificPathTakesPrecedenceOverBaseDirectory() {
        var fileName = $"mockserver_precedence_{Guid.NewGuid():N}.json";
        var specificFile = Path.Combine(_tempDir, fileName);
        var baseDirFile = Path.Combine(AppContext.BaseDirectory, fileName);
        try {
            await IO.FileSystem.SafeFileIO.WriteAllText(specificFile, """{ "port": 1111, "default_response": "from specific" }""");
            await IO.FileSystem.SafeFileIO.WriteAllText(baseDirFile, """{ "port": 2222, "default_response": "from basedir" }""");

            var config = await MockServerConfig.LoadFromFileOrDefault(specificFile);

            config.Port.Should().Be(1111);
            config.DefaultResponse.Should().Be("from specific");
        } finally {
            if (File.Exists(baseDirFile))
                File.Delete(baseDirFile);
        }
    }

    [Fact]
    public async Task LoadFromFileOrDefault_FileNotInCwdOrBaseDir_ReturnsDefault() {
        var config = await MockServerConfig.LoadFromFileOrDefault($"totally_nonexistent_mockserver_{Guid.NewGuid():N}.json");

        config.Should().NotBeNull();
        config.Port.Should().Be(0);
        config.ScriptedTurns.Should().BeEmpty();
        config.DefaultResponse.Should().Be("Mock response (script exhausted).");
    }

    #endregion

    #region Default Values Tests

    [Fact]
    public void DefaultConfig_HasExpectedDefaults() {
        var config = new MockServerConfig();

        config.Port.Should().Be(0);
        config.ScriptedTurns.Should().BeEmpty();
        config.DefaultResponse.Should().Be("Mock response (script exhausted).");
    }

    [Fact]
    public void ScriptedTurn_Defaults_AreCorrect() {
        var turn = new ScriptedTurn();

        turn.TextResponse.Should().BeNull();
        turn.ToolCalls.Should().BeEmpty();
        turn.ThinkingContent.Should().BeNull();
        turn.FollowUpText.Should().BeNull();
    }

    [Fact]
    public void ToolCallConfig_Defaults_AreCorrect() {
        var tc = new ToolCallConfig();

        tc.ToolName.Should().Be("");
        tc.Arguments.Should().Be("{}");
        tc.ToolCallId.Should().BeNull();
    }

    #endregion
}