# -*- coding: utf-8 -*-
"""不变量登记册可执行性校验（ADR 0235）。

每条 active 不变量必须有可执行断言；proposed 允许只有陈述。
校验 id 唯一、oracle 合法、statement 可证伪、assertion 指向真实测试方法、
subject 对应真实源码类型。--strict 已接入 CI（ci-architecture.yml，ADR 0233）。

用法:
    python Verify-Invariants.py            # 报告
    python Verify-Invariants.py --strict   # 发现问题退出码 1（CI 门禁）
"""
import argparse
import io
import re
import sys
from pathlib import Path

import yaml

ROOT = Path(__file__).resolve().parents[2]
REGISTRY = ROOT / "resources" / "invariants.yaml"
VALID_ORACLE = {"reference_model", "algebraic", "metamorphic"}
VALID_STATUS = {"active", "proposed"}
SKIP_PARTS = {"obj", "bin", "artifacts", ".git", ".xxx", ".jcc"}


def load_sources():
    """一次性读入仓库 C# 源码，避免逐条重复扫树。"""
    sources = []
    for path in ROOT.rglob("*.cs"):
        if any(part in SKIP_PARTS for part in path.parts):
            continue
        try:
            sources.append(path.read_text(encoding="utf-8"))
        except (OSError, UnicodeDecodeError):
            continue
    return sources


def report(rid, reason, fix, exemption):
    print(f"[FAIL] {rid}: {reason}", file=sys.stderr)
    print(f"  为什么：登记册里的不变量若没有可执行断言，就只是自然语言声明，AI 会当成可忽略的注释（ADR 0235 D1）。", file=sys.stderr)
    print(f"  怎么改：{fix}", file=sys.stderr)
    print(f"  豁免：{exemption}", file=sys.stderr)


def main():
    parser = argparse.ArgumentParser(description="不变量登记册可执行性校验")
    parser.add_argument("--strict", action="store_true", help="发现问题退出码 1（CI 门禁）")
    args = parser.parse_args()

    if not REGISTRY.exists():
        report("REGISTRY", f"登记册不存在: {REGISTRY.relative_to(ROOT)}",
               "创建 resources/invariants.yaml，按 ADR 0235 D1 填写字段",
               "无豁免：登记册是本门禁的数据源")
        return 1

    try:
        document = yaml.safe_load(io.open(REGISTRY, encoding="utf-8").read())
    except yaml.YAMLError as exc:
        report("REGISTRY", f"YAML 解析失败: {exc}", "修正缩进与冒号后重跑", "无豁免：YAML 必须可解析")
        return 1

    entries = (document or {}).get("invariants") or []
    if not isinstance(entries, list) or not entries:
        report("REGISTRY", "invariants 为空或不是列表", "至少登记一条不变量", "无豁免：空登记册使门禁失去意义")
        return 1

    sources = load_sources()
    seen_ids = set()
    problems = 0
    active = 0

    for entry in entries:
        if not isinstance(entry, dict):
            report("ENTRY", "条目不是映射", "改为 '- id: ...' 形式", "无豁免")
            problems += 1
            continue

        rid = str(entry.get("id") or "").strip()
        if not rid or rid in seen_ids:
            report(rid or "(空 id)", "id 缺失或重复",
                   f"填唯一 id，格式 <域>-<序号>，如 TRN-BOUNDED-004", "无豁免：id 是稳定性承诺")
            problems += 1
            continue
        seen_ids.add(rid)

        statement = str(entry.get("statement") or "").strip()
        if len(statement) < 10:
            report(rid, "statement 过短或为空，不构成可证伪断言",
                   "写清「在什么条件下恒满足什么」，如「元素数恒不超过 Capacity」",
                   "无豁免：不可证伪的陈述不应登记")
            problems += 1

        oracle = str(entry.get("oracle") or "").strip()
        if oracle not in VALID_ORACLE:
            report(rid, f"oracle 非法: {oracle!r}",
                   f"从 {sorted(VALID_ORACLE)} 中选一个", "无豁免：oracle 决定验证手段")
            problems += 1

        status = str(entry.get("status") or "").strip()
        if status not in VALID_STATUS:
            report(rid, f"status 非法: {status!r}",
                   f"从 {sorted(VALID_STATUS)} 中选一个", "无豁免")
            problems += 1
            continue

        subject = str(entry.get("subject") or "").strip()
        type_name = subject.rsplit(".", 1)[-1]
        if not type_name or not any(re.search(rf"\b(class|record|struct)\s+{re.escape(type_name)}\b", s) for s in sources):
            report(rid, f"subject 对应的源码类型不存在: {subject}",
                   "填写仓库中真实存在的类型全名", "无豁免：不变量必须挂在真实类型上")
            problems += 1

        assertion = str(entry.get("assertion") or "").strip()
        if status == "active":
            active += 1
            match = re.fullmatch(r"([A-Za-z_]\w*)\.([A-Za-z_]\w*)", assertion)
            if not match:
                report(rid, f"assertion 格式非法: {assertion!r}",
                       "写 ClassName.MethodName，指向 xunit 测试方法",
                       "暂不执行：把 status 改为 proposed（须补计划）")
                problems += 1
                continue
            class_name, method_name = match.groups()
            found = any(
                re.search(rf"\bclass\s+{re.escape(class_name)}\b", s)
                and re.search(rf"\b{re.escape(method_name)}\s*\(", s)
                for s in sources
            )
            if not found:
                report(rid, f"assertion 指向的测试方法不存在: {assertion}",
                       "先写 xunit [Theory]/[Fact] 断言，再登记；方法名须与源码一致",
                       "暂不执行：把 status 改为 proposed（须补计划）")
                problems += 1

    print(f"TOTAL_INVARIANTS {len(entries)}")
    print(f"ACTIVE {active}")
    print(f"PROBLEMS {problems}")
    if problems and args.strict:
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main())
