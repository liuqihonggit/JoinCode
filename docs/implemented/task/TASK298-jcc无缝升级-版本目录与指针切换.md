# TASK298 jcc 无缝升级 — 版本目录与指针切换

- 起点：`w2 = 8b0370d52`（承接 TASK297 提交 `9e6affc41`）。
- 依据：[ADR 0201](../adr/architecture/0201-real-user-experience-priority-and-evidence.md)（输入—预期—实际—修复—复验闭环）、[HubLaunchCoordinator](../../../modules/apps/cli/core/commands/core/HubLaunchCoordinator.cs) 的指纹目录先例（同目录常驻进程锁 178 个 DLL → 固化到 `%LOCALAPPDATA%\jcc\hub\{指纹}\`）。
- 范围：PATH 包装脚本（`jcc` / `jcc.cmd` / `gh` / `gh.cmd`）、部署脚本 `Deploy-JccDev.ps1`。不触碰 C# 消费逻辑——`AppContext.BaseDirectory` 天然指向 jcc.exe 所在目录，工具节点按 `<jcc.exe 目录>/tools/<组>/` 发现，整条链随 jcc.exe 的物理目录自动跟随。
- 诉求：升级期间长驻 `jcc gh ... --watch` 正在运行，不杀进程、不被 DLL 文件锁阻断，升级后新调用走新版本、老 watch 不受影响。jcc 与 gh 两条入口都要满足。

## 1. 真实证据与根因（改造前）

| # | 输入 | 实际输出 | 判定 |
|---|------|---------|------|
| 1 | 两个并发 `jcc gh pr checks 1081 --json` | A exit 0 / 3371ms，B exit 0 / 3093ms，输出一致 | 排除「多进程不能共存」——只读并发无问题 |
| 2 | watch 进程运行时跑 `Deploy-JccDev.ps1 -SkipBuild` | `Copy-Item ... being used by another process`（`Abstractions.Configuration.dll`），重试 3 次仍失败 | 根因是**升级覆盖已映射的 DLL**，不是进程互斥 |
| 3 | `jcc.d` 布局 | 所有 exe/dll/tools 混在 `jcc.d/dev/` 单一目录 | 新版本与老进程共用物理路径，必然撞锁 |

根因：`GhSubCommand` 用 `ProcessStartInfo` 拉起 `jcc-gh.exe` 卫星进程（ADR 0157），`--watch` 让它常驻并映射 `dev/` 下的 DLL；Windows 对已映射 DLL 加文件锁，部署脚本用 `Copy-Item -Force` 原地覆盖同一路径即失败。这是 OS 语义，不是 jcc/gh 的功能限制。

## 2. 设计决策

**逻辑分支名与物理版本目录解耦**（Hub 指纹目录思路下沉到部署层）：

```
C:/Users/54076/bin/jcc.d/
  dev -> releases/dev-<指纹>/        # 指针：目录 junction（Windows）/ 文本文件
  main -> releases/main-<指纹>/
  releases/
    dev-1a2b3c/                       # 完整自包含版本：jcc.exe + jcc-gh.exe + 所有 dll + tools/
    dev-9f8e7d/                       # 新版本，升级只新建此目录，不触碰旧目录
```

- 升级流程：全量编译 → 复制产物到**全新的** `releases/<branch>-<指纹>/` → 装配 tools → 验证 → **原子切指针**指向新目录。
- 老进程持有的是启动时的物理绝对路径（`.../releases/dev-1a2b3c/jcc.exe`，经 junction 解析或包装脚本给定），其 `AppContext.BaseDirectory` 与按需加载的 DLL 都留在旧目录；升级不写旧目录，故无锁冲突。
- 新调用经包装脚本读指针，走新版本目录。gh 卫星进程按 `AppContext.BaseDirectory` 找 `jcc-gh.exe`，自动跟随 jcc.exe 的物理目录，**无需改 gh 的 C# 代码**。
- 指针实现：**Windows 目录 junction**（`mklink /J`），对现有 `jcc.d/dev` 的引用零改动即可继续工作；切换用「新建临时 junction → 原子 move 替换」。备选纯文本指针需改所有 `.../dev/jcc.exe` 硬编码，放弃。
- 旧版本目录保留供运行中 watch 使用；提供显式清理命令，只清理**未被任何进程映射**的旧指纹目录（照搬 Hub `IsHubCopyInUse` 判据）。

排除方案：让 gh 变常驻共享服务（代价一个数量级，需请求级 CLI-AUTH 隔离与多路 stdout 回投）；取消 watch 改外部轮询（体验倒退）。

## 3. 四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|----------|--------|--------|--------|
| 部署脚本写到 `releases/<branch>-<指纹>/` 并切 junction 指针 | `non_deliverables_tools/scripts/Deploy-JccDev.ps1` | 是 | 是：首次迁移 `dev` 实体目录→归档 `dev-legacy-20261218060643`+建 junction；`deploy_exit=0`，206 个主项目文件与产物逐项一致、13 组工具/637 工具、`jcc gh --version` 路由正常 |
| 包装脚本 `which`/`branches`/`versions` 诊断 | `C:/Users/54076/bin/jcc`（备份见 §4） | 是 | 是：`jcc which` 显示 `版本：dev-c6-8df5c8aa495b545`；`jcc versions` 列出全部版本目录；`bash -n` 通过 |
| cmd / gh 入口经 junction 透明 | `jcc.cmd` / `gh` / `gh.cmd`（零改动） | 是 | 是：`gh --version`、`jcc gh --version` 均 exit 0；junction 对 `%JCC_DIR%\%BRANCH%\jcc.exe` 透明，无需改入口 |
| gh 卫星随 `AppContext.BaseDirectory` 跟随版本目录 | `GhSubCommand.cs`（未改） | 是 | 是：升级后 `jcc gh --version` 输出 `jcc gh (jcc-gh) 1.0.0` exit 0；委托链路落在当前 `releases/.../tools/jcc-gh.exe` |
| 旧版本目录显式清理（跳过被占用 + 预检防删坏） | 部署脚本 `-RetireOld` + `Test-DirectoryFullyFree` | 是 | 是：-RetireOld 清理未占用的 legacy 版本；被占用的旧版本输出「跳过（文件被独占锁定，跳过以免删坏）」且目录完好。修复前有删一半的坑，已加整目录独占预检 |
| 无缝升级真机验收 | watch 运行中升级 | 是 | 是：见 §3.1 |

### 3.1 无缝升级真机验收（核心）

**锁的正确语义**：真实 `--watch` 映射 DLL 时，Windows 允许其他进程**读/加载**（否则同一 exe 的多个进程无法共存），只拒绝写/删。故用 `[System.IO.File]::Open(dll, Open, Read, Read)`（`FileShare.Read`）持有当前版本 `Abstractions.Configuration.dll` 的句柄——读可、写拒，与真实映射一致。

**第一轮假绿（如实记录，避免复验时重蹈）**：最初用 `FileShare.None` 且锁脚本未设 `$ErrorActionPreference='Stop'`。后台输出显示 `Open(...) with 4 arguments` 抛 `being used by another process`（启动即因残留进程占用而失败），但非终止错误使脚本继续写 `held` 哨兵、`$h.Close()` 对 null 又抛错仍写 `released` —— 哨兵「全绿」而锁从未建立。教训：**哨兵必须区分「锁建立成功」与「流程走完」，失败哨兵要先于成功哨兵检查**。已废弃该轮证据。

**第二轮干净重验**（先确认无残留 jcc 进程，锁脚本加 `ErrorActionPreference=Stop` + 独立 error 哨兵；锁句柄指向物理版本目录 `.../dev-c6-8df5c8a21a46ccd/`，不随 junction 变化）：

| 判据 | 真实输出 | 结论 |
|------|---------|------|
| 锁真实建立 | `lock2-held.flag = held-file-share-read`，无 error 哨兵；后台 exit 0 / stderr 空 | ✓ |
| 锁语义精确 | 共享读句柄 `OK — matches real DLL mapping`；写句柄 `blocked as expected` | ✓ |
| 锁定时升级部署成功 | 新版本 `dev-c6-8df5c8aa495b545` 装配（182 gh + 168 rg + 463 主 + 13 组工具）与验证全过，`deploy_exit=0` | ✓ 旧脚本在此场景必失败 |
| 老进程不受影响 | 锁哨兵全程 `held`；被锁旧 DLL 仍可读 `4D-5A-90-00`（MZ 头）、`version.txt` 完好；`-RetireOld` 输出「跳过（文件被独占锁定，跳过以免删坏）」，旧目录 694 文件一个不少 | ✓ |
| 新调用走新版本 | `jcc which` → `版本：dev-c6-8df5c8aa495b545`；`jcc --version` = `JoinCode v1.0.0.0` exit 0 | ✓ |
| gh 入口同样无缝 | `jcc gh --version` = `jcc gh (jcc-gh) 1.0.0` exit 0 | ✓ |
| junction 原子切换 | `dev -> ...\releases\dev-c6-8df5c8aa495b545`；先建临时 junction→删旧→rename | ✓ |
| 幂等重部署 | 指纹不变时「指针已指向…无需切换」，复用版本目录跳过拷贝避免碰运行中 DLL | ✓ |
| 锁释放干净 | `lock2-released.flag = released`，后台进程 exit 0 / stderr 空 | ✓ |

## 4. 备份与回退

- `C:/Users/54076/bin/jcc` 备份：`jcc.bak.20261218-0537`（TASK297 前）；`jcc.cmd.bak.20261218-0605`；部署脚本 `.xxx/Deploy-JccDev.ps1.20261218-0600.bak`。
- 回退：junction 指针可 `New-Item -ItemType Junction` 指回任意旧版本目录；或删除 junction 后把 `releases/<指纹>/` 作为实体目录放回 `jcc.d/dev/`。

## 5. 未验证路径（如实披露）

- **未用真实 `jcc gh pr checks <n> --watch` 做升级验收**：改用 `[File]::Open(dll, Open, Read, Read)`（FileShare.Read）模拟 DLL 映射锁 —— 与 Windows 加载 DLL 的语义一致（允许其他进程读/加载，拒绝写/删），这正是原地 `Copy-Item -Force` 失败的根因。但未覆盖 watch 自身的状态机/网络轮询。理由：watch 依赖 GitHub token 与实时 CI 状态，不可控。
- **第一轮验收作废**：误用 `FileShare.None` + 锁脚本无 `ErrorActionPreference='Stop'`，锁启动失败却写出全绿哨兵（假绿）。已按 §3.1 记录并重做；结论以第二轮为准。
- **`-RetireOld` 的进程占用白名单只含 jcc/jcc-gh/jcchub**：已用 `Test-DirectoryFullyFree` 独占预检兜底非白名单占用（本次即发现验证残留进程锁旧目录），但极端情况（跨会话/跨用户独占）只保证「跳过不删坏」，不保证及时回收。
- **GUI（NativeGui.Host）入口未走查**；本批只覆盖 CLI 与 PATH 包装。
- 产物 `jcc.dll` 的 mtime 在验收中被 `touch` 以制造指纹变化；artifacts 不进版本库，当前部署版本与产物内容一致。
