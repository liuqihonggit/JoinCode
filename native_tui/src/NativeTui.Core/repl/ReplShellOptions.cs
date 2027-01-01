namespace NativeTui.Core.Repl;

/// <summary>
/// ReplShell 可选构造参数聚合 — 把 36 个平铺构造参数收敛为单一 options 对象。
/// <para>默认值与历史构造函数保持一致；null 表示使用默认/不启用该能力。</para>
/// </summary>
public sealed record ReplShellOptions {
    /// <summary>是否内联渲染（false = 备用屏）。</summary>
    public bool Inline { get; init; } = true;

    /// <summary>初始滚动消息。</summary>
    public IReadOnlyList<IScrollItem>? SeedMessages { get; init; }

    /// <summary>斜杠命令候选。</summary>
    public IReadOnlyList<CommandSuggestion>? Commands { get; init; }

    /// <summary>代码高亮器。</summary>
    public ICodeHighlighter? CodeHighlighter { get; init; }

    /// <summary>终端尺寸来源。</summary>
    public ITerminalSizeSource? SizeSource { get; init; }

    /// <summary>剪贴板写入委托。</summary>
    public Action<string>? Clipboard { get; init; }

    /// <summary>主题名。</summary>
    public string? ThemeName { get; init; }

    /// <summary>命令使用记忆。</summary>
    public CommandUsageMemory? CommandUsage { get; init; }

    /// <summary>工作区根目录（@ 文件补全）。</summary>
    public string? WorkspaceRoot { get; init; }

    /// <summary>停止任务回调。</summary>
    public Action<string, string>? OnStopTask { get; init; }

    /// <summary>认证结算回调（TASK188 — /login 等认证命令结束后触发宿主刷新；null = 不刷新）。</summary>
    public Action<bool>? OnAuthSettled { get; init; }

    /// <summary>流式 markdown 投影器。</summary>
    public IStreamingMarkdownProjector? StreamingProjector { get; init; }

    /// <summary>保存主题异步委托。</summary>
    public Func<string, Task>? SaveThemeAsync { get; init; }

    /// <summary>外部编辑器启动委托。</summary>
    public Func<string, Task<string?>>? LaunchExternalEditor { get; init; }

    /// <summary>输入泵。</summary>
    public IInputPump? InputPump { get; init; }

    /// <summary>保存导出异步委托。</summary>
    public Func<string, Task<string?>>? SaveExportAsync { get; init; }

    /// <summary>搜索来源。</summary>
    public ISearchSource? SearchSource { get; init; }

    /// <summary>终端状态协调器。</summary>
    public TerminalStatusCoordinator? TerminalStatus { get; init; }

    /// <summary>键位表。</summary>
    public KeybindingProfile? Keybindings { get; init; }

    /// <summary>issue 所属 owner/repo。</summary>
    public string? IssueOwnerRepo { get; init; }

    /// <summary>shell 超时秒数。</summary>
    public int ShellTimeoutSeconds { get; init; } = 120;

    /// <summary>备用屏控制器。</summary>
    public AlternateScreenController? AlternateScreen { get; init; }

    /// <summary>选区状态。</summary>
    public SelectionState? Selection { get; init; }

    /// <summary>选中即复制委托。</summary>
    public Action<string>? CopySelection { get; init; }

    /// <summary>在系统浏览器中打开外部链接委托（点击 AI 回复中的超链接时触发）。</summary>
    public Action<string>? OpenUrl { get; init; }

    /// <summary>在外部编辑器中打开工作区文件委托（点击 AI 回复中的文件路径时触发）。</summary>
    public Action<string>? OpenFile { get; init; }

    /// <summary>空闲返回分钟阈值。</summary>
    public int? IdleReturnThresholdMinutes { get; init; }

    /// <summary>空闲返回 token 阈值。</summary>
    public long? IdleReturnTokenThreshold { get; init; }

    /// <summary>图片文件读取委托。</summary>
    public Func<string, ImageAttachment?>? LoadImageFromFile { get; init; }

    /// <summary>vim 编辑模式开关。</summary>
    public bool VimMode { get; init; }

    /// <summary>滚轮加速度基础步长。</summary>
    public double? WheelBaseLines { get; init; }

    /// <summary>剪贴板图片读取委托。</summary>
    public Func<Task<ImageAttachment?>>? ReadClipboardImage { get; init; }

    /// <summary>状态栏模板。</summary>
    public string? StatusLineTemplate { get; init; }

    /// <summary>状态栏对齐方式（默认 Right = 旧行为右对齐）。</summary>
    public StatusLineAlign StatusLineAlignment { get; init; } = StatusLineAlign.Right;

    /// <summary>TASK417 — 启动常驻页脚提示（种子时落到 footer 右下 dim 静态通知槽，如「配置 /config · 配置地图 /config guide」；null = 不显示）。</summary>
    public string? FooterHint { get; init; }

    /// <summary>状态栏模型提供者。</summary>
    public Func<string?>? StatusLineModelProvider { get; init; }

    /// <summary>状态栏工作目录提供者（TASK418 {cwd}；null = 空）。</summary>
    public Func<string?>? StatusLineCwdProvider { get; init; }

    /// <summary>状态栏 git 分支提供者（TASK418 {branch}；null = 空）。</summary>
    public Func<string?>? StatusLineBranchProvider { get; init; }

    /// <summary>默认 shell 名。</summary>
    public string? DefaultShell { get; init; }

    /// <summary>gitignore 判定委托。</summary>
    public Func<string, bool>? GitignorePredicate { get; init; }

    /// <summary>shell 补全器。</summary>
    public ShellCompleter? ShellCompleter { get; init; }

    /// <summary>流式预览门控（null = 按平台/环境判定）。</summary>
    public bool? AllowStreamingText { get; init; }

    /// <summary>kitty 键盘协议。</summary>
    public bool KittyKeyboard { get; init; }

    /// <summary>斜杠命令参数补全总开关（TASK407 — 别名解析 + 多 token 二级/动态值域；false = 旧行为）。</summary>
    public bool SlashArgumentCompletion { get; init; }

    /// <summary>斜杠命令参数补全-回车按原文执行子开关（TASK407 — 仅方向键选中行后 Enter 接受选中行；需总开关开启）。</summary>
    public bool SlashArgumentEnterTyped { get; init; }

    /// <summary>输入区撤销重做总开关（TASK407 — 非 Vim 输入区 Ctrl+Shift+Z 重做 + 撤销/重做附件恢复）。</summary>
    public bool ComposerUndoRedo { get; init; }

    /// <summary>输入区撤销重做-附件恢复子开关（TASK407 — 需总开关开启）。</summary>
    public bool ComposerUndoAttachments { get; init; }

    /// <summary>Vim 扩展键总开关（TASK407 — X 删前字符 / S 整行替换，Codex 0.177）。</summary>
    public bool VimExtraBindings { get; init; }

    /// <summary>Vim 扩展键-重做子开关（TASK407 — NORMAL 模式 Ctrl+R 重做；需总开关开启）。</summary>
    public bool VimRedoKey { get; init; }

    /// <summary>TUI 专注模式总开关（TASK407 — Ctrl+X o 隐藏辅助面板聚焦对话，Codex 0.179）。</summary>
    public bool TuiFocusMode { get; init; }

    /// <summary>TUI 专注模式-隐藏辅助面板子开关（TASK407 — 需总开关开启）。</summary>
    public bool TuiFocusHidePanels { get; init; }

    /// <summary>TASK416 — 终端背景是否浅色（宿主经 OSC 11 探测；主题 auto 按此解析，null = 未知回退按小时）。</summary>
    public Func<bool?>? IsLightTerminalBackground { get; init; }

    /// <summary>TASK416 — /reload-tui 主题重读委托：宿主重读 theme 设置并重新探测终端背景，
    /// 返回解析后的主题名（light/dark 等）或 null = 不变（未连接引擎/开关关闭）。</summary>
    public Func<Task<string?>>? ReloadTuiAsync { get; init; }

    /// <summary>TASK416 — 用户键位配置文件路径（/reload-tui 重新加载用；null = KeybindingLoader 默认 ~/.jcc/keybindings.json）。</summary>
    public string? KeybindingConfigPath { get; init; }

    /// <summary>transcript 选择模式总开关（TASK407 — Ctrl+X [ 进入 hjkl/v/V/y 选区复制，Codex 0.179）。</summary>
    public bool TuiTranscriptSelect { get; init; }

    /// <summary>transcript 选择模式-复制子开关（TASK407 — y/Y 写入剪贴板；需总开关开启，关闭时只移动不复制）。</summary>
    public bool TuiTranscriptYank { get; init; }

    /// <summary>TUI 多栏工作区总开关（TASK407 — 右侧分栏文档/代码/图片预览 + 子代理转录）。</summary>
    public bool TuiWorkspace { get; init; }

    /// <summary>TUI 工作区-文件预览子开关（TASK407 — 需总开关开启）。</summary>
    public bool TuiWorkspacePreview { get; init; }

    /// <summary>TUI 工作区-子代理转录子开关（TASK407 — 需总开关开启）。</summary>
    public bool TuiWorkspaceSubagent { get; init; }

    /// <summary>工作区文件加载委托（TASK407 — 宿主读文件/解码 PNG；null = 预览能力未接入）。</summary>
    public Func<string, WorkspaceFileLoadResult>? WorkspaceFileLoader { get; init; }
}