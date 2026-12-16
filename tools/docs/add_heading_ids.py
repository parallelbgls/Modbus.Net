#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""给 docs 下所有 heading 补显式 id（{#slug}），让站点锚点与 check_docs 的判定完全一致。

MkDocs 默认 slug 与 GitHub 不同（大小写、中文），靠配置改 slugify 又依赖非安全 YAML tag。
显式 id 消除整类分歧：attr_list 已启用，`## Device {#device}` 的锚点就是 #device。
"""
import os, re

W = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(W, '..', '..'))
DOCS = os.path.join(ROOT, 'docs')

HEADING = re.compile(r'^(#{1,6})\s+(.*?)\s*$')
HAS_ID = re.compile(r'\{#[-a-zA-Z0-9_\u4e00-\u9fff]+\}\s*$')


def slug(text):
    s = re.sub(r'`([^`]*)`', r'\1', text)
    s = re.sub(r'\[([^\]]*)\]\([^)]*\)', r'\1', s)
    s = s.lower()
    s = re.sub(r'[^\w\u4e00-\u9fff\- ]', '', s)
    s = re.sub(r'\s+', '-', s)
    return s.strip('-')


def main():
    changed = 0
    for dp, dn, fn in os.walk(DOCS):
        for f in sorted(fn):
            if not f.endswith('.md'):
                continue
            path = os.path.join(dp, f)
            out, dirty = [], False
            for line in open(path, encoding='utf-8').read().splitlines():
                m = HEADING.match(line)
                if m and not HAS_ID.search(m.group(2)):
                    sid = slug(m.group(2))
                    if sid:
                        line = f'{line} {{#{sid}}}'
                        dirty = True
                out.append(line)
            if dirty:
                open(path, 'w', encoding='utf-8', newline='\n').write('\n'.join(out) + '\n')
                changed += 1
    print(f'heading ids: {changed} 个文件已补')


if __name__ == '__main__':
    main()
