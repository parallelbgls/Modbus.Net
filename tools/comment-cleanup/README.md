# comment-cleanup — Matt Pocock 四分类注释清理工具（Transport 仓）

> 方法论见技能 `delete-comment`。本目录是**仓本地**落点：引擎随仓提交，扫描器改动必须重跑自测。

## 目录

| 文件 | 作用 |
|---|---|
| `engine.py` | `extract`（扫全仓产出 span）/ `apply`（按 ledger 删除，带代码流等价守门）/ `verify` |
| `make_slices.py` | 把 spans 切成分类任务片 |
| `verify_all.py` | 逐文件比对「HEAD vs 工作区」的去注释代码流（终局不变量） |
| `fix_stat.py` / `diag_eol.py` | 行尾/stat 修复与诊断 |
| `probe/probe.cs` | **C# 扫描器自测探针**（覆盖 `@""`、`$@"`、`@$"`、`"""` raw、`'x'`、字符串内 `//`） |
| `probe/Sample.mspec` | **MSpec 扫描器自测探针**（`//`、`/* */`、双引号/单引号值内的伪注释、`//` 尾注释） |
| `spans.jsonl` / `slices/` / `ledger/` | 中间产物，**不入库**（extract 秒级重生） |

## 🔴 改扫描器后必须重跑自测

```bash
cd tools/comment-cleanup
python engine.py extract probe probe-spans.jsonl
python -c "import json;[print(json.loads(l)['id'], repr(json.loads(l)['text'])[:120]) for l in open('probe-spans.jsonl',encoding='utf-8')]"
```

判定标准：抽出的每一条都必须以 `//`、`///` 或 `/*` 开头且**不含字符串内容**；
`probe.cs` 里 7 个 `MARK-n` 全在、`not a comment` 一次都不出现。只比条数不够 —— 误抽常常正好凑齐条数。

## 扫描面（仓本地适配）

- `.cs` 走专用 `scan_cs()`（C 系扫描器在 C# 上会删代码：`"""` 的第一引号立刻闭合）。
  覆盖：`@"..."`（`""` 转义）、`$"` / `$@"` / `@$"`（插值洞 `{…}` 整段当串内文本）、
  `"""..."""`（3+ 引号 raw，可跨行）、`'x'` 字符字面量。一切分歧向「不删」倒。
- 排除面（`engine.SKIP_PREFIX` + 目录名排除）：`.hermes/`、`artifacts/`、`site/`（MkDocs 产物）、
  `TestResults/`、`src/Transport.MSpec/Generated/`（ANTLR 生成物）、`samples/Legacy/*/wwwroot/lib/`（前端库）、
  `tools/comment-cleanup/probe/`、`tools/comment-cleanup/backup/`、`tools/docs/snippets/`（docs 门禁编译产物）；
  目录名级另有 `.git/bin/obj/.vs/node_modules/...`。
- 🔴 `.gitignore` 不被 `os.walk` 读取，新增生成物目录时要**手动加进 SKIP_PREFIX**。
- `.mspec` 走 `scan_mspec()`：只认 `//` 行注释与 `/* */` 块注释；`"..."`（含 `\"` 转义）与
  `'...'` 单引号值按同行跳过（未闭合只跳到行尾）。字符串不跨行（MSpec.g4 排除 `\r\n`），
  一切拿不准向「不删」倒。自测：`extract probe` 共 12 条（probe.cs 6 + Sample.mspec 6），
  `MARK-` 标记全在、`not a comment` 一次都不出现。
- 分类前置：`preclassify.py`（默认 D，只强信号降 T/S/E）与 `analyze.py`（模块占比表）。
  `preclassify.py` 的「下一行」判据以 `span['start']` 为 **1-based** 行号 ⇒ 下一行是 `lines[start]`（不是 `lines[start+1]`）。

## 流程

```bash
python engine.py extract . spans.jsonl          # 全仓扫（排除面已在 SKIP_PREFIX）
python make_slices.py                            # 切任务片
python engine.py apply spans.jsonl ledger.jsonl -n   # 干跑，拒绝数必须为 0
python engine.py apply spans.jsonl ledger.jsonl      # 写入
python verify_all.py <改动清单>                  # 代码流逐字符等价
```

分类判据（T/S/E/D）与「宁可判 D」的规则见技能 `delete-comment` 的 SKILL.md。
