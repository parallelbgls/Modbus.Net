#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""清理「内容与 HEAD 完全一致、只是 stat 缓存失效」的假修改。

只对 blob 与 HEAD 逐字节相等（经 git 过滤器后）的文件执行 `git add`——此时 add 是**空操作**，
仅刷新 stat 缓存；内容有任何差异的文件一律不动（可能是用户既有未提交改动，不得入索引）。
"""
import os, subprocess, collections

ROOT = os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', '..'))
BAK = os.path.join(os.path.dirname(os.path.abspath(__file__)), 'backup')


def find_repo(d):
    while True:
        if os.path.isdir(os.path.join(d, '.git')):
            return d
        p = os.path.dirname(d)
        if p == d:
            return None
        d = p


def run(repo, *args, **kw):
    return subprocess.run(['git', '-C', repo] + list(args), capture_output=True, text=True, **kw)


def main():
    by_repo = collections.defaultdict(list)
    for dp, dns, fns in os.walk(BAK):
        for fn in fns:
            src = os.path.join(dp, fn)
            dst = os.path.join(ROOT, os.path.relpath(src, BAK))
            repo = find_repo(os.path.dirname(dst))
            if repo:
                by_repo[repo].append(dst)
    total = 0
    for repo, files in by_repo.items():
        refresh = []
        for dst in files:
            sub = os.path.relpath(dst, repo).replace(os.sep, '/')
            head = run(repo, 'rev-parse', 'HEAD:' + sub).stdout.strip()
            wt = run(repo, 'hash-object', '--path=' + sub, '--', dst).stdout.strip()
            if head and head == wt and head != '0' * 40:
                refresh.append(sub)
        if refresh:
            r = run(repo, 'add', '--', *refresh)
            total += len(refresh)
            print(f'{os.path.relpath(repo, ROOT)}: 刷新 stat {len(refresh)} 个（rc={r.returncode}）')
    print('合计', total)


if __name__ == '__main__':
    main()
