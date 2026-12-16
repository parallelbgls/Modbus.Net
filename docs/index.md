# Transport {#transport}

.NET 工业通信库：协议无关的设备/传输/调度核心，加 MSpec 驱动的 Modbus 全栈（TCP / RTU / ASCII，主站与从站）。

## 从这里开始 {#从这里开始}

| 你想做的事 | 入口 |
|---|---|
| 在代码里读写一台 Modbus 设备 | [Quick start · 库 API](quickstart/library.md) |
| 用 `appsettings.json` 声明设备清单 | [Quick start · 配置驱动](quickstart/configuration.md) |
| 用命令行当主站或从站模拟器 | [Quick start · CLI](quickstart/cli.md) |
| 用桌面工具调试点位 | [Quick start · 桌面工具](quickstart/desktop.md) |
| 理解这套库怎么设计 | [Learn](learn/index.md) |
| 查某个类型的签名与行为 | [Reference](reference/index.md) |

## 这套库解决什么 {#这套库解决什么}

工业现场的设备协议各不相同，但每一条连接都逃不开同样几件事：把地址翻译成请求、
按协议的帧边界收发、把响应还原成点位值、在设备离线时按既定策略失败。

Transport 把这几件事分层处理，协议之间的差别压进 [MSpec 语料](learn/index.md#mspec-corpus)，
而不是散在几十个手写编解码器里。四层结构与每层的职责见 [Learn · Device](learn/index.md#device)。

## 包 {#包}

| 包 | 内容 |
|---|---|
| `Transport.Core` | 设备/传输/编解码抽象、连接池、地址合并、调度、配置装配 |
| `Transport.MSpec` | 语料解析与校验、编译式通道运行期、服务端声明面运行时 |
| `Transport.Modbus` | Modbus TCP/RTU/ASCII 主站（编译式通道驱动） |
| `Transport.Modbus.Server` | Modbus 从站：`DataStore`、声明面驱动的 PDU 处理 |

## 文档边界 {#文档边界}

本站在讲**怎么用**这个库。仓库自身的协作规范、范围裁决与术语表在
[`AGENTS.md`](https://github.com/parallelbgls/Transport/blob/dev/AGENTS.md)、
[`SCOPE.md`](https://github.com/parallelbgls/Transport/blob/dev/SCOPE.md)、
[`GLOSSARY.md`](https://github.com/parallelbgls/Transport/blob/dev/GLOSSARY.md) —— 那是给贡献者的，不是给用户的。
