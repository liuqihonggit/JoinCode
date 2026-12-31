namespace Core.Tests.Hooks.Lifecycle;

/// <summary>
/// UserPromptSubmit 上下文载荷测试 — 对齐 Claude Code 2.1.348 / 2.1.345：
/// 附件数组（name / media / fileReference）、model 与 context_window.context_window_size 按三级开关进入载荷。
/// </summary>
public class UserPromptSubmitContextFieldsTests {
    private static readonly JsonElement Prompt = JsonElementHelper.FromString("hi");

    private static Dictionary<string, JsonElement> Payload() => new() { ["prompt"] = Prompt };

    [Fact]
    public void Append_SwitchesOn_AddsAttachmentsModelAndContextWindow() {
        var prevMaster = Environment.GetEnvironmentVariable("JCC_USER_PROMPT_SUBMIT_CONTEXT");
        var prevAttach = Environment.GetEnvironmentVariable("JCC_USER_PROMPT_SUBMIT_ATTACHMENTS");
        var prevRuntime = Environment.GetEnvironmentVariable("JCC_USER_PROMPT_SUBMIT_RUNTIME");
        try {
            Environment.SetEnvironmentVariable("JCC_USER_PROMPT_SUBMIT_CONTEXT", "1");
            Environment.SetEnvironmentVariable("JCC_USER_PROMPT_SUBMIT_ATTACHMENTS", "1");
            Environment.SetEnvironmentVariable("JCC_USER_PROMPT_SUBMIT_RUNTIME", "1");
            var payload = Payload();

            Core.Hooks.UserPromptSubmitContextFields.Append(
                payload,
                [new HookPromptAttachment("shot.png", "image", "/tmp/shot.png")],
                "claude-sonnet-5",
                200000);

            payload.Should().ContainKeys("attachments", "model", "context_window");
            payload["attachments"].GetArrayLength().Should().Be(1);
            payload["attachments"][0].GetProperty("name").GetString().Should().Be("shot.png");
            payload["attachments"][0].GetProperty("media").GetString().Should().Be("image");
            payload["attachments"][0].GetProperty("fileReference").GetString().Should().Be("/tmp/shot.png");
            payload["model"].GetString().Should().Be("claude-sonnet-5");
            payload["context_window"].GetProperty("context_window_size").GetInt32().Should().Be(200000);
        } finally {
            Environment.SetEnvironmentVariable("JCC_USER_PROMPT_SUBMIT_CONTEXT", prevMaster);
            Environment.SetEnvironmentVariable("JCC_USER_PROMPT_SUBMIT_ATTACHMENTS", prevAttach);
            Environment.SetEnvironmentVariable("JCC_USER_PROMPT_SUBMIT_RUNTIME", prevRuntime);
        }
    }

    [Fact]
    public void Append_SubSwitchesOff_DropTheirFields() {
        var prevMaster = Environment.GetEnvironmentVariable("JCC_USER_PROMPT_SUBMIT_CONTEXT");
        var prevAttach = Environment.GetEnvironmentVariable("JCC_USER_PROMPT_SUBMIT_ATTACHMENTS");
        var prevRuntime = Environment.GetEnvironmentVariable("JCC_USER_PROMPT_SUBMIT_RUNTIME");
        try {
            Environment.SetEnvironmentVariable("JCC_USER_PROMPT_SUBMIT_CONTEXT", "1");
            Environment.SetEnvironmentVariable("JCC_USER_PROMPT_SUBMIT_ATTACHMENTS", "0");
            Environment.SetEnvironmentVariable("JCC_USER_PROMPT_SUBMIT_RUNTIME", "0");
            var payload = Payload();

            Core.Hooks.UserPromptSubmitContextFields.Append(
                payload,
                [new HookPromptAttachment("shot.png", "image", "/tmp/shot.png")],
                "claude-sonnet-5",
                200000);

            payload.Should().NotContainKeys("attachments", "model", "context_window");
        } finally {
            Environment.SetEnvironmentVariable("JCC_USER_PROMPT_SUBMIT_CONTEXT", prevMaster);
            Environment.SetEnvironmentVariable("JCC_USER_PROMPT_SUBMIT_ATTACHMENTS", prevAttach);
            Environment.SetEnvironmentVariable("JCC_USER_PROMPT_SUBMIT_RUNTIME", prevRuntime);
        }
    }

    [Fact]
    public void Append_MasterOff_LeavesPayloadUntouched() {
        var prevMaster = Environment.GetEnvironmentVariable("JCC_USER_PROMPT_SUBMIT_CONTEXT");
        try {
            Environment.SetEnvironmentVariable("JCC_USER_PROMPT_SUBMIT_CONTEXT", "0");
            var payload = Payload();

            Core.Hooks.UserPromptSubmitContextFields.Append(payload, [new HookPromptAttachment("a", "document", null)], "m", 1000);

            payload.Keys.Should().Equal("prompt");
        } finally {
            Environment.SetEnvironmentVariable("JCC_USER_PROMPT_SUBMIT_CONTEXT", prevMaster);
        }
    }
}
