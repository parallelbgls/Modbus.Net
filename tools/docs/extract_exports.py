#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""导出清单：从 4 个包源码提取 public 类型（Reference coverage 的单一事实源）。

用法：python extract_exports.py [--json out.json] [--md-dir docs/reference]
输出每条：package / namespace / kind / name / file / signature / enum_members
"""
import json, os, re, sys

ROOT = os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', '..'))
PKGS = {
    'core': os.path.join(ROOT, 'src', 'Transport.Core'),
    'mspec': os.path.join(ROOT, 'src', 'Transport.MSpec'),
    'modbus': os.path.join(ROOT, 'src', 'protocols', 'Modbus', 'Transport.Modbus'),
    'server': os.path.join(ROOT, 'src', 'protocols', 'Modbus', 'Transport.Modbus.Server'),
}
TYPE_RE = re.compile(
    r'^\s*public\s+(?:(?:sealed|abstract|static|partial|readonly|ref|unsafe)\s+)*'
    r'(class|interface|enum|record|struct)\s+([A-Za-z_][A-Za-z0-9_]*)')
NS_RE = re.compile(r'^\s*namespace\s+([\w\.]+)')


def scan(path):
    text = open(path, encoding='utf-8', errors='replace').read()
    ns = ''
    out = []
    lines = text.splitlines()
    for i, line in enumerate(lines):
        m = NS_RE.match(line)
        if m:
            ns = m.group(1)
            continue
        m = TYPE_RE.match(line)
        if not m:
            continue
        kind, name = m.group(1), m.group(2)
        members = []
        if kind == 'enum':
            depth = 0
            started = False
            for body in lines[i:]:
                depth += body.count('{') - body.count('}')
                if '{' in body:
                    started = True
                if started and depth == 0:
                    break
                if started and depth >= 1:
                    mm = re.match(r'\s*([A-Za-z_][A-Za-z0-9_]*)\s*(?:=\s*[^,}]+)?,?\s*$', body)
                    if mm and mm.group(1) not in ('public', 'private', 'internal'):
                        members.append(mm.group(1))
        out.append({
            'namespace': ns,
            'kind': kind,
            'name': name,
            'file': os.path.relpath(path, ROOT).replace('\\', '/'),
            'signature': ' '.join(line.strip().split()),
            'enum_members': members[:40],
        })
    return out


def main():
    rows = []
    for pkg, base in PKGS.items():
        for dp, dn, fn in os.walk(base):
            d = dp.replace('\\', '/')
            if '/obj' in d or '/bin' in d or '/Generated' in d:
                continue
            for f in fn:
                if f.endswith('.cs'):
                    for r in scan(os.path.join(dp, f)):
                        r['package'] = pkg
                        rows.append(r)
    seen = set()
    uniq = []
    for r in rows:
        key = (r['package'], r['namespace'], r['name'])
        if key in seen:
            continue
        seen.add(key)
        uniq.append(r)
    uniq.sort(key=lambda r: (r['package'], r['namespace'], r['name']))

    out = os.path.join(os.path.dirname(os.path.abspath(__file__)), 'reference-manifest.json')
    with open(out, 'w', encoding='utf-8') as f:
        json.dump(uniq, f, ensure_ascii=False, indent=1)

    from collections import Counter
    print(f'exports {len(uniq)} -> {out}')
    for pkg, n in Counter(r['package'] for r in uniq).most_common():
        print(f'  {pkg}: {n}')


if __name__ == '__main__':
    main()
