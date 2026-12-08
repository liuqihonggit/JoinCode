namespace NativeTui.Core.Repl.Vim;

/// <summary>
/// vim motion — 基准 src/vim/motions.ts:30-67 applySingleMotion 的 switch 全集
///（h l j k gj gk w b e W B E 0 ^ $ G）+ gg（transitions.ts:398-416 fromG 分支，linewise 判定 motions.ts:81）。
/// 枚举成员注释标注对应按键；键→枚举解析见 <see cref="VimMotions.TryResolveSimpleKey"/>（SIMPLE_MOTIONS 14 键，
/// types.ts:135-149 —— gj/gk/G/gg 不在 SIMPLE_MOTIONS，经 g 前缀状态或独立分支进入）。
/// </summary>
public enum VimMotion
{
    /// <summary>非 motion 占位 — lineOp（dd/cc/yy）的 dot-repeat 记录用：
    /// 基准 executeLineOp 记 motion: op[0]（'d'/'c'/'y'，operators.ts:165），重放走 resolveMotion 不识别 → 无操作；
    /// C# 侧用 None 等价占位，Resolve(None) 原地不动（对齐基准 dd. 为 noop 的实际行为）。</summary>
    None,

    /// <summary>h：光标左移一个 grapheme（Cursor.ts:301-309 left）。</summary>
    CharLeft,

    /// <summary>l：光标右移一个 grapheme（Cursor.ts:311-319 right）。</summary>
    CharRight,

    /// <summary>j：下一逻辑行同列（短行钳制行尾 + grapheme 边界对齐，Cursor.ts:533-553 downLogicalLine）。</summary>
    LineDown,

    /// <summary>k：上一逻辑行同列（首行回 0，Cursor.ts:511-531 upLogicalLine）。</summary>
    LineUp,

    /// <summary>gj：下一视觉（折行）行同显示列（Cursor.ts:377-408 down — 需折行宽度）。</summary>
    VisualLineDown,

    /// <summary>gk：上一视觉行同显示列（Cursor.ts:353-375 up）。</summary>
    VisualLineUp,

    /// <summary>w：下一 vim 词首（词=字母数字下划线串或标点串，跨空白，Cursor.ts:658-689 nextVimWord）。</summary>
    WordForward,

    /// <summary>b：前一 vim 词首（Cursor.ts:737-772 prevVimWord）。</summary>
    WordBack,

    /// <summary>e：当前/下一 vim 词尾（光标落词尾字符上，Cursor.ts:691-735 endOfVimWord）。</summary>
    WordEnd,

    /// <summary>W：下一大词首（大词=非空白连续段，Cursor.ts:774-786 nextWORD）。</summary>
    BigWordForward,

    /// <summary>B：前一大词首（Cursor.ts:821-843 prevWORD）。</summary>
    BigWordBack,

    /// <summary>E：当前/下一大词尾（Cursor.ts:788-819 endOfWORD）。</summary>
    BigWordEnd,

    /// <summary>0：当前逻辑行行首（Cursor.ts:499-501 startOfLogicalLine）。</summary>
    LineStart,

    /// <summary>^：当前逻辑行首个非空白（Cursor.ts:503-509 firstNonBlankInLogicalLine）。</summary>
    FirstNonBlank,

    /// <summary>$：当前逻辑行行尾（光标落 \n 位或文末 — 基准 endOfLogicalLine 语义，Cursor.ts:495-497）。</summary>
    LineEnd,

    /// <summary>G：末行行首（count&gt;1 时第 N 行行首 — 独立分支处理，transitions.ts:146-158；
    /// operator 变体 operators.ts:524-539）。</summary>
    BufferEnd,

    /// <summary>gg：首行行首（count&gt;1 时第 N 行行首，transitions.ts:398-416；operator 变体 operators.ts:541-556）。</summary>
    FirstLine,
}
