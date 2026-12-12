namespace JoinCode.Gui.WebHost;

/// <summary>
/// 斜杠命令元数据 → DSH 命令目录投影（TASK058 B5，翻译单点）：
/// 引擎 <see cref="SlashCommandMetadata"/>（Name 含 / 前缀）→ 前端 <c>/{name}</c> 组装约定（去前缀）；
/// <see cref="SlashCommandMetadata.ArgumentHint"/> → input.hint（补全提示）。
/// </summary>
internal static class DshCommandsProjection {
    /// <summary>
    /// DSH 前端自带命令贡献的名字（dsh-client-ui-model-selection 的 <c>command.register({name:"model"})</c>）。
    /// 前端合并宿主目录与贡献时同名直接抛 <c>ui-commands: contribution /model collides with a host command</c>，
    /// 导致整个「指令」分组静默消失（真机证据：GUI 输入 / 只剩「技能」分组 11 条）。
    /// 这些名字在前端有原生 UI（/model 打开 GUI 模型选择器），宿主目录必须让位。
    /// </summary>
    internal static readonly FrozenSet<string> ClientContributedNames =
        new[] { "model" }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>投影单条命令元数据（无参数提示时省略 input）</summary>
    internal static DshCommandInfo Project(SlashCommandMetadata metadata) => new() {
        Name = metadata.Name.TrimStart('/'),
        Description = metadata.Description,
        Input = string.IsNullOrEmpty(metadata.ArgumentHint)
            ? null
            : new DshCommandInputInfo { Hint = metadata.ArgumentHint },
    };

    /// <summary>整目录投影 — 先剔除前端自带贡献的同名命令，再逐条投影（避免前端冲突异常吞掉整组命令）。</summary>
    internal static List<DshCommandInfo> ProjectAll(IEnumerable<SlashCommandMetadata> catalog) =>
        catalog
            .Where(metadata => !ClientContributedNames.Contains(metadata.Name.TrimStart('/')))
            .Select(Project)
            .ToList();
}
