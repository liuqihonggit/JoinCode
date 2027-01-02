namespace JoinCode.Abstractions.Protocol;

/// <summary>协议投影结果 — 成功带裁剪后的协议，失败带人类可读错误。</summary>
public sealed class SchemaProjectionResult {
    /// <summary>成功时的协议模型（裁剪后）。</summary>
    public JccProtocol? Protocol { get; init; }

    /// <summary>失败时的错误信息。</summary>
    public string? Error { get; init; }

    /// <summary>是否成功。</summary>
    public bool Success => Protocol is not null;

    /// <summary>成功结果。</summary>
    public static SchemaProjectionResult Ok(JccProtocol protocol) => new() { Protocol = protocol };

    /// <summary>失败结果。</summary>
    public static SchemaProjectionResult Fail(string message) => new() { Error = message };
}

/// <summary>
/// 协议投影 — `--jcc-schema` 的子树定位（<c>--path</c>）与层深裁剪（<c>--depth</c>）。
/// <para>路径按 <c>.</c> / <c>/</c> / 空白分隔，可省略根命令名；层深 0 = 只留节点自身（子命令清空），
/// 1 = 含直接子命令，缺省 = 不裁剪。</para>
/// </summary>
public static class SchemaProjection {
    private static readonly char[] RouteSeparators = ['.', '/', ' ', '\t'];

    /// <summary>按路径与层深裁剪协议；失败时不输出半截结果。</summary>
    public static SchemaProjectionResult Select(JccProtocol source, string? route, int? maxDepth) {
        if (maxDepth is < 0)
            return SchemaProjectionResult.Fail("--depth 不能为负数");

        var current = source.Root;
        if (!string.IsNullOrWhiteSpace(route)) {
            var segments = route.Split(RouteSeparators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            var start = segments.Length > 0 && string.Equals(segments[0], source.Root.Name, StringComparison.Ordinal) ? 1 : 0;
            for (var i = start; i < segments.Length; i++) {
                var segment = segments[i];
                CommandNode? next = null;
                foreach (var child in current.SubCommands) {
                    if (string.Equals(child.Name, segment, StringComparison.Ordinal)) {
                        next = child;
                        break;
                    }
                }
                if (next is null) {
                    var available = current.SubCommands.Length == 0
                        ? "（无子命令）"
                        : string.Join(", ", Array.ConvertAll(current.SubCommands, static c => c.Name));
                    return SchemaProjectionResult.Fail($"未知命令路径 '{route}'：'{current.Name}' 下没有子命令 '{segment}'，可用：{available}");
                }
                current = next;
            }
        }

        var pruned = Prune(current, maxDepth);
        return SchemaProjectionResult.Ok(new JccProtocol {
            ProtocolVersion = source.ProtocolVersion,
            Exe = source.Exe,
            Root = pruned,
            CodingMap = source.CodingMap,
            Registry = source.Registry,
            ExitCodes = source.ExitCodes,
            EnvVars = source.EnvVars,
            Completion = source.Completion,
            Discovery = source.Discovery,
            Capabilities = source.Capabilities,
        });
    }

    private static CommandNode Prune(CommandNode node, int? remaining) {
        if (remaining is not { } budget)
            return node;
        if (budget <= 0)
            return Copy(node, []);
        var children = new CommandNode[node.SubCommands.Length];
        for (var i = 0; i < node.SubCommands.Length; i++)
            children[i] = Prune(node.SubCommands[i], budget - 1);
        return Copy(node, children);
    }

    private static CommandNode Copy(CommandNode node, CommandNode[] children) => new() {
        Id = node.Id,
        Name = node.Name,
        Summary = node.Summary,
        Description = node.Description,
        Category = node.Category,
        SelfHelp = node.SelfHelp,
        Deprecated = node.Deprecated,
        Aliases = node.Aliases,
        Parameters = node.Parameters,
        SubCommands = children,
        Constraints = node.Constraints,
        Examples = node.Examples,
    };
}
