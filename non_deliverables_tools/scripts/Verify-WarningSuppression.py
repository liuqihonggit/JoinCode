"""警告抑制审计：三层载体（NoWarn / pragma / SuppressMessage）分类 + 分级建议。

核心判别原则（这三层语义完全不同，不能混为一谈）：
  NoWarn            项目/解决方案级整体关闭 → 整类问题被无视 = 治理欠账
  pragma            文件内点豁免，带注释说明原因 → 分析器设计允许的出口
  SuppressMessage   成员级点豁免，带 Justification → 分析器设计允许的出口

因此同样是 JCC 规则：出现在 NoWarn 里是欠账，出现在 pragma/SuppressMessage 里通常是合规豁免。
这一区分决定了「哪些能直接打开、哪些打开只会制造噪音」。

分级：
  DEBT    应清理（项目级整体关闭，掩盖了整类问题）
  FIX     抑制掩盖的是真实工程问题（缺失文档、NuGet 结构、项目配置）
  KEEP    刻意决定（AOT 反射、代码生成、规则明确提供的豁免出口）
  REVIEW  需人工确认
"""
import os
import re
import collections
import sys

SKIP = ('/obj/', '/bin/', '/.xxx/', '/.jcc/', '/artifacts/', '/.nuget/')

# 非 JCC 前缀的分级
PREFIX_CLASSIFY = {
    'RS': ('FIX', '分析器开发规范：应由分析器项目中央配置统一处理'),
    'NU': ('FIX', 'NuGet 包警告：反映包结构与版本问题，应修配置'),
    'IL': ('KEEP', 'AOT 裁剪警告：反射/序列化场景刻意抑制'),
    'VSTHRD': ('KEEP', '异步分析器：已被 JCC 异步规则接管，保留防回退'),
    'CA': ('REVIEW', '代码分析器警告：确认是否已有 JCC 等价规则接管'),
    'IDE': ('REVIEW', 'IDE 风格警告：EnforceCodeStyleInBuild 下才生效'),
}

EXACT = {
    'CS1591': ('FIX', '缺少 XML 文档注释：库项目须有，App/测试免'),
    'CS1573': ('FIX', '参数缺文档：与 CS1591 同源'),
    'CS1587': ('FIX', 'XML 注释位置错误：与 CS1591 同源'),
    'CS0618': ('FIX', '使用过时 API：应改为新 API'),
    'CS0612': ('FIX', '使用过时 API：应改为新 API'),
    'CS0436': ('REVIEW', '类型冲突：源码优先于引用，确认是否刻意'),
    'CS8604': ('FIX', '可空实参告警：应就地修复'),
    'CS8603': ('FIX', '可空返回值告警：应就地修复'),
    'CS8625': ('FIX', 'null 赋给非空类型：应就地修复'),
    'CS0067': ('REVIEW', '事件从未使用：确认是否接口要求'),
    'CS0162': ('FIX', '检测到无法访问的代码：应删除'),
}


def classify(code, layer):
    """layer: nowarn / pragma / suppress"""
    if code in EXACT:
        return EXACT[code]
    m = re.match(r'^([A-Z]+)', code)
    prefix = m.group(1) if m else code
    if prefix == 'JCC':
        if layer == 'nowarn':
            return ('DEBT', '自有规则被项目级整体关闭：整类问题被无视')
        return ('KEEP', '自有规则的点豁免：规则设计提供的显式出口')
    if prefix in PREFIX_CLASSIFY:
        return PREFIX_CLASSIFY[prefix]
    if code.startswith('CS'):
        return ('FIX', '编译器警告：逐条评估')
    return ('REVIEW', '未归类')


def iter_files(exts):
    for dp, dn, fn in os.walk('.'):
        p = dp.replace('\\', '/')
        if any(s in p + '/' for s in SKIP):
            dn[:] = []
            continue
        for f in fn:
            if f.endswith(exts):
                yield os.path.join(dp, f)


def rel(fp):
    return os.path.relpath(fp, '.').replace('\\', '/')


layers = {'nowarn': collections.Counter(), 'pragma': collections.Counter(),
          'suppress': collections.Counter()}
owners = {'nowarn': collections.defaultdict(set), 'pragma': collections.defaultdict(set),
          'suppress': collections.defaultdict(set)}
cs1591_strip = []

for fp in iter_files(('.props', '.targets', '.csproj')):
    r = rel(fp)
    s = open(fp, encoding='utf-8', errors='ignore').read()
    for m in re.finditer(r'<NoWarn>(.*?)</NoWarn>', s, re.S):
        body = m.group(1)
        if 'Replace(' in body and 'CS1591' in body:
            cs1591_strip.append(r)
            body = ''
        body = body.replace('$(NoWarn)', '')
        for code in re.split(r'[;,\s]+', body):
            code = code.strip().strip('\'"')
            if re.fullmatch(r'[A-Z]{2,4}\d{3,5}', code):
                layers['nowarn'][code] += 1
                owners['nowarn'][code].add(r)

for fp in iter_files(('.cs',)):
    r = rel(fp)
    s = open(fp, encoding='utf-8', errors='ignore').read()
    if '#pragma warning disable' in s:
        for m in re.finditer(r'#pragma\s+warning\s+disable\s+([0-9A-Za-z, ]+)', s):
            for code in m.group(1).split(','):
                code = code.strip()
                if re.fullmatch(r'[A-Z]{2,4}\d{3,5}', code):
                    layers['pragma'][code] += 1
                    owners['pragma'][code].add(r)
    if 'SuppressMessage' in s:
        for m in re.finditer(r'SuppressMessage\(\s*"[^"]*"\s*,\s*"([A-Za-z0-9]+)"', s):
            layers['suppress'][m.group(1)] += 1
            owners['suppress'][m.group(1)].add(r)

grand = sum(sum(c.values()) for c in layers.values())
print(f'=== 抑制总数 {grand} 处 ===')
for layer, name in (('nowarn', 'NoWarn（项目级整体关闭）'),
                    ('pragma', '#pragma（文件级点豁免）'),
                    ('suppress', 'SuppressMessage（成员级点豁免）')):
    print(f'  {name:34} {sum(layers[layer].values()):5} 处')
print(f'=== 反向强制开启 CS1591 的库项目 {len(cs1591_strip)} 个 ===')

buckets = collections.defaultdict(list)
for layer in layers:
    for code, n in layers[layer].items():
        level, reason = classify(code, layer)
        buckets[level].append((n, code, layer, reason))

for level in ('DEBT', 'FIX', 'REVIEW', 'KEEP'):
    items = buckets[level]
    if not items:
        continue
    total = sum(i[0] for i in items)
    print(f'\n{"=" * 72}\n[{level}] 合计 {total} 处\n{"=" * 72}')
    for n, code, layer, reason in sorted(items, reverse=True):
        if level == 'KEEP' and n < 5:
            continue
        print(f'  {code:12} {n:5} 处  ({layer:8}) {reason}')
    if level == 'KEEP':
        small = [i for i in items if i[0] < 5]
        if small:
            print(f'  ... 另有 {len(small)} 个小额豁免（<5 处）')

print('\n=== DEBT 明细：需要逐个决策的项目级关闭 ===')
for n, code, layer, _ in sorted(buckets['DEBT'], reverse=True):
    projs = sorted(owners['nowarn'][code])
    print(f'\n{code}  被 {len(projs)} 个项目关闭:')
    for p in projs[:5]:
        print(f'    {p}')
    if len(projs) > 5:
        print(f'    ... 共 {len(projs)} 个')

sys.exit(0)
