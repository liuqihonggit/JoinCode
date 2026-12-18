# TASK300 — RetireOld 误删被占用版本修复（双防线）

> 状态：implemented · 日期：2026-12-18 · 关联：TASK298（无缝升级）、ADR 0201（真实用户走查）

## 1. 问题（真机证据，非推测）

TASK298 交付的无缝升级机制本身正确：升级只写新版本目录 + 切 junction 指针，不碰运行中进程映射的 DLL。但配套的可选清理 `-RetireOld` 有一个**会让无缝升级承诺失效的 P0 缺陷**。

真机复现（用真实 `jcc gh pr checks 1085 --watch` 常驻进程，非句柄模拟）：

1. 起真实 watch（PID jcc+jcc-gh 各一组），`Process.Modules` 确认它加载 `dev\Abstractions.Configuration.dll`。
2. 升级部署：新版本 `...edf43244a`，切指针，`deploy_exit=0`，watch 存活、旧 DLL 完好。← 无缝升级本身 OK。
3. 执行 `-RetireOld`：日志显示 `已清理: dev-c6-8df5cfca0eb8526`（**正是 watch 正在使用的旧版本**）。
4. 后果：被清理后 `jcc.exe` / `version.txt` 均不存在、文件数=0；4 个 watch 进程全部退出（延迟加载 DLL 失败而崩溃）。

## 2. 根因（两层防线为何同时失效）

### 2.1 进程路径判据失效
- 原逻辑扫 `Get-Process` 的 `MainModule.FileName` 落在哪个版本目录。
- 但进程经 junction 路径 `dev\jcc.exe` 启动，切指针后该字符串仍写 `dev\`，被解析成**新版本**；旧版本物理目录反而不在保护名单。
- 试图改用 `Process.Modules[].FileName` 也不行：实测它同样返回 `dev\` junction 路径；遍历时还可能因权限/竞态返回空。切 junction 时"进程究竟绑定哪个物理版本"这个信息已经丢失，任何基于当前路径的判据都不可靠。

### 2.2 独占探测失效
- 原 `Test-DirectoryFullyFree` 用 `[File]::Open(...,'ReadWrite','None')` 独占打开每个文件。
- **DLL 一旦映射进进程内存，Windows 即关闭文件句柄**；独占探测检测不到"已映射但句柄已关闭"的 DLL，于是误判"空闲"。
- （补充：对仍持有独占句柄的场景——如本实验后期的 jcchub——探测有效，见 §3 第三行。）

两层防线各有盲区，叠加导致被占用版本被删。

## 3. 修复（保守优先，不追磁盘回收率）

**主防线：按时间保留最近 N 个版本。** 正在运行的长任务，其加载的版本必然是"切指针那一刻的当前版本"或其邻近版本。按 `LastWriteTime` 降序保留最近 `KeepVersions` 个（默认 2 = 当前 + 1 前版本），无需解析任何进程路径，覆盖所有可能仍在跑的长任务。

**辅防线：独占预检保留**，挡第三方进程/调试器仍持句柄的场景（DLL 映射外的另一类占用）。

**架构取舍**：宁可多留一个版本（磁盘），也绝不误删运行中的版本（会杀死长任务）。无缝升级的承诺优先于磁盘回收率。

新增参数 `-KeepVersions <int>`（默认 2）。

## 4. 四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|----------|--------|--------|--------|
| 时间保护：保留最近 N 个版本 | `Deploy-JccDev.ps1` 清理段 `$allVersions` + `$protectedFull` | 是 | 是：3 版本时 `KeepVersions=2` 跳过最近 2 个；`KeepVersions=1` 清理空闲的第 2 个 |
| 独占预检保留 | 同上 `Test-DirectoryFullyFree` | 是 | 是：被占用的 `...edf43244a`（31 DLL 被锁）始终跳过，694 文件完好 |
| 移除失效的进程路径判据 | 同上（删除 MainModule/Modules 扫描） | 是 | 是：`Get-Process` 模块遍历为空时不再误判 |
| 端到端：升级 + RetireOld 不杀长任务 | 真机 watch + 多次升级 | 是 | 是：被占版本超出时间窗口后仍被独占预检兜住，3 进程存活 |
| 清理功能仍有效 | `-RetireOld -KeepVersions 1` | 是 | 是:空闲 `...a0f8ac1` 被正确清理 |

## 5. 真机验收记录（真实输出）

```
# KeepVersions=2，3 个版本
  保护最近 2 个版本（含当前，护住长驻任务）
  跳过（最近版本，护住可能的长驻任务）: dev-c6-8df5d0035aa54c1
  跳过（最近版本，护住可能的长驻任务）: dev-c6-8df5cfffa0f8ac1
  跳过（文件被独占锁定，跳过以免删坏）: dev-c6-8df5cfedf43244a
  清理 0 个旧版本

# KeepVersions=1（第2个空闲、第3个被占）
  保护最近 1 个版本（含当前，护住长驻任务）
  跳过（最近版本，护住可能的长驻任务）: dev-c6-8df5d0035aa54c1
  已清理: dev-c6-8df5cfffa0f8ac1
  跳过（文件被独占锁定，跳过以免删坏）: dev-c6-8df5cfedf43244a
  清理 1 个旧版本
  → 被占版本存在=True 文件数=694；jcc/jcc-gh/jcchub 进程数=3（全存活）

# 端到端：升级到 ...71451ec1 后默认 RetireOld
  ==> 指针已切换: dev -> dev-c6-8df5d0071451ec1
  保护最近 2 个版本
  跳过（文件被独占锁定，跳过以免删坏）: dev-c6-8df5cfedf43244a
  清理 0 个旧版本
  → 被占版本 694 文件完好
```

修复前同一场景：`已清理: dev-c6-8df5cfca0eb8526` → 文件数=0、4 进程全崩。对比鲜明。

## 6. 复验命令

```bash
# 复现占用：起真实 watch（需有 pending check 的 PR；CI 完成后会立即退出，故也可直接用任意存活 jcc 进程）
jcc gh pr checks <PR> --watch --interval 60 &
# 升级 + 清理（默认保留最近 2 个）
pwsh non_deliverables_tools/scripts/Deploy-JccDev.ps1 -SkipBuild -RetireOld
# 验证被占版本完好
ls "C:/Users/54076/bin/jcc.d/releases/<被占版本>/" | wc -l
```

## 7. 未验证路径（如实披露）

- 未覆盖"多个版本同时被不同长任务占用且都超出时间窗口"的极端场景——此时独占预检若也测不到映射（句柄已关闭），仍可能误删。彻底解法需在部署时写租约文件，成本高，本批未做。
- watch 用真实进程起过一次并复现了 bug；修复后的端到端验证用的是 jcchub/jcc 常驻进程产生的真实 DLL 占用（31 文件被锁），与 watch 的映射占用在"独占探测"维度表现不同（前者可探测、后者不可探测），但时间保护对两者一视同仁。
- GUI 入口仍未走查。

## 8. 备份与回退

- 脚本改前备份：`.xxx/Deploy-JccDev.ps1.20261218-2010.bak`。
- 回退：恢复备份即可；但会带回本 bug，不建议。
