#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""按人工复核结果生成全量 ledger（每条 span 一行，D 也写）。

T 集合 = 复核确认为「直译」的注释；其余一律 D（技能：宁可判 D，不可误删）。
T 按（文件相对路径, 注释原文）匹配，不按 span id —— 重新 extract 后 id 会漂移。
"""
import json, os

W = os.path.dirname(os.path.abspath(__file__))
SPANS = os.path.join(W, 'spans.jsonl')
OUT = os.path.join(W, 'ledger.jsonl')

T = {
    ('src/Transport.Core/Configuration/ConfigurationReloader.cs', '// 更新设备'):
        '直译下一个循环：更新设备（UpdateDeviceAsync）',
    ('src/Transport.Core/Configuration/ConfigurationReloader.cs', '// 检查新增和修改的设备'):
        '直译下一个循环：检查新增和修改的设备',
    ('src/Transport.Core/Configuration/ConfigurationReloader.cs', '// 检查删除的设备'):
        '直译下一个循环：检查删除的设备',
    ('src/Transport.Core/Configuration/ConfigurationServiceCollectionExtensions.cs', '// 注册配置验证器'):
        '直译下一行 TryAddSingleton<IConfigurationValidator>',
    ('src/Transport.Core/Configuration/ConfigurationServiceCollectionExtensions.cs', '// 注册传输工厂'):
        '直译下一行 TryAddSingleton<ITransportFactory>',
    ('src/Transport.Core/Configuration/ConfigurationServiceCollectionExtensions.cs', '// 注册配置热更新'):
        '直译下一行 TryAddSingleton<IConfigurationReloader>',
}


def _key(r):
    return (r['file'], ' '.join(r['text'].split()))


rows = [json.loads(l) for l in open(SPANS, encoding='utf-8') if l.strip()]
with open(OUT, 'w', encoding='utf-8') as f:
    for r in rows:
        k = _key(r)
        if k in T:
            f.write(json.dumps({'id': r['id'], 'cls': 'T', 'why': T[k],
                                'text': r['text']}, ensure_ascii=False) + '\n')
        else:
            f.write(json.dumps({'id': r['id'], 'cls': 'D',
                                'why': '技术约束/文档注释/测试守则/跨实现对照（默认保留）'},
                               ensure_ascii=False) + '\n')

t_lines = sum(r['lines'] for r in rows if _key(r) in T)
print(f'ledger {len(rows)} 条；T={len(T)} span / {t_lines} 行；D={len(rows)-len(T)}')
