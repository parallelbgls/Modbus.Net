# Quick start · 库 API {#quick-start-库-api}

在这条路径结束时，你会有一个连上 Modbus TCP 设备、读到第一个点位的控制台程序。

```bash
dotnet new console -n ReadOneRegister
cd ReadOneRegister
dotnet add package Transport.Modbus
```

## 1. 装包 {#1-装包}

`Transport.Modbus` 依赖 `Transport.Core` 与 `Transport.MSpec`，NuGet 会一并还原。四个包都可单独引用：
`Transport.Core`、`Transport.MSpec`、`Transport.Modbus`、`Transport.Modbus.Server`。

## 2. 注册协议 {#2-注册协议}

库用 DI 装配。`AddModbusTcp()` 注册设备管线加 TCP/MBAP 编解码器：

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
```

`AddModbus()` 是默认注册（TCP）；`AddModbusRtu()` / `AddModbusAscii()` / `AddModbusTcp()` 各自可单独调用，
重复调用只留一份，后一次显式变体会替换默认项。

## 3. 描述一台设备 {#3-描述一台设备}

设备由 [`ModbusDeviceParameters`](../reference/modbus.md#modbusdeviceparameters) 描述，点位由
[`AddressDescriptor`](../reference/core.md#addressdescriptor) 描述：

```csharp
IDeviceFactory factory = provider.GetRequiredService<IDeviceFactory>();

await using IDevice device = await factory.CreateDeviceAsync(new ModbusDeviceParameters
{
    DeviceId = "line-1",
    Name = "Line 1",
    ConnectionType = ModbusConnectionType.Tcp,
    SlaveAddress = 1,
    TcpOptions = new TcpTransportOptions { Host = "127.0.0.1", Port = 502 },
});
```

## 4. 读一个点位 {#4-读一个点位}

```csharp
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

if (read.IsSuccess)
{
    Console.WriteLine($"temp = {read.Values["temp"].ScaledValue}");
}
else
{
    Console.WriteLine($"read failed: {read.Error?.Code} {read.Error?.Message}");
}
```

`ReadAsync` 接受**一组**地址：库会把相邻地址合并成一次 Modbus 请求，再把结果按 `Id` 拆回字典。
`Scale` 只在 `DataValue.ScaledValue` 上生效，`RawValue` 保持线上原值。

## 5. 完整程序 {#5-完整程序}

```csharp standalone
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

await device.DisconnectAsync();
```

## 没有设备时怎么办 {#没有设备时怎么办}

仓库自带命令行从站模拟器，起来就是一个 TCP 从站，可以当上面的程序的对端。命令见
[Quick start · CLI](cli.md)。没有 GUI，也不需要外接硬件。

## 下一步 {#下一步}

- 为什么地址要写成 `Area` + `Address`，见 [Learn · AddressDescriptor](../learn/index.md#addressdescriptor)。
- 一次读多个点位、失败与合并策略，见 [Learn · AddressMerger](../learn/advanced.md#addressmerger)。
- 所有公开类型的签名，见 [Reference](../reference/index.md)。
