namespace JoinCode.App.Protocol;

/// <summary>
/// 跨 exe 协议发现入口（ADR 0271 / TASK424 P7）— 早期拦截 `--jcc-exes`，枚举同目录已接入协议的兄弟 exe
/// 输出 `DiscoveryListView` JSON。开关 JccProtocolPeer 关闭时返回 null 落回未知参数路径。
/// </summary>
internal static class ProtocolDiscoveryCommand {
    private const string ListFlag = "--jcc-exes";

    /// <summary>识别并处理 --jcc-exes；返回 null 表示未拦截。</summary>
    public static async Task<int?> TryHandleAsync(string[] args) {
        if (Array.IndexOf(args, ListFlag) < 0)
            return null;
        if (!JccFeatureFlags.JccProtocolEnabled || !JccFeatureFlags.JccProtocolPeerEnabled)
            return null;
        var host = ProtocolRuntime.Model;
        var peers = await ProtocolDiscoveryRunner.DiscoverAsync(host).ConfigureAwait(false);
        Console.Out.WriteLine(JccProtocolJson.Serialize(ProtocolDiscoveryProjector.Project(host, peers)));
        return (int)ExitCode.Success;
    }
}
