# 测试与门禁 {#testing}

读完能做到：跑本仓的文档门禁与全量测试，并判断一次失败是回归还是 flake。

## 文档门禁 {#文档门禁}

站点在 `docs/`，配置在仓根 `mkdocs.yml`，检查工具在 `tools/docs/`。六项检查：

```bash
# 首次准备（本机 Python 无 pip 时用 uv） {#首次准备本机-python-无-pip-时用-uv}
uv venv .venv-docs --python 3.12
uv pip install --python .venv-docs/Scripts/python.exe mkdocs mkdocs-material pymdown-extensions

# 六项全跑 {#五项全跑}
.venv-docs/Scripts/python.exe tools/docs/check_docs.py all

# 单项 {#单项}
.venv-docs/Scripts/python.exe tools/docs/check_docs.py links
```

| 子命令 | 保证什么 |
|---|---|
| `examples` | 每个 ` ```csharp ` 块被 `dotnet build` 检查（同页累积成一个编译单元） |
| `signatures` | 每个 ` ```csharp signature ` 块的每一行都是 `src/**/*.cs` 里的真实声明行 |
| `coverage` | Reference 条目 ↔ public 导出双向一致 |
| `crosslinks` | Learn/Guides/Quick start 里的导出提及都链到 entry，每条 entry 链到 Learn |
| `links` | 每个内部链接的文件与锚点都解析成功 |
| `urls` | `docs/urls.txt` 与当前文档一致 |

首次或确认无历史 URL 后生成 `urls.txt`：

```bash
.venv-docs/Scripts/python.exe tools/docs/check_docs.py urls --write
```

## 全量测试 {#全量测试}

```bash
dotnet build Transport.slnx --no-incremental -m:1 /nr:false
dotnet test Transport.slnx --no-build -m:1
```

全量测试必须 `-m:1`，并且跑之前确认没有 `dotnet.exe` / `testhost.exe` 残留 —— 并发构建会因 `obj/` 争写报假失败（`CS0006`）。

## 门禁判据 {#门禁判据}

「通过」不是「没有红」，而是逐值等于基线：

| 项 | 判据 |
|---|---|
| 构建 | 0 警告 / 0 错误 |
| 测试套件数 | 等于基线（新增套件要显式计入） |
| 用例数 | 等于基线 + 本次增量，且增量能逐套件归因 |
| 失败 / 跳过 | 0 / 0 |
| 退出码 | `TEST_RC=0` |

## 判 flake 三步 {#判-flake-三步}

一个用例红了，先别改代码：

1. 单独重跑该用例：通过 ⇒ 可能是 flake，但不充分
2. 查 `dotnet.exe` / `testhost.exe` 的 cmdline 有无残留的全量测试进程
3. 查板面有无 `running` 的卡（worker 可能也在跑测试）

只有 ②③ 都为空，「单独重跑通过」才能证明是 flake。前两条为空而它稳定复现，就是真回归。

## 取证 {#取证}

每个协议的金帧不靠手抄，靠执行参照实现：起一个 `TcpListener` 当设备，让参照实现连上来，抓它在网线上的字节。产物放 `docs/evidence/<日期>-<卡号>-<主题>/`：

```text
docs/evidence/20261211-t_xxx-keyence-mc/
    README.md              现象、根因、偏离登记、门禁读数
    probe/                 取证程序（可复跑）
    out/                   原始输出
    MANIFEST.sha256        产物哈希
```

真机校验做不了时，完成「参照实现启动 + 虚拟端点」校验后即可，并在 README 里明确标注「非真机」。不得把「跑不起来」写成「通过」。

## 静态锁 {#静态锁}

有些判据用反射与源码扫描锁住，比运行时断言更难绕过：

- **零手写 codec**：协议工程里 0 个 `override GetFrameLength`
- **零引擎**：生成代码不引用引擎类型
- **注册表对账**：语料根名 ↔ 注册表 ↔ csproj 三处一致

这些锁在「有人想绕过规则」时先红，而不是等到线上出问题。

## 下一步 {#下一步}

- 门禁与技能的对应关系，见 [Learn](../learn/index.md)。
- 新增协议的测试要求，见 [接入新协议](add-a-protocol.md)。
