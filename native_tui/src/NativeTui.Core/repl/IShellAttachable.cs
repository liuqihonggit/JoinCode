namespace NativeTui.Core.Repl;

/// <summary>
/// 「需要外壳引用」的 REPL 引擎装饰器（TASK158）。
/// <para><b>为什么是接口而不是「inner is CommandPickerEngine」</b>：装饰层数是会变的 ——
/// TASK078 在透明化层与选择器层之间插入了澄清层之后，两处按具体类型判断的传播同时失效，
/// <c>CommandPickerEngine._shell</c> 恒为 null，<c>/vendor</c> 与 <c>/model</c> 的选择器再也打不开
/// （命令本身照常执行，所以看起来「没坏」）。按能力传播，下一次插层才不会被同一个坑绊住。</para>
/// <para>用法：<c>new ReplShell(最外层)</c> 之后调一次 <c>最外层.Attach(shell)</c>，
/// 每层先保存外壳再问 <c>inner is IShellAttachable</c> 递归传递。</para>
/// </summary>
public interface IShellAttachable {
    /// <summary>绑定外壳（延迟绑定 — 构造顺序决定的注入通道）。</summary>
    /// <param name="shell">已构造的外壳。</param>
    void Attach(ReplShell shell);
}
