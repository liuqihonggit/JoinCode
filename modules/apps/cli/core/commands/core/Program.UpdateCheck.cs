namespace JoinCode;

partial class Program {
    /// <summary>ADR 0225 — 启动后台更新检查（不阻塞启动；总闸 JCC_UPDATE_CHECK + settings.update）</summary>
    /// <param name="fs">文件系统</param>
    private static void StartBackgroundUpdateCheck(IFileSystem fs) {
        IO.Services.Update.UpdateStartupCheck.TryCleanupStaleBackup(fs);
        if (!JccFeatureFlags.UpdateCheckEnabled) return;
        IO.Services.Update.UpdateStartupCheck.StartBackground(fs);
    }

    /// <summary>非交互路径退出前：后台更新检查已完成（或短暂等待）时把提示写到 stderr</summary>
    private static async Task ReportBackgroundUpdateCheckAsync() {
        var task = IO.Services.Update.UpdateStartupCheck.CurrentBackgroundTask;
        if (task is null) return;
        if (!task.IsCompleted) {
            var wait = FeatureFlagCatalog.GetTimeSpan("UpdateStartupCheck.NoticeWaitMs");
            await Task.WhenAny(task, Task.Delay(wait)).ConfigureAwait(false);
        }
        if (!task.IsCompletedSuccessfully) return;
        var outcome = await task.ConfigureAwait(false);
        if (!string.IsNullOrEmpty(outcome.Message)) App.ErrorConsole.Info(outcome.Message);
    }
}
