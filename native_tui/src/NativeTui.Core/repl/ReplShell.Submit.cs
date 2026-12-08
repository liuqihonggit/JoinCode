namespace NativeTui.Core.Repl;

/// <summary>ReplShell — 提交与后台查询（partial；行为已迁入 SubmitController）。</summary>
public sealed partial class ReplShell
{
    private readonly SubmitController _submitCtrl;
    internal void Submit() => _submitCtrl.Submit();
    internal void SubmitCore(string text, string expanded, IReadOnlyDictionary<int, string>? pastedContents = null, bool skipIdleCheck = false, IReadOnlyList<ImageAttachment>? frozenAttachments = null) => _submitCtrl.SubmitCore(text, expanded, pastedContents, skipIdleCheck, frozenAttachments);
    private void SubmitToEngine(string expanded, IReadOnlyList<ImageAttachment> attachments) => _submitCtrl.SubmitToEngine(expanded, attachments);
    private void TrackBackgroundQuery(string queryId) => _submitCtrl.TrackBackgroundQuery(queryId);
    private bool BufferIfBackgroundQuery(BridgeEvent bridgeEvent) => _submitCtrl.BufferIfBackgroundQuery(bridgeEvent);
    private void ToggleQueryBackground() => _submitCtrl.ToggleQueryBackground();
}
