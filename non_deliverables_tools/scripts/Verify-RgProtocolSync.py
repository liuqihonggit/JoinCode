#!/usr/bin/env python3
"""jcc-rg 协议单源一致性门禁（ADR 0271 D1/D3，P13b）— 静态对照解析器与 jcc-rg.yaml。

背景：统一协议后参数表唯一真相是 ``resources/protocol/jcc-rg.yaml``；``RgSubCommand``
的 switch 是运行时实现。本脚本纯静态解析两侧源码/协议文件，防止再次出现「解析器接受
某选项、YAML 未登记」或反向的残留死条目，以及短选项缺项/多余/重名。

判定：
  1. 解析器长选项（``case "--xxx"``）与 YAML ``root.parameters`` 名称双向一致；
  2. 解析器短字符（``case 'X'``，``h``=help 除外）与 YAML ``shortName`` 双向一致；
  3. ``shortName`` 形态为 ``-X``，且 YAML 内长选项/短选项均无重名。

不做语义判断：短字符与长选项的配对以 YAML 声明为准；新增兼容占位短开关时两侧必须同时补。
纯静态，不构建、不运行 jcc-rg。

用法: python non_deliverables_tools/scripts/Verify-RgProtocolSync.py
退出码: 0 全通过 / 1 有漂移。
"""
from __future__ import annotations

import re
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
RG_SOURCE = ROOT / "modules/tools/rg/RgSubCommand.cs"
RG_YAML = ROOT / "resources/protocol/jcc-rg.yaml"

LONG_CASE = re.compile(r'case\s+"(--[A-Za-z0-9-]+)"')
SHORT_CASE = re.compile(r"case\s+'([A-Za-z0-9])'")
PARAM_NAME = re.compile(r"^\s*- name:\s*(--\S+?)\s*$")
PARAM_SHORT = re.compile(r"""^\s*shortName:\s*["']?(-[^"'\s]+)["']?\s*$""")
# -h/--help 由 ProtocolEntry（开关开启）或回退路径接管，不进参数表。
HELP_SHORTS = {"h"}


def parse_parser(source: str) -> tuple[set[str], set[str]]:
    longs = set(LONG_CASE.findall(source))
    shorts = set(SHORT_CASE.findall(source)) - HELP_SHORTS
    return longs, shorts


def parse_yaml(text: str) -> tuple[list[str], dict[str, list[str]]]:
    """返回长选项名称列表、shortName -> 挂到的长选项列表（用于重名检测）。"""
    names: list[str] = []
    short_to_longs: dict[str, list[str]] = {}
    current: str | None = None
    for line in text.splitlines():
        m = PARAM_NAME.match(line)
        if m:
            current = m.group(1)
            names.append(current)
            continue
        m = PARAM_SHORT.match(line)
        if m and current is not None:
            short_to_longs.setdefault(m.group(1), []).append(current)
    return names, short_to_longs


def main() -> int:
    problems: list[str] = []
    if not RG_SOURCE.exists():
        print(f"[FAIL] 找不到解析器源码: {RG_SOURCE}")
        return 1
    if not RG_YAML.exists():
        print(f"[FAIL] 找不到协议文件: {RG_YAML}")
        return 1

    source = RG_SOURCE.read_text(encoding="utf-8")
    yaml_text = RG_YAML.read_text(encoding="utf-8")
    parser_longs, parser_short_chars = parse_parser(source)
    parser_shorts = {"-" + s for s in parser_short_chars}
    yaml_names, short_to_longs = parse_yaml(yaml_text)
    yaml_longs = set(yaml_names)
    yaml_shorts = set(short_to_longs)

    missing_longs = sorted(parser_longs - yaml_longs)
    stale_longs = sorted(yaml_longs - parser_longs)
    if missing_longs:
        problems.append(f"解析器接受但 YAML 未登记: {', '.join(missing_longs)}")
    if stale_longs:
        problems.append(f"YAML 登记但解析器未接受（死条目）: {', '.join(stale_longs)}")

    missing_shorts = sorted(parser_shorts - yaml_shorts)
    extra_shorts = sorted(yaml_shorts - parser_shorts)
    if missing_shorts:
        problems.append(f"解析器短字符未挂 shortName: {', '.join(missing_shorts)}")
    if extra_shorts:
        problems.append(f"YAML shortName 解析器未接受（死短名）: {', '.join(extra_shorts)}")

    dup_names = sorted({n for n in yaml_names if yaml_names.count(n) > 1})
    if dup_names:
        problems.append(f"YAML 长选项重名: {', '.join(dup_names)}")
    dup_shorts = sorted(s for s, longs in short_to_longs.items() if len(longs) > 1)
    if dup_shorts:
        problems.append(f"YAML shortName 被多个选项共用: {', '.join(dup_shorts)}")

    bad_shorts = sorted(s for s in yaml_shorts if not (len(s) == 2 and s[0] == "-" and s[1] != "-"))
    if bad_shorts:
        problems.append(f"shortName 形态非法（应为 -X）: {', '.join(bad_shorts)}")

    if problems:
        print("[FAIL] jcc-rg 解析器 ↔ 协议 YAML 不一致:")
        for problem in problems:
            print(f"  - {problem}")
        print("  处置: 两侧同时补/删；参数表唯一真相是 jcc-rg.yaml（ADR 0271 D1）。")
        return 1

    print(f"[OK] jcc-rg 解析器与协议 YAML 一致: {len(yaml_names)} 个长选项, {len(short_to_longs)} 个短选项。")
    return 0


if __name__ == "__main__":
    sys.exit(main())
