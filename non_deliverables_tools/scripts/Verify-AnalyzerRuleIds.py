"""扫描 [AnalyzerRule] 的 Id 唯一性与号段占用。

只做括号配对解析，禁止用非贪婪正则截断属性体（描述里含 [ParamMeta] 会提前闭合）。
"""
import os
import re
import sys
import collections

ROOT = 'modules/generators/aot_safety_generator'
SKIP = ('/obj/', '/bin/', '/.jcc/')


def read(path):
    return open(path, encoding='utf-8', errors='ignore').read()


def find_attr_bodies(text):
    """返回所有 [AnalyzerRule( ... )] 的括号内文本，用括号配对而非正则截断。"""
    out = []
    for m in re.finditer(r'\[AnalyzerRule\s*\(', text):
        start = m.end()
        depth = 1
        pos = start
        in_str = False
        escaped = False
        while pos < len(text) and depth > 0:
            ch = text[pos]
            if in_str:
                if escaped:
                    escaped = False
                elif ch == '\\':
                    escaped = True
                elif ch == '"':
                    in_str = False
            else:
                if ch == '"':
                    in_str = True
                elif ch == '(':
                    depth += 1
                elif ch == ')':
                    depth -= 1
            pos += 1
        out.append(text[start:pos - 1])
    return out


def string_field(body, key):
    """取 key = "value" 的 value；只匹配独立 key，避免 AnalyzerId 命中 Id。"""
    m = re.search(r'(?<![A-Za-z0-9_])' + key + r'\s*=\s*"((?:[^"\\]|\\.)*)"', body)
    return m.group(1) if m else None


rows = []
for dp, dn, fn in os.walk(ROOT):
    p = dp.replace('\\', '/')
    if any(s in p + '/' for s in SKIP):
        dn[:] = []
        continue
    for f in sorted(fn):
        if not f.endswith('.cs'):
            continue
        fp = os.path.join(dp, f)
        rel = os.path.relpath(fp, '.').replace('\\', '/')
        text = read(fp)
        if '[AnalyzerRule' not in text:
            continue
        for body in find_attr_bodies(text):
            rid = string_field(body, 'Id')
            if not rid:
                continue
            rows.append((rid, string_field(body, 'AnalyzerId') or '?',
                         (string_field(body, 'Title') or '')[:60], rel))

by_id = collections.defaultdict(list)
for rid, group, title in [(r[0], r[1], r[2]) for r in rows]:
    by_id[rid].append((group, title))

print(f'=== 规则总数 {len(rows)} / 唯一 Id {len(by_id)} ===')
dups = {k: v for k, v in by_id.items() if len(v) > 1}
if dups:
    print(f'\n!!! 重号 {len(dups)} 个 !!!')
    for rid in sorted(dups):
        print(f'\n{rid} 被占用 {len(dups[rid])} 次:')
        for group, title in dups[rid]:
            print(f'   [{group}] {title}')
        print('   文件:')
        for r in rows:
            if r[0] == rid:
                print(f'     {r[3]}')
else:
    print('\n无重号')

by_group = collections.defaultdict(list)
for rid, group, title, rel in rows:
    by_group[group].append(rid)
print('\n=== 各组号段 ===')
for group in sorted(by_group):
    ids = sorted(by_group[group])
    print(f'{group:20} {len(ids):3} 条   {ids[0]}..{ids[-1]}')

sys.exit(1 if dups else 0)
