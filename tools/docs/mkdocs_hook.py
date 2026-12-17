"""MkDocs hook：把代码围栏的 info string 归一化成 `csharp` 再交给渲染器。

源文档用两种**多词** info string 给门禁做标记：

- ` ```csharp signature ` —— API 签名块，`tools/docs/check_docs.py signatures` 逐行对源码核对；
- ` ```csharp standalone ` —— 独立编译的完整示例（不复用同页累积上下文），`examples` 门禁编译它。

但 pymdownx.highlight 的围栏校验只接受 `语言 [hl_lines=… linenums=… title=…]` 这种写法，
多出的词会被当成未知选项 ⇒ superfences 判定围栏非法、不进代码块渲染，整段 markdown 退化
成一坨缺行的文本（实测：reference 页每两个 entry 就丢一个）。这里只在**渲染时**把
` ```csharp <词> ` 改写成 ` ```csharp `，源文件里的门禁约定保持不变。
"""

import re

_CSHARP_MARKER_FENCE = re.compile(r"^```csharp(?:[ \t]+\w+)+[ \t]*$", re.MULTILINE)


def on_page_markdown(markdown, **kwargs):
    return _CSHARP_MARKER_FENCE.sub("```csharp", markdown)
