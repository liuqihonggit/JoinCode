namespace JoinCode.App.Protocol;

/// <summary>
/// JCC 统一协议补全入口（ADR 0271 / TASK424 P4）— 早期拦截 <c>--jcc-complete --path &lt;路径&gt; --partial &lt;前缀&gt;</c>，
/// 从协议模型输出候选（每行一个）；动态候选源超时/拒绝只降级不阻断，exit 0。
/// 开关 <c>JccProtocol</c> / <c>JccProtocolComplete</c> 关闭时返回 null，落回原参数解析路径。
/// </summary>
internal static class ProtocolCompletionCommand {
    private const string CompleteFlag = "--jcc-complete";

    /// <summary>识别并处理协议补全入口；返回 null 表示未拦截，否则返回进程退出码。</summary>
    public static async Task<int?> TryHandleAsync(string[] args) {
        if (Array.IndexOf(args, CompleteFlag) < 0)
            return null;
        if (!JccFeatureFlags.JccProtocolEnabled || !JccFeatureFlags.JccProtocolCompleteEnabled)
            return null;

        string? route = null;
        string? partial = null;
        string? targetExe = null;
        for (var i = 0; i < args.Length; i++) {
            var arg = args[i];
            if (arg == "--path") {
                if (i + 1 >= args.Length)
                    return Fail("--path 缺少值");
                route = args[++i];
            } else if (arg == "--partial") {
                if (i + 1 >= args.Length)
                    return Fail("--partial 缺少值");
                partial = args[++i];
            } else if (arg == "--exe") {
                if (i + 1 >= args.Length)
                    return Fail("--exe 缺少值");
                targetExe = args[++i];
            }
        }

        var protocol = ProtocolRuntime.Model;
        if (!string.IsNullOrEmpty(targetExe) && !string.Equals(targetExe, protocol.Exe.Name, StringComparison.OrdinalIgnoreCase)) {
            if (!JccFeatureFlags.JccProtocolPeerEnabled)
                return Fail("--exe 需要启用 JccProtocolPeer");
            var peer = await ProtocolDiscoveryRunner.LoadPeerProtocolAsync(protocol, targetExe).ConfigureAwait(false);
            if (peer is null) {
                Console.Error.WriteLine("无法发现目标 exe 协议: " + targetExe);
                return (int)ExitCode.Success;
            }
            return await CompleteAsync(peer, route, partial, null).ConfigureAwait(false);
        }
        return await CompleteAsync(
            protocol, route, partial, source => DynamicCompletionRunner.ResolveAsync(protocol, source)).ConfigureAwait(false);
    }

    private static async Task<int> CompleteAsync(
        JccProtocol protocol, string? route, string? partial, Func<DynamicSource, Task<CompletionOutcome>>? dynamicResolver) {
        var outcome = await ProtocolCompletion.CompleteAsync(protocol, route, partial, dynamicResolver).ConfigureAwait(false);
        foreach (var candidate in outcome.Candidates ?? [])
            Console.Out.WriteLine(candidate);
        return (int)ExitCode.Success;
    }

    private static int Fail(string message) {
        Console.Error.WriteLine(message);
        return (int)ExitCode.ArgumentParseError;
    }
}
