# Transport

[English](README.md) | **简体中文**

> **开源仓**：Transport 工业通信平台的开源版本，基于 MSpec 协议规范引擎。
> 当前范围：核心框架（传输 / 协议编解码 / 设备 / 连接池）+ Modbus 协议全栈
> （TCP/RTU/ASCII 主站编解码 + 从站服务端）。
> 目录结构与完整仓库同构（`src/protocols/<Family>/` 布局），后续协议家族将逐步补充进来。

Transport 是 Modbus.Net 的下一代重写版：高扩展性硬件通信平台，零泛型 API，全异步，
支持 Modbus TCP/RTU/ASCII 主站与从站（服务端）。

> 📖 **用户文档**：<https://parallelbgls.github.io/transport/> ·
> [Quick start](docs/quickstart/library.md) ·
> [Learn](docs/learn/index.md) · [Reference](docs/reference/index.md)
> （站点构建：`uvx --from "mkdocs-material>=9,<10" mkdocs serve`；文档门禁：`python tools/docs/check_docs.py all`）

## 使用样例

```bash
dotnet add package Transport.Modbus
```

```csharp
using Microsoft.Extensions.DependencyInjection;
using Transport;
using Transport.Configuration;
using Transport.Modbus;
using Transport.Modbus.Configuration;

ServiceCollection services = new();
services.AddLogging();
services.AddModbusTcp();

await using ServiceProvider provider = services.BuildServiceProvider();
IDeviceFactory factory = provider.GetRequiredService<IDeviceFactory>();

await using IDevice device = await factory.CreateDeviceAsync(new ModbusDeviceParameters
{
    DeviceId = "line-1",
    Name = "Line 1",
    ConnectionType = ModbusConnectionType.Tcp,
    SlaveAddress = 1,
    TcpOptions = new TcpTransportOptions { Host = "127.0.0.1", Port = 502 },
});

await device.ConnectAsync();

ReadResult read = await device.ReadAsync(new[]
{
    new AddressDescriptor
    {
        Id = "temp",
        Area = "4X",
        Address = 0,
        DataType = DataType.UInt16,
        Scale = 0.1,
        DecimalPlaces = 1,
    },
});

Console.WriteLine(read.IsSuccess
    ? $"temp = {read.Values["temp"].ScaledValue}"
    : $"read failed: {read.Error?.Code} {read.Error?.Message}");

await device.DisconnectAsync();```

代码连到 `127.0.0.1:502` 的 Modbus TCP 从站，读一个保持寄存器（`4X`、地址 0、`UInt16`）。
没有设备时可以先起仓库自带的命令行从站模拟器（`samples/ModbusUtils`），或按
[用户文档](https://parallelbgls.github.io/transport/) 里的配置驱动 / CLI Quick start 试。

## 仓库结构

```
Transport/
├── Transport.slnx                     # 解决方案（27 个项目）
├── .github/workflows/ci.yml           # CI：双平台构建+测试（ubuntu/windows）+ NuGet 打包
├── .github/workflows/pages.yml        # GitHub Pages：mkdocs 构建并发布文档站点
├── src/                               # 5 个项目（4 个可打包 NuGet 库 + 1 个源生成器）
│   ├── Transport.Core/                # 核心框架（传输、协议编解码、设备、连接池、调度抽象）
│   ├── Transport.MSpec/               # MSpec 协议规范引擎（Protocols/plc4x/modbus.mspec，1.0 版）
│   ├── Transport.MSpec.CodeGen/       # MSpec Roslyn 源生成器（netstandard2.0，不打包）
│   └── protocols/
│       └── Modbus/                    # 协议家族层（与完整仓库同路径，后续家族平级并列）
│           ├── Transport.Modbus/          # Modbus TCP/RTU/ASCII 主站编解码 + ModbusDevice
│           └── Transport.Modbus.Server/   # Modbus TCP/RTU/ASCII 从站服务端 + DataStore
├── tests/                             # 9 个项目（2183 个测试，8 个可运行套件）
│   ├── Transport.Core.Tests/          # 330 tests（Span 收发契约/FrameReader 成帧/串口读超时/串口流控与清缓冲/调度器/虚拟串口/配置）
│   ├── Transport.Integration.Tests/   # 7 tests（配置驱动端到端：样例配置加载/逐字段绑定/枚举两写法/JsonElement 回退）
│   ├── Transport.MSpec.Tests/         # 318 tests（解析器/编译式门面/帧长锁/known-vectors/语料门）
│   ├── Transport.Modbus.Tests/        # 525 tests
│   ├── Transport.Modbus.Server.Tests/ # 259 tests
│   ├── Transport.ModScanSim.Tests/    # 634 tests（ModScan/ModSim 复刻锁 + 轮询/时序语义 + 串口 MODEM 线选项）
│   ├── Transport.ModScanSim.UiTests/  # 86 tests（Avalonia.Headless UI：窗口冒烟/Connection Details/区间窗口/像素断言）
│   ├── Transport.ModbusTool.Tests/    # 24 tests（从站服务/配置持久化/数据模拟器）
│   └── Transport.MSpec.TestHelpers/   # 共享测试工具（MSpec TDD 向量生成器）
└── samples/                           # 13 个项目
    ├── BasicRead/                     # Modbus 配置驱动读取示例
    ├── ModbusTcpToRtu/                # Modbus TCP→RTU 桥接服务
    ├── ModbusUtils/                   # Modbus 实用工具集（mbClient/mbServer 复刻，见其 README）
    ├── ModbusTool/                    # Modbus Master/Slave Avalonia 桌面工具
    │   ├── ModbusTool.Master/         # 主站（读写、轮询）
    │   ├── ModbusTool.Slave/          # 从站（TCP/RTU/ASCII 服务端）
    │   └── ModbusTool.Shared/         # 共享模型与服务
    ├── ModCommon/                     # ModScan/ModSim 复刻共用库（引擎/模型/菜单常量）
    ├── ModScanSharp/                  # ModScan 风格主站 Avalonia GUI
    ├── ModSimSharp/                   # ModSim 风格从站 Avalonia GUI
    └── Legacy/                        # Modbus.Net 时代遗留示例（AnyType、CrossLamp、MachineJob、TripleAdd）
```

## 构建与测试

```bash
dotnet build Transport.slnx -p:RestoreOnBuild=false
dotnet test Transport.slnx -p:RestoreOnBuild=false -m:1
```

全量测试必须带 `-m:1`（工程级串行）：`Transport.ModScanSim.Tests` 与 `Transport.ModScanSim.UiTests`
两个程序集都会打开本机的 `COM5` ↔ `COM6`（com0com 虚拟串口对），跨工程并行会抢端口
（`Access to the path 'COM6' is denied`）并夹带时序断言抖动。

要求：[.NET 10.0 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) +
Java（JRE/JDK 均可）——`Transport.MSpec` 构建期由 Antlr4BuildTasks 从
`Generated/*.g4` 文法生成 C# 解析器（生成产物不入库）。
库项目多目标 `net8.0;net10.0`；示例与测试为 `net10.0`。

CI（`.github/workflows/ci.yml`）：ubuntu + windows 双平台构建与测试，
Release 打包 4 个 NuGet 库（Transport.Core / Transport.MSpec /
Transport.Modbus / Transport.Modbus.Server，版本见 `Directory.Build.props`）。

Legacy 示例（AnyType/CrossLamp/MachineJob/TripleAdd）的前端库 bootstrap@5.3.0
随仓库跟踪在 `wwwroot/lib/bootstrap/`，构建期不需要还原（已移除 libman 构建项）。

## 许可证

Apache-2.0（见 [LICENSE](LICENSE)）

## 相关链接

- [plc4x](https://github.com/apache/plc4x)（仓库）
- [plc4x-mspec](https://plc4x.apache.org/plc4x/latest/developers/code-gen/protocol/mspec.html)（文档入口）
