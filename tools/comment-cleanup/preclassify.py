#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""预分类器：默认 D，只有强信号才降到 T/S/E（技能要求：D 占绝大多数时不要派人通读）。

输出 candidates.jsonl（仅 T/S/E 候选）供逐条复核；全量基线仍以 spans.jsonl 为准。
"""
import json, os, re, sys

W = os.path.dirname(os.path.abspath(__file__))
SPANS = os.path.join(W, 'spans.jsonl')
OUT = os.path.join(W, 'candidates.jsonl')
ROOT = os.path.abspath(os.path.join(W, '..', '..'))

DOC_RE = re.compile(r'^\s*(///|/\*\*)')
E_RE = re.compile(r'\b(TODO|FIXME|HACK|XXX|TEMP|临时|先这样|以后再|待补|待优化)\b', re.I)
DIRECT_RE = re.compile(
    r'^\s*//\s*(设置|获取|返回|创建|初始化|构造|调用|判断|检查|读取|写入|发送|接收|启动|停止|'
    r'打开|关闭|清空|重置|记录|打印|保存|加载|注册|构建|生成|解析|编码|解码|添加|移除|删除|'
    r'更新|计算|转换|验证|等待|取消|释放|分配|复制|移动|排序|过滤|构建|执行|处理|遍历|查找|'
    r'Set |Get |Return |Create |Init |Call |Check |Read |Write |Send |Receive |Start |Stop |'
    r'Open |Close |Clear |Reset |Log |Save |Load |Register |Build |Parse |Encode |Decode |'
    r'Add |Remove |Delete |Update |Compute |Convert |Validate |Wait |Cancel |Dispose|'
    r'Apply |Run |Execute |Process |Loop |Find )\S*')


def load_lines(path):
    try:
        with open(path, encoding='utf-8', errors='replace', newline='') as f:
            return f.read().split('\n')
    except OSError:
        return []


def looks_code(text):
    body = '\n'.join(l.lstrip('/ *#').strip() for l in text.split('\n')).strip()
    if not body or body.endswith(('.', '。', '：', ':')):
        return False
    if '=' in body and body.split('=')[0].strip().replace('_', '').isidentifier():
        return True
    if body.endswith(';') or body.endswith('{') or body.endswith('}'):
        return True
    return body.startswith(('if ', 'for ', 'while ', 'return ', 'var ', 'int ', 'string ',
                            'await ', 'using ', 'public ', 'private ', 'internal '))


rows = [json.loads(l) for l in open(SPANS, encoding='utf-8') if l.strip()]
cache = {}
cands = []
stats = {'D': 0, 'T': 0, 'S': 0, 'E': 0}

for r in rows:
    if r.get('pragma'):
        stats['D'] += 1
        continue
    text = r['text']
    first = text.strip().split('\n')[0]
    if DOC_RE.match(text):
        stats['D'] += 1
        continue
    if E_RE.search(first):
        cls, why = 'E', '自认临时/TODO/FIXME'
    elif looks_code(text):
        cls, why = 'S', '注释掉的代码'
    elif r['lines'] == 1 and DIRECT_RE.match(first):
        fp = os.path.join(ROOT, r['file'])
        if fp not in cache:
            cache[fp] = load_lines(fp)
        lines = cache[fp]
        # span['start'] 是 1-based 行号：0-based 索引 = start-1 是注释行本身，下一行是 lines[start]。
        nxt = lines[r['start']].strip() if r['start'] < len(lines) else ''
        if nxt and not nxt.startswith(('//', '/*', '///', '*', '}')):
            cls, why = 'T', '单行直译（下一行非注释代码）'
        else:
            cls, why = 'D', '下一行非代码/块尾，保留'
    else:
        cls, why = 'D', '散文/块注释/技术约束（默认保留）'

    stats[cls] += 1
    if cls != 'D':
        cands.append({'id': r['id'], 'file': r['file'], 'start': r['start'],
                      'end': r['end'], 'cls': cls, 'why': why, 'text': text})

with open(OUT, 'w', encoding='utf-8') as f:
    for c in cands:
        f.write(json.dumps(c, ensure_ascii=False) + '\n')

print(f'span {len(rows)}  D={stats["D"]} T={stats["T"]} S={stats["S"]} E={stats["E"]}')
print(f'候选 {len(cands)} -> {OUT}')
for cls in 'TSE':
    n = sum(1 for c in cands if c['cls'] == cls)
    print(f'  {cls}: {n}')
