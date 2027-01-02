namespace JoinCode.Abstractions.Protocol;

/// <summary>
/// 统一协议入口（P1/P7/P8/P11）— 共享 `--jcc-schema`、兄弟 exe 的 `--help`/`--jcc-complete` 与
/// `--jcc-config`/`--jcc-object` 消费面：全部从同一份协议 JSON 投影；开关关闭时返回 false 落回原路径。
/// <para>jcc 宿主的富帮助、动态补全与宿主自有配置/对象存储由宿主既有消费点处理，调用时保持对应开关参数 false。</para>
/// </summary>
public static class ProtocolEntry {
    /// <summary>协议入口参数名。</summary>
    public const string SchemaFlag = "--jcc-schema";
    private const string CompleteFlag = "--jcc-complete";
    private const string HelpLongFlag = "--help";
    private const string HelpShortFlag = "-h";
    private const string HelpFormatFlag = "--help-format";

    /// <summary>
    /// 识别并处理协议入口；返回 true 时 exitCode 即进程退出码。
    /// <paramref name="includeHelpAndCompletion"/> 为 true 时同时处理 `--help`/`-h` 与 `--jcc-complete --path --partial`
    /// （兄弟 exe 一行接入；jcc 宿主保留自身富帮助与动态补全路径）。
    /// <paramref name="includeConfigAndObject"/> 为 true 时同时处理 `--jcc-config`/`--jcc-object`
    /// （兄弟 exe 接入 L0 共享运行时与轻量文件适配；jcc 宿主保留自有存储适配）。
    /// </summary>
    public static bool TryHandle(string[] args, string protocolText, out int exitCode,
        bool includeHelpAndCompletion = false, bool includeConfigAndObject = false) {
        exitCode = 0;
        var hasSchema = Contains(args, SchemaFlag);
        var hasComplete = includeHelpAndCompletion && Contains(args, CompleteFlag);
        var hasHelp = includeHelpAndCompletion && (Contains(args, HelpLongFlag) || Contains(args, HelpShortFlag));
        var hasConfig = includeConfigAndObject && Contains(args, ProtocolConfigRuntime.ConfigFlag);
        var hasObject = includeConfigAndObject && Contains(args, ProtocolObjectRuntime.ObjectFlag);
        if (!hasSchema && !hasComplete && !hasHelp && !hasConfig && !hasObject)
            return false;
        if (!FeatureFlagCatalog.GetBool(JccFeatureFlag.JccProtocol))
            return false;
        if (hasSchema && !FeatureFlagCatalog.GetBool(JccFeatureFlag.JccProtocolSchema))
            return false;
        if (hasComplete && !FeatureFlagCatalog.GetBool(JccFeatureFlag.JccProtocolComplete))
            return false;

        if (hasConfig && FeatureFlagCatalog.GetBool(JccFeatureFlag.JccProtocolConfig)) {
            if (TryParse(protocolText, out var protocol)) {
                var refValidator = new ProtocolFileObjectRefValidator(ProtocolFileObjectStore.Default);
                if (ProtocolConfigRuntime.TryHandle(args, protocol, ProtocolFileConfigStore.Default, refValidator, out exitCode))
                    return true;
            }
        }
        if (hasObject && FeatureFlagCatalog.GetBool(JccFeatureFlag.JccProtocolObject)) {
            if (TryParse(protocolText, out var protocol)) {
                if (ProtocolObjectRuntime.TryHandle(args, protocol, ProtocolFileObjectStore.Default, out exitCode))
                    return true;
            }
        }
        if (hasConfig || hasObject)
            return false;

        var protocolModel = JccProtocolJson.Parse(protocolText);
        if (hasSchema) return HandleSchema(args, protocolModel, out exitCode);
        if (hasComplete) return HandleComplete(args, protocolModel, out exitCode);
        return HandleHelp(args, protocolModel, out exitCode);
    }

    private static bool TryParse(string protocolText, out JccProtocol protocol) {
        try {
            protocol = JccProtocolJson.Parse(protocolText);
            return true;
        } catch (JsonException) {
            protocol = new JccProtocol();
            return false;
        }
    }

    private static bool HandleSchema(string[] args, JccProtocol protocol, out int exitCode) {
        exitCode = 0;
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

    private static bool HandleComplete(string[] args, JccProtocol protocol, out int exitCode) {
        exitCode = 0;
        string? route = null;
        string? partial = null;
        for (var i = 0; i < args.Length; i++) {
            var arg = args[i];
            if (arg == "--path") {
                if (i + 1 >= args.Length) return Fail("--path 缺少值", out exitCode);
                route = args[++i];
            } else if (arg == "--partial") {
                if (i + 1 >= args.Length) return Fail("--partial 缺少值", out exitCode);
                partial = args[++i];
            }
        }
        var outcome = ProtocolCompletion.Complete(
            protocol, route, partial, source => ProtocolDynamicRunner.Resolve(protocol, source));
        foreach (var candidate in outcome.Candidates ?? [])
            Console.Out.WriteLine(candidate);
        return true;
    }

    private static bool HandleHelp(string[] args, JccProtocol protocol, out int exitCode) {
        exitCode = 0;
        var hasSubCommands = (protocol.Root.SubCommands ?? []).Length > 0;
        var routeParts = new List<string>();
        for (var i = 0; i < args.Length; i++) {
            var arg = args[i];
            if (arg is HelpLongFlag or HelpShortFlag)
                continue;
            if (arg == HelpFormatFlag) {
                if (i + 1 >= args.Length) {
                    if (hasSubCommands)
                        return false;
                    return Fail("--help-format 缺少值", out exitCode);
                }
                i++;
                continue;
            }
            routeParts.Add(arg);
        }
        if (routeParts.Count > 0 && !hasSubCommands)
            return false;

        var format = HelpFormat.Text;
        var sawFormat = false;
        for (var i = 0; i < args.Length; i++) {
            if (args[i] != HelpFormatFlag)
                continue;
            sawFormat = true;
            var raw = args[++i];
            if (!ProtocolHelpRenderer.TryParseFormat(raw, out format))
                return Fail("--help-format 取值必须是 text/markdown/man: " + raw, out exitCode);
        }
        if (sawFormat && format != HelpFormat.Text
            && !FeatureFlagCatalog.GetBool(JccFeatureFlag.JccProtocolHelp))
            return Fail("--help-format 非 text 格式需要启用统一协议帮助（JCC_UNIFIED_PROTOCOL_HELP）", out exitCode);

        if (routeParts.Count > 0) {
            var rendered = ProtocolHelpRenderer.RenderCommand(protocol, string.Join(" ", routeParts), format);
            if (rendered is null)
                return false;
            Console.Out.WriteLine(rendered);
            return true;
        }
        Console.Out.WriteLine(ProtocolHelpRenderer.RenderOverview(protocol, format));
        return true;
    }

    private static bool Contains(string[] args, string flag) {
        for (var i = 0; i < args.Length; i++) {
            if (string.Equals(args[i], flag, StringComparison.Ordinal))
                return true;
        }
        return false;
    }

    private static bool Fail(string message, out int exitCode) {
        exitCode = 3;
        Console.Error.WriteLine(message);
        return true;
    }
}
