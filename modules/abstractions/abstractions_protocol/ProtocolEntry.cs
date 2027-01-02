namespace JoinCode.Abstractions.Protocol;

/// <summary>
/// 统一协议入口（P7）— 任意 exe 的共享 `--jcc-schema` 实现：解析 `--path`/`--depth`/
/// `--jcc-protocol-version`，版本协商与投影全部走同一份协议 JSON；开关关闭时返回 false 落回原路径。
/// </summary>
public static class ProtocolEntry {
    /// <summary>协议入口参数名。</summary>
    public const string SchemaFlag = "--jcc-schema";

    /// <summary>识别并处理 `--jcc-schema`；返回 true 时 exitCode 即进程退出码。</summary>
    public static bool TryHandle(string[] args, string protocolText, out int exitCode) {
        exitCode = 0;
        if (Array.IndexOf(args, SchemaFlag) < 0)
            return false;
        if (!FeatureFlagCatalog.GetBool(JccFeatureFlag.JccProtocol)
            || !FeatureFlagCatalog.GetBool(JccFeatureFlag.JccProtocolSchema))
            return false;

        string? route = null;
        int? maxDepth = null;
        string? requestedVersion = null;
        for (var i = 0; i < args.Length; i++) {
            var arg = args[i];
            if (arg == "--path") {
                if (i + 1 >= args.Length) return Fail("--path 缺少值", out exitCode);
                route = args[++i];
            } else if (arg == "--depth") {
                if (i + 1 >= args.Length) return Fail("--depth 缺少值", out exitCode);
                if (!int.TryParse(args[i + 1], out var parsed) || parsed < 0)
                    return Fail("--depth 必须是非负整数: " + args[i + 1], out exitCode);
                maxDepth = parsed;
                i++;
            } else if (arg == "--jcc-protocol-version") {
                if (i + 1 >= args.Length) return Fail("--jcc-protocol-version 缺少值", out exitCode);
                requestedVersion = args[++i];
            }
        }

        var protocol = JccProtocolJson.Parse(protocolText);
        var negotiation = ProtocolNegotiation.Negotiate(protocol.ProtocolVersion, requestedVersion);
        if (!string.IsNullOrEmpty(negotiation.Error))
            return Fail(negotiation.Error, out exitCode);
        if (!string.IsNullOrEmpty(negotiation.Warning))
            Console.Error.WriteLine(negotiation.Warning);
        var result = SchemaProjection.Select(protocol, route, maxDepth);
        if (!result.Success || result.Protocol is null)
            return Fail(result.Error ?? "协议投影失败", out exitCode);
        Console.Out.WriteLine(JccProtocolJson.Serialize(result.Protocol));
        return true;
    }

    private static bool Fail(string message, out int exitCode) {
        exitCode = 3;
        Console.Error.WriteLine(message);
        return true;
    }
}
