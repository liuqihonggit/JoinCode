namespace JoinCode.App.Protocol;

/// <summary>
/// JCC 统一协议补全入口（ADR 0271 / TASK422 P4）— 早期拦截 <c>--jcc-complete --path &lt;路径&gt; --partial &lt;前缀&gt;</c>，
/// 从协议模型输出候选（每行一个）；动态候选源超时/拒绝只降级不阻断，exit 0。
/// 开关 <c>JccProtocol</c> / <c>JccProtocolComplete</c> 关闭时返回 false，落回原参数解析路径。
/// </summary>
internal static class ProtocolCompletionCommand {
    private const string CompleteFlag = "--jcc-complete";

    /// <summary>识别并处理协议补全入口；返回 true 时 <paramref name="exitCode"/> 即进程退出码。</summary>
    public static bool TryHandle(string[] args, out int exitCode) {
        exitCode = 0;
        if (Array.IndexOf(args, CompleteFlag) < 0)
            return false;
        if (!JccFeatureFlags.JccProtocolEnabled || !JccFeatureFlags.JccProtocolCompleteEnabled)
            return false;

        string? route = null;
        string? partial = null;
        for (var i = 0; i < args.Length; i++) {
            var arg = args[i];
            if (arg == "--path") {
                if (i + 1 >= args.Length)
                    return Fail("--path 缺少值", out exitCode);
                route = args[++i];
            } else if (arg == "--partial") {
                if (i + 1 >= args.Length)
                    return Fail("--partial 缺少值", out exitCode);
                partial = args[++i];
            }
        }

        var protocol = ProtocolRuntime.Model;
        var outcome = ProtocolCompletion.Complete(protocol, route, partial, source => DynamicCompletionRunner.Resolve(protocol, source));
        foreach (var candidate in outcome.Candidates ?? [])
            Console.Out.WriteLine(candidate);
        exitCode = (int)ExitCode.Success;
        return true;
    }

    private static bool Fail(string message, out int exitCode) {
        exitCode = (int)ExitCode.ArgumentParseError;
        Console.Error.WriteLine(message);
        return true;
    }
}
