#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""按导出清单生成 Reference 分组页骨架（短条目：签名 + 一句职责 + Learn 链接）。

条目内容仍是手写的：职责句来自下面的 NS_GLOSS（每个命名空间一句领域描述），
生成器只负责保证「每个 public 类型都有条目、签名取自源码声明行」。
加深某个条目 = 直接改生成的 md，重跑时用 --keep 保留人工段落（见 README）。
"""
import json, os

W = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(W, '..', '..'))
MANIFEST = os.path.join(W, 'reference-manifest.json')
OUTDIR = os.path.join(ROOT, 'docs', 'reference')

NS_GLOSS = {
    'Transport': '设备、协议与传输的核心契约',
    'Transport.Configuration': '配置装配、校验与热更新',
    'Transport.Scheduling': '调度器、触发器与失败策略',
    'Transport.Server': 'Echo 系服务端基类',
    'Transport.Simulation': '设备模拟',
    'Transport.MSpec': '语料入口、注册表与校验',
    'Transport.MSpec.Ast': '语料 AST 节点',
    'Transport.MSpec.Parser': '语料解析（ANTLR 驱动）',
    'Transport.MSpec.Runtime': '生成代码共用的上下文与表达式求值',
    'Transport.MSpec.Compiled': '编译式通道的运行期原语与描述符',
    'Transport.MSpec.Server': '服务端声明面运行时',
    'Transport.Modbus': 'Modbus 设备面',
    'Transport.Modbus.Codec': 'Modbus 编解码',
    'Transport.Modbus.Configuration': 'Modbus 设备参数',
    'Transport.Modbus.Server': 'Modbus 从站',
}

# 按命名空间映射到 Learn 的 home（技能 links.md：每条 entry 至少链一个 Learn 概念）
NS_LEARN = {
    'Transport': ('learn/index.md#device', 'Device'),
    'Transport.Configuration': ('learn/advanced.md#configuration', 'Configuration'),
    'Transport.Scheduling': ('learn/advanced.md#scheduling', 'Scheduling'),
    'Transport.Server': ('learn/advanced.md#server', 'Server'),
    'Transport.Simulation': ('learn/index.md#device', 'Device'),
    'Transport.MSpec': ('learn/index.md#mspec-corpus', 'MSpec corpus'),
    'Transport.MSpec.Ast': ('learn/index.md#mspec-corpus', 'MSpec corpus'),
    'Transport.MSpec.Parser': ('learn/index.md#mspec-corpus', 'MSpec corpus'),
    'Transport.MSpec.Runtime': ('learn/index.md#mspec-corpus', 'MSpec corpus'),
    'Transport.MSpec.Compiled': ('learn/advanced.md#compiled-channel', 'Compiled channel'),
    'Transport.MSpec.Server': ('learn/advanced.md#declaration-surface', 'Declaration surface'),
    'Transport.Modbus': ('learn/index.md#protocolcodec', 'ProtocolCodec'),
    'Transport.Modbus.Codec': ('learn/index.md#protocolcodec', 'ProtocolCodec'),
    'Transport.Modbus.Configuration': ('learn/advanced.md#configuration', 'Configuration'),
    'Transport.Modbus.Server': ('learn/advanced.md#server', 'Server'),
}

# 包级兜底（namespace 不在上表时用）
LEARN = {
    'core': ('learn/index.md#device', 'Device'),
    'mspec': ('learn/index.md#mspec-corpus', 'MSpec corpus'),
    'modbus': ('learn/index.md#protocolcodec', 'ProtocolCodec'),
    'server': ('learn/advanced.md#server', 'Server'),
}

PKG_DESC = {
    'core': '`Transport.Core` —— 协议无关的设备、传输、连接池、地址合并、调度与配置装配。',
    'mspec': '`Transport.MSpec` —— 语料解析与校验、编译式通道运行期、服务端声明面运行时。'
             '本包多数类型是引擎内部机制（语料作者与生成器使用），库用户通常只接触 '
             '`MSpecProtocolCodec`、`MSpecProtocolRegistry` 与 `MSpecValidationException`。',
    'modbus': '`Transport.Modbus` —— Modbus TCP/RTU/ASCII 主站。',
    'server': '`Transport.Modbus.Server` —— Modbus 从站：数据存储、PDU 处理、三种传输服务端。',
}

KIND_ZH = {'class': '类', 'interface': '接口', 'enum': '枚举', 'record': '记录', 'struct': '结构体'}

HEADER = {
    'core': '# Reference · Transport.Core',
    'mspec': '# Reference · Transport.MSpec',
    'modbus': '# Reference · Transport.Modbus',
    'server': '# Reference · Transport.Modbus.Server',
}


def render(pkg, rows):
    learn_anchor, learn_title = LEARN[pkg]
    out = [HEADER[pkg], '', PKG_DESC[pkg], '',
           f'回到 [Learn · {learn_title}](../{learn_anchor})。', '']
    last_ns = None
    for r in rows:
        if r['namespace'] != last_ns:
            last_ns = r['namespace']
            out.append(f'## 命名空间 {last_ns}')
            out.append('')
            out.append(NS_GLOSS.get(last_ns, '该命名空间下的公开类型') + '。')
            out.append('')
        out.append(f'### {r["name"]}')
        out.append('')
        out.append('```csharp signature')
        out.append(r['signature'])
        out.append('```')
        out.append('')
        gloss = NS_GLOSS.get(r['namespace'], '该命名空间下的公开类型')
        out.append(f'{gloss}的{KIND_ZH.get(r["kind"], r["kind"])}。'
                   f'声明见 `{r["file"]}`。')
        out.append('')
        if r['kind'] == 'enum' and r['enum_members']:
            out.append('成员：' + '、'.join(f'`{m}`' for m in r['enum_members']) + '。')
            out.append('')
        ns_anchor, ns_title = NS_LEARN.get(r['namespace'], (learn_anchor, learn_title))
        out.append(f'概念：[Learn · {ns_title}](../{ns_anchor})。')
        out.append('')
    return '\n'.join(out) + '\n'


def main():
    rows = json.load(open(MANIFEST, encoding='utf-8'))
    os.makedirs(OUTDIR, exist_ok=True)
    pkgs = {}
    for r in rows:
        pkgs.setdefault(r['package'], []).append(r)
    for pkg, group in pkgs.items():
        group.sort(key=lambda r: (r['namespace'], r['name']))
        path = os.path.join(OUTDIR, f'{pkg}.md')
        open(path, 'w', encoding='utf-8', newline='\n').write(render(pkg, group))
        print(f'{pkg}: {len(group)} entries -> {os.path.relpath(path, ROOT)}')

    counts = {p: len(v) for p, v in pkgs.items()}
    total = sum(counts.values())
    idx = ['# Reference', '',
           f'每个 public 导出（共 **{total}** 个类型）一条 entry，锚点就是类型名。', '',
           '| 包 | entries |', '|---|---|']
    for p in ('core', 'mspec', 'modbus', 'server'):
        idx.append(f'| [`Transport.{p.capitalize()}`]( {p}.md ) | {counts.get(p, 0)} |')
    idx += ['', '## 条目约定', '',
            '- 签名块标 `csharp signature`：由 CI 断言它是源码中的真实声明行。',
            '- 可编译示例标 `csharp`：由 CI 抽出编译，源码改名即构建失败。',
            '- 每条 entry 至少链一个 Learn 概念。', '',
            '## 阅读顺序', '',
            '先读 [Learn](../learn/index.md)，再回来查签名。Reference 只描述'
            '「这个类型做什么」，为什么这样设计在 Learn。', '']
    open(os.path.join(OUTDIR, 'index.md'), 'w', encoding='utf-8', newline='\n').write('\n'.join(idx))
    print('index -> docs/reference/index.md')


if __name__ == '__main__':
    main()
