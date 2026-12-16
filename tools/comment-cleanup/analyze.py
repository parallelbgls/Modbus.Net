#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""spans 占比表：开工前先量，不按总 span 报工期（技能要求）。"""
import json, collections, sys

SPANS = sys.argv[1] if len(sys.argv) > 1 else 'spans.jsonl'
DECO = set('-=*#/~_─—┄┅┈┉ ')

rows = [json.loads(l) for l in open(SPANS, encoding='utf-8') if l.strip()]


def module(f):
    parts = f.split('/')
    if parts[0] == 'src' and len(parts) > 2:
        return '/'.join(parts[:2])
    if parts[0] == 'tests' and len(parts) > 2:
        return '/'.join(parts[:2])
    return '/'.join(parts[:2])


def is_banner(text):
    body = text.strip()
    if not body.startswith(('//', '/*', '#', '--')):
        return False
    lines = [l.strip().lstrip('/*#-').rstrip('*/').strip() for l in body.split('\n')]
    if len(lines) > 2:
        return False
    for l in lines:
        if not l:
            continue
        if any(ch not in DECO for ch in l):
            return False
    return any(l for l in lines)


def is_doc(text):
    t = text.lstrip()
    return t.startswith('///') or t.startswith('/**') or t.startswith('/// <')


def is_todo(text):
    up = text.upper()
    return 'TODO' in up or 'FIXME' in up or 'HACK' in up or 'XXX' in up


def looks_code(text):
    body = '\n'.join(l.lstrip('/ *#').strip() for l in text.split('\n')).strip()
    if not body or body.endswith(('.', '。', '：', ':')):
        return False
    if '=' in body and body.split('=')[0].strip().replace('_', '').isidentifier():
        return True
    if body.endswith(';') or body.endswith('{') or body.endswith('}'):
        return True
    if body.startswith(('if ', 'for ', 'while ', 'return ', 'var ', 'int ', 'string ', 'await ')):
        return True
    return False


mods = collections.defaultdict(lambda: collections.Counter())
tot = collections.Counter()
for r in rows:
    m = module(r['file'])
    c = mods[m]
    n = r['lines']
    c['span'] += 1
    c['lines'] += n
    tot['span'] += 1
    tot['lines'] += n
    if is_banner(r['text']):
        c['banner_s'] += 1; c['banner_l'] += n; tot['banner_s'] += 1; tot['banner_l'] += n
    if is_doc(r['text']):
        c['doc_s'] += 1; c['doc_l'] += n; tot['doc_s'] += 1; tot['doc_l'] += n
    if is_todo(r['text']):
        c['todo_s'] += 1; c['todo_l'] += n; tot['todo_s'] += 1; tot['todo_l'] += n
    if looks_code(r['text']):
        c['deadcode_s'] += 1; c['deadcode_l'] += n; tot['deadcode_s'] += 1; tot['deadcode_l'] += n

print(f"文件 {len({r['file'] for r in rows})}  span {tot['span']}  注释行 {tot['lines']}\n")
print('| 模块 | span | 行 | 横幅 span/行 | 文档注释 span/行 | TODO span/行 | 疑似死代码 span/行 |')
print('|---|---|---|---|---|---|---|')
for m in sorted(mods, key=lambda k: -mods[k]['lines']):
    c = mods[m]
    print(f"| {m} | {c['span']} | {c['lines']} | {c['banner_s']}/{c['banner_l']} | "
          f"{c['doc_s']}/{c['doc_l']} | {c['todo_s']}/{c['todo_l']} | {c['deadcode_s']}/{c['deadcode_l']} |")
print(f"\n合计 横幅 {tot['banner_l']} 行 / 文档注释 {tot['doc_l']} 行 / TODO {tot['todo_l']} 行 / "
      f"疑似死代码 {tot['deadcode_l']} 行")

kinds = collections.Counter(r.get('kind') for r in rows)
print('\nkind 分布:', dict(kinds))
