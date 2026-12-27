namespace JoinCode.Gui.WebHost;

/// <summary>
/// 自定义供应商 RPC（ADR 0254）— vendors/save|test|remove|activate。
/// <para>校验、落盘、加密存密钥与连接测试全部委托共享 <see cref="VendorProfileStore"/> 与
/// <see cref="VendorConnectionTester"/>，与 TUI <c>/vendor add|test|remove</c> 同一实现，
/// 本类只做参数编排与运行态刷新。</para>
/// </summary>
internal sealed class DshVendorRpcHandlers {
    private readonly DshHostServices _services;

    /// <summary>构造处理器。</summary>
    internal DshVendorRpcHandlers(DshHostServices services) {
        _services = services;
    }

    /// <summary>vendors/save：保存自定义供应商（写 vendors.yml + auth.yml），并刷新模型目录。</summary>
    public async Task<DshRpcResult> VendorsSave(JsonElement args, CancellationToken cancellationToken) {
        if (!JccFeatureFlags.CustomVendorEnabled) return Disabled();
        var request = args.Deserialize(DshJsonContext.Default.DshVendorSaveArgs);
        if (request is null) {
            return DshRpcResults.Fail("vendors/rejected", "vendors/save 需要 {vendor, protocol, endpoint, model, effort, apiKey}；收到空参数");
        }
        VendorProfile profile;
        try {
            profile = await _services.LoginGuide.SaveCustomAsync(request, cancellationToken).ConfigureAwait(false);
        } catch (VendorValidationException ex) {
            return DshRpcResults.Fail("vendors/rejected", ex.Message);
        }
        await RefreshCatalogAsync(cancellationToken).ConfigureAwait(false);
        return OkString($"已保存自定义供应商 {profile.DisplayName}（{profile.Vendor}）：{VendorProfileStore.GetVendorsFilePath(_services.Paths)}");
    }

    /// <summary>vendors/test：用表单当前值（缺省回退已保存档案/密钥）发起模型列表探测。</summary>
    public async Task<DshRpcResult> VendorsTest(JsonElement args, CancellationToken cancellationToken) {
        if (!JccFeatureFlags.CustomVendorEnabled) return Disabled();
        if (!JccFeatureFlags.CustomVendorTestConnectionEnabled) {
            return DshRpcResults.Fail("vendors/test-disabled", "连接测试已关闭（JCC_CUSTOM_VENDOR_TEST=false）：可保存配置但不发起探测");
        }
        var request = args.Deserialize(DshJsonContext.Default.DshVendorTestArgs);
        if (request is null) {
            return DshRpcResults.Fail("vendors/rejected", "vendors/test 需要 {vendor, protocol, endpoint, model, apiKey}；收到空参数");
        }
        var result = await _services.LoginGuide.TestConnectionAsync(request, cancellationToken).ConfigureAwait(false);
        return DshRpcResults.Ok(JsonSerializer.SerializeToElement(result, DshJsonContext.Default.VendorConnectionTestResult));
    }

    /// <summary>vendors/remove：删除自定义供应商并移除 auth.yml 对应密钥。</summary>
    public async Task<DshRpcResult> VendorsRemove(JsonElement args, CancellationToken cancellationToken) {
        if (!JccFeatureFlags.CustomVendorEnabled) return Disabled();
        var request = args.Deserialize(DshJsonContext.Default.DshVendorRemoveArgs);
        if (request is null || string.IsNullOrWhiteSpace(request.Vendor)) {
            return DshRpcResults.Fail("vendors/rejected", "vendors/remove 需要 vendor（自定义供应商标识）；收到空参数");
        }
        var vendor = request.Vendor.Trim().ToLowerInvariant();
        bool removed;
        try {
            removed = await _services.LoginGuide.RemoveCustomAsync(vendor, cancellationToken).ConfigureAwait(false);
        } catch (VendorValidationException ex) {
            return DshRpcResults.Fail("vendors/rejected", ex.Message);
        }
        if (!removed) {
            return DshRpcResults.Fail("vendors/not-found", $"未找到自定义供应商 {vendor}；内置预设不可删除，可在供应商列表查看可用项");
        }
        await RefreshCatalogAsync(cancellationToken).ConfigureAwait(false);
        var active = _services.Engine is { } engine && string.Equals(engine.CurrentVendor, vendor, StringComparison.OrdinalIgnoreCase);
        return OkString($"已删除自定义供应商 {vendor}（同时移除 auth.yml 对应 API Key）" + (active ? "；当前会话仍指向它，请切换到其他供应商" : string.Empty));
    }

    /// <summary>vendors/activate：把供应商切为当前（引擎按定义刷新协议/端点/凭据/模型/思考深度并持久化）。</summary>
    public async Task<DshRpcResult> VendorsActivate(JsonElement args, CancellationToken cancellationToken) {
        if (!JccFeatureFlags.CustomVendorEnabled) return Disabled();
        var request = args.Deserialize(DshJsonContext.Default.DshVendorActivateArgs);
        if (request is null || string.IsNullOrWhiteSpace(request.Vendor)) {
            return DshRpcResults.Fail("vendors/rejected", "vendors/activate 需要 vendor（供应商标识）；收到空参数");
        }
        var profile = await _services.LoginGuide.FindProfileAsync(request.Vendor, cancellationToken).ConfigureAwait(false);
        if (profile is null) {
            return DshRpcResults.Fail("vendors/not-found", $"未知供应商 {request.Vendor}；请先在供应商面板新增或检查拼写");
        }
        if (_services.Engine is not { } engine) {
            return DshRpcResults.Fail("vendors/engine-not-ready", "引擎仍在组装中：配置已保存，稍后在模型/供应商页选择该供应商即可生效");
        }
        try {
            await engine.SetVendorAsync(profile.Vendor, cancellationToken).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(profile.Model)) await engine.SetModelAsync(profile.Model, cancellationToken).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(profile.Effort) && EffortLevelExtensions.FromValue(profile.Effort) is { } level) {
                await engine.SetEffortLevelAsync(level, cancellationToken).ConfigureAwait(false);
            }
        } catch (Exception ex) when (ex is not OperationCanceledException) {
            return DshRpcResults.Fail("vendors/activate-failed", $"切换供应商 {profile.Vendor} 失败：{ex.Message}");
        }
        await RefreshAfterActivateAsync(engine, cancellationToken).ConfigureAwait(false);
        var effort = string.IsNullOrWhiteSpace(profile.Effort) ? engine.EffortLevel.ToValue() : profile.Effort;
        return OkString($"已切换到 {profile.DisplayName}（{profile.Vendor}），模型 {engine.CurrentModelId}，思考深度 {effort}");
    }

    private async Task RefreshAfterActivateAsync(IJccChatSession engine, CancellationToken cancellationToken) {
        _services.Models.AttachEngine(engine.CurrentVendor, engine.CurrentModelId, engine.VendorModelMap);
        _services.Sessions.SetCurrentModelSelection(engine.CurrentVendor, engine.CurrentModelId);
        foreach (var openSessionId in _services.Streams.OpenSessionIds()) {
            await _services.PublishModelSelectionProjectionAsync(openSessionId, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task RefreshCatalogAsync(CancellationToken cancellationToken) {
        try {
            await _services.Models.LoadAsync(_services.FileSystem, _services.Paths.SettingsFilePath, cancellationToken).ConfigureAwait(false);
        } catch (Exception ex) when (ex is not OperationCanceledException) {
            GuiDiag.Log($"[DSH-VENDOR] 刷新模型目录失败: {ex.Message}");
        }
    }

    private static DshRpcResult OkString(string message) =>
        DshRpcResults.Ok(JsonSerializer.SerializeToElement(message, DshJsonContext.Default.String));

    private static DshRpcResult Disabled() =>
        DshRpcResults.Fail("vendors/disabled", "自定义供应商已关闭（JCC_CUSTOM_VENDOR=false）；如需启用请设置该环境变量后重启");
}
