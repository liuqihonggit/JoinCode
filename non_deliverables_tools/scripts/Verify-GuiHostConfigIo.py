#!/usr/bin/env python3
"""GUI 宿主配置 I/O 门禁：Host 层不得绕过共享配置入口读写用户配置文件。

检查两类违规：
1. 直接按 JSON 解析用户配置 / 硬编码用户主目录（历史缺陷根因，ADR 0176）。
2. 直接对 settings.yml / auth.yml / vendors.yml 做文件写操作（绕过共享写入口的写后重读自证，ADR 0256）。
"""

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

# 写文件 API：Host 只能写 GUI 自有数据文件（会话/附件/偏好等），写用户配置必须走共享写入口。
WRITE_CALLS = [
    (re.compile(r"\bWriteAllText(?:Async)?\s*\("), "WriteAllText"),
    (re.compile(r"\bWriteAllBytes(?:Async)?\s*\("), "WriteAllBytes"),
    (re.compile(r"\bAppendAllText(?:Async)?\s*\("), "AppendAllText"),
    (re.compile(r"\bEditFileAsync\s*\("), "EditFileAsync"),
    (re.compile(r"\bFile\s*\.\s*(?:WriteAll\w*|Create|Open|Replace)\s*\("), "File.Write/Create/Open/Replace"),
]

# 用户配置路径/文件名线索：与写 API 出现在同一语句窗口内即判违规（允许跨行调用）。
CONFIG_HINTS = re.compile(
    r"(?:SettingsFilePath|AuthFilePath|GetVendorsFilePath|\b(?:settings|auth|vendors)\.(?:ya?ml|json)\b)"
)
# 窗口半径（字符）：足够覆盖跨行的一次写调用，又不至于把相邻无关语句的文案算进来。
WINDOW_RADIUS = 120

# 白名单：只允许与用户配置无关的 RPC 线协议解析，且必须写清理由。
ALLOWED_FILES = {
    "native_gui/apps/NativeGui.Host/web_host/DshSmokeRunner.cs": "冒烟脚本解析 RPC 线协议 JSON 字面量/响应，不接触用户配置文件",
}


def iter_code_lines(rel: str, path: str):
    """产出 (行号, 原文)：跳过空行、注释行，并记录相对路径。"""
    with open(path, encoding="utf-8") as handle:
        for lineno, line in enumerate(handle, 1):
            stripped = line.strip()
            if not stripped or stripped.startswith("//") or stripped.startswith("*"):
                continue
            yield lineno, line


def scan_forbidden(rel: str, path: str) -> tuple[list[tuple[str, int, str, str]], list[tuple[str, int, str]]]:
    violations: list[tuple[str, int, str, str]] = []
    allowed_hits: list[tuple[str, int, str]] = []
    for lineno, line in iter_code_lines(rel, path):
        for pattern, label in FORBIDDEN:
            if not pattern.search(line) or "ToJson(" in line:
                continue
            if rel in ALLOWED_FILES:
                allowed_hits.append((rel, lineno, label))
            else:
                violations.append((rel, lineno, label, line.strip()))
            break
    return violations, allowed_hits


def scan_config_writes(rel: str, path: str) -> list[tuple[str, int, str, str]]:
    """写 API 与用户配置路径线索同处一个语句窗口 → 违规（绕过共享写入口）。"""
    violations: list[tuple[str, int, str, str]] = []
    lines = list(iter_code_lines(rel, path))
    if not lines:
        return violations
    joined = "\n".join(text for _, text in lines)
    line_starts = []
    offset = 0
    for lineno, text in lines:
        line_starts.append((offset, lineno, text))
        offset += len(text) + 1
    for pattern, label in WRITE_CALLS:
        for match in pattern.finditer(joined):
            window = joined[max(0, match.start() - WINDOW_RADIUS): match.end() + WINDOW_RADIUS]
            if not CONFIG_HINTS.search(window):
                continue
            lineno = next(item[1] for item in reversed(line_starts) if item[0] <= match.start())
            violations.append((rel, lineno, label, joined[match.start():join_end(joined, match.start())]))
    return violations


def join_end(joined: str, start: int) -> int:
    """取匹配所在行尾作为片段终点，避免把整段代码贴进报告。"""
    end = joined.find("\n", start)
    return len(joined) if end < 0 else end


def main() -> int:
    parse_violations: list[tuple[str, int, str, str]] = []
    write_violations: list[tuple[str, int, str, str]] = []
    allowed_hits: list[tuple[str, int, str]] = []
    for dirpath, dirnames, filenames in os.walk(HOST_DIR):
        dirnames[:] = [d for d in dirnames if d not in SKIP_DIRS]
        for name in sorted(filenames):
            if not name.endswith(".cs"):
                continue
            path = os.path.join(dirpath, name)
            rel = os.path.relpath(path, ROOT).replace("\\", "/")
            found, hits = scan_forbidden(rel, path)
            parse_violations.extend(found)
            allowed_hits.extend(hits)
            write_violations.extend(scan_config_writes(rel, path))

    if parse_violations or write_violations:
        print(
            f"[FAIL] GUI 宿主配置 I/O 门禁：{len(parse_violations)} 处解析/主目录违规、"
            f"{len(write_violations)} 处直写用户配置违规"
        )
        print("  为什么：settings.yml/auth.yml/vendors.yml 已是 YAML（ADR 0176）；宿主直接按 JSON 解析会在真机报")
        print("          'v' is an invalid start of a value 或静默不落盘；Host 绕过共享写入口直写配置会失去")
        print("          「写成功 = 重读读得回来」的自证（ADR 0256），并可能与其他前端不一致。")
        print("  怎么改：读经 IConfigurationService.GetAsync 或 ConfigLoader/ConfigFileFormat/ConfigTextFormat.ToJson；")
        print("          写经 IConfigurationService.SetAsync/RemoveAsync、ConfigLoader.SaveApiKeyToJccAsync、")
        print("          VendorProfileStore.SaveCustomAsync/RemoveCustomAsync（三者内部已做写后重读自证）。")
        print("          只有 RPC 线协议 JSON 解析才可留在 Host，并登记到脚本 ALLOWED_FILES 写明理由。")
        print("  豁免：无豁免 —— Host 层不得自行解析用户配置、写死用户目录或直写用户配置文件；确属线协议按白名单登记。")
        print("  参考：docs/implemented/adr/state_machine_serialization/0176-guard-config-yaml-migration.md")
        print("        docs/implemented/adr/architecture/0256-config-write-readback-self-proof.md")
        for rel, lineno, label, text in parse_violations + write_violations:
            print(f"  {rel}:{lineno}: {label} -> {text}")
        return 1
    allowed_note = f"；白名单 {len(ALLOWED_FILES)} 个文件（{', '.join(sorted(os.path.basename(p) for p in ALLOWED_FILES))}）" if ALLOWED_FILES else ""
    print(f"[OK] GUI 宿主配置 I/O 门禁通过：Host 生产代码经共享配置服务读写（扫描命中 {len(allowed_hits)} 处白名单线协议解析{allowed_note}）")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
