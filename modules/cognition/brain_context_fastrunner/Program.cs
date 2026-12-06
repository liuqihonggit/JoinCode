namespace Brain.Context.FastRunner;

/// <summary>
/// 开发期高频反馈宿主入口；用例清单由 FastCase.Generator 扫描测试源码生成。
/// 预算口径见 ADR 0186：单用例冷启动 p95 ≤ 2s。
/// </summary>
internal static class Program {
    private static int Main(string[] args) =>
        JoinCode.FastRunnerHosting.FastRunnerHost.Run(args, FastCaseRegistry.All);
}