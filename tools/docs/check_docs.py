#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""文档门禁：examples / signatures / coverage / crosslinks / links / urls 六项检查。

用法（在仓根跑）：
  python tools/docs/check_docs.py all
  python tools/docs/check_docs.py examples|signatures|coverage|crosslinks|links|urls [--write]

约定：
  ```csharp          可编译示例 —— 抽成独立 top-level 文件，dotnet build 全过才算绿
  ```csharp signature API 签名块 —— 每个非空行必须是 src/**/*.cs 中的真实声明行
  其它 info string   跳过（bash / text / json / xml / yaml）
Reference 条目锚点 = 类型名（### Name）；条目必须链一个 Learn 概念。
crosslinks：Learn/Guides/Quick start 里每个 public 导出的内联代码提及必须链到它的 entry。
"""
import json, os, re, subprocess, sys, urllib.parse

W = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(W, '..', '..'))
DOCS = os.path.join(ROOT, 'docs')
MANIFEST = os.path.join(W, 'reference-manifest.json')
URLS = os.path.join(DOCS, 'urls.txt')
SNIPPETS = os.path.join(ROOT, 'tools', 'docs', 'snippets')

FENCE = re.compile(r'^```(\S.*)?$')
LINK = re.compile(r'\[[^\]]*\]\(([^)\s]+)\)')
SPACED_LINK = re.compile(r'\]\(\s+[^)]*\)')
HEADING = re.compile(r'^(#{1,6})\s+(.*?)\s*$')


def md_files():
    for dp, dn, fn in os.walk(DOCS):
        for f in sorted(fn):
            if f.endswith('.md'):
                yield os.path.join(dp, f)


def blocks(path):
    """返回 [(info, first_line_no, text)]。"""
    out, cur, info, start = [], None, None, 0
    for i, line in enumerate(open(path, encoding='utf-8').read().splitlines(), 1):
        m = FENCE.match(line)
        if m:
            if cur is None:
                cur, info, start = [], (m.group(1) or '').strip(), i
            else:
                out.append((info, start, '\n'.join(cur)))
                cur, info = None, None
            continue
        if cur is not None:
            cur.append(line)
    return out


def slug(text):
    s = text.strip()
    s = re.sub(r'`([^`]*)`', r'\1', s)
    s = re.sub(r'\[([^\]]*)\]\([^)]*\)', r'\1', s)
    s = s.lower()
    s = re.sub(r'[^\w\u4e00-\u9fff\- ]', '', s)
    s = re.sub(r'\s+', '-', s)
    return s.strip('-')


def anchors(path):
    a = []
    for line in open(path, encoding='utf-8').read().splitlines():
        m = HEADING.match(line)
        if not m:
            continue
        text = m.group(2)
        explicit = re.search(r'\{#([-a-zA-Z0-9_一-鿿]+)\}\s*$', text)
        if explicit:
            a.append(explicit.group(1))
        else:
            a.append(slug(text))
    return a


# ---------------------------------------------------------------- examples

CSPROJ = """<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <OutputType>Library</OutputType>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
    <NoWarn>CS0219;CS0168</NoWarn>
  </PropertyGroup>
  <ItemGroup>
    <ProjectReference Include="{core}" />
    <ProjectReference Include="{mspec}" />
    <ProjectReference Include="{modbus}" />
    <ProjectReference Include="{server}" />
  </ItemGroup>
  <ItemGroup>
    <PackageReference Include="Microsoft.Extensions.DependencyInjection" Version="10.0.0" />
    <PackageReference Include="Microsoft.Extensions.Logging" Version="10.0.0" />
    <PackageReference Include="Microsoft.Extensions.Configuration.Json" Version="10.0.0" />
  </ItemGroup>
</Project>
"""


def cmd_examples():
    os.makedirs(SNIPPETS, exist_ok=True)
    for old in os.listdir(SNIPPETS):
        if old.endswith('.cs') or old.endswith('.csproj') or old == 'INDEX.txt':
            os.remove(os.path.join(SNIPPETS, old))
    groups = {}   # 文档 -> [块...]（同页累积编译）
    standalone = []
    for path in md_files():
        rel = os.path.relpath(path, ROOT).replace('\\', '/')
        for info, line, text in blocks(path):
            if info not in ('csharp', 'csharp standalone'):
                continue
            (standalone if info == 'csharp standalone' else groups.setdefault(rel, [])).append(
                (info, rel, line, text))
    n = 0
    index = []
    for rel, chunks in groups.items():
        n += 1
        usings, body = [], []
        for info, r, line, text in chunks:
            body.append(f'        // {r}:{line}')
            for raw in text.splitlines():
                if re.match(r'^using [A-Z][\w\.]*;$', raw.strip()):
                    if raw.strip() not in usings:
                        usings.append(raw.strip())
                else:
                    body.append('        ' + raw if raw.strip() else '')
        name = f'Snippet{n:03d}.cs'
        open(os.path.join(SNIPPETS, name), 'w', encoding='utf-8', newline='\n').write(
            f'// docs: {rel} (accumulated)\n' + '\n'.join(usings)
            + f'\n\ninternal static class Snippet{n:03d}\n{{\n'
            + '    public static async Task RunAsync()\n    {\n'
            + '\n'.join(body) + '\n    }\n}\n')
        index.append((name, rel, chunks[0][2]))
    for info, rel, line, text in standalone:
        n += 1
        usings, body = [], []
        for raw in text.splitlines():
            if re.match(r'^using [A-Z][\w\.]*;$', raw.strip()):
                usings.append(raw.strip())
            else:
                body.append('        ' + raw if raw.strip() else '')
        name = f'Snippet{n:03d}.cs'
        open(os.path.join(SNIPPETS, name), 'w', encoding='utf-8', newline='\n').write(
            f'// docs: {rel}:{line}\n' + '\n'.join(usings)
            + f'\n\ninternal static class Snippet{n:03d}\n{{\n'
            + '    public static async Task RunAsync()\n    {\n'
            + '\n'.join(body) + '\n    }\n}\n')
        index.append((name, rel, line))
    csproj = CSPROJ.format(
        core='../../../src/Transport.Core/Transport.Core.csproj',
        mspec='../../../src/Transport.MSpec/Transport.MSpec.csproj',
        modbus='../../../src/protocols/Modbus/Transport.Modbus/Transport.Modbus.csproj',
        server='../../../src/protocols/Modbus/Transport.Modbus.Server/Transport.Modbus.Server.csproj')
    open(os.path.join(SNIPPETS, 'docs-snippets.csproj'), 'w', encoding='utf-8', newline='\n').write(csproj)
    open(os.path.join(SNIPPETS, 'INDEX.txt'), 'w', encoding='utf-8').write(
        '\n'.join(f'{a}\t{b}:{c}' for a, b, c in index))
    print(f'编译单元 {n}（同页累积 + standalone）-> {os.path.relpath(SNIPPETS, ROOT)}')
    r = subprocess.run(['dotnet', 'build', os.path.join(SNIPPETS, 'docs-snippets.csproj'), '-v', 'q', '--nologo'],
                       capture_output=True, text=True)
    if r.returncode != 0:
        print(r.stdout[-4000:])
        return 1
    print('examples: OK')
    return 0


def cmd_signatures():
    src_lines = set()
    for dp, dn, fn in os.walk(os.path.join(ROOT, 'src')):
        d = dp.replace('\\', '/')
        if '/obj' in d or '/bin' in d or '/Generated' in d:
            continue
        for f in fn:
            if f.endswith('.cs'):
                for line in open(os.path.join(dp, f), encoding='utf-8', errors='replace'):
                    s = ' '.join(line.split())
                    if s:
                        src_lines.add(s)
    bad = []
    n = 0
    for path in md_files():
        for info, line, text in blocks(path):
            if info != 'csharp signature':
                continue
            for raw in text.splitlines():
                s = ' '.join(raw.split())
                if not s or s.startswith('//'):
                    continue
                n += 1
                if s not in src_lines:
                    bad.append((os.path.relpath(path, ROOT), line, s))
    for b in bad:
        print(f'  ✗ 签名不在源码中 {b[0]}:{b[1]}  {b[2][:100]}')
    print(f'signatures: {n} 行，{len(bad)} 处不匹配')
    return 1 if bad else 0


def _load_exports():
    """现跑 extract_exports.py 并读回导出名集合（清单不入库）。"""
    subprocess.run([sys.executable, os.path.join(W, 'extract_exports.py')],
                   check=True, stdout=subprocess.DEVNULL)
    return {r['name'] for r in json.load(open(MANIFEST, encoding='utf-8'))}


def _reference_entries():
    """reference/*.md 的 `### Name` 条目 → {name: relpath}。"""
    entries = {}
    for path in md_files():
        if os.sep + 'reference' + os.sep not in path:
            continue
        for line in open(path, encoding='utf-8').read().splitlines():
            m = re.match(r'^###\s+([A-Za-z_][A-Za-z0-9_]*)(?:\s+\{#[^}]+\})?\s*$', line)
            if m:
                entries[m.group(1)] = os.path.relpath(path, ROOT)
    return entries


def cmd_coverage():
    exports = _load_exports()
    entries = _reference_entries()
    missing = sorted(exports - set(entries))
    stale = sorted(set(entries) - exports)
    for m in missing:
        print(f'  ✗ 无 entry: {m}')
    for s in stale:
        print(f'  ✗ 条目无对应导出: {s} ({entries[s]})')
    print(f'coverage: 导出 {len(exports)}，entry {len(entries)}，缺 {len(missing)}，多余 {len(stale)}')
    return 1 if missing or stale else 0


INLINE_EXPORT = re.compile(r'`([A-Za-z_][A-Za-z0-9_]*)`')
MD_LINK = re.compile(r'\[[^\]]*\]\(([^)\s]+)\)')


def cmd_crosslinks():
    """Learn/Guides/Quick start 的导出提及必须链到 entry；每条 entry 必须链到 Learn。"""
    exports = _load_exports()
    bad = []
    mentions = 0
    for path in md_files():
        rel = os.path.relpath(path, DOCS).replace('\\', '/')
        if not rel.startswith(('learn/', 'guides/', 'quickstart/')):
            continue
        in_fence = False
        for i, line in enumerate(open(path, encoding='utf-8').read().splitlines(), 1):
            if line.lstrip().startswith('```'):
                in_fence = not in_fence
                continue
            if in_fence:
                continue
            linked = {urllib.parse.unquote(m.group(1).split('#', 1)[1]).lower()
                      for m in MD_LINK.finditer(line) if '#' in m.group(1)}
            for m in INLINE_EXPORT.finditer(line):
                nm = m.group(1)
                if nm not in exports:
                    continue
                mentions += 1
                if nm.lower() not in linked:
                    bad.append((rel, i, f'导出提及未链到 entry: `{nm}`'))
    entries = 0
    for path in md_files():
        rel = os.path.relpath(path, DOCS).replace('\\', '/')
        if not rel.startswith('reference/'):
            continue
        text = open(path, encoding='utf-8').read()
        for sec in re.split(r'(?m)^### ', text)[1:]:
            name = sec.split(None, 1)[0]
            if name not in exports:
                continue
            entries += 1
            if not re.search(r'\]\((?:\.\./)?learn/[^)]*\)', sec):
                bad.append((rel, 0, f'entry 缺 Learn 链接: {name}'))
    for b in bad:
        print(f'  ✗ {b[0]}:{b[1]}  {b[2]}')
    print(f'crosslinks: {mentions} 处导出提及 / {entries} 条 entry，{len(bad)} 处违规')
    return 1 if bad else 0


def cmd_links():
    bad = []
    total = 0
    for path in md_files():
        base = os.path.dirname(path)
        for line_no, line in enumerate(open(path, encoding='utf-8').read().splitlines(), 1):
            for m in SPACED_LINK.finditer(line):
                bad.append((os.path.relpath(path, ROOT), line_no, m.group(0),
                            '链接目标含空格（LINK 正则不匹配 ⇒ 会被静默跳过）'))
            for m in LINK.finditer(line):
                target = m.group(1)
                if target.startswith(('http://', 'https://', 'mailto:')):
                    continue
                total += 1
                path_part, _, anchor = target.partition('#')
                path_part = urllib.parse.unquote(path_part)
                if path_part:
                    dst = os.path.normpath(os.path.join(base, path_part))
                    if not os.path.exists(dst):
                        bad.append((os.path.relpath(path, ROOT), line_no, target, '文件不存在'))
                        continue
                else:
                    dst = path
                if anchor and dst.endswith('.md'):
                    if slug(anchor) not in anchors(dst):
                        bad.append((os.path.relpath(path, ROOT), line_no, target, '锚点不存在'))
    for b in bad:
        print(f'  ✗ {b[0]}:{b[1]} -> {b[2]}（{b[3]}）')
    print(f'links: {total} 条内部链接，{len(bad)} 处断链')
    return 1 if bad else 0


def cmd_urls(write=False):
    lines = []
    for path in md_files():
        rel = os.path.relpath(path, DOCS).replace('\\', '/')
        page = rel[:-3]
        if page.endswith('/index'):
            page = page[:-6] + '/'
        elif page == 'index':
            page = ''
        lines.append('/' + page)
        for a in anchors(path):
            lines.append('/' + page + '#' + a)
    lines = sorted(set(l for l in lines if l))
    new = '\n'.join(lines) + '\n'
    if write or not os.path.exists(URLS):
        open(URLS, 'w', encoding='utf-8', newline='\n').write(new)
        print(f'urls: 写入 {len(lines)} 条 -> docs/urls.txt')
        return 0
    old = open(URLS, encoding='utf-8').read()
    if old == new:
        print(f'urls: {len(lines)} 条，与 docs/urls.txt 一致')
        return 0
    old_set, new_set = set(old.splitlines()), set(lines)
    for x in sorted(old_set - new_set):
        print(f'  - 消失（需 redirect/alias）: {x}')
    for x in sorted(new_set - old_set):
        print(f'  + 新增: {x}')
    print('urls: 与 docs/urls.txt 不一致（更新用 --write，消失的 URL 必须补 redirect）')
    return 1


def main():
    cmd = sys.argv[1] if len(sys.argv) > 1 else 'all'
    write = '--write' in sys.argv
    fail = 0
    if cmd in ('all', 'examples'):
        fail |= cmd_examples()
    if cmd in ('all', 'signatures'):
        fail |= cmd_signatures()
    if cmd in ('all', 'coverage'):
        fail |= cmd_coverage()
    if cmd in ('all', 'crosslinks'):
        fail |= cmd_crosslinks()
    if cmd in ('all', 'links'):
        fail |= cmd_links()
    if cmd in ('all', 'urls'):
        fail |= cmd_urls(write)
    print('DOCS_FAIL' if fail else 'DOCS_OK')
    return 1 if fail else 0


if __name__ == '__main__':
    sys.exit(main())
