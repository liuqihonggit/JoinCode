namespace NativeTui.Core.Repl;

/// <summary>输入协作态 — 输入缓冲、历史、光标导航、建议器、选择与附件的单一持有者。</summary>
internal sealed class ReplInputCollaborators {
    /// <summary>输入缓冲。</summary>
    public InputBuffer Input { get; set; } = new();

    /// <summary>历史环。</summary>
    public HistoryRing History { get; set; } = new();

    /// <summary>消息光标导航。</summary>
    public MessageCursor CursorNav { get; set; } = new();

    /// <summary>Vim 引擎（null = 未启用）。</summary>
    public VimEngine? VimEngine { get; set; }

    /// <summary>斜杠命令建议器（null = 未挂载）。</summary>
    public SlashSuggester? Suggester { get; set; }

    /// <summary>At 文件建议器（null = 未挂载）。</summary>
    public AtFileSuggester? AtFileSuggester { get; set; }

    /// <summary>Shell 补全器。</summary>
    public ShellCompleter ShellCompleter { get; set; } = new();

    /// <summary>文本选择态。</summary>
    public SelectionState Selection { get; set; } = new();

    /// <summary>附件列表。</summary>
    public AttachmentList Attachments { get; set; } = new();
}

/// <summary>宿主回调 — 剪贴板/选择复制/图片加载/状态行模板/忽略规则等注入点。</summary>
internal sealed class ReplCallbacks {
    /// <summary>复制文本到剪贴板。</summary>
    public Action<string>? CopyToClipboard { get; set; }

    /// <summary>复制选择内容。</summary>
    public Action<string>? CopySelection { get; set; }

    /// <summary>工作区文件加载委托（TASK407 — 宿主注入，Core 零 IO）。</summary>
    public Func<string, WorkspaceFileLoadResult>? WorkspaceFileLoader { get; set; }

    /// <summary>打开外部链接（点击 AI 回复中的超链接）。</summary>
    public Action<string>? OpenUrl { get; set; }

    /// <summary>在外部编辑器中打开工作区文件（点击 AI 回复中的文件路径）。</summary>
    public Action<string>? OpenFile { get; set; }

    /// <summary>从文件加载图片附件。</summary>
    public Func<string, ImageAttachment?>? LoadImageFromFile { get; set; }

    /// <summary>读取剪贴板图片。</summary>
    public Func<Task<ImageAttachment?>>? ReadClipboardImage { get; set; }

    /// <summary>状态行模型名提供者。</summary>
    public Func<string?>? StatusLineModelProvider { get; set; }

    /// <summary>状态行工作目录提供者（TASK418 {cwd}；null = {cwd} 渲染为空 — Core 不读 IO 惯例）。</summary>
    public Func<string?>? StatusLineCwdProvider { get; set; }

    /// <summary>状态行 git 分支提供者（TASK418 {branch}；null/开关关闭 = {branch} 渲染为空）。</summary>
    public Func<string?>? StatusLineBranchProvider { get; set; }

    /// <summary>gitignore 判定。</summary>
    public Func<string, bool>? GitignorePredicate { get; set; }

    /// <summary>TASK416 — 终端背景是否浅色（主题 auto 解析用；null = 未知）。</summary>
    public Func<bool?>? IsLightTerminalBackground { get; set; }

    /// <summary>TASK416 — 用户键位配置文件路径（/reload-tui 重读用；null = 默认路径）。</summary>
    public string? KeybindingConfigPath { get; set; }
}