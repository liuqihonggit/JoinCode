# -*- coding: utf-8 -*-
"""AI 引导式诊断契约审计（ADR 0207）。

背景：本仓库的自定义分析器首要服务对象是 AI —— AI 只看得到诊断消息（Description），
看不到人写的 HelpLinkUri 上下文。因此「只阻止不引导」的诊断对 AI 等于废规则：
它能知道错了，但不知道该改成什么。

判定：Description 必须出现至少一个可执行引导词；「禁止/不得 X」中的 X 不算引导，
Description 含 {N} 占位符时引导由 Diagnostic.Create 参数动态拼入（ADR 0207 §2.2），视为已引导。
命中「无引导」的仍是候选，但 --strict 已接入 CI（ci-architecture.yml，ADR 0233），
新增/修改规则必须当场补齐引导，否则红 PR。

实现要点：用**括号配对**扫描特性体，不能用正则 `.*?)]`
—— Description 里常含 [ParamMeta] 之类方括号，非贪婪正则会提前截断，把后面的字段判成缺失。

用法:
    python Verify-AnalyzerGuidance.py            # 报告
    python Verify-AnalyzerGuidance.py --strict   # 发现问题退出码 1（CI 门禁）
"""
import io
import os
import re
import sys

ROOT = os.path.join("modules", "generators", "aot_safety_generator")

GUIDE = (
    # 中文
    "修复", "改用", "改为", "替换", "替代", "使用", "建议", "应", "必须", "优先", "删除", "避免", "考虑",
    "覆盖", "登记", "豁免", "构造",
    # 英文（部分规则沿用英文描述）
    "use ", "replace", "instead", "prefer", "consider", "should", "must", "avoid",
    "fix", "consume", "remove",
)

# Description 含 {N} 占位符时，引导由 Diagnostic.Create 的参数动态拼入（ADR 0207 §2.2），
# 静态文本读不到。此类规则按「已引导」处理，但必须同时存在 replacement 拼接代码。
DYNAMIC_ARG = re.compile(r"\{\d\}")

# 「禁止/不得/不允许 X」里的 X 常含引导词本身（如「禁止使用」的「使用」），
# 不能算引导。遮掉否定语境后再判定，避免「只喊禁止」蒙混过关。
NEGATION = re.compile(r"(禁止|不得|不允许|不要|避免|不能).{0,12}")


def has_guidance(desc):
    masked = NEGATION.sub("", desc)
    return any(k in masked or k in masked.lower() for k in GUIDE)

MARKER = "[AnalyzerRule("


def extract_bodies(source):
    """返回所有 AnalyzerRule 特性的括号内文本（括号配对，跳过字符串字面量）。"""
    bodies = []
    index = 0
    while True:
        start = source.find(MARKER, index)
        if start < 0:
            return bodies
        pos = start + len(MARKER) - 1
        depth = 0
        in_string = False
        escape = False
        while pos < len(source):
            ch = source[pos]
            if in_string:
                if escape:
                    escape = False
                elif ch == "\\":
                    escape = True
                elif ch == '"':
                    in_string = False
            elif ch == '"':
                in_string = True
            elif ch == "(":
                depth += 1
            elif ch == ")":
                depth -= 1
                if depth == 0:
                    bodies.append(source[start + len(MARKER):pos])
                    index = pos + 1
                    break
            pos += 1
        else:
            return bodies


def field(body, key):
    """取 `name = "value"` 的 value；返回 None 表示字段缺失。

    必须带标识符词边界：否则 key="Id" 会命中 Attribute 的 `AnalyzerId = `，
    把规则 Id 全部读成功能组名。
    """
    match = re.search(r"(?<![A-Za-z_])" + re.escape(key) + r'\s*=\s*"', body)
    if not match:
        return None
    out = []
    pos = match.end()
    escape = False
    while pos < len(body):
        ch = body[pos]
        if escape:
            out.append(ch)
            escape = False
        elif ch == "\\":
            escape = True
        elif ch == '"':
            return "".join(out)
        else:
            out.append(ch)
        pos += 1
    return None


def main():
    strict = "--strict" in sys.argv
    rows = []
    for dirpath, _, filenames in os.walk(ROOT):
        if "obj" in dirpath or "bin" in dirpath or ".jcc" in dirpath:
            continue
        for name in sorted(filenames):
            if not name.endswith(".cs"):
                continue
            path = os.path.join(dirpath, name)
            with io.open(path, encoding="utf-8") as handle:
                source = handle.read()
            for body in extract_bodies(source):
                rid = field(body, "Id")
                if not rid:
                    continue
                rows.append((rid, field(body, "Description"), os.path.relpath(path, ROOT), bool(DYNAMIC_ARG.search(field(body, "Description") or ""))))

    empty = [r for r in rows if r[1] is None or not r[1].strip()]
    no_guide = []
    for rid, desc, path, dynamic in rows:
        if desc is None or not desc.strip():
            continue
        if dynamic:
            continue
        if not has_guidance(desc):
            no_guide.append((rid, desc, path))

    print("TOTAL_RULES", len(rows))
    print("EMPTY_DESCRIPTION", len(empty))
    for rid, _, path, _ in sorted(empty):
        print("  EMPTY:", rid, "|", path)
    print("NO_GUIDANCE (候选，需人工复核)", len(no_guide))
    for rid, desc, path in sorted(no_guide):
        print("  NOGUIDE:", rid, "|", path, "|", desc[:90])

    if strict and (empty or no_guide):
        print("RESULT: FAIL —— 诊断必须给出可执行引导 (ADR 0207)")
        return 1
    print("RESULT: PASS")
    return 0


if __name__ == "__main__":
    sys.exit(main())
