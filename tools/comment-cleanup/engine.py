#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""注释清理引擎：抽取(extract) / 应用(apply) / 复核(verify)。

设计要点（为什么不是"让模型直接改文件"）：
- 抽取阶段用语言级扫描器产出**稳定的 span id**，模型只对 span 分类，不碰行号 → 不会漂移。
- 应用阶段只按 span 删除，且删除前后做「代码字符流等价」自校验 → 不可能误删代码。
- 扫描器一律**保守**：拿不准就不当注释（宁可不删，不可删错）。

子命令：
  extract  <root> <outfile.jsonl>          扫描全仓，输出 span 记录
  apply    <spanfile.jsonl> <ledger.jsonl> [-n]   按分类账删除（-n 干跑）
  verify   <spanfile.jsonl> <ledger.jsonl> 复核：重扫 + 代码流比对
"""
import json, os, sys, re, hashlib

# ---------------------------------------------------------------- 语言定义

LANG_BY_EXT = {
    '.lua': 'lua',
    '.java': 'c', '.go': 'c', '.ts': 'c', '.js': 'c', '.mjs': 'c', '.cjs': 'c',
    '.c': 'c', '.h': 'c', '.css': 'c', '.scss': 'c', '.cs': 'cs',
    '.py': 'py', '.sh': 'sh', '.ps1': 'sh', '.yml': 'yaml', '.yaml': 'yaml',
    '.toml': 'hash', '.conf': 'hash', '.properties': 'hash', '.cfg': 'hash', '.ini': 'hash',
    '.sql': 'sql', '.xml': 'xml', '.html': 'xml', '.mspec': 'mspec',
}

# 功能型注释：机器判定，永不由模型裁决
PRAGMA_PATTERNS = [
    (r'^//go:build\b', 'go 构建约束'),
    (r'^//\s*\+build\b', 'go 旧式构建约束'),
    (r'^//go:embed\b', 'go 嵌入指令'),
    (r'^//go:generate\b', 'go 代码生成指令'),
    (r'^//go:noinline\b|^//go:nosplit\b', 'go 编译器指令'),
    (r'^//export\b', 'cgo 导出'),
    (r'^//line\b', '编译器行号指令'),
    (r'^//\s*(nolint|NOSONAR)', '静态检查抑制'),
    (r'^//\s*eslint[- ]', 'eslint 指令'),
    (r'^///\s*<reference\b', 'TS 三斜线引用'),
    (r'^//\s*@ts-(ignore|nocheck|expect-error|check)', 'TS 检查指令'),
    (r'^//\s*prettier-', 'prettier 指令'),
    (r'^//\s*#region|^//\s*#endregion', 'IDE 折叠'),
    (r'^#!', 'shebang'),
    (r'^#\s*-\*-.*-\*-', '编码声明'),
    (r'^#\s*pragma:\s*no\s*cover', '覆盖率 pragma'),
    (r'^#\s*(noqa|type:\s*ignore|pylint:|flake8:|mypy:|isort:)', 'python 工具指令'),
    (r'^#\s*shellcheck\b', 'shellcheck 指令'),
    (r'^--\[(=*)\[', 'lua 长注释开括号（需独立判定）'),
    (r'^---@', 'EmmyLua 类型标注'),
    (r'^---#', 'EmmyLua 标注'),
    (r'^--#', 'EmmyLua 标注'),
    (r'^--\[\[@', 'EmmyLua 块标注'),
    (r'^<!--\s*prettier', 'prettier 指令'),
    (r'^<!--\s*(markdownlint|htmlhint)', '静态检查抑制'),
    (r'^/\*\s*eslint-|^/\*\s*global\s', 'eslint 指令'),
    (r'^/\*\s*@ts-', 'TS 检查指令'),
    (r'^/\*\s*istanbul\s+ignore', '覆盖率抑制'),
    (r'^/\*\s*#__PURE__\s*\*/', '打包器注解'),
    (r'^--\s*@', 'lua 注解'),
    (r'^-{3,}\s*$', '分隔线（非注释语义，可删）'),
]
PRAGMA_RE = [(re.compile(p), why) for p, why in PRAGMA_PATTERNS]
# 上面几条是"保护"，分隔线那条是"可删"，单独处理
KEEP_ALWAYS = re.compile(r'^(--\[(=*)\[|/\*!|<!--\s*!|<!\s*DOCTYPE)', re.I)


def lang_of(path):
    return LANG_BY_EXT.get(os.path.splitext(path)[1].lower())


# ---------------------------------------------------------------- 扫描器
# 统一输出：comments = [(start_line, start_col, end_line, end_col)] 0-based 行列
# 另有 opaque_lines = 集合，表示该行不参与注释判定（heredoc / yaml 块标量 / python 三引号）

def scan_c(text, line_tok='//', block=('/*', '*/'), strings=('"', "'", '`')):
    """C 系：Java/Go/TS/JS/CSS。strings 含反引号时按模板字符串处理（不处理 ${} 嵌套，保守）。"""
    cmts, opaque = [], set()
    i, n = 0, len(text)
    line = 0
    ls = [0]  # 行首偏移
    for idx, ch in enumerate(text):
        if ch == '\n':
            ls.append(idx + 1)

    def loc(p):
        # 二分找行
        lo, hi = 0, len(ls) - 1
        while lo < hi:
            mid = (lo + hi + 1) // 2
            if ls[mid] <= p:
                lo = mid
            else:
                hi = mid - 1
        return lo, p - ls[lo]

    while i < n:
        ch = text[i]
        if ch == '\n':
            i += 1
            continue
        if text.startswith(block[0], i):
            e = text.find(block[1], i + len(block[0]))
            e = n if e < 0 else e + len(block[1])
            sl, sc = loc(i); el, ec = loc(e - 1)
            cmts.append((sl, sc, el, ec + 1))
            i = e
            continue
        if text.startswith(line_tok, i):
            e = text.find('\n', i)
            e = n if e < 0 else e
            sl, sc = loc(i); el, ec = loc(max(i, e - 1))
            cmts.append((sl, sc, el, ec + 1))
            i = e
            continue
        if ch in strings:
            q = ch
            j = i + 1
            while j < n:
                c = text[j]
                if c == '\\' and q != '`':
                    j += 2
                    continue
                if c == '\\' and q == '`':
                    j += 2
                    continue
                if c == q:
                    j += 1
                    break
                if c == '\n' and q != '`':
                    break
                j += 1
            # 字符串内不判注释：把跨行字符串的行记 opaque（保守）
            sl, _ = loc(i); el, _ = loc(max(i, j - 1))
            if el > sl:
                for k in range(sl + 1, el + 1):
                    opaque.add(k)
            i = j
            continue
        i += 1
    return cmts, opaque


def scan_cs(text):
    """C#：@"..." 原义串、\"\"\" raw string、$" / $@" / @$" 插值、'x' 字符字面量。

    C 系扫描器在 C# 上会**删代码**（`\"\"\"` 的第一个引号立刻闭合），所以单独实现。
    一切分歧向「不删」倒：跨行串整段记 opaque，插值洞 {…} 整段当串内文本。
    """
    cmts, opaque = [], set()
    n = len(text)
    ls = [0]
    for idx, ch in enumerate(text):
        if ch == '\n':
            ls.append(idx + 1)

    def loc(p):
        lo, hi = 0, len(ls) - 1
        while lo < hi:
            mid = (lo + hi + 1) // 2
            if ls[mid] <= p:
                lo = mid
            else:
                hi = mid - 1
        return lo, p - ls[lo]

    def mark_opaque(a, b):
        sl, _ = loc(a); el, _ = loc(max(a, b - 1))
        for k in range(sl, el + 1):
            opaque.add(k)

    def skip_string(start, verbatim, interp):
        j = start + 1
        depth = 0
        while j < n:
            c = text[j]
            if interp and depth == 0:
                if c == '{':
                    if j + 1 < n and text[j + 1] == '{':
                        j += 2; continue
                    depth = 1; j += 1; continue
            elif interp:
                if c == '{':
                    depth += 1; j += 1; continue
                if c == '}':
                    depth -= 1; j += 1; continue
                if c == '"':
                    j = skip_string(j, False, False); continue
                j += 1; continue
            if verbatim:
                if c == '"':
                    if j + 1 < n and text[j + 1] == '"':
                        j += 2; continue
                    return j + 1
                j += 1; continue
            if c == '\\':
                j += 2; continue
            if c == '"':
                return j + 1
            if c == '\n':
                return j  # 普通串不跨行；语法非法时保守截断
            j += 1
        return n

    def skip_raw(quote_pos, q):
        term = '"' * q
        e = text.find(term, quote_pos + q)
        return n if e < 0 else e + q

    i = 0
    while i < n:
        ch = text[i]
        if ch == '\n':
            i += 1; continue
        if text.startswith('/*', i):
            e = text.find('*/', i + 2)
            e = n if e < 0 else e + 2
            sl, sc = loc(i); el, ec = loc(e - 1)
            cmts.append((sl, sc, el, ec + 1))
            i = e; continue
        if text.startswith('//', i):
            e = text.find('\n', i)
            e = n if e < 0 else e
            sl, sc = loc(i); el, ec = loc(max(i, e - 1))
            cmts.append((sl, sc, el, ec + 1))
            i = e; continue
        if ch == '"':
            q = 1
            while i + q < n and text[i + q] == '"':
                q += 1
            if q >= 3:
                e = skip_raw(i, q)
                mark_opaque(i, e); i = e; continue
            j = skip_string(i, False, False)
            mark_opaque(i, j); i = j; continue
        if ch in '@$':
            j = i; prefix = ''
            while j < n and text[j] in '@$' and len(prefix) < 2:
                prefix += text[j]; j += 1
            if j < n and text[j] == '"':
                q = 1
                while j + q < n and text[j + q] == '"':
                    q += 1
                if q >= 3:
                    e = skip_raw(j, q)
                else:
                    e = skip_string(j, '@' in prefix, '$' in prefix)
                mark_opaque(i, e); i = e; continue
            i += 1; continue
        if ch == "'":
            j = i + 1
            while j < n:
                c = text[j]
                if c == '\\':
                    j += 2; continue
                if c == "'":
                    j += 1; break
                if c == '\n':
                    break
                j += 1
            mark_opaque(i, j); i = j; continue
        i += 1
    return cmts, opaque


def scan_lua(text):
    cmts, opaque = [], set()
    n = len(text)
    ls = [0]
    for idx, ch in enumerate(text):
        if ch == '\n':
            ls.append(idx + 1)

    def loc(p):
        lo, hi = 0, len(ls) - 1
        while lo < hi:
            mid = (lo + hi + 1) // 2
            if ls[mid] <= p:
                lo = mid
            else:
                hi = mid - 1
        return lo, p - ls[lo]

    def long_bracket(p):
        """p 指向 '['，返回 (content_start, close_seq) 或 None"""
        m = re.match(r'\[(=*)\[', text[p:p + 32])
        if not m:
            return None
        eq = m.group(1)
        return p + m.end(), ']' + eq + ']'

    i = 0
    while i < n:
        ch = text[i]
        if ch == '\n':
            i += 1; continue
        if text.startswith('--', i):
            lb = long_bracket(i + 2)
            if lb:
                cs, close = lb
                e = text.find(close, cs)
                e = n if e < 0 else e + len(close)
            else:
                e = text.find('\n', i)
                e = n if e < 0 else e
            sl, sc = loc(i); el, ec = loc(max(i, e - 1))
            cmts.append((sl, sc, el, ec + 1))
            i = e; continue
        if ch == '[':
            lb = long_bracket(i)
            if lb:
                cs, close = lb
                e = text.find(close, cs)
                e = n if e < 0 else e + len(close)
                sl, _ = loc(i); el, _ = loc(max(i, e - 1))
                for k in range(sl + 1, el + 1):
                    opaque.add(k)   # 长字符串内的行不做注释判定
                i = e; continue
        if ch in '"\'':
            q = ch; j = i + 1
            while j < n:
                c = text[j]
                if c == '\\':
                    j += 2; continue
                if c == q:
                    j += 1; break
                if c == '\n':
                    break
                j += 1
            i = j; continue
        i += 1
    return cmts, opaque


def scan_py(text):
    cmts, opaque = [], set()
    n = len(text)
    ls = [0]
    for idx, ch in enumerate(text):
        if ch == '\n':
            ls.append(idx + 1)

    def loc(p):
        lo, hi = 0, len(ls) - 1
        while lo < hi:
            mid = (lo + hi + 1) // 2
            if ls[mid] <= p:
                lo = mid
            else:
                hi = mid - 1
        return lo, p - ls[lo]

    i = 0
    while i < n:
        ch = text[i]
        if ch == '\n':
            i += 1; continue
        if ch == '#':
            e = text.find('\n', i)
            e = n if e < 0 else e
            sl, sc = loc(i); el, ec = loc(max(i, e - 1))
            cmts.append((sl, sc, el, ec + 1))
            i = e; continue
        # 三引号字符串 → 整段 opaque（docstring 不当作注释，避免改 __doc__）
        m = re.match(r'[rRbBuUfF]{0,2}("""|\'\'\')', text[i:i + 8])
        if m:
            q = m.group(1)
            cs = i + m.end()
            e = text.find(q, cs)
            e = n if e < 0 else e + len(q)
            sl, _ = loc(i); el, _ = loc(max(i, e - 1))
            for k in range(sl, el + 1):
                opaque.add(k)
            i = e; continue
        if ch in '"\'':
            q = ch; j = i + 1
            while j < n:
                c = text[j]
                if c == '\\':
                    j += 2; continue
                if c == q:
                    j += 1; break
                if c == '\n':
                    break
                j += 1
            i = j; continue
        i += 1
    return cmts, opaque


def scan_hash(text, shebang=False):
    """# 行注释家族：sh/yml/toml/conf/properties。保守：
    - '#' 仅在行首或前有空白时才可能是注释
    - 引号内不判
    - sh 处理 heredoc <<EOF ... EOF（体内不判）
    - yaml 处理块标量 | > （后续缩进行不判）
    """
    cmts, opaque = [], set()
    lines = text.split('\n')
    heredoc_end = None
    block_scalar_indent = None
    for ln, raw in enumerate(lines):
        s = raw.strip()
        if heredoc_end is not None:
            if s == heredoc_end:
                heredoc_end = None
            continue
        if block_scalar_indent is not None:
            if not s:
                continue
            ind = len(raw) - len(raw.lstrip())
            if ind > block_scalar_indent:
                continue
            block_scalar_indent = None
        if not s:
            continue
        # heredoc 起始
        m = re.search(r'<<-?\s*[\'"]?([A-Za-z_][A-Za-z0-9_]*)[\'"]?', s)
        if m and not s.startswith('#'):
            heredoc_end = m.group(1)
        # yaml 块标量
        m2 = re.match(r'^[^#]*:\s*[|>][+-]?\d*\s*(#.*)?$', s)
        if m2:
            block_scalar_indent = len(raw) - len(raw.lstrip())
        # 逐字符找 '#'，跳过引号内容
        i, n = 0, len(raw)
        q = None
        while i < n:
            c = raw[i]
            if q:
                if c == '\\' and q == '"':
                    i += 2; continue
                if c == q:
                    q = None
                i += 1; continue
            if c in '"\'':
                q = c; i += 1; continue
            if c == '#' and (i == 0 or raw[i - 1] in ' \t'):
                cmts.append((ln, i, ln, n))
                break
            i += 1
    return cmts, opaque


def scan_sql(text):
    cmts, opaque = [], set()
    n = len(text)
    ls = [0]
    for idx, ch in enumerate(text):
        if ch == '\n':
            ls.append(idx + 1)

    def loc(p):
        lo, hi = 0, len(ls) - 1
        while lo < hi:
            mid = (lo + hi + 1) // 2
            if ls[mid] <= p:
                lo = mid
            else:
                hi = mid - 1
        return lo, p - ls[lo]

    i = 0
    while i < n:
        if text.startswith('--', i):
            e = text.find('\n', i); e = n if e < 0 else e
            sl, sc = loc(i); el, ec = loc(max(i, e - 1))
            cmts.append((sl, sc, el, ec + 1)); i = e; continue
        if text.startswith('/*', i):
            e = text.find('*/', i + 2); e = n if e < 0 else e + 2
            sl, sc = loc(i); el, ec = loc(max(i, e - 1))
            cmts.append((sl, sc, el, ec + 1)); i = e; continue
        c = text[i]
        if c in '"\'':
            j = i + 1
            while j < n:
                if text[j] == c:
                    if j + 1 < n and text[j + 1] == c:
                        j += 2; continue
                    j += 1; break
                j += 1
            i = j; continue
        i += 1
    return cmts, opaque


def scan_xml(text):
    cmts, opaque = [], set()
    n = len(text); ls = [0]
    for idx, ch in enumerate(text):
        if ch == '\n':
            ls.append(idx + 1)

    def loc(p):
        lo, hi = 0, len(ls) - 1
        while lo < hi:
            mid = (lo + hi + 1) // 2
            if ls[mid] <= p:
                lo = mid
            else:
                hi = mid - 1
        return lo, p - ls[lo]

    i = 0
    while i < n:
        s = text.find('<!--', i)
        if s < 0:
            break
        e = text.find('-->', s + 4); e = n if e < 0 else e + 3
        sl, sc = loc(s); el, ec = loc(max(s, e - 1))
        cmts.append((sl, sc, el, ec + 1))
        i = e
    return cmts, opaque


def scan_mspec(text, path=''):
    """MSpec 语料：`//` 行注释、`/* */` 块注释；`"..."` 双引号串与 `'...'` 单引号值按同行跳过。

    保守取向：任何拿不准的片段一律不当注释（只会少删，不会删错）。
    字符串不跨行（MSpec.g4 的 STRING_CHARACTER 排除 \r\n），未闭合引号只跳到行尾；
    `'...'` 在语法里是 TICK 包围的值/标识符，同行内跳过以免其中的 `//` 被误认成注释。
    """
    cmts, opaque = [], set()
    n = len(text)
    ls = [0]
    for idx, ch in enumerate(text):
        if ch == '\n':
            ls.append(idx + 1)

    def loc(p):
        lo, hi = 0, len(ls) - 1
        while lo < hi:
            mid = (lo + hi + 1) // 2
            if ls[mid] <= p:
                lo = mid
            else:
                hi = mid - 1
        return lo, p - ls[lo]

    i = 0
    while i < n:
        ch = text[i]
        if ch == '/' and i + 1 < n and text[i + 1] == '*':
            e = text.find('*/', i + 2)
            e = n if e < 0 else e + 2
            sl, sc = loc(i); el, ec = loc(max(i, e - 1))
            cmts.append((sl, sc, el, ec + 1))
            i = e
            continue
        if ch == '/' and i + 1 < n and text[i + 1] == '/':
            e = text.find('\n', i)
            e = n if e < 0 else e
            sl, sc = loc(i); el, ec = loc(max(i, e - 1))
            cmts.append((sl, sc, el, ec + 1))
            i = e
            continue
        if ch == '"' or ch == "'":
            q = ch
            j = i + 1
            while j < n:
                c = text[j]
                if q == '"' and c == '\\':
                    j += 2
                    continue
                if c == q:
                    j += 1
                    break
                if c == '\n':
                    break
                j += 1
            i = j
            continue
        i += 1
    return cmts, opaque


SCANNERS = {
    'c': lambda t, p: scan_c(t),
    'cs': lambda t, p: scan_cs(t),
    'lua': lambda t, p: scan_lua(t),
    'py': lambda t, p: scan_py(t),
    'sh': lambda t, p: scan_hash(t, shebang=True),
    'yaml': lambda t, p: scan_hash(t),
    'hash': lambda t, p: scan_hash(t),
    'sql': lambda t, p: scan_sql(t),
    'xml': lambda t, p: scan_xml(t),
    'mspec': lambda t, p: scan_mspec(t),
}

# ---------------------------------------------------------------- span 构建

def build_spans(path, text, lang):
    cmts, opaque = SCANNERS[lang](text, path)
    lines = text.split('\n')
    if not cmts:
        return []
    # 每行 -> [(s,e)] 注释区间
    per = {}
    for (sl, sc, el, ec) in cmts:
        if sl == el:
            per.setdefault(sl, []).append((sc, ec))
        else:
            per.setdefault(sl, []).append((sc, len(lines[sl])))
            for k in range(sl + 1, el):
                per.setdefault(k, []).append((0, len(lines[k])))
            per.setdefault(el, []).append((0, ec))

    def fully_comment(ln):
        if ln in opaque or ln not in per:
            return False
        txt = lines[ln]
        spans = sorted(per[ln])
        pos = 0
        for (a, b) in spans:
            if txt[pos:a].strip():
                return False
            pos = max(pos, b)
        return not txt[pos:].strip()

    # 连续"整行注释"合并成 span，遇空行/代码行断开
    spans = []
    ln = 0
    while ln < len(lines):
        if fully_comment(ln):
            start = ln
            end = ln
            k = ln + 1
            while k < len(lines) and (fully_comment(k) or not lines[k].strip()):
                if not lines[k].strip():
                    # 空行允许出现在块内，但若后面不再有整行注释则截至此处
                    nxt = k
                    while nxt < len(lines) and not lines[nxt].strip():
                        nxt += 1
                    if nxt < len(lines) and fully_comment(nxt):
                        k = nxt
                        continue
                    break
                end = k
                k += 1
            spans.append(make_span(path, lines, 'line', start, end))
            ln = end + 1
            continue
        # 行内尾随注释
        if ln in per and ln not in opaque:
            txt = lines[ln]
            segs = []
            for (a, b) in sorted(per[ln]):
                if txt[:a].strip() and b > a:
                    segs.append((a, b))
            if segs:
                a = segs[0][0]; b = max(x[1] for x in segs)
                spans.append(make_span(path, lines, 'trailing', ln, ln, a, b))
        ln += 1
    return spans


def make_span(path, lines, kind, start, end, col_start=None, col_end=None):
    code_before = ''
    if kind == 'trailing':
        raw = lines[start]
        code_before = raw[:col_start].rstrip()
        text = raw[col_start:col_end].rstrip()
    else:
        raw_block = lines[start:end + 1]
        text = '\n'.join(l.strip() for l in raw_block)
    # 上下文：后面最多 3 行非空非注释代码
    ctx = []
    k = end + 1
    while k < len(lines) and len(ctx) < 3:
        s = lines[k].strip()
        if s and not s.startswith(('#', '--', '//', '/*', '*', '<!--')):
            ctx.append(s[:120])
        k += 1
    return {
        'file': path, 'kind': kind, 'start': start + 1, 'end': end + 1,
        'col_start': col_start, 'col_end': col_end,
        'text': text[:1200], 'code_before': code_before[:160], 'ctx': ctx,
        'lines': end - start + 1,
    }


def pragma_of(span):
    t = span['text'].lstrip()
    first = t.split('\n')[0].strip()
    for rx, why in PRAGMA_RE:
        if rx.search(first):
            if '分隔线' in why:
                return None
            return why
    if KEEP_ALWAYS.match(first):
        return '文件级保留块（许可/doctype）'
    low = first.lower()
    for w in ('copyright', 'license', 'spdx', 'licensed under', '版权', '许可证'):
        if w in low:
            return '许可声明'
    return None


def cmd_extract(root, out):
    rows = []
    skipped = []
    for dp, dns, fns in os.walk(root):
        dns[:] = [d for d in dns if d not in
                  {'.git', 'node_modules', 'dist', 'dist-ng', 'build', 'target', '.idea', 'vendor',
                   'coverage', '.angular', 'bin', 'obj', '__pycache__', '.vs', '.mvn', '.gradle',
                   'out', '.venv', 'venv', 'logs', 'pki', '.next', '.scratch'}]
        for fn in fns:
            fp = os.path.join(dp, fn)
            lang = lang_of(fn)
            if not lang:
                continue
            rel = os.path.relpath(fp, root).replace('\\', '/')
            if any(rel.startswith(p) for p in SKIP_PREFIX):
                continue
            try:
                if os.path.getsize(fp) > 4_000_000:
                    skipped.append(rel); continue
                text = open(fp, encoding='utf-8', errors='replace').read()
            except OSError:
                skipped.append(rel); continue
            for sp in build_spans(rel, text.replace('\r\n', '\n'), lang):
                sp['lang'] = lang
                sp['pragma'] = pragma_of(sp)
                rows.append(sp)
    with open(out, 'w', encoding='utf-8') as f:
        for idx, r in enumerate(rows):
            r['id'] = idx
            f.write(json.dumps(r, ensure_ascii=False) + '\n')
    n_c = sum(r['lines'] for r in rows)
    n_pragma = sum(1 for r in rows if r['pragma'])
    print(f'span={len(rows)}  注释行={n_c}  功能型={n_pragma}  文件={len({r["file"] for r in rows})}')
    if skipped:
        print(f'跳过(体积/读失败) {len(skipped)}: {skipped[:5]}')


SKIP_PREFIX = [
    '.hermes/',
    'artifacts/',
    'site/',                      # MkDocs 构建产物（.gitignore 的 site/；os.walk 不读 gitignore）
    'TestResults/',               # dotnet test --logger trx 产物
    'src/Transport.MSpec/Generated/',
    'samples/Legacy/AnyType/wwwroot/lib/',
    'samples/Legacy/CrossLamp/wwwroot/lib/',
    'samples/Legacy/MachineJob/wwwroot/lib/',
    'samples/Legacy/TripleAdd/wwwroot/lib/',
    'tools/comment-cleanup/probe/',
    'tools/comment-cleanup/backup/',   # 上一轮 apply 的备份（工具自身产物）
    'tools/docs/snippets/',            # docs 门禁编译产物（.gitignore；不入库）
]


# ---------------------------------------------------------------- 应用/复核

def load_jsonl(path):
    rows = []
    with open(path, encoding='utf-8') as f:
        for i, line in enumerate(f):
            line = line.strip()
            if not line:
                continue
            r = json.loads(line)
            r.setdefault('id', i)
            rows.append(r)
    return rows


def comment_mask(text, lang):
    """返回 (fully_comment_lines:set, ranges_by_line:dict)。用于删除前的守门。"""
    cmts, opaque = SCANNERS[lang](text, '')
    lines = text.split('\n')
    per = {}
    for (sl, sc, el, ec) in cmts:
        if sl == el:
            per.setdefault(sl, []).append((sc, ec))
        else:
            per.setdefault(sl, []).append((sc, len(lines[sl])))
            for k in range(sl + 1, el):
                per.setdefault(k, []).append((0, len(lines[k])))
            per.setdefault(el, []).append((0, ec))
    full = set()
    for ln in per:
        if ln in opaque:
            continue
        txt = lines[ln]
        pos = 0
        ok = True
        for (a, b) in sorted(per[ln]):
            if txt[pos:a].strip():
                ok = False
                break
            pos = max(pos, b)
        if ok and not txt[pos:].strip():
            full.add(ln)
    return full, per, opaque


def strip_comments(text, lang):
    """代码字符流：把注释区间替换为空格，按行去尾空白、丢弃空行。"""
    cmts, opaque = SCANNERS[lang](text, '')
    lines = text.split('\n')
    out = []
    # 行 -> 注释列区间
    per = {}
    for (sl, sc, el, ec) in cmts:
        if sl == el:
            per.setdefault(sl, []).append((sc, ec))
        else:
            per.setdefault(sl, []).append((sc, len(lines[sl])))
            for k in range(sl + 1, el):
                per.setdefault(k, []).append((0, len(lines[k])))
            per.setdefault(el, []).append((0, ec))
    for ln, txt in enumerate(lines):
        if ln not in per:
            s = txt.rstrip()
            if s:
                out.append(s)
            continue
        buf = list(txt)
        for (a, b) in per[ln]:
            for k in range(max(0, a), min(b, len(buf))):
                buf[k] = ' '
        s = ''.join(buf).rstrip()
        if s:
            out.append(s)
    return '\n'.join(out)


def normalize(s):
    return re.sub(r'[ \t]+', ' ', s).strip()


def cmd_apply(spanfile, ledger_path, dry=False):
    spans = {r['id']: r for r in load_jsonl(spanfile)}
    ledger = load_jsonl(ledger_path)
    accepted = [r for r in ledger if str(r.get('cls', '')).upper() in ('T', 'S', 'E')]
    by_file = {}
    for r in accepted:
        sp = spans.get(r['id'])
        if sp is None:
            print(f'! ledger 引用了不存在的 span id={r["id"]}'); continue
        by_file.setdefault(sp['file'], []).append(sp)

    root = os.getcwd()
    bakdir = os.path.join(os.path.dirname(os.path.abspath(__file__)), 'backup')
    stats = {'files': 0, 'del_lines': 0, 'del_trailing': 0, 'rejected': 0, 'blank_collapsed': 0}
    rejected = []
    changed = []
    for rel, sps in sorted(by_file.items()):
        fp = os.path.join(root, rel)
        if not os.path.isfile(fp):
            print(f'! 缺失 {rel}'); continue
        orig = open(fp, encoding='utf-8', errors='surrogateescape', newline='').read()
        text = orig
        lang = spans[sps[0]['id']]['lang']
        full, per, opaque = comment_mask(text, lang)
        lines = text.split('\n')
        # 🔴 行尾按字节保留：按行切分且**每个行尾跟它自己那一行走**。
        # 旧实现用 (''.join + 全局 CRLF 归一) 会把「混合行尾文件」（如 air8000 的
        # tests/*.lua、CloudFiles/deploy/*.sh：整体 LF 里夹少量 CRLF）整文件改成 CRLF，
        # git 因 autocrlf 看不出，但盘上字节全变了（实测一轮波及 40 个文件）。
        raw = re.findall(r'[^\n]*(?:\n|$)', text)
        if raw and raw[-1] == '':
            raw.pop()
        keep = []
        for sp in sps:
            s, e = sp['start'] - 1, sp['end'] - 1
            if sp['kind'] == 'trailing':
                ln = s
                if ln in opaque or ln not in per:
                    rejected.append((rel, sp['start'], '守门：行内注释定位失败')); continue
                cs, ce = sp['col_start'], sp['col_end']
                if not any(a <= cs < b for (a, b) in per[ln]):
                    rejected.append((rel, sp['start'], '守门：列区间不在注释内')); continue
                keep.append(sp); continue
            ok = True
            for k in range(s, e + 1):
                if k >= len(lines):
                    ok = False; break
                if lines[k].strip() and k not in full:
                    ok = False; break
            if ok:
                keep.append(sp)
            else:
                rejected.append((rel, sp['start'], '守门：整行注释区间内混有代码'))

        if not keep:
            continue
        drop = set()
        trail = {}
        for sp in keep:
            if sp['kind'] == 'trailing':
                trail.setdefault(sp['start'] - 1, []).append((sp['col_start'], sp['col_end']))
            else:
                for k in range(sp['start'] - 1, sp['end']):
                    drop.add(k)
        newlines = []
        blank = 0
        for i, ln in enumerate(raw):
            if i in drop:
                stats['del_lines'] += 1
                continue
            if i in trail:
                body, eol = ln, ''
                if ln.endswith('\r\n'):
                    body, eol = ln[:-2], '\r\n'
                elif ln.endswith('\n'):
                    body, eol = ln[:-1], '\n'
                buf = list(body)
                for (a, b) in trail[i]:
                    for k in range(max(0, a), min(b, len(buf))):
                        buf[k] = ''
                s = ''.join(buf).rstrip()
                stats['del_trailing'] += 1
                if not s.strip():
                    stats['del_lines'] += 1
                    continue
                ln = s + eol
            # 折叠 3+ 连续空行（只数「删除后」剩下的空行，行尾随行保留）
            if ln.strip('\r\n \t') == '':
                blank += 1
                if blank >= 3:
                    stats['blank_collapsed'] += 1
                    continue
            else:
                blank = 0
            newlines.append(ln)
        new = ''.join(newlines)
        if new.endswith('\r') and not new.endswith('\r\n'):
            rejected.append((rel, 0, '文件末尾出现孤立 \\r，整文件回滚')); continue
        if normalize(strip_comments(text, lang)) != normalize(strip_comments(new, lang)):
            rejected.append((rel, 0, '代码流不等价，整文件回滚')); continue
        changed.append(rel)
        stats['files'] += 1
        if dry:
            continue
        os.makedirs(os.path.dirname(os.path.join(bakdir, rel)) or '.', exist_ok=True)
        open(os.path.join(bakdir, rel), 'w', encoding='utf-8', errors='surrogateescape',
             newline='').write(orig)
        open(fp, 'w', encoding='utf-8', errors='surrogateescape', newline='').write(new)

    stats['rejected'] = len(rejected)
    print(('干跑' if dry else '已写入') + f"：文件 {stats['files']}，删整行 {stats['del_lines']}，"
          f"删尾注释 {stats['del_trailing']}，折叠空行 {stats['blank_collapsed']}，拒绝 {stats['rejected']}")
    for r in rejected[:40]:
        print(f'  reject {r[0]}:{r[1]} {r[2]}')
    with open(os.path.join(os.path.dirname(os.path.abspath(__file__)), f'applied-{"dry" if dry else "real"}.txt'),
              'w', encoding='utf-8') as f:
        f.write('\n'.join(changed))


if __name__ == '__main__':
    cmd = sys.argv[1]
    if cmd == 'extract':
        cmd_extract(sys.argv[2], sys.argv[3])
    elif cmd == 'apply':
        cmd_apply(sys.argv[2], sys.argv[3], '-n' in sys.argv)

