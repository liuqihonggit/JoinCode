namespace Core.DependencyInjection;

/// <summary>
/// 停放台账条目 —— 「已登记但明确不参与组合」的零件。
/// </summary>
/// <param name="Id">零件 ID（<c>consumer:node</c> 或 <c>service/IXxx</c>）。</param>
/// <param name="Reason">停放原因（必须说明为什么不组合，而不是「暂时没写」）。</param>
/// <param name="Adr">决策依据 ADR 编号。</param>
/// <param name="Owner">负责的工作流（P2/P3/P4…）。</param>
/// <param name="Expires">到期条件（何时必须复核）。</param>
public sealed record ParkedPartInfo(string Id, string Reason, string Adr, string Owner, string Expires);

/// <summary>
/// 装配清单读取器 —— 只读 <c>resources/composition/parked.yaml</c>。
/// <para>
/// ADR 0178 D3：目录里没被任何 profile 声明的零件必须在停放台账交代原因，
/// 否则「静默少一块功能」就只能等运行期发现。台账本波只用于展示与门禁，
/// 不参与任何装配决策（P0 零行为变更）。
/// </para>
/// </summary>
public static class PartsManifest {
    private const string ParkedResource = "JoinCode.Composition.Manifests.parked.yaml";
    private const string Tag = "[PARKED]";

    /// <summary>读取内嵌停放台账。</summary>
    /// <param name="assembly">内嵌资源所在程序集（默认当前程序集）。</param>
    /// <returns>停放条目列表；台账为空或不存在时返回空列表。</returns>
    /// <exception cref="InvalidOperationException">台账结构非法或条目缺字段时抛出（fail-closed）。</exception>
    public static IReadOnlyList<ParkedPartInfo> LoadParked(System.Reflection.Assembly? assembly = null) {
        var asm = assembly ?? System.Reflection.Assembly.GetExecutingAssembly();
        using var stream = asm.GetManifestResourceStream(ParkedResource);
        if (stream is null) return [];

        using var reader = new StreamReader(stream);
        var yaml = reader.ReadToEnd();

        var streamYaml = new YamlDotNet.RepresentationModel.YamlStream();
        streamYaml.Load(new StringReader(yaml));
        if (streamYaml.Documents.Count == 0)
            throw new InvalidOperationException($"{Tag} parked.yaml 为空文档。");
        if (streamYaml.Documents[0].RootNode is not YamlDotNet.RepresentationModel.YamlMappingNode root)
            throw new InvalidOperationException($"{Tag} parked.yaml 根节点必须是 mapping。");
        if (!root.Children.TryGetValue("parked", out var parkedNode)) return [];
        if (parkedNode is not YamlDotNet.RepresentationModel.YamlSequenceNode parkedSeq) return [];

        var result = new List<ParkedPartInfo>(parkedSeq.Children.Count);
        foreach (var item in parkedSeq.Children) {
            if (item is not YamlDotNet.RepresentationModel.YamlMappingNode entry)
                throw new InvalidOperationException($"{Tag} parked.yaml 的 parked 条目必须是 mapping。");

            var id = Read(entry, "id");
            var reason = Read(entry, "reason");
            var adr = Read(entry, "adr");
            var owner = Read(entry, "owner");
            var expires = Read(entry, "expires");

            if (string.IsNullOrWhiteSpace(id))
                throw new InvalidOperationException($"{Tag} parked.yaml 有条目缺少 id。");
            if (string.IsNullOrWhiteSpace(reason))
                throw new InvalidOperationException($"{Tag} 停放零件 '{id}' 缺少 reason（必须说明为什么不组合）。");
            if (string.IsNullOrWhiteSpace(adr))
                throw new InvalidOperationException($"{Tag} 停放零件 '{id}' 缺少 adr（新增停放必须带 ADR 编号）。");
            if (string.IsNullOrWhiteSpace(owner))
                throw new InvalidOperationException($"{Tag} 停放零件 '{id}' 缺少 owner。");
            if (string.IsNullOrWhiteSpace(expires))
                throw new InvalidOperationException($"{Tag} 停放零件 '{id}' 缺少 expires（到期复核条件）。");

            result.Add(new ParkedPartInfo(id, reason, adr, owner, expires));
        }

        Diag.WriteLine($"{JoinCode.Abstractions.Parts.PartDiagTags.Parked} parked={result.Count}");
        return result;

        static string Read(YamlDotNet.RepresentationModel.YamlMappingNode node, string key) =>
            node.Children.TryGetValue(key, out var value) ? value.ToString() ?? "" : "";
    }
}
