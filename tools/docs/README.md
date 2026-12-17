# tools/docs — 文档门禁与生成器

站点本身在 `docs/`，配置在仓根 `mkdocs.yml`。本目录只放**检查**与**生成**工具。

## 六个检查（CI `docs` job 跑 `all`）

| 子命令 | 保证什么 | 失败后果 |
|---|---|---|
| `examples` | 每个 ` ```csharp ` 块被 `dotnet build` 检查（同页累积成一个编译单元；`csharp standalone` 单独成单元） | 源码改名而文档未跟上 ⇒ CI 红 |
| `signatures` | 每个 ` ```csharp signature ` 块的每一行都是 `src/**/*.cs` 里的真实声明行 | 签名块与源码漂移 ⇒ CI 红 |
| `coverage` | Reference 条目 ↔ public 导出双向一致（导出清单由 `extract_exports.py` 现跑生成） | 漏条目 / 陈旧条目 ⇒ CI 红 |
| `crosslinks` | Learn/Guides/Quick start 里每个 public 导出的内联代码提及都链到它的 entry；每条 entry 链到至少一个 Learn heading | 导出提及没链 ⇒ CI 红 |
| `links` | 每个内部链接的文件与锚点都解析成功 | 死链 ⇒ CI 红 |
| `urls` | `docs/urls.txt`（全部页面 + 锚点）与当前文档一致 | 改名未补 redirect ⇒ CI 红 |

```bash
python tools/docs/check_docs.py all          # 六项全跑
python tools/docs/check_docs.py crosslinks   # 单项
python tools/docs/check_docs.py links        # 单项
python tools/docs/check_docs.py urls --write # 首次生成 / 确认无历史 URL 后更新
```

## 生成器

| 脚本 | 作用 |
|---|---|
| `extract_exports.py` | 从 4 个包源码提取 public 类型 → `reference-manifest.json`（coverage 的输入，**不入库**） |
| `gen_reference.py` | 按清单生成 `docs/reference/*.md` 骨架（签名 + 一句职责 + Learn 链接） |
| `add_heading_ids.py` | 给所有 heading 补显式 `{#slug}`，让站点锚点与本仓库判定完全一致 |

⚠️ `gen_reference.py` 会**覆盖** `docs/reference/*.md`。加深某条 entry 的正文后不要重跑它，
或在重跑前把人工段落搬进模板。本仓 231 条 entry 已按手写语义深化；重跑生成器会把正文覆盖回骨架，勿直接运行。

## 已知边界

- 站点锚点靠**显式 `{#id}`**（`attr_list`），不靠 MkDocs 的 slugify —— 后者的 YAML 配置依赖非安全
  tag，不同版本行为不一。`mkdocs.yml` 里 `validation.links.anchors: ignore` 是因为 MkDocs 的锚点
  校验不认识 attr_list 显式 id（会误报）；锚点真实性由 `check_docs.py links` 负责。
- `csharp` 块**同页累积**编译：分步示例共用前一步的变量。某页若要放互不依赖的完整程序，
  标 ` ```csharp standalone `。
- `signatures` 只做「行级包含」判定：签名块里的一行必须是源码某一行的原文（去空白后）。
  这能抓住改名/改参数，抓不住「注释性签名」（不会有人把注释写进签名块）。
- `crosslinks` 只看反引号包住的**单个标识符**（`` `Name` ``），并逐行要求该行有指向
  `reference/*.md#name` 的链接；`Type.Member` 写法与 ``` 代码块内的提及不参与判定。
- 多词代码围栏 info string（`csharp signature` / `csharp standalone`）是给门禁用标记，pymdownx.highlight
  不认，直接在 mkdocs 渲染会整段失效；`mkdocs.yml` 的 `hooks` 挂 `tools/docs/mkdocs_hook.py`，只在渲染期
  把这类围栏归一化成 `csharp`（源文件与门禁不变）。
