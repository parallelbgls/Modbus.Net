# 一次读一千个点位 {#一次读一千个点位}

一个进程按间隔读一批点位。库把相邻点位合成一次请求：1000 个连续保持寄存器在默认策略下是
**8 次 FC03**，不是 1000 次。

## 前提 {#前提}

- 点位怎么描述：[Learn · AddressDescriptor](../learn/index.md#addressdescriptor)
- 合并为什么存在：[Learn · AddressMerger](../learn/advanced.md#addressmerger)
- 读失败给什么：[Learn · Error model](../learn/index.md#error-model)

## 1. 把点位写成 AddressDescriptor {#1-把点位写成-addressdescriptor}

[`AddressDescriptor`](../reference/core.md#addressdescriptor) 的 `Count` 是**元素个数**，不是寄存器数。
一个寄存器点 `Count = 1` 占 1 个寄存器；一个 `UInt32` 点 `Count = 1` 占 2 个寄存器；
`DataType.String` / `DataType.Bytes` 没有固定元素宽度，`Count` 直接就是寄存器数。

```csharp
using Transport;

List<AddressDescriptor> points = new();
for (int i = 0; i < 1000; i++)
{
    points.Add(new AddressDescriptor
    {
        Id = $"hr-{i}",
        Name = $"holding {i}",
        Area = "4X",
        Address = i,
        DataType = DataType.UInt16,
        Count = 1,
    });
}
```

`Area` 只能是 `0X` / `1X` / `3X` / `4X`，见 [Learn · Modbus area](../learn/index.md#modbus-area)。
四个区各走不同的功能码，所以不同区的点位永远不会被合进同一次请求。

## 2. 选合并策略 {#2-选合并策略}

[`IAddressMerger`](../reference/core.md#iaddressmerger) 把点位列表变成若干
[`ReadPlan`](../reference/core.md#readplan)：每个计划对应一次请求，带合并后的起址、数量与成员点位
（计划数量超过分批长度时，一次计划会被再切成几帧 —— 三个数量上限的交互见下文「三条上限」）。

| 策略 | 什么时候用 | 一次请求最多装多少 |
|---|---|---|
| [`ContiguousAddressMerger`](../reference/core.md#contiguousaddressmerger) | 点位成簇，簇间不连续 | 每簇一次；簇内 `MaxLength = 250` 字节 = 125 寄存器 / 250 位 |
| [`FixedRegionMerger`](../reference/core.md#fixedregionmerger) | 设备只认固定的几条大块命令 | 每个 [`ReadRegion`](../reference/core.md#readregion) 一次，数量由配置给 |
| [`NumericJumpAddressMerger`](../reference/core.md#numericjumpaddressmerger) | 稀疏，但空洞不大 | gap 字节数从 `JumpBytes` 预算里扣 |
| [`PercentageJumpAddressMerger`](../reference/core.md#percentagejumpaddressmerger) | 稀疏程度随点位数变化 | 预算 = 总字节数 × `Percentage` / 100 |
| [`AutoAddressMerger`](../reference/core.md#autoaddressmerger)（默认） | 不知道点位分布 | 窗口 `MaxAddressSpan = 125` 个地址 |

[`AutoAddressMerger`](../reference/core.md#autoaddressmerger) 的窗口按**地址单元**算，不按字节算。位区一个窗口只装 125 位，而规范允许
2000 位一发 —— 2000 个线圈点用 `Auto` 是 16 次请求，用 `Contiguous` 是 8 次。位区成片时选后者。

```csharp
AutoAddressMerger auto = new() { MaxAddressSpan = 125 };
IReadOnlyList<ReadPlan> autoPlans = auto.Merge(points);
Console.WriteLine($"auto: {autoPlans.Count} 次请求，最宽 {autoPlans.Max(p => p.Quantity)} 个寄存器");

ContiguousAddressMerger contiguous = new() { MaxLength = 250 };
IReadOnlyList<ReadPlan> contiguousPlans = contiguous.Merge(points);
Console.WriteLine($"contiguous: {contiguousPlans.Count} 次请求");
```

`Merge` 不碰硬件，所以请求数可以在写代码时就数出来。唯一会抛的是 [`FixedRegionMerger`](../reference/core.md#fixedregionmerger)：
配置缺失、或某个请求地址落在所有 [`ReadRegion`](../reference/core.md#readregion) 之外。

## 3. 换掉默认策略 {#3-换掉默认策略}

`AddModbusTcp()` / `AddModbusRtu()` / `AddModbusAscii()` 内部用 `TryAddSingleton` 注册
[`AutoAddressMerger`](../reference/core.md#autoaddressmerger)。`TryAdd` 先到先得，所以两条路：

1. 在 `AddModbus*()` **之前**调 `AddContiguousAddressMerger()` / `AddFixedRegionMerger(...)` 等扩展；
2. 或者直接用 `AddSingleton<IAddressMerger>(...)` 覆盖 —— 解析时取最后一条注册。

```csharp
using Microsoft.Extensions.DependencyInjection;
using Transport;
using Transport.Modbus;

ServiceCollection services = new();
services.AddLogging();
services.AddSingleton<IAddressMerger>(new ContiguousAddressMerger { MaxLength = 250 });
services.AddModbusTcp();
```

[`FixedRegionMerger`](../reference/core.md#fixedregionmerger) 的 `Regions` 必须覆盖每个请求地址，否则合并期抛
[`TransportException`](../reference/core.md#transportexception)（`InvalidParameter`，报文列出漏掉的点位）。
设备只认大块命令时这是唯一能用的策略。

## 4. 三个上限：窗口、规范、分批 {#4-三个上限窗口规范分批}

上限有三个，作用在不同的层：合并窗口决定一个计划装多少（第 2 步），另外两个在一次请求发出之前判定。

1. **协议上限**：[`ModbusProtocolLimits`](../reference/modbus.md#modbusprotocollimits) 给出位区 2000、
   寄存器区 125。计划数量超上限时，`SplitOversizedReads = false`（默认）返回
   [`ErrorCode`](../reference/core.md#errorcode)`.InvalidParameter` 且**不发帧**；置 `true` 时按上限
   切成多片顺序读，各片载荷按地址序拼回同一块再切片。
2. **分批长度**：`RegisterReadBatchLength` 只能**收紧**寄存器区（构造 [`ModbusDevice`](../reference/modbus.md#modbusdevice)
   时 clamp 到 `[1, 125]`）；位区恒按规范上限 2000，不受这个旋钮影响。

两条路径互不替代：分批在数量**合法**范围内就能触发，`SplitOversizedReads` 只决定超规范上限时是失败还是切片。

```csharp
using Transport.Configuration;
using Transport.Modbus.Configuration;

ModbusDeviceParameters parameters = new()
{
    DeviceId = "line-1",
    Name = "Line 1",
    ConnectionType = ModbusConnectionType.Tcp,
    SlaveAddress = 1,
    SplitOversizedReads = true,
    RegisterReadBatchLength = 60,
    TcpOptions = new TcpTransportOptions { Host = "192.168.1.10", Port = 502, ReadTimeoutMs = 3000 },
};
```

以 1000 个连续保持寄存器为例：

| 配置 | 请求数 | 来源 |
|---|---|---|
| 默认（`Auto` 125、`SplitOversizedReads=false`、批次 125） | 8 | 8 个计划各 125，都不超上限 |
| 批次 `RegisterReadBatchLength = 60` | 24 | 每个 125 的计划切成 60 + 60 + 5 |
| 单个点 `Count = 200`，默认 | 0（失败） | 计划 200 > 125 ⇒ `InvalidParameter`，不发帧 |
| 同一个点 + `SplitOversizedReads = true` | 2 | 125 + 75 |

[`ModbusDeviceParameters`](../reference/modbus.md#modbusdeviceparameters) 上还有一个
`AddressCombinerMaxCount`（默认 100）：它在当前实现里**没有任何消费者**，改它不影响请求数。
真正生效的是合并器的窗口（`MaxAddressSpan` / `MaxLength`）与上面两个旋钮。

## 5. 读回来仍是点位级结果 {#5-读回来仍是点位级结果}

`ReadAsync` 收发的是合并后的块，返回的是点位字典：键是 `AddressDescriptor.Id`，值见
[Learn · DataValue](../learn/index.md#datavalue)。调用方不需要知道块边界。

```csharp
await using ServiceProvider provider = services.BuildServiceProvider();
IDeviceFactory factory = provider.GetRequiredService<IDeviceFactory>();

await using IDevice device = await factory.CreateDeviceAsync(parameters);
await device.ConnectAsync();

ReadResult result = await device.ReadAsync(points);
Console.WriteLine(result.IsSuccess
    ? $"{result.Values.Count} 个点位读回，hr-0={result.Values["hr-0"].RawValue}"
    : $"失败：{result.Error?.Code} {result.Error?.Message}");

await device.DisconnectAsync();
```

一个计划失败即整次失败：[`ReadResult.Values`](../reference/core.md#readresult) 为空，不产生部分结果（分片读也一样）。
要让一部分点位先落地，把点位按区、按簇拆成多次 `ReadAsync`。

## 完整程序 {#完整程序}

```csharp standalone
using Microsoft.Extensions.DependencyInjection;
using Transport;
using Transport.Configuration;
using Transport.Modbus;
using Transport.Modbus.Configuration;

List<AddressDescriptor> points = new();
for (int i = 0; i < 1000; i++)
{
    points.Add(new AddressDescriptor
    {
        Id = $"hr-{i}",
        Area = "4X",
        Address = i,
        DataType = DataType.UInt16,
        Count = 1,
    });
}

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
    RegisterReadBatchLength = 125,
    TcpOptions = new TcpTransportOptions { Host = "192.168.1.10", Port = 502, ReadTimeoutMs = 3000 },
});

await device.ConnectAsync();

ReadResult read = await device.ReadAsync(points);
Console.WriteLine(read.IsSuccess
    ? $"{read.Values.Count} 个点位读回"
    : $"失败：{read.Error?.Code} {read.Error?.Message}");

await device.DisconnectAsync();
```

## 下一步 {#下一步}

- 请求按间隔重复发起：[Learn · Scheduling](../learn/advanced.md#scheduling)。
- 设备离线时怎么分级处置：[从站离线时让告警而不是挂死](slave-offline-alert.md)。
- 每个类型的完整签名：[`Transport.Modbus` Reference](../reference/modbus.md)。
