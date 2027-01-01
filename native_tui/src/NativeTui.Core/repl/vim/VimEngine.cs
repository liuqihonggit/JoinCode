namespace NativeTui.Core.Repl.Vim;

/// <summary>
/// vim 编辑模式纯逻辑引擎 — 基准 src/vim/{types,motions,operators,textObjects,transitions}.ts 四模块 +
/// src/hooks/useVimInput.ts 消费层的合并收敛体（状态机 + 镜像 + 效果产出）。
/// 职责边界：
/// ① 引擎自持文本镜像与光标偏移（全文 char 偏移 0..len，与 InputBuffer.CursorCol 同构），
/// 不触碰 InputBuffer — 宿主经 <see cref="Sync"/> 回写镜像、经 <see cref="HandleKey"/> 返回的
/// <see cref="VimEffect"/> 接线（PassThrough 转发原键 / ApplyText 写回 / EnterInsert 切形态 / UndoRequested 委托）；
/// ② INSERT 模式不编辑文本 — 透传原键给宿主（基准 useVimInput.ts:184-227），引擎仅跟踪 insertedText
/// 供 dot-repeat；NORMAL 模式按键驱动命令状态机（基准 transitions.ts）；
/// ③ 模式仅 Insert/Normal 两态（基准 textInputTypes.ts:222），无 Visual/Replace 模式。
/// 键模型复用 KeyPress（对齐基准 ink 的 (input, key) 二元组语义）。
/// </summary>
public sealed partial class VimEngine
{
    private VimMode _mode = VimMode.Insert; // 基准 createInitialVimState 返回 INSERT（types.ts:188-190）
    private VimCommand _command = VimCommand.Idle();
    private readonly VimRegister _register = new();
    private VimRecordedChange? _lastChange;
    private VimLastFind? _lastFind;
    private string _text = string.Empty;
    private int _offset;
    private string _insertedText = string.Empty;

    /// <summary>创建空文本引擎（INSERT 起步 — 对齐基准初始态）。</summary>
    public VimEngine()
    {
    }

    /// <summary>创建指定镜像的引擎（测试/恢复用）。</summary>
    /// <param name="text">初始文本镜像。</param>
    /// <param name="offset">初始光标偏移（钳制到文本界）。</param>
    /// <param name="mode">初始模式（默认 Insert — 基准初始态）。</param>
    public VimEngine(string text, int offset, VimMode mode = VimMode.Insert)
    {
        _text = text ?? string.Empty;
        _offset = Math.Clamp(offset, 0, _text.Length);
        _mode = mode;
    }

    /// <summary>工厂：指定文本/光标/模式。</summary>
    public static VimEngine Of(string text, int offset, VimMode mode = VimMode.Insert) =>
        new(text, offset, mode);

    /// <summary>当前模式（INSERT/NORMAL）。</summary>
    public VimMode Mode => _mode;

    /// <summary>光标偏移（文本内 0..len — 与 InputBuffer.CursorCol 同构）。</summary>
    public int Cursor => _offset;

    /// <summary>文本镜像（引擎侧真身 — NORMAL 编辑直接改写，INSERT 透传经 Sync 回写）。</summary>
    public string Text => _text;

    /// <summary>模式指示串 — 基准仅 INSERT 显示 "-- INSERT --"（PromptInputFooterLeftSide.tsx:191，dim 色）；NORMAL 为空串。</summary>
    public string StatusLine => _mode == VimMode.Insert ? "-- INSERT --" : string.Empty;

    /// <summary>NORMAL 命令状态机当前状态（pending operator/count 等观察口）。</summary>
    public VimCommand Command => _command;

    /// <summary>无名寄存器（yank/paste 数据通道）。</summary>
    public VimRegister Register => _register;

    /// <summary>INSERT 期间累计键入文本（dot-repeat insert 记录源 — Esc 时落账）。</summary>
    public string InsertedText => _insertedText;

    /// <summary>最近一次查找记忆（;/, 重复源）。</summary>
    public VimLastFind? LastFind => _lastFind;

    /// <summary>最近一次变更记录（dot-repeat 源）。</summary>
    public VimRecordedChange? LastChange => _lastChange;

    /// <summary>视觉行折行内容宽（gj/gk 用 — 对齐基准 columns 折行语义；宿主接终端宽-PromptWidth）。</summary>
    public int WrapWidth { get; set; } = 80;

    /// <summary>Vim 扩展键总开关（TASK407 — X 删前字符 / S 整行替换，Codex 0.177；默认关闭保持旧行为）。</summary>
    public bool ExtraBindings { get; set; }

    /// <summary>NORMAL 模式 Ctrl+R 重做开关（TASK407 — 需同时开启 <see cref="ExtraBindings"/>；默认关闭）。</summary>
    public bool RedoEnabled { get; set; }

    /// <summary>
    /// 宿主回写镜像 — INSERT 透传键经 InputBuffer 实际编辑后，宿主把结果同步回引擎
    ///（基准 useVimInput 的 text/offset 即 props.value/textInput.offset，每次按键实时读宿主真身；
    /// C# 引擎持镜像，Sync 是宿主真身 → 镜像的通道）。
    /// </summary>
    /// <param name="text">宿主当前文本。</param>
    /// <param name="offset">宿主当前光标偏移。</param>
    public void Sync(string text, int offset)
    {
        _text = text ?? string.Empty;
        _offset = Math.Clamp(offset, 0, _text.Length);
    }

    /// <summary>
    /// 处理按键 — 基准 useVimInput.ts:175-295 handleVimInput 的纯逻辑化：
    /// Ctrl 任意模式透传（184-187）；Esc 切 NORMAL/取消 pending（192-201）；Enter 任意模式透传（204-207）；
    /// INSERT 跟踪 insertedText 后透传（209-229）；NORMAL idle 方向键透传历史导航（235-243）；
    /// 其余 NORMAL 键方向键/退格映射 motion 后进命令状态机（264-286）。
    /// </summary>
    /// <param name="key">解析后的按键事件。</param>
    /// <returns>接线效果序列（宿主按序执行；PassThrough 处理后需 Sync 回镜像）。</returns>
    public IReadOnlyList<VimEffect> HandleKey(KeyPress key)
    {
        var effects = new List<VimEffect>();

        if (key.Ctrl)
        {
            if (_mode == VimMode.Normal && RedoEnabled && key.Kind == KeyKind.Char
                && string.Equals(key.Input, "r", StringComparison.OrdinalIgnoreCase))
            {
                effects.Add(VimEffect.Redo());
                return effects;
            }

            effects.Add(VimEffect.Pass(key)); // 基准 184-187：ctrl 快捷两模式都走宿主 base handler
            return effects;
        }

        if (key.Kind == KeyKind.Escape)
        {
            HandleEscape(effects);
            return effects;
        }

        if (key.Kind == KeyKind.Return)
        {
            effects.Add(VimEffect.Pass(key)); // 基准 204-207：Enter 允许 NORMAL 模式直接提交
            return effects;
        }

        if (_mode == VimMode.Insert)
        {
            TrackInsertedText(key); // 基准 209-229：dot-repeat 跟踪
            effects.Add(VimEffect.Pass(key));
            return effects;
        }

        // NORMAL idle 下方向键委托宿主（历史导航回退 — 基准 235-243）
        if (_command.Kind == VimCommandKind.Idle
            && key.Kind is KeyKind.UpArrow or KeyKind.DownArrow or KeyKind.LeftArrow or KeyKind.RightArrow)
        {
            effects.Add(VimEffect.Pass(key));
            return effects;
        }

        var input = MapNormalInput(key);
        var (next, executed) = Transition(_command, input, effects);

        // execute 可能已切 INSERT（enterInsert）— 此时命令状态由 EnterInsert 重置，不再覆盖（基准 279-286）
        if (_mode == VimMode.Normal)
        {
            if (next is { } command)
            {
                _command = command;
            }
            else if (executed)
            {
                _command = VimCommand.Idle();
            }
        }

        return effects;
    }
}
