# JoinCode 用户手册

> 3 分钟从零到对话：**装好 → 登录 → 说人话**。只需要三件事，其余都是可选项。

## 1. 安装（1 分钟）

- 从 GitHub Release 下载 `JoinCode-<版本>-win-x64.zip` 整包（含 `jcc.exe` / `jcc-gui.exe` / `jcchub.exe` / `jccperception.exe` / `jcc-update.exe` 与运行时原生库），解压到任意目录——这些文件要放在一起，别只拷单个 exe；也可以按 [README 的 Build 段](../README.md#build)自行构建。发布页上的单独 exe 与 zip 内是同一份文件，供脚本下载与自更新清单使用；`manifest.json` 是 Release 页上的单独资产（不在 zip 内）。
- 把解压目录加入 `PATH`（可选，方便在终端直接敲 `jcc`），验证：

```powershell
jcc --version
```

- 在真实终端里运行（Windows Terminal / PowerShell / bash）。不带参数运行 `jcc` 即进入全屏 TUI；在文件管理器里直接双击 `jcc.exe` 也会弹出控制台窗口进入同一个 TUI。

### 桌面客户端（GUI，可选）

- 同一个发布包里的 `jcc-gui.exe` 是桌面窗口版（Avalonia + WebView2），双击即可像普通桌面软件一样打开窗口。
- 启动后右下角系统托盘出现蓝色 `>_` 图标：点窗口的关闭按钮只是**最小化到托盘**，会话不中断；单击托盘图标（或右键 →「显示主窗口」）把窗口拉回来；右键 →「退出 JoinCode」才真正退出。
- 再次双击 `jcc-gui.exe` 不会开出第二个窗口，而是把正在运行的窗口唤到前台（单实例）。
- 首次打开若提示 WebView2 初始化失败，按提示安装 Microsoft Edge WebView2 Runtime（Windows 10/11 一般已自带）。
- 托盘图标若被 Windows 收进「^ 隐藏的图标」里，把它拖到任务栏可见区即可常驻显示。
- 登录与 TUI 共用 `~/.jcc/auth.yml`：在 TUI 里 `/login` 一次，GUI 与 TUI 都能直接对话。

### 更新（/upgrade）

- 启动时 `jcc` 与 `jcc-gui` 都会在后台查一次最新 Release 的 `manifest.json`（默认 24 小时一次；`update.checkIntervalHours: 0` = 每次启动都查），发现新版本时在会话里提示「发现新版本 X — 运行 /upgrade 更新」。
- 在 TUI 或 GUI 输入框执行 `/upgrade apply`（或 `/upgrade auto`）：下载并校验整包 `JoinCode-<版本>-win-x64.zip` → 启动 `jcc-update.exe` → 主程序退出 → 更新器等进程退出后整目录替换（含 GUI、Hub、感知进程、原生库与 `webui/`）并自动重启为新版本。`/upgrade download` 只下载校验、不安装；`/upgrade check` / `force` 只查版本。
- `update.autoUpdate: true` 时启动检查会自动下载整包并记为待安装，**下次启动**时自动完成替换并重启；也可以随时 `/upgrade apply` 立即更新。
- 失败安全：下载后校验整包 SHA256；更新器替换中途失败会回滚旧文件；旧清单没有整包信息时只提示 `/upgrade`，不再用单文件替换。

## 2. 登录（30 秒，一次性）

在项目目录运行 `jcc`，然后输入：

```text
/login
```

1. 会列出可登录的供应商，输入序号回车。列表里标了 **（内置端点）** 的供应商最省事——只需要一个 API Key；
   标 **（需自备 Endpoint）** 的需要额外提供接口地址。
2. 粘贴 API Key 回车。看到「登录成功」后，模型会自动选好，横幅显示 `供应商/模型`。
3. 直接输入问题即可开始。

- 密钥只保存在本机 `~/.jcc/auth.yml`（明文，别提交到仓库）。
- 换供应商：`/login <名称>`；查看当前状态：`/status`。
- 不想用 `/login` 也可以设置环境变量代替：`DEEPSEEK_API_KEY` / `OPENAI_API_KEY` / `ANTHROPIC_API_KEY` / `ZHIPUAI_API_KEY`。
- 没有 Key？到对应供应商的开发者控制台创建。

## 3. 使用（说人话）

- 直接输入任务，例如「解释这个项目的入口」「把 xxx 重构成 yyy」「跑测试并修失败」。
- AI 要改文件或执行命令时会请求权限，按提示选择允许 / 拒绝即可。
- 后台有任务在跑时，jcc 会通过感知工厂自动汇总并提示查看入口；需要时 AI 可以选择查看、等候或继续，无需手动配置。不想要可关闭（见第 6 节）。
- 三个键够用：

| 按键 | 作用 |
|------|------|
| `Shift+Tab` | 切换权限模式（auto / plan / ask / bypass） |
| `Esc` | 打断当前回合（忙时首按只提示「再按一次 Esc 打断」，连按两次确认） |
| `Ctrl+D` 按两次 | 退出 |

- 常用命令：

| 命令 | 作用 |
|------|------|
| `/help` | 查看全部命令 |
| `/model` | 换模型（无参数打开选择器） |
| `/clear` | 清空上下文，重新开始 |
| `/compact` | 压缩上下文省 token |
| `/resume` | 恢复历史会话 |
| `/rewind` | 回退代码/对话到之前的状态 |
| `/status` | 查看供应商、模型、连接状态 |
| `/exit` | 退出 |

## 4. 脚本里用（可选）

```powershell
jcc -p "解释这段代码"        # 单次提问，不进入界面
jcc -c                       # 继续最近的会话
jcc -r <会话ID或标题>         # 恢复指定会话
jcc --json -p "..."          # 输出结构化 JSON
```

## 5. 出问题先看这里

| 现象 | 下一步 |
|------|--------|
| 底部提示「未登录」 | 输入 `/login` |
| 请求返回 401 | Key 无效或过期：`/login` 重新粘贴 |
| 提示「已检测到凭据，但还没拉到模型」 | 检查网络与 Key 有效性，重跑 `/login` |
| 想换模型 | `/model` |
| 权限被拒 / 想少弹确认 | `Shift+Tab` 切换权限模式，或 `/permissions` 查看规则 |
| 想从头再来 | `/clear`（清上下文）或 `/reset-config`（重置配置） |

> Hub（`jcchub.exe`）由 jcc 自动拉起，不需要手动启动或配置；`~/.jcc/` 下的配置文件也只在高级场景才需要手改。

## 6. 感知与后台任务（可选）

- jcc 用**感知工厂**统一观察环境、流程和后台任务，每轮只把有用的变化压缩成一段摘要交给 AI；单个来源超时或失败不会阻断主任务。
- 主动查看：后台任务句柄带查看入口（如 `tool_task_list` / `tool_task_output`）；被动推送：每轮自动汇总运行中任务，失联等关键事件必达。
- 所有感知行为都有二值开关：`JCC_PERCEPTION` 是总开关，子开关包括 `JCC_SITUATION_PERCEPTION`、`JCC_BACKGROUND_PERCEPTION`、`JCC_PERCEPTION_DAEMON`、`JCC_PERCEPTION_RECOMMENDATIONS`、`JCC_PERCEPTION_LEDGER`、`JCC_PERCEPTION_EXPERIMENTS`；父开关关闭时子开关自动失效。
- 详细开关表、常用命令、分层设计与验收门禁：[perception.md](perception.md)。

## 7. 手册之外

- 聊天室 / 多模型会议（轮盘发言、额度与复会）：[manual-chat-room.md](manual-chat-room.md)。
- 感知能力与开关（后台任务、推荐决策、独立进程 `jccperception.exe` 实时感知与 watch 投递）：[perception.md](perception.md)。
- 项目级配置：`.jcc/settings.yml`（团队共享，可提交）、`.jcc/settings.local.yml`（个人覆盖，勿提交）。
- 全部命令 / 参数 / 环境变量 / 配置文件：[docs/reference/](reference/)（由源码生成）。
- 扩展能力：`/mcp` 接入 MCP 服务器、`/skills` 自定义技能、`/plugin` 插件。
