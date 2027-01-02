namespace JoinCode.App.Protocol;

/// <summary>
/// JCC 统一协议配置入口（ADR 0271 / TASK422 P5）— 早期拦截 <c>--jcc-config</c>：
/// 读取配置空间有效值+来源（层级/文件/行号，敏感项脱敏），或 <c>--set key=value</c> 在 capability 允许时写入并返回 diff。
/// </summary>
internal static class ProtocolConfigCommand {
    private const string ConfigFlag = "--jcc-config";
    private const string WriteCapability = "config-write";

    /// <summary>识别并处理协议参数；返回 true 时 <paramref name="exitCode"/> 即进程退出码。</summary>
    public static bool TryHandle(string[] args, out int exitCode) {
        exitCode = 0;
        if (Array.IndexOf(args, ConfigFlag) < 0)
            return false;
        if (!JccFeatureFlags.JccProtocolEnabled || !JccFeatureFlags.JccProtocolConfigEnabled)
            return false;

        string? key = null;
        string? setArg = null;
        string? layerName = null;
        for (var i = 0; i < args.Length; i++) {
            var arg = args[i];
            if (arg == "--key") {
                if (i + 1 >= args.Length) return Fail("--key 缺少值", out exitCode);
                key = args[++i];
            } else if (arg == "--set") {
                if (i + 1 >= args.Length) return Fail("--set 缺少值", out exitCode);
                setArg = args[++i];
            } else if (arg == "--layer") {
                if (i + 1 >= args.Length) return Fail("--layer 缺少值", out exitCode);
                layerName = args[++i];
            }
        }

        var protocol = ProtocolRuntime.Model;
        var layers = ProtocolConfigStore.ResolveLayers(protocol);
        if (setArg is not null) {
            if (key is not null) return Fail("--set 与 --key 不能同时使用", out exitCode);
            return ExecuteSet(protocol, layers, setArg, layerName, out exitCode);
        }
        if (key is not null) {
            var entry = ProtocolConfigProjector.FindEntry(protocol, key);
            if (entry is null) return Fail("未知配置 key: " + key, out exitCode);
            var view = ProtocolConfigProjector.ProjectEntry(entry, e => ResolveEffective(layers, e));
            Console.Out.WriteLine(JccProtocolJson.Serialize(new ConfigListView { Name = protocol.Exe.Name, Entries = [view] }));
            return true;
        }
        var list = ProtocolConfigProjector.Project(protocol, e => ResolveEffective(layers, e));
        Console.Out.WriteLine(JccProtocolJson.Serialize(list));
        return true;
    }

    private static bool ExecuteSet(
        JccProtocol protocol, ProtocolConfigLayerFile[] layers, string setArg, string? layerName, out int exitCode) {
        exitCode = 0;
        if (!HasCapability(protocol, WriteCapability))
            return Fail($"当前 exe 未声明 {WriteCapability} 能力，拒绝写入配置", out exitCode);
        var eq = setArg.IndexOf('=', StringComparison.Ordinal);
        if (eq <= 0) return Fail("--set 需要 key=value 形式", out exitCode);
        var key = setArg[..eq];
        var raw = setArg[(eq + 1)..];
        var entry = ProtocolConfigProjector.FindEntry(protocol, key);
        if (entry is null) return Fail("未知配置 key: " + key, out exitCode);
        if (entry.IsSensitive) return Fail("敏感配置项禁止命令行回写: " + key, out exitCode);
        if (!ProtocolConfigProjector.TryNormalizeValue(entry, raw, out var normalized, out var valueError))
            return Fail(valueError, out exitCode);

        var targetName = string.IsNullOrWhiteSpace(layerName) ? "user" : layerName;
        var target = layers.FirstOrDefault(l => string.Equals(l.Layer.Name, targetName, StringComparison.OrdinalIgnoreCase));
        if (target is null) {
            var names = string.Join("/", layers.Where(static l => l.Layer.Writable).Select(static l => l.Layer.Name));
            return Fail($"未知配置层级: {targetName}（可写层级: {names}）", out exitCode);
        }
        if (!target.Layer.Writable || target.File is null)
            return Fail($"配置层级不可写或不可用: {targetName}", out exitCode);

        var before = ProtocolConfigProjector.ProjectEntry(entry, e => ResolveEffective(layers, e));
        int line;
        try {
            line = ProtocolConfigStore.WriteValue(target.File, entry.Key, normalized, entry.Type);
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) {
            return Fail("写入配置失败: " + ex.Message, out exitCode);
        }
        var after = ProtocolConfigProjector.ProjectEntry(entry, e => ResolveEffective(layers, e));
        var diff = new ConfigSetDiff {
            Name = protocol.Exe.Name,
            Key = entry.Key,
            Layer = target.Layer.Name,
            File = target.File,
            Line = line,
            Before = before.Value,
            After = after.Value,
            Changed = !string.Equals(before.Value, after.Value, StringComparison.Ordinal),
        };
        Console.Out.WriteLine(JccProtocolJson.Serialize(diff));
        return true;
    }

    private static ResolvedConfigValue? ResolveEffective(ProtocolConfigLayerFile[] layers, ConfigEntry entry) {
        ResolvedConfigValue? winner = null;
        var winnerRank = int.MinValue;
        foreach (var layer in layers) {
            if (layer.File is null) continue;
            var hit = ProtocolConfigStore.TryRead(layer.File, entry.Key);
            if (hit is null) continue;
            if (winner is null || layer.Layer.Rank >= winnerRank) {
                winnerRank = layer.Layer.Rank;
                winner = new ResolvedConfigValue {
                    Value = hit.Value,
                    Layer = layer.Layer.Name,
                    File = layer.File,
                    Line = hit.Line,
                };
            }
        }
        return winner;
    }

    private static bool HasCapability(JccProtocol protocol, string capability) {
        foreach (var item in protocol.Exe.Capabilities ?? []) {
            if (string.Equals(item, capability, StringComparison.Ordinal))
                return true;
        }
        return false;
    }

    private static bool Fail(string message, out int exitCode) {
        exitCode = (int)ExitCode.ArgumentParseError;
        Console.Error.WriteLine(message);
        return true;
    }
}
