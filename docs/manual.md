# JoinCode 用户手册

> 3 分钟从零到对话：**装好 → 登录 → 说人话**。只需要三件事，其余都是可选项。

## 1. 安装（1 分钟）

- 拿到 `jcc.exe`：用 Release / NativeAOT 构建产物（单文件、零运行时依赖），或按 [README 的 Build 段](../README.md#build)自行构建。
- 把 `jcc.exe` 所在目录加入 `PATH`，验证：

```powershell
jcc --version
```

- 在真实终端里运行（Windows Terminal / PowerShell / bash）。不带参数运行 `jcc` 即进入全屏 TUI。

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
- 三个键够用：

| 按键 | 作用 |
|------|------|
| `Shift+Tab` | 切换权限模式（auto / plan / ask / bypass） |
| `Esc` | 打断当前回合 |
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

## 6. 手册之外

- 聊天室 / 多模型会议（轮盘发言、额度与复会）：[manual-chat-room.md](manual-chat-room.md)。
- 项目级配置：`.jcc/settings.yml`（团队共享，可提交）、`.jcc/settings.local.yml`（个人覆盖，勿提交）。
- 全部命令 / 参数 / 环境变量 / 配置文件：[docs/reference/](reference/)（由源码生成）。
- 扩展能力：`/mcp` 接入 MCP 服务器、`/skills` 自定义技能、`/plugin` 插件。
