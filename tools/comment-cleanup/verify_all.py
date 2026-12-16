#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""全局复核：对每个改动文件，比对 HEAD 版本与工作区的「去注释代码流」，必须逐字符相同。

这是删注释这一动作的终局不变量：代码流不变 ⇒ 行为不可能变。
用法：python verify_all.py <changed-list.txt>
"""
import os, subprocess, sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from engine import lang_of, strip_comments, normalize  # noqa: E402

ROOT = os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', '..'))


def find_repo(d):
    while True:
        if os.path.isdir(os.path.join(d, '.git')):
            return d
        p = os.path.dirname(d)
        if p == d:
            return None
        d = p


def head_text(repo, rel):
    r = subprocess.run(['git', '-C', repo, 'show', 'HEAD:' + rel], capture_output=True)
    if r.returncode != 0:
        return None
    return r.stdout.decode('utf-8', 'surrogateescape')


def main(listfile):
    files = [l.strip() for l in open(listfile, encoding='utf-8').read().splitlines() if l.strip()]
    bad, skipped, ok = [], [], 0
    for f in files:
        lang = lang_of(f)
        if not lang:
            skipped.append((f, '非代码文件'))
            continue
        dst = os.path.join(ROOT, f)
        repo = find_repo(os.path.dirname(dst))
        if not repo:
            skipped.append((f, '无 git 仓'))
            continue
        rel = os.path.relpath(dst, repo).replace(os.sep, '/')
        old = head_text(repo, rel)
        new = open(dst, encoding='utf-8', errors='surrogateescape', newline='').read()
        if old is None:
            skipped.append((f, 'HEAD 无此文件'))
            continue
        a = normalize(strip_comments(old, lang))
        b = normalize(strip_comments(new, lang))
        if a == b:
            ok += 1
        else:
            # 定位首个差异行
            la, lb = a.split('\n'), b.split('\n')
            first = next((i for i, (x, y) in enumerate(zip(la, lb)) if x != y), min(len(la), len(lb)))
            bad.append((f, len(la), len(lb),
                        (la[first] if first < len(la) else '<eof>'),
                        (lb[first] if first < len(lb) else '<eof>')))
    print(f'代码流等价：{ok} 个文件通过，{len(bad)} 个不一致，{len(skipped)} 个跳过')
    for f, n_a, n_b, x, y in bad:
        print(f'  ✗ {f}\n    HEAD 行{n_a}: {x[:110]}\n    工作区行{n_b}: {y[:110]}')
    for f, why in skipped:
        print(f'  - 跳过 {f}（{why}）')
    return 1 if bad else 0


if __name__ == '__main__':
    sys.exit(main(sys.argv[1]))
