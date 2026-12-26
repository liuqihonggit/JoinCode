namespace NativeTui.Core.Repl;

/// <summary>ReplShell — 提交与后台查询（partial；行为已迁入 SubmitController）。</summary>
public sealed partial class ReplShell
{
    private SubmitController _submitCtrl;
    internal void Submit() => _submitCtrl.Submit();
    internal void SubmitShortcut(string command) => _submitCtrl.SubmitShortcut(command);
    internal void SubmitCore(string text, string expanded, IReadOnlyDictionary<int, string>? pastedContents = null, bool skipIdleCheck = false, IReadOnlyList<ImageAttachment>? frozenAttachments = null) => _submitCtrl.SubmitCore(text, expanded, pastedContents, skipIdleCheck, frozenAttachments);
    internal void SubmitToEngine(string expanded, IReadOnlyList<ImageAttachment> attachments) => _submitCtrl.SubmitToEngine(expanded, attachments);
    internal void TrackBackgroundQuery(QueryId queryId) => _submitCtrl.TrackBackgroundQuery(queryId);
    internal bool BufferIfBackgroundQuery(BridgeEvent bridgeEvent) => _submitCtrl.BufferIfBackgroundQuery(bridgeEvent);
    internal void ToggleQueryBackground() => _submitCtrl.ToggleQueryBackground();
}
