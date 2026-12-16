# 从 Modbus.Net 迁移 {#migration}

读完能做到：把 v1（Modbus.Net）的调用点改成 v2 的形状，并知道每一处为什么必须改。

v2 是**破坏性升级**，没有兼容层。三处根因都指向同一件事：v2 要让设备描述从配置文件读出来，而泛型与 `System.Type` 都是编译期概念，写不进 JSON。

## 1. 泛型接口 → 零泛型 {#1-泛型接口--零泛型}

v1 用泛型参数携带值类型：

```text
IModbusMachine<ushort, ushort> machine = new ModbusTcpMachine(...);
var values = machine.Read<ushort>(addresses);
```

v2 用 [`IDevice`](../reference/core.md#idevice)，值的类型写在 [`AddressDescriptor`](../reference/core.md#addressdescriptor) 上：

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

ReadResult read = await device.ReadAsync(new[]
{
    new AddressDescriptor { Id = "temps", Area = "4X", Address = 0, DataType = DataType.UInt16, Count = 10 },
});
```

好处是同一个 [`IDevice`](../reference/core.md#idevice) 变量可以读任何类型、任何协议。

## 2. System.Type → DataType {#2-systemtype--datatype}

| v1 | v2 |
|---|---|
| `typeof(ushort)` | [`DataType.UInt16`](../reference/core.md#datatype) |
| `typeof(int)` | [`DataType.Int32`](../reference/core.md#datatype) |
| `typeof(float)` | [`DataType.Float32`](../reference/core.md#datatype) |
| `typeof(double)` | [`DataType.Float64`](../reference/core.md#datatype) |
| `typeof(bool)` | [`DataType.Bool`](../reference/core.md#datatype) |
| `typeof(string)` | [`DataType.String`](../reference/core.md#datatype) |
| `typeof(byte[])` | [`DataType.Bytes`](../reference/core.md#datatype) |

枚举可以从配置里读，`System.Type` 不行。这是整轮改动的原因。

## 3. 数字错误码 → ErrorCode {#3-数字错误码--errorcode}

v1 判断 `result.ErrorCode != 0` 再看字符串。v2 用 [`ReadResult.IsSuccess`](../reference/core.md#readresult) 与 [`TransportError`](../reference/core.md#transporterror)：

```csharp
if (!read.IsSuccess)
{
    ErrorCode code = read.Error!.Code;
    int layer = (int)code / 100;   // 0 通用 / 1 连接 / 2 协议 / 3 设备 / 4 数据
    Console.WriteLine($"[{read.Error.Severity}] {code}: {read.Error.Message} (layer {layer})");
}
```

[`ErrorCode`](../reference/core.md#errorcode) 按百位分段，所以拿到码就知道该找传输、协议、设备还是数据的问题。

## 4. 字符串地址 → AddressDescriptor {#4-字符串地址--addressdescriptor}

| v1 | v2 |
|---|---|
| `"40001"` | `Area = "4X"` + `Address = 0` |
| `"M100.3"` | `Area = "M"` + `Address = 100` + `BitAddress = 3` |

v1 的字符串地址按协议各自解析（每个协议一套规则）。v2 把区、偏移、位拆成三个字段，同一份配置可以喂给不同协议。

Modbus 的 `Area` 只接受四个词法：`0X` 线圈、`1X` 离散输入、`3X` 输入寄存器、`4X` 保持寄存器，见 [Learn · Modbus area](../learn/index.md#modbus-area)。

## 迁移清单 {#迁移清单}

- [ ] `IModbusMachine<…>` 等泛型接口换成 [`IDevice`](../reference/core.md#idevice)
- [ ] `typeof(T)` 换成 [`DataType`](../reference/core.md#datatype)
- [ ] 字符串地址换成 [`AddressDescriptor`](../reference/core.md#addressdescriptor)
- [ ] 数字错误码判断换成 [`ErrorCode`](../reference/core.md#errorcode)
- [ ] `Connect` / `Disconnect` 两段式改成 `await using`（[`IDevice`](../reference/core.md#idevice) 与传输都实现 `IAsyncDisposable`）
- [ ] 原来手写 codec 的，改成 `.mspec` 语料，见 [接入新协议](add-a-protocol.md)

## 为什么不留兼容层 {#为什么不留兼容层}

带兼容层会让新旧两套语义长期并存，而它们在**错误码、泛型、地址**三处是冲突的。并存意味着每次读代码都要先判断「这段用的是哪套」。

## 下一步 {#下一步}

- 一次读多个点位怎么合并，见 [Learn · AddressMerger](../learn/advanced.md#addressmerger)。
- 从配置装配设备，见 [Quick start · 配置驱动](../quickstart/configuration.md)。
