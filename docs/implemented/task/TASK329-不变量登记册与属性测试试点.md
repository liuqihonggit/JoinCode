# TASK329. 不变量登记册与属性测试试点落地

> 🔗 ADR：[0235](../implemented/adr/engineering_ci_test/0235-invariant-registry-and-property-tests.md)
> 📅 2026-12-21

## 1. 目标

把土豆姐第③④条落到可执行载体：`resources/invariants.yaml` 登记不变量，xunit `Theory`+`MemberData` 属性测试作为 oracle，`Verify-Invariants.py` 保证「登记的不变量必须有可执行断言」并接 CI。

## 2. 现状盘点与判定

| 项 | 现状 | 判定 |
|----|------|------|
| ADR 0028 | 名字含 Invariant，实为 InvariantGlobalization | **歧义澄清**，不得当依据 |
| FsCheck | 未引入 | 不引入，用 Theory+MemberData |
| 试点域 | BoundedUUIDSet 有 12 个单点 Fact | 选为试点 |
| 不变量登记 | 无 | 从 0 到 1 |

## 3. 改动清单

1. `BoundedUUIDSetPropertyTests.cs`：参考模型 + 幂等 + 蜕变三组属性；
2. `resources/invariants.yaml`：3 条 active 不变量；
3. `Verify-Invariants.py`：登记册校验门禁，三要素引导，`--strict`；
4. `ci-architecture.yml`：接入门禁，同步 `gates.md`；
5. 本任务文档记录验收。

## 4. 四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收（真机记录） |
|----------|--------|--------|--------------------|
| ADR 0235 契约 | 属性测试 + 登记册 | ✅ | ✅ 见 §5 |
| 属性测试 3 组 | BoundedUUIDSet | ✅ | ✅ 编译 + 测试通过 |
| invariants.yaml 3 条 | Verify-Invariants.py | ✅ | ✅ 正反例红绿 |
| 门禁接 CI | ci-architecture.yml | ✅ | ✅ 脚本 --strict PASS |

## 5. 验收记录

### 5.1 属性测试抓到的两次 oracle 反例（真实输出）

**第一次**：`capacity=2, inputs=[a,b,c,a,d,b,e]` → 期望 `[d,e]`、实际 `[b,e]`。
手工推演实现：`a` 淘汰后重新 Add 会排到 `d` 之后。**结论：实现正确，oracle 错**——`Distinct()` 保留首次出现顺序，不符合 FIFO 淘汰语义。

**第二次（改成 GroupBy.Last() 后）**：`capacity=2, inputs=[a,b,a,c]` → 期望 `[a,c]`、实际 `[b,c]`。
推演：`Add("a")` 时 a 仍在集合中，返回 false 且不刷新位置。**结论：实现正确，oracle 又错**——这是 FIFO 集合，不是 LRU；重复 Add 不刷新位置。

两次反例逼出了精确语义，最终参考模型改为 `Queue<string>` + `HashSet<string>`：仍在集合中则跳过，满容量时 `Dequeue()`（O(1)）淘汰最旧。与被测实现的环形缓冲 CAS/head 索引是不同算法路径。

> 值得记下的教训：**属性测试失败时，先怀疑 oracle，再怀疑实现**。两次都是 oracle 错；如果当时直接改生产代码，就会把正确实现改坏。

### 5.2 注入实现缺陷的反例验收

临时注释掉 `BoundedUUIDSet.AddCore` 的 `head = (head + 1) % _capacity;`（备份+恢复，不留痕）：

```
注入后：失败 4，通过 4，总计 8      ← 属性测试抓到缺陷
恢复后：失败 0，通过 28，总计 28    ← 全绿
实现文件 git diff --stat：空        ← 无残留改动
```

### 5.3 编译与测试

```
dotnet test Transport.Impl.Tests.csproj --filter "FullyQualifiedName~BoundedUUIDSet"
已通过! - 失败: 0，通过: 28，已跳过: 0，总计: 28
```
（13 个属性用例 + 15 个原有单点用例，0 警告 0 错误）

中途 JCC6002 分析器拦下过参考模型里的循环内 `List.RemoveAt`（O(n²)），改用 `Queue.Dequeue()` 后消除——项目规则在测试代码中同样生效。

### 5.4 不变量门禁正反例

```
正例：TOTAL_INVARIANTS 3 / ACTIVE 3 / PROBLEMS 0 / exit=0
反例（assertion 改为不存在的方法）：
  [FAIL] TRN-BOUNDED-001: assertion 指向的测试方法不存在: ...NotExistMethod
    为什么：登记册里的不变量若没有可执行断言，就只是自然语言声明...
    怎么改：先写 xunit [Theory]/[Fact] 断言，再登记；方法名须与源码一致
    豁免：暂不执行：把 status 改为 proposed（须补计划）
  exit=1
恢复后：exit=0
```

### 5.5 CI 接线

`ci-architecture.yml` 新增 `Verify invariant registry` step（`timeout 30 python3 ... --strict`）与配套的 PyYAML 安装 step。

**踩坑（创建 PR 前自查抓到）**：最初以为「`ci-unit-tests.yml` 的 `Verify-Capabilities` 已用 PyYAML，所以 CI 环境有」——错。那是**另一个 job**，环境不跨 job 共享；`ci-unit-tests.yml` 里恰好有显式 `pip install pyyaml`，注释也写明「runner 默认环境不带该包」。若直接推 PR，新门禁会在 `import yaml` 阶段红 PR。已在同 job 补 `python3 -m pip install --disable-pip-version-check --quiet pyyaml`。教训：**CI 依赖要按 job 核，不能按仓库核**。

重跑 `Sync-OrgReferenceDocs.py` 后 `gates.md` 第 28 行收录该门禁，`--check` 一致性校验 PASS。

## 6. 未验证路径

- CI 上真实运行该 step：本地已验证脚本与 PyYAML 依赖，CI 环境尚无实机 run（本次不开 PR）。
- 属性测试仅试点 BoundedUUIDSet，未推广到其它域（按 ADR 0235 D6「触达即补」）。
