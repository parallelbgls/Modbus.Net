# ModbusUtils

C 语言 [modbus-utils](https://github.com/Krzysztow/modbus-utils) 的 C# 复刻：
`mbClient`（Modbus 主站）+ `mbServer`（Modbus 从站模拟器），命令行输出与上游原版保持一致。
同时作为 Transport.Modbus / Transport.Modbus.Server 的端到端集成验证工具。

## 构建与运行

```bash
# 从仓库根目录
dotnet build samples/ModbusUtils
dotnet run --project samples/ModbusUtils -- <command> [options]
```

发布为单文件可执行程序（可选）：

```bash
dotnet publish samples/ModbusUtils -c Release -r win-x64 --self-contained false
```

## 命令总览

```
ModbusUtils client ...   # Modbus 主站（读/写从站设备）
ModbusUtils server ...   # Modbus 从站模拟器
ModbusUtils --help       # 帮助
```

支持三种连接后端：`tcp` / `rtu` / `ascii`。

## server（mbServer 复刻）

```
ModbusUtils server [--debug] [-m {tcp|rtu|ascii}] [-a <slave-addr>=1]
                   [--co <n>=100] [--di <n>=100] [--ir <n>=100] [--hr <n>=100]
                   [tcp: -p <port>=502 | rtu/ascii: -b <baud>=9600 -d <databits>=8
                    -s <stopbits>=1 -p <parity>=even <serialport>]
```

| 选项 | 说明 | 默认 |
|------|------|------|
| `-m` | 连接类型（必填）：tcp / rtu / ascii | — |
| `-a` | 从站地址 | 1 |
| `--co` | 线圈（0X 区）数量 | 100 |
| `--di` | 离散输入（1X 区）数量 | 100 |
| `--ir` | 输入寄存器（3X 区）数量 | 100 |
| `--hr` | 保持寄存器（4X 区）数量 | 100 |
| `-p` | TCP 端口 / RTU 奇偶校验（none/even/odd） | 502 / even |
| `-b -d -s` | 波特率 / 数据位 / 停止位（RTU/ASCII） | 9600 / 8 / 1 |
| `--debug` | 打印数据区范围等调试信息 | 关 |

Ctrl+C（SIGINT）优雅退出；TCP 支持多客户端并发连接。

示例：

```bash
# TCP 从站，端口 1502，各区 100 个寄存器
ModbusUtils server -m tcp -p 1502 --co 100 --di 100 --ir 100 --hr 100

# RTU 从站
ModbusUtils server -m rtu -b 9600 -d 8 -s 1 -p none COM3
```

## client（mbClient 复刻）

```
ModbusUtils client [--debug] [-m {tcp|rtu|ascii}] [-a <slave-addr>=1] [-c <count>=1]
                   [-r <start-addr>=100] [-t <f-type>] [-o <timeout-ms>=1000] [-0]
                   [tcp: -p <port>=502 | rtu/ascii: -b -d -s -p]
                   <host|serialport> [<write-data> ...]
```

| 选项 | 说明 | 默认 |
|------|------|------|
| `-m` | 连接类型（必填） | — |
| `-t` | 功能码（必填），hex 或十进制 | — |
| `-a` | 从站地址 | 1 |
| `-r` | 起始地址 | 100 |
| `-c` | 读取数量 | 1 |
| `-o` | 超时（毫秒） | 1000 |
| `-0` | 0-based 寻址（起始地址减 1） | 关 |
| 位置参数 1 | TCP 主机名 / 串口设备名 | — |
| 位置参数 2+ | 写入数据（hex `0xNN` 或十进制），仅写功能码 | — |

功能码（`-t`）：

| 功能码 | 说明 |
|--------|------|
| 0x01 | Read Coils |
| 0x02 | Read Discrete Inputs |
| 0x03 | Read Holding Registers |
| 0x04 | Read Input Registers |
| 0x05 | Write Single Coil |
| 0x06 | Write Single Register |
| 0x0F | Write Multiple Coils |
| 0x10 | Write Multiple Registers |

选项支持拼接写法（getopt_long 风格）：`-mtcp`、`-t0x03`、`-r0`、`-p1502`、`-c3`。

示例：

```bash
# 写 3 个保持寄存器（FC10）
ModbusUtils client --debug -mtcp -t0x10 -r0 -p1502 127.0.0.1 0x01 0x02 0x03

# 读回 3 个保持寄存器（FC03）
ModbusUtils client --debug -mtcp -t0x03 -r0 -p1502 127.0.0.1 -c3
# 输出: SUCCESS: read 3 of elements:
#         Data: 0x0001 0x0002 0x0003

# 读线圈（FC01），0-based 寻址
ModbusUtils client -mtcp -t0x01 -r1 -c8 -0 127.0.0.1 -p 1502

# RTU 读输入寄存器
ModbusUtils client -mrtu -t0x04 -r0 -c10 -b9600 -d8 -s1 -pnone COM3
```

## 与原版 modbus-utils 的差异

- 增加 `ascii` 后端（原版仅 tcp/rtu）。
- 实现基于 Transport 库：client 走 `TcpTransport`/`ComTransport` + `ModbusTcpMSpecCodec`/
  `ModbusRtuMSpecCodec`（MSpec 引擎驱动）；server 走 `ModbusTcpServer`/`ModbusRtuServer` +
  `DataStore`。因此本工具同时验证 Transport 客户端与服务端的字节级互通。
- 技术映射详见 [PLAN.md](PLAN.md)。

## 退出码

| 码 | 含义 |
|----|------|
| 0 | 成功 |
| 1 | 参数错误 / 连接失败 / Modbus 异常响应 |
