#!/usr/bin/env python3
"""GUI 宿主配置 I/O 门禁：禁止 Host 层绕过共享配置服务直接解析用户配置或硬编码用户主目录。"""

from __future__ import annotations

import os
import re
import sys

if hasattr(sys.stdout, "reconfigure"):
    sys.stdout.reconfigure(encoding="utf-8")

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
HOST_DIR = os.path.join(ROOT, "native_gui", "apps", "NativeGui.Host")
SKIP_DIRS = {"bin", "obj"}

# 逐行扫描的禁止调用：Host 层应经 IConfigurationService / ConfigLoader / ConfigFileFormat 读写配置。
# 行内带 ToJson(...) 是合法写法（YAML 先经共享转换器转成 JSON 中间表示），放行。
FORBIDDEN = [
    (re.compile(r"\bJsonNode\s*\.\s*Parse\s*\("), "JsonNode.Parse"),
    (re.compile(r"\bJsonDocument\s*\.\s*Parse\s*\("), "JsonDocument.Parse"),
    (re.compile(r"\bRelaxedJsonSerializer\s*\.\s*Deserialize\s*[<(]"), "RelaxedJsonSerializer.Deserialize"),
    (re.compile(r"\bJsonSerializer\s*\.\s*Deserialize\s*[<(]"), "JsonSerializer.Deserialize"),
    (re.compile(r"\bSpecialFolder\s*\.\s*UserProfile\b"), "SpecialFolder.UserProfile"),
]

# 白名单：只允许与用户配置无关的 RPC 线协议解析，且必须写清理由。
ALLOWED_FILES = {
    "native_gui/apps/NativeGui.Host/web_host/DshSmokeRunner.cs": "冒烟脚本解析 RPC 线协议 JSON 字面量/响应，不接触用户配置文件",
}


def scan() -> tuple[list[tuple[str, int, str, str]], list[tuple[str, int, str]]]:
    violations: list[tuple[str, int, str, str]] = []
    allowed_hits: list[tuple[str, int, str]] = []
    for dirpath, dirnames, filenames in os.walk(HOST_DIR):
        dirnames[:] = [d for d in dirnames if d not in SKIP_DIRS]
        for name in sorted(filenames):
            if not name.endswith(".cs"):
                continue
            path = os.path.join(dirpath, name)
            rel = os.path.relpath(path, ROOT).replace("\\", "/")
            with open(path, encoding="utf-8") as handle:
                for lineno, line in enumerate(handle, 1):
                    stripped = line.strip()
                    if not stripped or stripped.startswith("//") or stripped.startswith("*"):
                        continue
                    for pattern, label in FORBIDDEN:
                        if not pattern.search(line) or "ToJson(" in line:
                            continue
                        if rel in ALLOWED_FILES:
                            allowed_hits.append((rel, lineno, label))
                        else:
                            violations.append((rel, lineno, label, stripped))
                        break
    return violations, allowed_hits


def main() -> int:
    violations, allowed_hits = scan()
    if violations:
        print(f"[FAIL] GUI 宿主配置 I/O 门禁：{len(violations)} 处违规 —— Host 层直接解析用户配置或硬编码用户目录")
        print("  为什么：settings.yml/auth.yml/vendors.yml 已是 YAML（ADR 0176）；宿主直接按 JSON 解析会在真机报")
        print("          'v' is an invalid start of a value 或静默不落盘，而 RPC 仍可能回成功；写死 ~/.jcc 还会忽略 JCC_APP_DATA_FOLDER。")
        print("  怎么改：改用共享 IConfigurationService（SetAsync/GetAsync）或 ConfigLoader/ConfigFileFormat/ConfigTextFormat.ToJson；")
        print("          只有 RPC 线协议 JSON 解析才可留在 Host，并登记到脚本 ALLOWED_FILES 写明理由。")
        print("  豁免：无豁免 —— Host 层不得自行解析用户配置或硬编码用户目录；确属线协议按白名单登记。")
        print("  参考：docs/implemented/adr/state_machine_serialization/0176-guard-config-yaml-migration.md")
        for rel, lineno, label, text in violations:
            print(f"  {rel}:{lineno}: {label} -> {text}")
        return 1
    allowed_note = f"；白名单 {len(ALLOWED_FILES)} 个文件（{', '.join(sorted(os.path.basename(p) for p in ALLOWED_FILES))}）" if ALLOWED_FILES else ""
    print(f"[OK] GUI 宿主配置 I/O 门禁通过：Host 生产代码经共享配置服务读写（扫描命中 {len(allowed_hits)} 处白名单线协议解析{allowed_note}）")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
