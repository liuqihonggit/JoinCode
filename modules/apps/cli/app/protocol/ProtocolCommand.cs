namespace JoinCode.App.Protocol;

/// <summary>
/// JCC 统一协议入口（ADR 0271 / TASK422 P1）— 早期拦截 <c>--jcc-schema</c>，输出 jcc.yaml 生成的协议 JSON。
/// <para>必须早于 <c>CliArgParser.Parse</c> 与子命令路由：协议入口不属于既有 <c>CliArg</c> 参数表。
/// 开关 <c>JccProtocol</c> / <c>JccProtocolSchema</c> 关闭时返回 false，行为落回改造前路径。</para>
/// </summary>
internal static class ProtocolCommand {
    private const string SchemaFlag = "--jcc-schema";

    /// <summary>识别并处理协议参数；返回 true 时 <paramref name="exitCode"/> 即进程退出码。</summary>
    public static bool TryHandle(string[] args, out int exitCode) {
        exitCode = 0;
        if (Array.IndexOf(args, SchemaFlag) < 0)
            return false;
        if (!JccFeatureFlags.JccProtocolEnabled || !JccFeatureFlags.JccProtocolSchemaEnabled)
            return false;

        string? route = null;
        int? maxDepth = null;
        for (var i = 0; i < args.Length; i++) {
            var arg = args[i];
            if (arg == "--path") {
                if (i + 1 >= args.Length)
                    return Fail("--path 缺少值", out exitCode);
                route = args[++i];
            } else if (arg == "--depth") {
                if (i + 1 >= args.Length)
                    return Fail("--depth 缺少值", out exitCode);
                if (!int.TryParse(args[i + 1], out var parsed) || parsed < 0)
                    return Fail("--depth 必须是非负整数: " + args[i + 1], out exitCode);
                maxDepth = parsed;
                i++;
            }
        }

        var protocol = JccProtocolJson.Parse(JccProtocolDocument.ProtocolText);
        var result = SchemaProjection.Select(protocol, route, maxDepth);
        if (!result.Success || result.Protocol is null)
            return Fail(result.Error ?? "协议投影失败", out exitCode);

        Console.Out.WriteLine(JccProtocolJson.Serialize(result.Protocol));
        exitCode = (int)ExitCode.Success;
        return true;
    }

    private static bool Fail(string message, out int exitCode) {
        exitCode = (int)ExitCode.ArgumentParseError;
        Console.Error.WriteLine(message);
        return true;
    }
}
