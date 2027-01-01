namespace Composition.Tests.Commands;

/// <summary>
/// TASK407 输入区撤销重做 / Vim 扩展键 / TUI 专注模式开关族环境变量映射验证
/// （总开关关闭时子开关不可用；父开关开启后子开关按环境变量生效）。
/// </summary>
[Collection("command-output")]
public sealed class TuiEditingFeatureFlagsTest {
    [Fact]
    public void TuiEditingFlags_ReadEnvironmentOverrides() {
        var previous = (
            Environment.GetEnvironmentVariable("JCC_COMPOSER_UNDO_REDO"),
            Environment.GetEnvironmentVariable("JCC_COMPOSER_UNDO_ATTACHMENTS"),
            Environment.GetEnvironmentVariable("JCC_VIM_EXTRA_BINDINGS"),
            Environment.GetEnvironmentVariable("JCC_VIM_REDO_KEY"),
            Environment.GetEnvironmentVariable("JCC_TUI_FOCUS"),
            Environment.GetEnvironmentVariable("JCC_TUI_FOCUS_HIDE_PANELS"),
            Environment.GetEnvironmentVariable("JCC_TUI_TRANSCRIPT_SELECT"),
            Environment.GetEnvironmentVariable("JCC_TUI_TRANSCRIPT_YANK"),
            Environment.GetEnvironmentVariable("JCC_TUI_WORKSPACE"),
            Environment.GetEnvironmentVariable("JCC_TUI_WORKSPACE_PREVIEW"),
            Environment.GetEnvironmentVariable("JCC_TUI_WORKSPACE_SUBAGENT"));
        try {
            Environment.SetEnvironmentVariable("JCC_COMPOSER_UNDO_REDO", "0");
            Environment.SetEnvironmentVariable("JCC_COMPOSER_UNDO_ATTACHMENTS", "1");
            JccFeatureFlags.ComposerUndoRedoEnabled.Should().BeFalse();
            JccFeatureFlags.ComposerUndoAttachmentsEnabled.Should().BeFalse("父开关关闭时子开关不可用");

            Environment.SetEnvironmentVariable("JCC_COMPOSER_UNDO_REDO", "1");
            Environment.SetEnvironmentVariable("JCC_COMPOSER_UNDO_ATTACHMENTS", "1");
            JccFeatureFlags.ComposerUndoRedoEnabled.Should().BeTrue();
            JccFeatureFlags.ComposerUndoAttachmentsEnabled.Should().BeTrue();

            Environment.SetEnvironmentVariable("JCC_VIM_EXTRA_BINDINGS", "0");
            Environment.SetEnvironmentVariable("JCC_VIM_REDO_KEY", "1");
            JccFeatureFlags.VimExtraBindingsEnabled.Should().BeFalse();
            JccFeatureFlags.VimRedoKeyEnabled.Should().BeFalse("父开关关闭时子开关不可用");

            Environment.SetEnvironmentVariable("JCC_VIM_EXTRA_BINDINGS", "1");
            Environment.SetEnvironmentVariable("JCC_VIM_REDO_KEY", "0");
            JccFeatureFlags.VimExtraBindingsEnabled.Should().BeTrue();
            JccFeatureFlags.VimRedoKeyEnabled.Should().BeFalse();

            Environment.SetEnvironmentVariable("JCC_TUI_FOCUS", "0");
            Environment.SetEnvironmentVariable("JCC_TUI_FOCUS_HIDE_PANELS", "1");
            JccFeatureFlags.TuiFocusEnabled.Should().BeFalse();
            JccFeatureFlags.TuiFocusHidePanelsEnabled.Should().BeFalse("父开关关闭时子开关不可用");

            Environment.SetEnvironmentVariable("JCC_TUI_FOCUS", "1");
            Environment.SetEnvironmentVariable("JCC_TUI_FOCUS_HIDE_PANELS", "1");
            JccFeatureFlags.TuiFocusEnabled.Should().BeTrue();
            JccFeatureFlags.TuiFocusHidePanelsEnabled.Should().BeTrue();

            VerifyTranscriptSelectFlags();
            VerifyWorkspaceFlags();
        } finally {
            Environment.SetEnvironmentVariable("JCC_COMPOSER_UNDO_REDO", previous.Item1);
            Environment.SetEnvironmentVariable("JCC_COMPOSER_UNDO_ATTACHMENTS", previous.Item2);
            Environment.SetEnvironmentVariable("JCC_VIM_EXTRA_BINDINGS", previous.Item3);
            Environment.SetEnvironmentVariable("JCC_VIM_REDO_KEY", previous.Item4);
            Environment.SetEnvironmentVariable("JCC_TUI_FOCUS", previous.Item5);
            Environment.SetEnvironmentVariable("JCC_TUI_FOCUS_HIDE_PANELS", previous.Item6);
            Environment.SetEnvironmentVariable("JCC_TUI_TRANSCRIPT_SELECT", previous.Item7);
            Environment.SetEnvironmentVariable("JCC_TUI_TRANSCRIPT_YANK", previous.Item8);
            Environment.SetEnvironmentVariable("JCC_TUI_WORKSPACE", previous.Item9);
            Environment.SetEnvironmentVariable("JCC_TUI_WORKSPACE_PREVIEW", previous.Item10);
            Environment.SetEnvironmentVariable("JCC_TUI_WORKSPACE_SUBAGENT", previous.Item11);
        }
    }

    private static void VerifyTranscriptSelectFlags() {
        Environment.SetEnvironmentVariable("JCC_TUI_TRANSCRIPT_SELECT", "0");
        Environment.SetEnvironmentVariable("JCC_TUI_TRANSCRIPT_YANK", "1");
        JccFeatureFlags.TuiTranscriptSelectEnabled.Should().BeFalse();
        JccFeatureFlags.TuiTranscriptYankEnabled.Should().BeFalse("父开关关闭时子开关不可用");

        Environment.SetEnvironmentVariable("JCC_TUI_TRANSCRIPT_SELECT", "1");
        JccFeatureFlags.TuiTranscriptSelectEnabled.Should().BeTrue();
        JccFeatureFlags.TuiTranscriptYankEnabled.Should().BeTrue();
    }

    private static void VerifyWorkspaceFlags() {
        Environment.SetEnvironmentVariable("JCC_TUI_WORKSPACE", "0");
        Environment.SetEnvironmentVariable("JCC_TUI_WORKSPACE_PREVIEW", "1");
        Environment.SetEnvironmentVariable("JCC_TUI_WORKSPACE_SUBAGENT", "1");
        JccFeatureFlags.TuiWorkspaceEnabled.Should().BeFalse();
        JccFeatureFlags.TuiWorkspacePreviewEnabled.Should().BeFalse("父开关关闭时子开关不可用");
        JccFeatureFlags.TuiWorkspaceSubagentEnabled.Should().BeFalse("父开关关闭时子开关不可用");

        Environment.SetEnvironmentVariable("JCC_TUI_WORKSPACE", "1");
        JccFeatureFlags.TuiWorkspaceEnabled.Should().BeTrue();
        JccFeatureFlags.TuiWorkspacePreviewEnabled.Should().BeTrue();
        JccFeatureFlags.TuiWorkspaceSubagentEnabled.Should().BeTrue();
    }
}
