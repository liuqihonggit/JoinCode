# TASK266 真实用户走查第三十一批 — 首次运行与会话启动的横幅口径

- 起点：`w2 = 8fb06ac02`（#1037 合并后，`w2 == origin/main`）。
- 方式：全新数据目录（`JCC_APP_DATA_FOLDER` 指向空目录）模拟新用户第一次 `jcc -p "你好"`，只看**模型回合之前**用户能看到的那几行，再故意传错参数（`--vendor nosuch`、`-m nosuch-model-xyz`）看反馈是否诚实。规矩继承 [ADR 0201](../adr/architecture/0201-real-user-experience-priority-and-evidence.md)。
- 上一批（#1037）解决的是「有什么工具」，本批转向「第一句话之前屏幕上发生了什么」。

## 1. 候选与判定

| # | 输入/路径 | 现象 | 判定 |
|---|-----------|------|------|
| 1 | 空配置 `jcc -p "你好"` | 横幅 `供应商: hub \| 模型:  \| 流式: 是` — 模型字段是空白，读起来像字段坏了 | P2 空值口径不一致（`/status` 早已写「未设置」），修 |
| 2 | 同上，失败尾注 | 上游已给出「请更新对应环境变量后重启 jcchub」，紧接着又贴「请检查：1. API Key 配置 2. 网络连接 3. API 服务状态」 | P1 两套建议互相稀释，改为「消息自带下一步就不补通用清单」 |
| 3 | `jcc -m gpt-4o -p "你好"` | 横幅仍是「模型: 未设置」，`-m` 被**静默丢弃**（Hub 模式 ADR 0155 只认 Hub 下发的模型） | P1 显式参数被吞掉，必须说出来 |
| 4 | `jcc --vendor openai -p "你好"` | 同上，`--vendor` 也静默丢弃，报错却指向凭据，用户会怀疑参数拼错 | P1 与 #3 同源，一起修 |
| 5 | 空配置下的模型提示 | 「先运行 /login <供应商> 配置凭据，Hub 拉取模型后自动选择」— 但 Hub 模式下凭据可能来自环境变量，`/login` 不是有效下一步 | P2 Hub 语境下改指 `/doctor` |
| 6 | `-m nosuch-model-xyz` | 与 #3 相同：不校验、不提示，直接进入凭据 400 | 归入 #3 的提示（Hub 忽略说明已覆盖） |
| 7 | 错误分类与退出码（`ClassifyException`） | rc=10 等语义正确，无须改动 | 保留 |

## 2. 修复与测试

| 根因 | 改动 | 测试 |
|------|------|------|
| 横幅直接插值 `p.ModelId`，空串原样打印 | 空模型显示 `模型: 未设置`，与 `/status` 口径一致 | 真机横幅；`Execute_*` 既有用例仍绿 |
| 通用排查清单无条件追加 | 抽出 `NeedsGenericChecklist(message)`：消息里已带明确祈使（请更新/请运行/…或 `/doctor`、`/login`）时不补；补的时候把 `/doctor` 写进清单 | `NeedsGenericChecklist_SkipsWhenMessageAlreadyCarriesNextStep`（6 组数据，含「请求失败」里的「请」不误判） |
| Hub 模式静默丢弃 `--vendor`/`-m` | 抽出 `DescribeIgnoredProviderFlags(options)`：有传入就打印黄色一行「Hub 模式下供应商与模型由 Hub 下发，本次忽略 …（会话内用 /model 切换）」 | `DescribeIgnoredProviderFlags_ReportsVendorAndModel`、`..._ReturnsNullWhenNothingPassed` |
| Hub 模式模型提示指向 `/login` | Hub 分支改为「运行 /doctor 查看 Hub 与凭据状态（凭据被上游拒绝时以它给出的下一步为准）」；非 Hub 分支保留原提示 | 真机对比两次输出 |

## 3. 验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|----------|--------|--------|--------|
| `模型: 未设置` | `-p` 模式横幅 | 是 | 真机：`供应商: hub \| 模型: 未设置 \| 流式: 是` |
| `NeedsGenericChecklist` | 异常尾部清单 | 是 | 真机：凭据 400 后只剩「详细日志」，不再出现 1/2/3；单测 6 组 |
| `DescribeIgnoredProviderFlags` | Hub 分支横幅 | 是 | 真机：`-m gpt-4o` → 「本次忽略 -m gpt-4o」；`-m + --vendor` → 「忽略 --vendor openai / -m gpt-4o」；无参数时不出现 |
| Hub 语境的模型提示 | 同上 | 是 | 真机：`提示: 尚未选定模型 — 运行 /doctor 查看 Hub 与凭据状态…` |

## 4. 统一验证

- 分域编译：`JoinCode.csproj` 0 警告 0 错误。
- 全仓编译：`pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1 -Mode Fast`（239 工程）。
- 定向测试：`NonInteractiveExecuteStepTests` **19/19** 通过（新增 8 例：`NeedsGenericChecklist` 6 组数据 + 忽略参数 2 例）。
- 门禁：`Verify-ConstClassification.py`、`Verify-FeatureFlagCatalog.py`、`Gen-UserReferenceDocs.py --check` 通过。
- 真机证据：`.xxx/ux31/logs/`（`first-prompt.txt` 改造前、`first-prompt-v2.txt` 改造后、`first-run.txt` 交互模式无输出说明）。

## 5. 残余

1. **Hub 模式下 `--vendor` / `-m` 是否该改为「直接报错退出」**：当前是「忽略 + 明示」，理由是 Hub 场景下模型可能由服务端决定；要不要硬失败需要产品拍板。
2. **交互模式（TUI）首启横幅**：本批只修了 `-p` 非交互路径；`--await` 交互启动的输出直接写控制台句柄，stdout 抓不到，未逐行核对。
3. **`-m` 在非 Hub 模式下的模型名校验**：非法模型名仍会到上游才报错，未在本批处理。
4. **Auto 模式是否放行 `delete_path` 真删除**（第二十六批遗留，需产品拍板）：未动。