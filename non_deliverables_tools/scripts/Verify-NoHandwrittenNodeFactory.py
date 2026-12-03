#!/usr/bin/env python3
"""禁止新增手写节点工厂 — 「一个节点只在一处声明」的最后一道闸。

背景（ADR 0178 D2 / TASK166 S6）：P1 把 200 条 `yield return F("consumer:node", ...)`
迁到了 `resources/composition/nodes/*.yaml`。如果允许后人再往装配层写一条 lambda，
双写就会立刻复发 —— 而且复发时门禁全绿（声明、目录、工厂都在），只有「删 YAML 没删代码」
这种反向操作才会暴露，代价是排查一个静默少装的中间件。

白名单为空：`BuildLocalNodeFactories()` 保留签名只是为了给 dump/门禁当「手写来源」锚点，
它必须恒为空序列。注释行（`//`、`///`、`*`）不参与扫描 —— 文档里描述这一形态是合法的。

用法: python non_deliverables_tools/scripts/Verify-NoHandwrittenNodeFactory.py
退出码: 0 全通过 / 1 发现手写工厂。
"""
from __future__ import annotations

import pathlib
import re
import sys

REPO = pathlib.Path(__file__).resolve().parents[2]
SCAN_ROOTS = [REPO / "modules"]
PATTERN = re.compile(r"yield\s+return\s+F\(\s*\"")


def main() -> int:
    hits: list[str] = []
    for root in SCAN_ROOTS:
        for path in root.rglob("*.cs"):
            text_path = str(path)
            if any(part in text_path for part in ("\\obj\\", "/obj/", "\\bin\\", "/bin/")):
                continue
            try:
                text = path.read_text(encoding="utf-8")
            except UnicodeDecodeError:
                continue
            for number, line in enumerate(text.split("\n"), start=1):
                stripped = line.lstrip()
                # 注释里写形态说明不算违规（本门禁是文本扫描，不建语法树）。
                if stripped.startswith(("//", "*", "/*", "#")):
                    continue
                if PATTERN.search(line):
                    hits.append(f"{path.relative_to(REPO).as_posix()}:{number}: {line.strip()[:120]}")

    if hits:
        for hit in hits:
            print(f"[FAIL] 手写节点工厂: {hit}")
        print(
            f"\n[FAIL] 共 {len(hits)} 处。正确做法："
            "在 resources/composition/nodes/<域>.yaml 增加 `- key: consumer:node` + `type:`/`factory:`，"
            "参数化节点写一个 INodeFactory 类。"
        )
        return 1

    print("[OK] 无手写节点工厂（节点绑定全部来自 resources/composition/nodes/*.yaml）")
    return 0


if __name__ == "__main__":
    sys.exit(main())
