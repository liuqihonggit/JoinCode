
namespace JoinCode.ChatCommands;

/// <summary>
/// /sampling 命令 — 查看或设置采样参数(温度/最大 Token)
/// </summary>
[ChatCommand(Name = ChatCommandNameEnumConstants.Sampling, Description = "查看或设置采样参数（温度/最大Token）", Usage = "/sampling [温度] [最大Token|unset]", Category = ChatCommandCategory.Model, ArgumentHint = "[温度 0-2] [最大Token]|unset", Examples = ["/sampling", "/sampling 0.7 2048", "/sampling unset"])]
[ChatCommandArg("temperature", Type = "number", Description = "采样温度,范围 0-2;单独传 unset 则重置温度与最大Token为引擎默认")]
[ChatCommandArg("maxTokens", Type = "number", Description = "最大输出 Token 数,须为正整数;传 unset 则只清除最大Token覆盖;仅在 temperature 之后位置传入")]
public sealed class SamplingCommand : ChatCommandBase {
    /// <summary>温度合法上界 — 主流 LLM API 约定 0-2</summary>
    private static readonly float MaxTemperature = FeatureFlagCatalog.GetFloat("SamplingCommand.MaxTemperature"); // yaml默认 2.0

    /// <summary>
    /// 执行采样参数命令,无参时查询当前值,unset 时重置为引擎默认,否则按参数更新温度与最大 Token
    /// </summary>
    /// <param name="context">命令执行上下文,提供参数与执行设置提供者</param>
    /// <returns>表示命令执行结果的任务,始终返回 Continue 以继续会话</returns>
    public override Task<ChatCommandResult> ExecuteAsync(ChatCommandContext context) {
        var args = ChatCommandBase.GetSplitArgs(context);
        if (args.Length > 0 && ChatCommandBase.IsHelpFlag(args[0])) {
            TerminalHelper.WriteLine($"用法: {Usage}");
            TerminalHelper.WriteLine("示例: /sampling；/sampling 0.7 2048；/sampling unset");
            return Task.FromResult(ChatCommandResult.Continue());
        }

        var settingsProvider = context.GetCommandServices().ExecutionSettingsProvider;
        if (settingsProvider is null) {
            ChatCommandBase.HandleError("采样参数", new InvalidOperationException("引擎未就绪：缺少 ExecutionSettingsProvider"));
            return Task.FromResult(ChatCommandResult.Continue());
        }

        // 无参 → 查询模式：显示当前值（对齐 /effort current）
        if (args.Length == 0) {
            WriteCurrentSampling(settingsProvider);
            return Task.FromResult(ChatCommandResult.Continue());
        }

        // unset → 清除覆盖，回退引擎默认
        if (args[0].Equals("unset", StringComparison.OrdinalIgnoreCase)) {
            return Task.FromResult(ResetSampling(settingsProvider, args));
        }

        if (!float.TryParse(args[0], out var temperature) || temperature < 0f || temperature > MaxTemperature) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}无效温度: {args[0]}。有效范围 0-{MaxTemperature.ToString("0")}，或不带参数查询当前值{AnsiStyleEnumConstants.Reset}");
            return Task.FromResult(ChatCommandResult.Continue());
        }

        // 第二个可选参数 = MaxTokens；unset 表示只清除 MaxTokens 覆盖，温度仍按第一个参数更新。
        // 先完成全部校验再写入 —— 顺序写入会在 MaxTokens 非法时留下半截温度修改。
        var (ok, parsedMaxTokens, resetMaxTokens) = ParseMaxTokensArg(args);
        if (!ok) {
            return Task.FromResult(ChatCommandResult.Continue());
        }

        // 只接受「温度 [最大Token|unset]」两个位置参数：多出来的 token 说明用户以为有第三项能力
        if (args.Length > 2) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}未知参数: {string.Join(' ', args[2..])}。用法: {Usage}{AnsiStyleEnumConstants.Reset}");
            return Task.FromResult(ChatCommandResult.Continue());
        }

        settingsProvider.Temperature = temperature;
        if (resetMaxTokens)
            settingsProvider.MaxTokens = null;
        else if (parsedMaxTokens is { } newMaxTokens)
            settingsProvider.MaxTokens = newMaxTokens;

        var newTemp = settingsProvider.Temperature?.ToString("0.00") ?? "默认";
        var newMax = settingsProvider.MaxTokens?.ToString() ?? "默认";
        TerminalHelper.WriteLine($"采样参数已更新: 温度 {newTemp}, 最大 Token {newMax}");
        return Task.FromResult(ChatCommandResult.Continue());
    }

    private static void WriteCurrentSampling(IExecutionSettingsProvider settingsProvider) {
        var tempText = settingsProvider.Temperature?.ToString("0.00") ?? "默认";
        var maxText = settingsProvider.MaxTokens?.ToString() ?? "默认";
        TerminalHelper.WriteLine($"采样参数: 温度 {tempText}, 最大 Token {maxText}");
        TerminalHelper.WriteLine("修改: /sampling <温度 0-2> [最大Token]；恢复默认: /sampling unset");
    }

    private ChatCommandResult ResetSampling(IExecutionSettingsProvider settingsProvider, string[] args) {
        if (args.Length > 1) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}unset 不接受额外参数（收到 {string.Join(' ', args[1..])}）{AnsiStyleEnumConstants.Reset}");
            TerminalHelper.WriteLine($"用法: {Usage}");
            return ChatCommandResult.Continue();
        }
        settingsProvider.Temperature = null;
        settingsProvider.MaxTokens = null;
        TerminalHelper.WriteLine("采样参数已重置为引擎默认值");
        return ChatCommandResult.Continue();
    }

    private static (bool Ok, int? MaxTokens, bool ResetMaxTokens) ParseMaxTokensArg(string[] args) {
        int? parsedMaxTokens = null;
        var resetMaxTokens = false;
        if (args.Length >= 2) {
            if (args[1].Equals("unset", StringComparison.OrdinalIgnoreCase)) {
                resetMaxTokens = true;
            } else if (!int.TryParse(args[1], out var maxTokens) || maxTokens <= 0) {
                TerminalHelper.WriteLine($"{TerminalColors.Error}无效最大 Token 数: {args[1]}。须为正整数或 unset{AnsiStyleEnumConstants.Reset}");
                return (false, null, false);
            } else {
                parsedMaxTokens = maxTokens;
            }
        }
        return (true, parsedMaxTokens, resetMaxTokens);
    }
}