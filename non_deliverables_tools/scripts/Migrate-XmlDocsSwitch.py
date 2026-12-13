"""把 52 个 csproj 里的「文档注释严格」三行样板收敛为 <RequireXmlDocs>true</RequireXmlDocs>。

原写法：
    <GenerateDocumentationFile>true</GenerateDocumentationFile>
    <DocumentationFile>$(OutputPath)$(AssemblyName).xml</DocumentationFile>
    <NoWarn>$(NoWarn.Replace('CS1591;', '').Replace(';CS1591', '').Replace('CS1591', ''))</NoWarn>

新写法（手术逻辑集中在 Directory.Build.targets）：
    <RequireXmlDocs>true</RequireXmlDocs>
"""

import io
import re
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
SKIP = {"obj", "bin", ".xxx", ".git", "artifacts", ".nuget"}

DROP = (
    re.compile(r"^\s*<GenerateDocumentationFile>true</GenerateDocumentationFile>\s*$"),
    re.compile(r"^\s*<DocumentationFile>\$\(OutputPath\)\$\(AssemblyName\)\.xml</DocumentationFile>\s*$"),
    re.compile(r"^\s*<!--\s*强制 XML 文档注释完整"),
    re.compile(r"^\s*<!--\s*GenerateDocumentationFile 生成 \.xml"),
)
SWAP = re.compile(r"^(\s*)<NoWarn>\$\(NoWarn\.Replace\('CS1591")


def main() -> int:
    touched = 0
    for path in sorted(ROOT.rglob("*.csproj")):
        rel = path.relative_to(ROOT).as_posix()
        if any(part in SKIP for part in rel.split("/")):
            continue
        raw = path.read_bytes()
        text = raw.decode("utf-8-sig")
        if "NoWarn.Replace('CS1591" not in text:
            continue
        nl = "\r\n" if "\r\n" in text else "\n"
        lines = text.split(nl)
        out = []
        swapped = False
        for line in lines:
            if SWAP.match(line):
                indent = SWAP.match(line).group(1)
                out.append(indent + "<RequireXmlDocs>true</RequireXmlDocs>")
                swapped = True
                continue
            if any(p.match(line) for p in DROP):
                continue
            out.append(line)
        if not swapped:
            print("跳过（未找到 NoWarn 行）: " + rel, file=sys.stderr)
            continue
        path.write_bytes(("\n".join(out)).replace("\n", nl).encode("utf-8"))
        touched += 1
    print("已转换 csproj: %d" % touched)
    return 0


if __name__ == "__main__":
    sys.exit(main())
