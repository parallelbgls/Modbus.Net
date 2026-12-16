#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""把 spans 切成「模型分类任务片」，并机器预判两类：
   - 功能型 pragma  → K（永不删）
   - 分隔横幅 banner → T（可删，单独台账，便于整体否决）
其余 prose 交给模型按四分类裁决。
"""
import json, os, re, sys, collections

W = os.path.dirname(os.path.abspath(__file__))
SPANS = os.path.join(W, 'spans.jsonl')
OUT = os.path.join(W, 'slices')
DECO = set('-=─—_*#/·.•~+┄┅┈┉')
CJK = re.compile(r'[\u4e00-\u9fa5]')


def strip_marker(s):
    s = s.strip()
    for p in ('#!/', '//', '--', '#', '/*', '*/', '<!--', '-->', '*'):
        if s.startswith(p):
            s = s[len(p):]
    return s.strip()


def is_banner(text):
    lines = [l for l in text.split('\n') if l.strip()]
    if not lines:
        return False
    deco_heavy = 0
    for l in lines:
        body = strip_marker(l)
        if not body:
            deco_heavy += 1
            continue
        deco = sum(1 for c in body if c in DECO)
        if deco >= 4:
            deco_heavy += 1
    return deco_heavy >= 1 and len(lines) <= 4


def main():
    rows = [json.loads(l) for l in open(SPANS, encoding='utf-8')]
    rows = [r for r in rows if not r['file'].startswith('.scratch-archive/')]
    det = []
    todo = []
    for r in rows:
        if r['pragma']:
            det.append({'id': r['id'], 'cls': 'K', 'why': r['pragma']})
        elif is_banner(r['text']):
            det.append({'id': r['id'], 'cls': 'T', 'why': '分隔横幅：结构由代码本身可见'})
        else:
            todo.append(r)
    os.makedirs(OUT, exist_ok=True)
    with open(os.path.join(W, 'ledger.det.jsonl'), 'w', encoding='utf-8') as f:
        for r in det:
            f.write(json.dumps(r, ensure_ascii=False) + '\n')

    # 切片：按目录聚合，<=550 spans 且 <=2600 注释行
    def key(p):
        parts = p.split('/')
        return '/'.join(parts[:3])

    groups = collections.defaultdict(list)
    for r in todo:
        groups[key(r['file'])].append(r)

    index = []
    n = 0
    for g, rs in sorted(groups.items()):
        cur, cur_lines = [], 0
        for r in sorted(rs, key=lambda x: (x['file'], x['start'])):
            if cur and (len(cur) >= 800 or cur_lines + r['lines'] > 4200):
                n += 1
                index.append(write_slice(n, g, cur))
                cur, cur_lines = [], 0
            cur.append(r); cur_lines += r['lines']
        if cur:
            n += 1
            index.append(write_slice(n, g, cur))
    print(f'pre-K {sum(1 for r in det if r["cls"]=="K")}  pre-T(banner) {sum(1 for r in det if r["cls"]=="T")}')
    print(f'待模型分类 spans {len(todo)} / 注释行 {sum(r["lines"] for r in todo)}  切片 {len(index)}')
    with open(os.path.join(W, 'slices.json'), 'w', encoding='utf-8') as f:
        json.dump(index, f, ensure_ascii=False, indent=1)
    print('\n| 片 | 模块 | spans | 注释行 |')
    print('|---|---|---|---|')
    for it in index:
        print(f"| {it['slice']} | {it['module']} | {it['spans']} | {it['lines']} |")


def write_slice(n, module, rs):
    path = os.path.join(OUT, f'slice-{n:03d}.jsonl')
    with open(path, 'w', encoding='utf-8') as f:
        for r in rs:
            rec = {
                'id': r['id'], 'file': r['file'], 'lang': r['lang'], 'kind': r['kind'],
                'start': r['start'], 'end': r['end'], 'lines': r['lines'], 'text': r['text'][:600],
            }
            if r['code_before']:
                rec['code_before'] = r['code_before']
            if r['ctx']:
                rec['ctx'] = r['ctx'][:2]
            f.write(json.dumps(rec, ensure_ascii=False) + '\n')
    return {'slice': n, 'module': module, 'file': path, 'spans': len(rs),
            'lines': sum(r['lines'] for r in rs)}


if __name__ == '__main__':
    main()
