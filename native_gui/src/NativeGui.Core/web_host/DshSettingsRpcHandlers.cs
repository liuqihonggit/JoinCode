namespace JoinCode.Gui.WebHost;

/// <summary>
/// settings/* 命名空间读写的一元 RPC 处理器。
/// <para>从 <see cref="DshRpcDispatcher"/> 拆出的独立职责，Dispatcher 只保留路由表与构造。</para>
/// </summary>
internal sealed class DshSettingsRpcHandlers {
    private readonly DshHostServices _services;

    /// <summary>构造设置处理器。</summary>
    public DshSettingsRpcHandlers(DshHostServices services) {
        _services = services;
    }

    /// <summary>
    /// settings/describe：宿主设置命名空间 + 模型页供应商命名空间（TASK066 C8）。
    /// 供应商行由 <see cref="DshProviderSettingsStore"/> 从引擎配置文件投影，前端据此渲染编辑卡片。
    /// </summary>
    public async Task<DshRpcResult> SettingsDescribe(JsonElement args, CancellationToken cancellationToken) {
        await _services.Settings.InitializeAsync(cancellationToken);
        var describe = _services.Settings.Describe();
        describe.Namespaces.Add(await _services.Providers.DescribeAsync(cancellationToken));
        return DshRpcResults.Ok(JsonSerializer.SerializeToElement(describe, DshJsonContext.Default.DshSettingsDescribe));
    }

    /// <summary>
    /// settings/mutate：<c>llm-deepseek</c> 走供应商写回（providers_llm 子文件），其余命名空间走宿主设置存档。
    /// ns 无法解析时交给存档处理器返回统一的格式引导。
    /// </summary>
    public Task<DshRpcResult> SettingsMutate(JsonElement args, CancellationToken cancellationToken) =>
        string.Equals(ReadSettingsNamespace(args), DshProviderSettingsStore.Namespace, StringComparison.Ordinal)
            ? _services.Providers.MutateAsync(args, cancellationToken)
            : Task.FromResult(_services.Settings.Mutate(args));

    /// <summary>读取 settings 系方法的 ns 字段（非对象/无法解析返回 null）</summary>
    private static string? ReadSettingsNamespace(JsonElement args) {
        if (args.ValueKind != JsonValueKind.Object) {
            return null;
        }
        try {
            return args.Deserialize(DshJsonContext.Default.DshSettingsMutateArgs)?.Ns;
        } catch (JsonException) {
            return null;
        }
    }

    /// <summary>settings/replace：整段替换命名空间（先确保存档已加载；供应商命名空间引导改用 mutate）</summary>
    public async Task<DshRpcResult> SettingsReplace(JsonElement args, CancellationToken cancellationToken) {
        if (IsProviderNamespace(args)) {
            return RejectProviderReplace("replace");
        }
        await _services.Settings.InitializeAsync(cancellationToken);
        return _services.Settings.Replace(args);
    }

    /// <summary>settings/update：按顶层字段补丁合并命名空间（先确保存档已加载；供应商命名空间引导改用 mutate）</summary>
    public async Task<DshRpcResult> SettingsUpdate(JsonElement args, CancellationToken cancellationToken) {
        if (IsProviderNamespace(args)) {
            return RejectProviderReplace("update");
        }
        await _services.Settings.InitializeAsync(cancellationToken);
        return _services.Settings.Update(args);
    }

    /// <summary>判断 settings/replace|update 的目标是否模型页供应商命名空间</summary>
    private static bool IsProviderNamespace(JsonElement args) {
        if (args.ValueKind != JsonValueKind.Object) {
            return false;
        }
        try {
            return string.Equals(
                args.Deserialize(DshJsonContext.Default.DshSettingsUpdateArgs)?.Ns,
                DshProviderSettingsStore.Namespace,
                StringComparison.Ordinal);
        } catch (JsonException) {
            return false;
        }
    }

    /// <summary>供应商命名空间整段替换的拒绝提示（指出正确写法：逐字段 set/unset）</summary>
    private static DshRpcResult RejectProviderReplace(string method) =>
        DshRpcResults.Fail("settings/rejected",
            $"settings/{method} 不能整段替换 {DshProviderSettingsStore.Namespace}：供应商配置由引擎 providers_llm/{{vendor}}/ 维护，"
            + "整段写入会抹掉协议、供应商身份等模型页不展示的字段。请改用 settings/mutate 逐字段 set/unset，"
            + "路径形如 profiles/deepseek/baseURL 或 profiles/deepseek/models。");
}