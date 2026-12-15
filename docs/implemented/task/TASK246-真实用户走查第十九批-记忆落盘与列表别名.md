# TASK246 真实用户走查第十九批 — 记忆落盘、列表别名与命令参数边界

- 走查面：`jcc -p` 真实入口，场景覆盖记忆、技能、任务、MCP、Hook、Bridge、Peers。
- 起点基线：`origin/main = 4b3ef3a34`（第十八批已合入）。
- 规矩继承 [ADR 0201](../adr/architecture/0201-real-user-experience-priority-and-evidence.md)：只认真机、一次一个根因、P0→P3、不删文件、不自动 pull，攒批提 PR。
- 节奏调整：按用户要求不再“改一点跑一次”，本轮剩余改动批量收口，仅做一次统一编译与针对性测试，全量交给 PR CI。

## 1. 优先级与结论

| 优先级 | 问题 | 用户感受 | 结论 |
|--------|------|----------|------|
| P0 | `/memory add` 回执“记忆已添加”，但 `MemoryStore` 把 memdir 目录当文件写，写入必失败；且写入的聚合快照不是 `MemoryScanner` 扫描的单条记忆 | 添加成功，`/memory db`、搜索、健康报告都查不到 | 已修：快照落到 `memdir/memories.json`；同时补写扫描器可见的 `users/<id>/<memoryId>.json` |
| P1 | `/skills list`、`/memory list`、`/tasks list` 报“未知操作: list” | 最自然的列表写法被拒 | 已修：三个命令支持显式 `list`，并拒绝多余参数 |
| P1 | `/memory add --type bogus` 静默按 User 保存；`--type` 缺值把选项文本写进记忆 | 类型/内容与预期不一致，却回执成功 | 已修：非法类型、缺值、未知选项均拒绝且不落库 |
| P2 | `/memory search query --type bogus` 静默忽略类型；多余参数被忽略 | 以为过滤已生效 | 已修：校验类型选项与多余参数，类型统一转规范名 |
| P2 | `/mcp enable` 缺目标时提示“用法: /mcp 启用 ...”，但实际只接受 `enable` | 按提示操作反而报未知操作 | 已修：提示改用真实子命令，并拒绝多余参数 |
| P2 | `/hooks test PreToolUse x` 把 `PreToolUse x` 整串当事件 | Usage 声明的 matcher 永远用不了 | 已修：按 3 段拆分并展示 matcher |
| P3 | `/peers extra`、`/bridge status extra` 静默忽略参数 | 以为参数生效 | 已修：统一拒绝并给出用法 |
| P3 | `/memory open|stats|health extra` 静默忽略参数 | 以为参数生效 | 已修：无参信息子命令统一拒绝多余参数 |

## 2. 验收表

| 基建实现 | 消费点 | 已实现 | 已验收（真机） |
|----------|--------|--------|----------------|
| `MemoryStore.ResolveStoreFilePath`：目录 → `memories.json`，显式 `.json` 保持兼容 | `MemoryStore` 构造、加载、保存 | 目录输入解析到目录内快照；`MemoryStoreTests` 49/49 | `ux34` 数据根下 `/memory add` 生成 `memdir/memories.json`，无写入异常 |
| `MemoryManagementService.AddMemoryAsync` 返回 `MemoryEntry` 并补写单条 JSON | `/memory add`、`/memory db`、搜索、健康报告 | 新增 `MemoryPaths`/`IFileOperationService` 可选依赖；`AddMemory` 返回条目；写入失败抛错 | 同一记忆添加后，新进程 `/memory db` 显示 `[id] [User]` 与内容；`/memory search` 命中 |
| `MemorySubCommand.List` + `/memory list` | `MemoryCommand` 分派、枚举反查、错误提示 | 枚举 9 项，`list` 与 `db` 共用列表；>2 参数拒绝 | `/memory list` 列出已有记忆；`/memory list extra extra` 提示用法；`/memory` 仍显示记忆文件 |
| `/skills` 显式 `list` | `SkillsCommand` 分派与元数据 | Usage/Enum/ArgumentHint 同步；`info` 多余参数拒绝 | `/skills list` 正常；`/skills list extra`、`/skills info demo extra` 拒绝；`bogus` 未知操作 |
| `/tasks` 显式 `list` | `TasksCommand` 分派与元数据 | Usage/Enum/错误提示同步；显式 list 不查任务服务 | `/tasks list` 正常；`/tasks list extra` 拒绝 |
| `TryParseAddArguments` | `/memory add` 选项解析 | 非法类型/缺值/未知选项返回错误文本，主流程不调用服务 | `/memory add 选项校验 --type bogus`、`--type`、`--bogus x` 均拒绝；`--type Feedback --tags a,b` 成功 |
| `/memory search` 选项校验 | `SearchMemoryAsync` | 只接受 `--type <类型>`；类型转 `GetName()` 规范名 | 非法类型/缺值/多余参数拒绝；`--type feedback` 命中 Feedback 记忆 |
| `ToggleServerAsync` 用法修正 + 参数守卫 | `/mcp enable|disable` | Usage 使用 `enable/disable`；`args.Length > 2` 拒绝 | 缺目标输出真实用法；`enable all extra` 在触达客户端前拒绝 |
| `TestHook` 三段拆分 | `/hooks test <event> [matcher]` | event 与 matcher 分离；matcher 去除外层引号 | `test PreToolUse x` 输出事件与 `匹配器: x`；`bogus` 仍报未知事件 |
| `/peers`、`/bridge` 参数守卫 | 两个状态/视图命令 | 额外参数在查询服务前拒绝 | `/peers extra`、`/bridge status extra`、`/bridge qr extra` 均只输出用法 |
| `/memory open|stats|health` 参数守卫 | `MemoryCommand` 无参分支 | `RejectExtraArgs` 统一提示 | 三个子命令带 `extra` 均拒绝，无参路径正常 |
| 参考文档再生成 | `docs/reference/slash-commands.md` | 生成器从源码重跑 | `Gen-UserReferenceDocs.py --check` 通过 |

### 验证命令与结果

- `dotnet build modules/apps/cli/JoinCode.csproj -m:1 -v q --nologo`：0 警告 0 错误。
- `dotnet test modules/storage/vault_memdir_tests/Vault.Memdir.Tests.csproj --filter 'FullyQualifiedName~MemoryStoreTests|FullyQualifiedName~MemoryManagementServiceAddMemoryTests'`：57/57。
- `dotnet test modules/composition/composition_tests/Composition.Tests.csproj --filter 'FullyQualifiedName~MemoryCommandTest'`：44/44。
- `dotnet test ... --filter 'FullyQualifiedName~SkillsCommandTest'`：14/14。
- `dotnet test ... --filter 'FullyQualifiedName~TasksCommandTest'`：13/13。
- `dotnet test ... --filter 'FullyQualifiedName~McpCommandTest'`：31/31。
- `dotnet test ... --filter 'FullyQualifiedName~HooksCommandTest'`：21/21。
- `dotnet test ... --filter 'FullyQualifiedName~PeersCommandTest'`：5/5。
- 真机探针：`JCC_APP_DATA_FOLDER=D:\project\w2\.xxx\ux34\jccdata`，工作目录 `%TEMP%\jcc-nongit-probe`，逐条命令输出见 PR 描述。

## 3. 提交清单（按根因）

1. 记忆添加写入扫描器可见文件。
2. `/skills` 支持显式 `list`。
3. `/memory` 支持 `list` 别名。
4. `/tasks` 支持显式 `list`。
5. MCP 开关用法提示使用真实子命令。
6. `/hooks test` 正确拆分事件与匹配器。
7. `/peers` 拒绝多余参数。
8. `/bridge` 子命令拒绝多余参数。
9. `/memory add` 拒绝非法类型与缺失选项值。
10. `/memory search` 校验类型选项与多余参数。
11. `/memory` 无参信息命令拒绝多余参数。
12. 重新生成斜杠命令参考文档。
13. 本走查台账。

## 4. 未验证与残余

- 本轮按用户要求未逐条跑全量；PR CI 负责全量构建与测试。
- `/thinkback extra` 仍按既有测试契约回退为 1 条，未改语义。
- `/ide detect extra` 等隐藏平台命令仍可能忽略多余参数，未在本批扩大范围。
- 记忆快照与单条文件目前双写，属于兼容过渡；若后续统一存储模型，可再收敛为单写。

<!-- 🤖 Auto Decision:
决策: 记忆落盘采用“聚合快照 + 扫描器可见单条文件”双写；列表别名直接复用现有无参列表；选项解析改为白名单校验而非静默回退。
原因: 只修快照路径仍无法让 /memory db 看到新增记忆；静默回退会把拼错参数变成成功回执，违背“用户看到的成功必须真实”。
替代方案: ①只改 MemoryStore 路径（否决：db/搜索仍查不到）；②让 list 作为纯文档别名不实现（否决：用户最自然的输入仍被拒）；③继续逐条真机验证（用户明确要求提速，改为批量编译+CI）。
验证: 记忆添加后新进程 db 可见；三个 list 别名与参数边界真机通过；MCP/Hook/Peers/Bridge 用法与拒绝路径真机通过。
-->
