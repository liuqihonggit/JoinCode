namespace JoinCode.ChatCommands;

/// <summary>
/// <c>/room</c> 命令 — 多模型聊天室的 TUI 入口：开场、发言、看记录、看账单、管额度（DSG061 / TASK263 P7）。
/// <para>
/// 设计取向：用户不该为了开会去手敲 MCP 工具 JSON。最常用的一条路径是
/// <c>/room init</c> → 改 <c>.jcc/meeting.json</c> → <c>/room new</c> → <c>/room</c> 一直回车往下推进。
/// </para>
/// <para>
/// 装配/充值/复会/换模型的真正逻辑在 <see cref="MeetingAssembler"/> 与 <see cref="MeetingControl"/>，
/// 与 MCP 工具共用同一份实现，不在命令里另写一套。
/// </para>
/// </summary>
[ChatCommand(
    Name = ChatCommandNameEnumConstants.Room,
    Description = "多模型聊天室：开场 / 发言 / 看记录 / 看账单 / 管额度",
    Usage = "/room [init|new|ls|in|out|say|log|who|topup|rejoin|model|help]",
    Aliases = ["chatroom", "cr"],
    ArgumentHint = "[init|new|ls|in|out|say|log|who|topup|rejoin|model|help]",
    Category = ChatCommandCategory.Agent)]
[ChatCommandArg(
    "action",
    Type = "string",
    Description = "子命令：init 生成模板 / new 装配会议 / ls 列会议 / in 进入 / out 退出 / say 推进回合 / log 看记录 / who 看成员与账单 / topup 充值 / rejoin 复会 / model 换模型 / help 帮助",
    Enum = ["init", "new", "ls", "in", "out", "say", "log", "who", "topup", "rejoin", "model", "help"])]
[ChatCommandArg("args", Type = "string", Description = "子命令参数，如 /room in 周会、/room say 3、/room topup 5 alice")]
public sealed class RoomCommand : ChatCommandBase {
    /// <summary>当前房间状态文件名（落在 ~/.jcc/teams/ 下，跨 TUI 重启记得住）。</summary>
    private const string CurrentRoomFileName = "current-room";

    /// <summary>默认会议配置路径（工作区级）。</summary>
    private const string DefaultConfigRelativePath = ".jcc/meeting.json";

    /// <summary>执行 /room 命令。</summary>
    /// <param name="context">命令上下文。</param>
    /// <returns>命令结果。</returns>
    public override async Task<ChatCommandResult> ExecuteAsync(ChatCommandContext context) {
        var args = GetSplitArgs(context);
        // slash_call 把无参调用规范成 '{}'：空对象不是子命令名，别让 /room 退化成「未知子命令」。
        var rawAction = args.Length == 0 ? string.Empty : args[0].Trim();
        var action = rawAction is "{}" or "null" ? string.Empty : rawAction.ToLowerInvariant();
        var rest = args.Length <= 1 ? [] : args[1..];

        try {
            // help / init / out 不依赖团队服务：容器没起来时用户也得能看到用法、能生成模板。
            if (action is "help" || (rest.Length == 0 && ChatCommandBase.IsHelpFlag(rawAction))) {
                if (RejectExtraArgs(rest, 0, "/room help")) return ChatCommandResult.Continue();
                TerminalHelper.WriteLine($"用法: {Usage}");
                PrintHelp();
                return ChatCommandResult.Continue();
            }
            if (rest.Length == 1 && ChatCommandBase.IsHelpFlag(rest[0])) {
                TerminalHelper.WriteLine($"用法: {Usage}");
                PrintHelp();
                return ChatCommandResult.Continue();
            }
            if (action is "init") {
                await InitAsync(context, rest).ConfigureAwait(false);
                return ChatCommandResult.Continue();
            }
            if (action is "out" or "leave") {
                await LeaveAsync(context, rest).ConfigureAwait(false);
                return ChatCommandResult.Continue();
            }

            var teamManager = context.Services.GetService(typeof(ITeamManager)) as ITeamManager;
            if (teamManager is null) {
                TerminalHelper.WriteLine($"{TerminalColors.Error}团队服务未初始化，聊天室暂不可用（需要装配 agents 子系统）{AnsiStyleEnumConstants.Reset}");
                return ChatCommandResult.Continue();
            }

            await DispatchTeamActionAsync(context, action, teamManager, rest).ConfigureAwait(false);
        } catch (OperationCanceledException) {
            TerminalHelper.WriteLine("已取消");
        } catch (Exception ex) when (ex is not OutOfMemoryException) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}聊天室操作失败: {ChatCommandBase.FormatUserError(ex)}{AnsiStyleEnumConstants.Reset}");
            Diag.WriteLine($"[ROOM] {ex}");
        }

        return ChatCommandResult.Continue();
    }

    private static async Task DispatchTeamActionAsync(ChatCommandContext context, string action, ITeamManager teamManager, string[] rest) {
        switch (action) {
            case "":
                await DefaultAsync(context, teamManager).ConfigureAwait(false);
                break;
            case "new":
                await NewAsync(context, teamManager, rest).ConfigureAwait(false);
                break;
            case "ls":
            case "list":
                await ListAsync(context, teamManager, rest).ConfigureAwait(false);
                break;
            case "in":
            case "enter":
                await EnterAsync(context, teamManager, rest).ConfigureAwait(false);
                break;
            case "say":
            case "next":
                await SayAsync(context, teamManager, rest).ConfigureAwait(false);
                break;
            case "log":
            case "logs":
                await LogAsync(context, teamManager, rest).ConfigureAwait(false);
                break;
            case "who":
            case "status":
                await WhoAsync(context, teamManager, rest).ConfigureAwait(false);
                break;
            case "topup":
                await TopUpAsync(context, teamManager, ExpandArgs(rest)).ConfigureAwait(false);
                break;
            case "rejoin":
                await RejoinAsync(context, teamManager, ExpandArgs(rest)).ConfigureAwait(false);
                break;
            case "model":
                await ModelAsync(context, teamManager, ExpandArgs(rest)).ConfigureAwait(false);
                break;
            default:
                TerminalHelper.WriteLine($"{TerminalColors.Error}未知子命令: {action}。{AnsiStyleEnumConstants.Reset}");
                PrintHelp();
                break;
        }
    }

    /// <summary>
    /// 无参入口：在当前房间推进一回合；没有当前房间时自动进入（只有一个会议时）或列出会议。
    /// </summary>
    private static async Task DefaultAsync(ChatCommandContext context, ITeamManager teamManager) {
        var fs = ResolveFileSystem(context);
        var current = await RoomSession.LoadAsync(fs, context.CancellationToken).ConfigureAwait(false);
        if (current is { } teamId) {
            var team = await teamManager.GetTeamAsync(teamId, context.CancellationToken).ConfigureAwait(false);
            if (team is not null) {
                await RunTurnsAsync(context, teamManager, team, 1).ConfigureAwait(false);
                return;
            }
            // 记着的房间已被删除：清掉指针，回到列表，别让用户每次都被指向一个不存在的房间。
            await RoomSession.ClearAsync(fs, context.CancellationToken).ConfigureAwait(false);
            TerminalHelper.WriteLine($"{TerminalColors.Muted}上次的聊天室 {teamId} 已不存在，已退出。{AnsiStyleEnumConstants.Reset}");
            TerminalHelper.NewLine();
        }

        var teams = await teamManager.ListTeamsAsync(context.CancellationToken).ConfigureAwait(false);
        if (teams.Count == 1) {
            await RoomSession.SaveAsync(fs, teams[0].TeamId, context.CancellationToken).ConfigureAwait(false);
            TerminalHelper.WriteLine($"进入唯一聊天室: {teams[0].TeamName}（{teams[0].TeamId}）");
            await RunTurnsAsync(context, teamManager, teams[0], 1).ConfigureAwait(false);
            return;
        }

        if (teams.Count == 0) {
            TerminalHelper.WriteLine("还没有聊天室。两步开场:");
            TerminalHelper.WriteLine("  1) /room init   —— 生成 .jcc/meeting.json 模板");
            TerminalHelper.WriteLine("  2) /room new    —— 按模板开会（记得先 export 成员的 api_key_env）");
            return;
        }

        PrintTeamTable(teams, null);
        TerminalHelper.NewLine();
        TerminalHelper.WriteLine("进入: /room in <会议名或团队ID>");
    }

    /// <summary>
    /// <c>/room init</c> — 写一份带注释的 meeting.json 模板（已存在则拒绝覆盖，避免冲掉用户的配置）。
    /// </summary>
    private static async Task InitAsync(ChatCommandContext context, string[] rest) {
        if (RejectExtraArgs(rest, 0, "/room init")) return;

        var fs = ResolveFileSystem(context);
        if (fs is null) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}文件系统不可用，无法写模板{AnsiStyleEnumConstants.Reset}");
            return;
        }

        var path = System.IO.Path.GetFullPath(DefaultConfigRelativePath);
        if (fs.FileExists(path)) {
            TerminalHelper.WriteLine($"模板已存在: {path}");
            TerminalHelper.WriteLine($"{TerminalColors.Muted}不会覆盖你的配置。要重新生成，先把旧文件改名备份（如 meeting.json.bak）再执行 /room init；也可以直接编辑现有文件{AnsiStyleEnumConstants.Reset}");
            return;
        }

        var directory = System.IO.Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory)) {
            fs.CreateDirectory(directory);
        }
        await fs.WriteAllTextAsync(path, MeetingTemplate, context.CancellationToken).ConfigureAwait(false);

        TerminalHelper.WriteLine($"已生成模板: {path}");
        TerminalHelper.NewLine();
        TerminalHelper.WriteLine("接下来:");
        TerminalHelper.WriteLine("  1) 编辑它：把 members 里的模型/端点改成你要用的（api_key_env 只写环境变量名）");
        TerminalHelper.WriteLine("  2) 设置密钥: export DEEPSEEK_API_KEY=sk-xxx   （Windows: $env:DEEPSEEK_API_KEY=\"sk-xxx\"）");
        // 模板默认 round_robin，而轮盘模式有独立开关；不提前说，用户会在 /room new 才撞门禁。
        TerminalHelper.WriteLine("  3) 选发言模式：模板默认 round_robin，需要先 export JCC_TEAM_ROUND_ROBIN=1；");
        TerminalHelper.WriteLine("     不想设置就把 speaking_mode 改成 free_chat（自由聊天，无额外开关）");
        TerminalHelper.WriteLine("  4) /room new   开会");
    }

    /// <summary>
    /// <c>/room new</c> — 从 meeting.json 装配会议并进入。
    /// </summary>
    private static async Task NewAsync(ChatCommandContext context, ITeamManager teamManager, string[] rest) {
        if (RejectExtraArgs(rest, 1, "/room new [路径]")) return;

        var fs = ResolveFileSystem(context);
        if (fs is null) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}文件系统不可用，无法读 meeting.json{AnsiStyleEnumConstants.Reset}");
            return;
        }

        var path = rest.Length > 0 ? rest[0] : DefaultConfigRelativePath;
        var loader = new MeetingConfigLoader(fs);
        // meeting.json 的 provider 既可能是供应商（deepseek/openai），也可能是协议
        // （openai-compatible/anthropic）；两类都算已知，拼错的才拦。
        var load = await loader.LoadAsync(
            path,
            provider => VendorKindExtensions.FromValue(provider) is not null
                || ProtocolKindExtensions.FromValue(provider) is not null,
            context.CancellationToken).ConfigureAwait(false);

        if (!load.Success || load.Config is not { } config) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}会议配置没通过检查: {load.Path}{AnsiStyleEnumConstants.Reset}");
            // 加载错误已经在 Validation 的四要素行里（字段/实际/处置）；
            // 再单独打印一次 ErrorMessage 只会重复同一句话。
            if (!load.Validation.IsValid) {
                foreach (var line in load.Validation.FormattedErrors.Split('\n', StringSplitOptions.RemoveEmptyEntries)) {
                    TerminalHelper.WriteLine($"  {line}");
                }
            } else if (load.ErrorMessage is { } loadError) {
                TerminalHelper.WriteLine($"  {loadError}");
            }
            if (!fs.FileExists(load.Path) && !fs.DirectoryExists(load.Path)) {
                TerminalHelper.WriteLine("提示: 先 /room init 生成模板");
            }
            return;
        }

        TerminalHelper.WriteLine($"正在装配会议「{config.MeetingName}」…");
        var assembled = await MeetingAssembler
            .AssembleAsync(teamManager, config, $"meeting.json: {load.Path}", context.CancellationToken)
            .ConfigureAwait(false);

        if (!assembled.Success || assembled.TeamId is not { } teamId) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}{assembled.Error}{AnsiStyleEnumConstants.Reset}");
            foreach (var hint in assembled.Hints) {
                TerminalHelper.WriteLine($"  · {hint}");
            }
            return;
        }

        await RoomSession.SaveAsync(fs, teamId, context.CancellationToken).ConfigureAwait(false);
        foreach (var line in assembled.Lines) {
            TerminalHelper.WriteLine(line);
        }
        TerminalHelper.NewLine();
        TerminalHelper.WriteLine("已进入这个聊天室。敲 /room 推进一回合，/room help 看全部命令。");
    }

    /// <summary>
    /// <c>/room ls</c> — 列出所有会议及其当前状态。
    /// </summary>
    private static async Task ListAsync(ChatCommandContext context, ITeamManager teamManager, string[] rest) {
        if (RejectExtraArgs(rest, 0, "/room ls")) return;

        var fs = ResolveFileSystem(context);
        var current = await RoomSession.LoadAsync(fs, context.CancellationToken).ConfigureAwait(false);
        var teams = await teamManager.ListTeamsAsync(context.CancellationToken).ConfigureAwait(false);

        if (teams.Count == 0) {
            TerminalHelper.WriteLine("还没有聊天室。用 /room init + /room new 开场。");
            return;
        }

        PrintTeamTable(teams, current);
        TerminalHelper.NewLine();
        TerminalHelper.WriteLine("进入: /room in <会议名>　当前房间直接推进: /room");
    }

    /// <summary>
    /// <c>/room in</c> — 按名称或 ID 进入会议。
    /// </summary>
    private static async Task EnterAsync(ChatCommandContext context, ITeamManager teamManager, string[] rest) {
        if (RejectExtraArgs(rest, 1, "/room in <会议名或团队ID>")) return;
        if (rest.Length == 0) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}用法: /room in <会议名或团队ID>{AnsiStyleEnumConstants.Reset}");
            return;
        }

        var raw = rest[0].Trim();
        var team = await teamManager.GetTeamAsync(TeamId.From(raw), context.CancellationToken).ConfigureAwait(false);
        team ??= await teamManager.GetTeamByNameAsync(raw, context.CancellationToken).ConfigureAwait(false);

        if (team is null) {
            // 退一步做模糊匹配：用户记不住 team_0064_2026xxx 这种后缀。
            var teams = await teamManager.ListTeamsAsync(context.CancellationToken).ConfigureAwait(false);
            var matches = teams.Where(t => t.TeamName.Contains(raw, StringComparison.OrdinalIgnoreCase)).ToList();
            if (matches.Count == 1) {
                team = matches[0];
            } else if (matches.Count > 1) {
                TerminalHelper.WriteLine($"{TerminalColors.Error}'{raw}' 命中 {matches.Count} 个会议，请写全名:{AnsiStyleEnumConstants.Reset}");
                foreach (var match in matches) {
                    TerminalHelper.WriteLine($"  · {match.TeamName}（{match.TeamId}）");
                }
                return;
            }
        }

        if (team is null) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}找不到会议 '{raw}'。用 /room ls 看有哪些。{AnsiStyleEnumConstants.Reset}");
            return;
        }

        var fs = ResolveFileSystem(context);
        await RoomSession.SaveAsync(fs, team.TeamId, context.CancellationToken).ConfigureAwait(false);

        var mode = await teamManager.GetSpeakingModeAsync(team.TeamId, context.CancellationToken).ConfigureAwait(false);
        var budget = await teamManager.GetBudgetAsync(team.TeamId, context.CancellationToken).ConfigureAwait(false);
        TerminalHelper.WriteLine($"已进入: {team.TeamName}（{team.TeamId}）· {DescribeMode(mode)}");
        TerminalHelper.WriteLine($"成员 {team.MemberDetails.Count} 人 · 总池 {MeetingBudget.FormatUsd(budget.TotalUsd)} USD · 已花 {MeetingBudget.FormatUsd(budget.SpentUsd)} USD · 剩余 {MeetingBudget.FormatUsd(budget.RemainingUsd)} USD");
        TerminalHelper.WriteLine("敲 /room 推进一回合；/room who 看成员明细。");
    }

    /// <summary>
    /// <c>/room out</c> — 退出当前房间（只清指针，不动数据）。
    /// </summary>
    private static async Task LeaveAsync(ChatCommandContext context, string[] rest) {
        if (RejectExtraArgs(rest, 0, "/room out")) return;

        var fs = ResolveFileSystem(context);
        var current = await RoomSession.LoadAsync(fs, context.CancellationToken).ConfigureAwait(false);
        if (current is null) {
            TerminalHelper.WriteLine("当前不在任何聊天室里。");
            return;
        }
        await RoomSession.ClearAsync(fs, context.CancellationToken).ConfigureAwait(false);
        TerminalHelper.WriteLine($"已退出聊天室 {current}。会议数据、记录、账单都还在，/room in 可以再进。");
    }

    /// <summary>
    /// <c>/room say [n]</c> — 在当前房间连续推进 n 个回合（默认 1）。
    /// </summary>
    private static async Task SayAsync(ChatCommandContext context, ITeamManager teamManager, string[] rest) {
        if (RejectExtraArgs(rest, 1, "/room say [n]")) return;

        var team = await ResolveCurrentTeamAsync(context, teamManager).ConfigureAwait(false);
        if (team is null) {
            return;
        }

        var turns = 1;
        if (rest.Length > 0 && (!int.TryParse(rest[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out turns) || turns <= 0 || turns > 50)) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}回合数应为 1-50 的整数（收到 {rest[0]}）{AnsiStyleEnumConstants.Reset}");
            return;
        }

        await RunTurnsAsync(context, teamManager, team, turns).ConfigureAwait(false);
    }

    /// <summary>
    /// <c>/room log [n]</c> — 打印最近 n 条房间消息（默认 20）。
    /// </summary>
    private static async Task LogAsync(ChatCommandContext context, ITeamManager teamManager, string[] rest) {
        if (RejectExtraArgs(rest, 1, "/room log [n]")) return;

        var team = await ResolveCurrentTeamAsync(context, teamManager).ConfigureAwait(false);
        if (team is null) {
            return;
        }

        var limit = 20;
        if (rest.Length > 0 && (!int.TryParse(rest[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out limit) || limit <= 0 || limit > 200)) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}条数应为 1-200 的整数（收到 {rest[0]}）{AnsiStyleEnumConstants.Reset}");
            return;
        }

        var messages = await teamManager.GetTeamMessagesAsync(team.TeamId, limit, context.CancellationToken).ConfigureAwait(false);
        if (messages.Count == 0) {
            TerminalHelper.WriteLine("这个房间还没有发言记录。");
            return;
        }

        TerminalHelper.WriteLine($"=== {team.TeamName} 最近 {messages.Count} 条 ===");
        foreach (var message in messages) {
            var time = message.Timestamp.ToLocalTime().ToString("MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
            TerminalHelper.WriteLine($"{TerminalColors.Muted}{time}{AnsiStyleEnumConstants.Reset}  {message.SenderId}: {message.Content}");
        }
    }

    /// <summary>
    /// <c>/room who</c> — 成员在线状态、各自额度与花费、会议总池。
    /// </summary>
    private static async Task WhoAsync(ChatCommandContext context, ITeamManager teamManager, string[] rest) {
        if (RejectExtraArgs(rest, 0, "/room who")) return;

        var team = await ResolveCurrentTeamAsync(context, teamManager).ConfigureAwait(false);
        if (team is null) {
            return;
        }

        var budget = await teamManager.GetBudgetAsync(team.TeamId, context.CancellationToken).ConfigureAwait(false);
        var mode = await teamManager.GetSpeakingModeAsync(team.TeamId, context.CancellationToken).ConfigureAwait(false);

        TerminalHelper.WriteLine($"=== {team.TeamName}（{team.TeamId}）===");
        TerminalHelper.WriteLine($"模式: {DescribeMode(mode)}");
        TerminalHelper.WriteLine($"总池: {MeetingBudget.FormatUsd(budget.TotalUsd)} USD · 已花 {MeetingBudget.FormatUsd(budget.SpentUsd)} USD · 剩余 {MeetingBudget.FormatUsd(budget.RemainingUsd)} USD");
        TerminalHelper.NewLine();
        TerminalHelper.WriteLine("成员:");

        foreach (var member in team.MemberDetails.OrderBy(m => m.JoinedAt)) {
            var offline = budget.OfflineOf(member.AgentId);
            var state = member.IsActive ? "在线" : $"冻结（{FormatStatus(offline?.Status)}）";
            var quota = member.Model?.QuotaUsd is { } q ? $"{MeetingBudget.FormatUsd(q)} USD" : "仅总池";
            var model = member.Model is { } m ? $"{m.ModelId} @ {DescribeEndpoint(m.Endpoint)}" : "未挂模型";
            TerminalHelper.WriteLine($"  {(member.IsActive ? "·" : "×")} {member.AgentId}{(member.Role is null ? string.Empty : $"（{member.Role}）")} — {state}");
            TerminalHelper.WriteLine($"      {model} · 额度 {quota} · 已花 {MeetingBudget.FormatUsd(budget.SpentOf(member.AgentId))} USD");
            if (offline is { } record && !member.IsActive) {
                TerminalHelper.WriteLine($"      {TerminalColors.Muted}原因: {record.Reason}{AnsiStyleEnumConstants.Reset}");
            }
        }

        var frozen = team.MemberDetails.Where(m => !m.IsActive).Select(m => m.AgentId).ToList();
        if (frozen.Count > 0) {
            TerminalHelper.WriteLine(string.Empty);
            TerminalHelper.WriteLine($"冻结成员: {string.Join(", ", frozen)}");
            TerminalHelper.WriteLine($"恢复: /room rejoin {frozen[0]} [追加额度]　加钱: /room topup <金额> [成员]");
        }
    }

    /// <summary>
    /// <c>/room topup &lt;金额&gt; [成员]</c> — 给会议总池或某成员额度加钱。
    /// </summary>
    private static async Task TopUpAsync(ChatCommandContext context, ITeamManager teamManager, string[] rest) {
        var cancellationToken = context.CancellationToken;
        if (rest.Length == 0) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}用法: /room topup <金额> [成员]　例: /room topup 5 / /room topup 2 alice{AnsiStyleEnumConstants.Reset}");
            return;
        }
        if (RejectExtraArgs(rest, 2, "/room topup <金额> [成员]")) return;

        var team = await PickTeamForBareActionAsync(context, teamManager).ConfigureAwait(false);
        if (team is null) {
            return;
        }

        if (!decimal.TryParse(rest[0], NumberStyles.Number, CultureInfo.InvariantCulture, out var amount) || amount <= 0m) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}金额应为正数（收到 {rest[0]}）{AnsiStyleEnumConstants.Reset}");
            return;
        }

        var memberId = rest.Length > 1 ? AgentId.From(rest[1]) : (AgentId?)null;
        var outcome = await MeetingControl.TopUpAsync(teamManager, team.TeamId, amount, memberId, cancellationToken).ConfigureAwait(false);
        PrintOutcome(outcome);
    }

    /// <summary>
    /// <c>/room rejoin &lt;成员&gt; [追加额度]</c> — 让冻结成员回到座位。
    /// </summary>
    private static async Task RejoinAsync(ChatCommandContext context, ITeamManager teamManager, string[] rest) {
        var cancellationToken = context.CancellationToken;
        if (rest.Length == 0) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}用法: /room rejoin <成员> [追加额度]　例: /room rejoin alice 2{AnsiStyleEnumConstants.Reset}");
            return;
        }
        if (RejectExtraArgs(rest, 2, "/room rejoin <成员> [追加额度]")) return;

        var team = await PickTeamForBareActionAsync(context, teamManager).ConfigureAwait(false);
        if (team is null) {
            return;
        }

        var addQuota = 0m;
        if (rest.Length > 1 && (!decimal.TryParse(rest[1], NumberStyles.Number, CultureInfo.InvariantCulture, out addQuota) || addQuota < 0m)) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}追加额度应为非负数字（收到 {rest[1]}）{AnsiStyleEnumConstants.Reset}");
            return;
        }

        var outcome = await MeetingControl.RejoinAsync(teamManager, team.TeamId, AgentId.From(rest[0]), addQuota, cancellationToken).ConfigureAwait(false);
        PrintOutcome(outcome);
    }

    /// <summary>
    /// <c>/room model &lt;成员&gt; &lt;模型&gt; [--endpoint URL] [--provider 协议] [--quota 金额]</c> — 换模型/修端点，不重建房间。
    /// </summary>
    private static async Task ModelAsync(ChatCommandContext context, ITeamManager teamManager, string[] rest) {
        var cancellationToken = context.CancellationToken;
        if (rest.Length < 2) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}用法: /room model <成员> <模型> [--endpoint URL] [--provider 协议/供应商] [--quota 金额]{AnsiStyleEnumConstants.Reset}");
            TerminalHelper.WriteLine("  例: /room model alice qwen-max --endpoint http://127.0.0.1:8003/v1");
            return;
        }

        var team = await PickTeamForBareActionAsync(context, teamManager).ConfigureAwait(false);
        if (team is null) {
            return;
        }

        var (optionsOk, endpoint, provider, quota) = ParseModelOptions(rest);
        if (!optionsOk) {
            return;
        }

        var patch = new MemberModelPatch {
            ModelId = rest[1],
            Provider = provider,
            Endpoint = endpoint,
            QuotaUsd = quota,
            PatchQuota = quota is not null,
        };
        var outcome = await MeetingControl
            .SetModelAsync(teamManager, team.TeamId, AgentId.From(rest[0]), patch, null, cancellationToken)
            .ConfigureAwait(false);
        PrintOutcome(outcome);
    }

    private static (bool Ok, string? Endpoint, string? Provider, decimal? Quota) ParseModelOptions(string[] rest) {
        string? endpoint = null;
        string? provider = null;
        decimal? quota = null;

        for (var i = 2; i < rest.Length; i++) {
            var flag = rest[i];
            var value = i + 1 < rest.Length ? rest[i + 1] : null;
            switch (flag) {
                case "--endpoint":
                case "-e":
                    if (string.IsNullOrWhiteSpace(value) || value.StartsWith("-", StringComparison.Ordinal)) {
                        TerminalHelper.WriteLine($"{TerminalColors.Error}--endpoint 需要一个 URL{AnsiStyleEnumConstants.Reset}");
                        return (false, null, null, null);
                    }
                    endpoint = value;
                    i++;
                    break;
                case "--provider":
                case "-p":
                    if (string.IsNullOrWhiteSpace(value) || value.StartsWith("-", StringComparison.Ordinal)) {
                        TerminalHelper.WriteLine($"{TerminalColors.Error}--provider 需要一个协议名或供应商标识（如 openai-compatible / deepseek）{AnsiStyleEnumConstants.Reset}");
                        return (false, null, null, null);
                    }
                    provider = value;
                    i++;
                    break;
                case "--quota":
                case "-q":
                    if (value is null || !decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed) || parsed < 0m) {
                        TerminalHelper.WriteLine($"{TerminalColors.Error}--quota 应为非负数字{AnsiStyleEnumConstants.Reset}");
                        return (false, null, null, null);
                    }
                    quota = parsed;
                    i++;
                    break;
                default:
                    TerminalHelper.WriteLine($"{TerminalColors.Error}不认识的参数: {flag}{AnsiStyleEnumConstants.Reset}");
                    TerminalHelper.WriteLine("  可用: --endpoint URL / --provider 协议 / --quota 金额");
                    return (false, null, null, null);
            }
        }
        return (true, endpoint, provider, quota);
    }

    /// <summary>
    /// 跑回合 — 真正的「点名 → 成员自己的模型 → 按 token 扣费 → 发言落库」链路。
    /// </summary>
    private static async Task RunTurnsAsync(ChatCommandContext context, ITeamManager teamManager, TeamInfo team, int turns) {
        var factory = context.Services.GetService(typeof(IQueryServiceFactory)) as IQueryServiceFactory;
        if (factory is null) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}查询服务未初始化，无法真实调用模型（需要装配 LLM 子系统）{AnsiStyleEnumConstants.Reset}");
            return;
        }

        var runner = new MeetingTurnRunner(teamManager, factory);
        TerminalHelper.WriteLine($"=== {team.TeamName} · 推进 {turns} 回合 ===");

        for (var i = 0; i < turns; i++) {
            TerminalHelper.WriteLine($"{TerminalColors.Muted}第 {i + 1}/{turns} 回合，正在等成员发言…{AnsiStyleEnumConstants.Reset}");
            var result = await runner.RunTurnAsync(team.TeamId, context.CancellationToken).ConfigureAwait(false);
            PrintTurn(result);

            // 没人在线 / 房间失败时继续跑也没意义，早停比空转 50 次好。
            if (!result.Success && result.Status is "no_speaker" or "failed") {
                break;
            }
        }
    }

    /// <summary>
    /// 打印一个回合的结果（发言/沉默/让贤/失败）。
    /// </summary>
    private static void PrintTurn(MeetingTurnResult result) {
        if (!result.Success) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}回合失败: {result.Error}{AnsiStyleEnumConstants.Reset}");
            if (result.MemberWentOffline) {
                TerminalHelper.WriteLine($"  {TerminalColors.Warning}成员 {result.SpeakerId} 已掉线: {result.OfflineReason}{AnsiStyleEnumConstants.Reset}");
            }
            return;
        }

        var speaker = result.SpeakerId is { IsEmpty: false } speakerId ? speakerId.Value : "(未知)";
        var model = result.ModelLabel is { } label ? $"（{label}）" : string.Empty;

        switch (result.Choice) {
            case SpeechChoice.StaySilent:
                TerminalHelper.WriteLine($"— {speaker}{model} 这轮没话说（沉默）· 花费 {MeetingBudget.FormatUsd(result.ActualCostUsd)} USD");
                break;
            case SpeechChoice.Yield:
                TerminalHelper.WriteLine($"→ {speaker}{model} 让贤给 {result.Content} · 花费 {MeetingBudget.FormatUsd(result.ActualCostUsd)} USD");
                break;
            default:
                TerminalHelper.WriteLine($"{speaker}{model}: {result.Content}");
                TerminalHelper.WriteLine($"{TerminalColors.Muted}   花费 {MeetingBudget.FormatUsd(result.ActualCostUsd)} USD · 剩余 {MeetingBudget.FormatUsd(result.RemainingUsd)} USD · token {result.PromptTokens}/{result.CompletionTokens}{AnsiStyleEnumConstants.Reset}");
                break;
        }

        if (result.MemberWentOffline) {
            TerminalHelper.WriteLine($"{TerminalColors.Warning}  ⚠ 成员 {speaker} 已掉线: {result.OfflineReason}{AnsiStyleEnumConstants.Reset}");
            TerminalHelper.WriteLine($"   恢复: /room rejoin {speaker} [追加额度]");
        }
        if (result.Note is { } note) {
            TerminalHelper.WriteLine($"{TerminalColors.Muted}   {note}{AnsiStyleEnumConstants.Reset}");
        }
    }

    /// <summary>
    /// 解析当前房间；没有则打印引导。
    /// </summary>
    private static async Task<TeamInfo?> ResolveCurrentTeamAsync(ChatCommandContext context, ITeamManager teamManager) {
        var fs = ResolveFileSystem(context);
        var current = await RoomSession.LoadAsync(fs, context.CancellationToken).ConfigureAwait(false);
        if (current is not { } currentTeamId) {
            TerminalHelper.WriteLine("还没进入聊天室。用 /room 自动进入，或 /room ls 看看有哪些。");
            return null;
        }

        var team = await teamManager.GetTeamAsync(currentTeamId, context.CancellationToken).ConfigureAwait(false);
        if (team is null) {
            await RoomSession.ClearAsync(fs, context.CancellationToken).ConfigureAwait(false);
            TerminalHelper.WriteLine($"{TerminalColors.Error}聊天室 {currentTeamId} 已不存在，已退出。用 /room ls 重新选择。{AnsiStyleEnumConstants.Reset}");
        }
        return team;
    }

    /// <summary>
    /// topup / rejoin / model 这类「只操作当前房间」的命令用这个解析（带引导文案）。
    /// </summary>
    private static Task<TeamInfo?> PickTeamForBareActionAsync(ChatCommandContext context, ITeamManager teamManager) =>
        ResolveCurrentTeamAsync(context, teamManager);

    /// <summary>
    /// 把「整串参数」拆成多段 — 某些宿主（slash_call / 快捷键）会把 <c>alice qwen-max --quota 1</c> 塞进一个字段，
    /// 直接按位置取参会误判成「参数不足」。只在单段且确实含空格时拆，避免拆坏含空格的会议名。
    /// </summary>
    /// <param name="rest">子命令之后的参数。</param>
    /// <returns>拆分后的参数。</returns>
    private static string[] ExpandArgs(string[] rest) {
        if (rest.Length != 1 || rest[0].IndexOf(' ', StringComparison.Ordinal) < 0) {
            return rest;
        }
        return rest[0].Split(' ', StringSplitOptions.RemoveEmptyEntries);
    }

    /// <summary>
    /// 多余位置参数统一拒绝 — 静默忽略会让用户以为命令按他的意思执行了。
    /// </summary>
    /// <returns>true 表示已报错，调用方应立即返回。</returns>
    private static bool RejectExtraArgs(string[] rest, int allowed, string usage) {
        if (rest.Length <= allowed) return false;

        TerminalHelper.WriteLine($"{TerminalColors.Error}多余参数: {string.Join(" ", rest[allowed..])}{AnsiStyleEnumConstants.Reset}");
        TerminalHelper.WriteLine($"用法: {usage}");
        return true;
    }

    private static void PrintOutcome(MeetingActionResult outcome) {
        if (outcome.Success) {
            foreach (var line in outcome.Lines) {
                TerminalHelper.WriteLine(line);
            }
            return;
        }
        TerminalHelper.WriteLine($"{TerminalColors.Error}{outcome.Error}{AnsiStyleEnumConstants.Reset}");
        foreach (var hint in outcome.Lines) {
            TerminalHelper.WriteLine($"  · {hint}");
        }
    }

    private static void PrintTeamTable(IReadOnlyList<TeamInfo> teams, TeamId? currentTeamId) {
        TerminalHelper.WriteLine("会议（房间）:");
        foreach (var team in teams.OrderByDescending(t => t.CreatedAt)) {
            var marker = team.TeamId == currentTeamId ? "*" : " ";
            var members = team.MemberDetails.Count == 0 ? team.Members.Count : team.MemberDetails.Count;
            TerminalHelper.WriteLine($"{marker} {team.TeamName}  （{team.TeamId}）· {members} 人");
        }
        if (currentTeamId is not null) {
            TerminalHelper.WriteLine($"{TerminalColors.Muted}* 表示当前所在房间{AnsiStyleEnumConstants.Reset}");
        }
    }

    private static string DescribeMode(SpeakingMode mode) =>
        mode == SpeakingMode.RoundRobin ? "轮盘辩论（每人一轮，有话才说）" : "自由聊天";

    private static string DescribeEndpoint(string? endpoint) =>
        string.IsNullOrWhiteSpace(endpoint) ? "供应商默认端点" : endpoint;

    private static string FormatStatus(PresenceStatus? status) => status switch {
        PresenceStatus.QuotaExhausted => "额度不足",
        PresenceStatus.TooManyErrors => "连续错误",
        PresenceStatus.Manual => "手动停权",
        PresenceStatus.Active => "在线",
        null => "未知",
        _ => status.ToString() ?? "未知",
    };

    /// <summary>
    /// 从容器取文件系统；取不到时照片房状态退化为进程内（不阻塞主流程）。
    /// </summary>
    private static IFileSystem? ResolveFileSystem(ChatCommandContext context) =>
        context.Services.GetService(typeof(IFileSystem)) as IFileSystem;

    private static void PrintHelp() {
        TerminalHelper.WriteLine("=== /room 多模型聊天室 ===");
        TerminalHelper.WriteLine("开场:");
        TerminalHelper.WriteLine("  /room init               生成 .jcc/meeting.json 模板");
        TerminalHelper.WriteLine("  /room new [路径]         按配置开会（默认 .jcc/meeting.json）并进入");
        TerminalHelper.WriteLine("开会:");
        TerminalHelper.WriteLine("  /room                    当前房间推进一回合（没进房间时自动选/列）");
        TerminalHelper.WriteLine("  /room say [n]            连续推进 n 回合");
        TerminalHelper.WriteLine("  /room log [n]            看最近 n 条发言（默认 20）");
        TerminalHelper.WriteLine("  /room who                成员在线状态 + 各自额度花费 + 会议总池");
        TerminalHelper.WriteLine("房间:");
        TerminalHelper.WriteLine("  /room ls                 列出所有会议");
        TerminalHelper.WriteLine("  /room in <会议名|ID>     进入某个会议（支持名字片段）");
        TerminalHelper.WriteLine("  /room out                退出当前房间（只清指针，数据都在）");
        TerminalHelper.WriteLine("额度与成员:");
        TerminalHelper.WriteLine("  /room topup <金额> [成员]      给总池或某成员加钱");
        TerminalHelper.WriteLine("  /room rejoin <成员> [金额]     让冻结成员回座（可顺便加钱）");
        TerminalHelper.WriteLine("  /room model <成员> <模型> [--endpoint URL] [--provider 协议/供应商] [--quota 金额]");
        TerminalHelper.WriteLine("  例: /room model alice qwen-max --endpoint http://127.0.0.1:8003/v1");
        TerminalHelper.NewLine();
        TerminalHelper.WriteLine($"{TerminalColors.Muted}轮盘模式需要 JCC_TEAM_ROUND_ROBIN=1；成员密钥只放环境变量（api_key_env 写变量名）。{AnsiStyleEnumConstants.Reset}");
    }

    /// <summary>
    /// meeting.json 模板 — 字段名与 <see cref="MeetingConfig"/> 对齐，注释用下划线前缀字段承载（反序列化会忽略未知字段）。
    /// </summary>
    private const string MeetingTemplate = """
{
  "_help": "改这个文件就能开会。members 里每个角色挂一个模型；api_key_env 只写环境变量名，绝不写密钥本身。",
  "_help_endpoint": "endpoint 可以是官方地址，也可以是本地反向代理（如 http://127.0.0.1:8001/v1），一个成员一个端点。",
  "_help_quota": "quota_usd 是这个成员的额度上限；填 null 表示只受会议总池约束。",

  "meeting_name": "周会",
  "speaking_mode": "round_robin",
  "waterline": 3,
  "budget_usd": 5,

  "members": [
    {
      "id": "alice",
      "role": "moderator",
      "model": "deepseek-chat",
      "provider": "openai-compatible",
      "endpoint": "https://api.deepseek.com/v1",
      "api_key_env": "DEEPSEEK_API_KEY",
      "quota_usd": 1.5
    },
    {
      "id": "bob",
      "role": "member",
      "model": "glm-5",
      "provider": "openai-compatible",
      "endpoint": "http://127.0.0.1:8002/v1",
      "api_key_env": "BOB_API_KEY",
      "quota_usd": 1.5
    }
  ]
}
""";
}

/// <summary>
/// 当前房间指针 — 让用户在 TUI 里「进去一次，之后 /room 就是发言」，不用每次重复团队 ID。
/// <para>落地在 <c>~/.jcc/teams/current-room</c>，跨 TUI 重启仍然记得；写失败时退化为进程内。</para>
/// </summary>
internal static class RoomSession {
    private static TeamId? _cached;

    private static string StatePath => System.IO.Path.Combine(AppDataConstants.TeamsDirectory, "current-room");

    /// <summary>读取当前房间 ID；没有返回 null。</summary>
    /// <param name="fs">文件系统（null 时只用进程内缓存）。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>团队 ID 或 null。</returns>
    public static async Task<TeamId?> LoadAsync(IFileSystem? fs, CancellationToken cancellationToken) {
        if (_cached is not null) {
            return _cached;
        }
        if (fs is null) {
            return null;
        }

        try {
            var path = StatePath;
            if (!fs.FileExists(path)) {
                return null;
            }
            var text = (await fs.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false)).Trim();
            if (text.Length == 0) {
                return null;
            }
            var teamId = TeamId.From(text);
            _cached = teamId;
            return teamId;
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            Diag.WriteLine($"[ROOM] 读取当前房间失败: {ex.Message}");
            return null;
        }
    }

    /// <summary>保存当前房间 ID。</summary>
    /// <param name="fs">文件系统（null 时只写进程内缓存）。</param>
    /// <param name="teamId">团队 ID。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>任务。</returns>
    public static async Task SaveAsync(IFileSystem? fs, TeamId teamId, CancellationToken cancellationToken) {
        _cached = teamId;
        if (fs is null) {
            return;
        }

        try {
            var path = StatePath;
            var directory = System.IO.Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory)) {
                fs.CreateDirectory(directory);
            }
            await fs.WriteAllTextAsync(path, teamId.Value, cancellationToken).ConfigureAwait(false);
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            Diag.WriteLine($"[ROOM] 保存当前房间失败（仅本次会话有效）: {ex.Message}");
        }
    }

    /// <summary>清除当前房间指针。</summary>
    /// <param name="fs">文件系统（null 时只清进程内缓存）。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>任务。</returns>
    public static async Task ClearAsync(IFileSystem? fs, CancellationToken cancellationToken) {
        _cached = null;
        if (fs is null) {
            return;
        }

        try {
            var path = StatePath;
            if (fs.FileExists(path)) {
                fs.DeleteFile(path);
            }
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            Diag.WriteLine($"[ROOM] 清除当前房间失败: {ex.Message}");
        }
    }
}
