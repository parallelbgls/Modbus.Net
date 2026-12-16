# Guides {#guides}

一篇 Guide 只做一件事，标题就是开发者会拿去搜的那句话。Guides 是**补充**：
缺了它站点仍完整（Quick start / Learn / Reference 覆盖全部入口与概念）。

## 主题 {#主题}

| 主题 | 解决什么 | 状态 |
|---|---|---|
| [从 Modbus.Net 迁移](migration.md) | v1 的泛型接口、`System.Type`、数字错误码、字符串地址四处怎么换 | 已发布 |
| [接入新协议](add-a-protocol.md) | 语料 → 注册表 → 元数据 → 工程 → 测试 五步 | 已发布 |
| [测试与门禁](testing.md) | 六项文档门禁、全量测试、判 flake 三步、取证规范、静态锁 | 已发布 |
| [一次读一千个点位](read-a-thousand-points.md) | 地址合并策略怎么调、三个数量上限的交互 | 已发布 |
| [从站离线时让告警而不是挂死](slave-offline-alert.md) | 超时、重试、[`IFailurePolicy`](../reference/core.md#ifailurepolicy) 的取舍 | 已发布 |
| [把 RTU 设备接到 TCP 网关](rtu-to-tcp-gateway.md) | `samples/ModbusTcpToRtu` 的接线与部署 | 已发布 |
| [给设备加按间隔轮询](interval-polling.md) | `AddScheduling()` + [`IntervalTrigger`](../reference/core.md#intervaltrigger) + misfire 语义 | 已发布 |
| [写一份自己的 MSpec 语料](write-your-own-mspec.md) | 语料结构、`STATIC_CALL`、帧长探针的最小闭环 | 已发布 |
| [没有硬件也能测串口](no-hardware-serial-test.md) | 虚拟串口对与 [`ComTransport`](../reference/core.md#comtransport) 的超时契约 | 已发布 |

## 写一篇新 Guide 的形状 {#写一篇新-guide-的形状}

1. **结果先行**：一两句话说明读完能做到什么。
2. **前提**：链到需要的 Learn 概念，不在这里重讲。
3. **分步 + 代码**：每一步一个动作，配可编译的代码。
4. **完整结果**：完整示例，长的部分折叠。

Guide 不解释概念。提到任何 public 导出都链到 [Reference](../reference/index.md)，
提到任何概念都链到 [Learn](../learn/index.md)。
