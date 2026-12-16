# Quick start · CLI（ModbusUtils） {#quick-start-climodbusutils}

在这条路径结束时，你会在两个终端里跑起一对主站/从站，用命令行读写点位。
`ModbusUtils` 是 C 语言 [modbus-utils](https://github.com/Krzysztow/modbus-utils) 的 C# 复刻，
命令行输出与原版保持一致；它同时是这套库的端到端集成验证工具。

## 1. 构建 {#1-构建}

```bash
dotnet build samples/ModbusUtils
```

不想从源码构建，也可以发布成单文件：

```bash
dotnet publish samples/ModbusUtils -c Release -r win-x64 --self-contained false
```

## 2. 起一个从站 {#2-起一个从站}

一个终端里跑从站模拟器，四个区各开 100 个地址：

```bash
dotnet run --project samples/ModbusUtils -- server -m tcp -p 15502 --co 100 --di 100 --ir 100 --hr 100
```

`-m` 选后端（`tcp` / `rtu` / `ascii`）；`--co` 线圈、`--di` 离散输入、`--ir` 输入寄存器、`--hr` 保持寄存器。

## 3. 从另一个终端写三个寄存器 {#3-从另一个终端写三个寄存器}

```bash
dotnet run --project samples/ModbusUtils -- client -m tcp -t 0x10 -r 0 -p 15502 127.0.0.1 0x01 0x02 0x03
```

`-t 0x10` 是功能码（写多个保持寄存器），`-r 0` 是起始地址，后面三个值是待写数据。

## 4. 读回来 {#4-读回来}

```bash
dotnet run --project samples/ModbusUtils -- client -m tcp -t 0x03 -r 0 -p 15502 127.0.0.1 -c 3
```

期望输出：

```text
SUCCESS: read 3 of elements:
        Data: 0x0001 0x0002 0x0003
```

## 命令总览 {#命令总览}

```text
ModbusUtils client ...   # Modbus 主站（读写从站设备）
ModbusUtils server ...   # Modbus 从站模拟器
ModbusUtils --help       # 帮助
```

三种后端的差别只在位置参数：`tcp` 收主机名，配 `-p<port>`（默认 502）；`rtu` / `ascii` 收串口设备名，
并可加 `b<baud>` / `d<8>` / `s<1>` / `p<parity>` 四个串口参数前缀。
串口在主站与从站两侧都走 [`ComTransport`](../reference/core.md#comtransport)；对端静默时按
`ReadTimeout` 返回超时，而不是把进程挂住。

## 端到端自检 {#端到端自检}

本地改完协议代码后的快速验证就是上面这几步：写三个值、读三个值、比对输出。
`ServerClientInteropTests` 把同一件事做成了自动测试（客户端 codec 编请求 → 服务端处理 → 客户端 codec 解响应）。

## 下一步 {#下一步}

- 帧边界怎么定，见 [Learn · Framing](../learn/index.md#framing)。
- 从站的 [`DataStore`](../reference/server.md#datastore) 与声明面，见 [Learn · Server](../learn/advanced.md#server)。
- 功能码与点位的对应（`4X` 等），见 [Learn · Modbus area](../learn/index.md#modbus-area)。
