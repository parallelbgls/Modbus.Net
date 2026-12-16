# 把 RTU 设备接到 TCP 网关 {#把-rtu-设备接到-tcp-网关}

车间里只有一条串口总线，上层系统只认 TCP，你要让 RTU 从站看起来像一台 TCP 设备。
有两种做法：按间隔把 TCP 侧的点位搬到 RTU 侧（`samples/ModbusTcpToRtu` 的实现），
或以 TCP 从站身份把主站请求透传到 RTU 总线。

## 前提 {#前提}

- 一条协议能跑在哪种管道上：[Learn · Transport](../learn/index.md#transport)
- 帧边界谁定：[Learn · Framing](../learn/index.md#framing)
- 从站侧怎么接：[Learn · Server](../learn/advanced.md#server)
- 区与功能码： [Learn · Modbus area](../learn/index.md#modbus-area)

## 1. 样例做的是搬运，不是代理 {#1-样例做的是搬运不是代理}

`samples/ModbusTcpToRtu` 的名字容易被读成协议级网关，实际不是。它的 `Worker` 建两个**主站**设备：

| 侧 | 传输 | codec | 身份 | 动作 |
|---|---|---|---|---|
| 读 | [`TcpTransport`](../reference/core.md#tcptransport) | [`ModbusTcpMSpecCodec`](../reference/modbus.md#modbustcpmspeccodec) | 主站 | 读 `ReadStart` 起 `ReadCount` 个寄存器 |
| 写 | [`ComTransport`](../reference/core.md#comtransport) | [`ModbusRtuMSpecCodec`](../reference/modbus.md#modbusrtumspeccodec) | 主站 | 把读到的值写到 `WriteStart` |

然后按 `Interval` 秒循环。TCP 侧看到的是这台网关主动来读，不是别的 TCP 主站透传进来。
配置模型就是这三个类：

| 类 | 字段 |
|---|---|
| `ModbusTcpToRtuOptions` | `Interval`（秒）、`Count`（-1 = 不限次数）、`Read`、`Write`、`ReadWriteGroups` |
| `EndpointOptions` | `Type`、`Address`、`SlaveAddress`、`MasterAddress` |
| `ReadWriteGroup` | `ReadStart`、`ReadCount`、`WriteStart` |

```json
{
  "ModbusTcpToRtu": {
    "Interval": 10,
    "Count": -1,
    "Read": { "Type": "Tcp", "Address": "127.0.0.1:502", "SlaveAddress": 2 },
    "Write": { "Type": "Rtu", "Address": "COM2", "SlaveAddress": 3 },
    "ReadWriteGroups": [
      { "ReadStart": 40001, "ReadCount": 16, "WriteStart": 40001 }
    ]
  }
}
```

两处实测事实，照抄配置时会踩：`Type` 只写不读（只有 `Address` 被解析，`Tcp` 侧永远按 TCP 解析、
串口侧永远按串口解析），串口参数写死 9600-8-N-1。改波特率要改代码，或换成自己的配置模型。

## 2. 建两个设备：一侧必须手工构造 {#2-建两个设备一侧必须手工构造}

容器里只有一个 [`IProtocolCodec`](../reference/core.md#iprotocolcodec) 槽位：`AddModbusTcp()` /
`AddModbusRtu()` / `AddModbusAscii()` 都是「清掉再注册」，后调的赢。同一个进程里要两种帧型，
就得绕开 DI 在一侧定 codec —— 样例是两侧都手工构造：

```csharp
using Microsoft.Extensions.Logging.Abstractions;
using Transport;
using Transport.Configuration;
using Transport.Modbus;
using Transport.Modbus.Codec;

TcpTransport tcpTransport = new(
    new TcpTransportOptions { Host = "192.168.1.30", Port = 502, ReadTimeoutMs = 3000 },
    NullLogger<TcpTransport>.Instance);

await using ModbusDevice readDevice = new(
    "tcp-reader",
    "Modbus TCP Reader",
    tcpTransport,
    new ModbusTcpMSpecCodec(),
    NullLogger<ModbusDevice>.Instance,
    null,
    slaveAddress: 2);

ComTransport comTransport = new(
    new ComTransportOptions { PortName = "COM2", BaudRate = 9600, ReadTimeoutMs = 800 },
    NullLogger<ComTransport>.Instance);

await using ModbusDevice writeDevice = new(
    "rtu-writer",
    "Modbus RTU Writer",
    comTransport,
    new ModbusRtuMSpecCodec(),
    NullLogger<ModbusDevice>.Instance,
    null,
    slaveAddress: 3);
```

配对约束是硬性的，由设备创建入口 fail-fast 校验：`ConnectionType = Tcp` 只能配
[`ModbusTcpMSpecCodec`](../reference/modbus.md#modbustcpmspeccodec)（它同时承载 UDP），
`Rtu` 只能配 [`ModbusRtuMSpecCodec`](../reference/modbus.md#modbusrtumspeccodec)，
`Ascii` 只能配 [`ModbusAsciiMSpecCodec`](../reference/modbus.md#modbusasciimspeccodec)。
不匹配时 [`IDeviceFactory`](../reference/core.md#idevicefactory) 抛 `InvalidOperationException`，
端口不会被打开。手工构造绕过了这道校验，所以上面这三对要自己对上。

## 3. 地址换算：40001 对应 4X / 0 {#3-地址换算40001-对应-4x-0}

样例从配置里拿到的是 1 基址的 `ReadStart`，换算成 [`AddressDescriptor`](../reference/core.md#addressdescriptor)：

```csharp
int readStart = 40001;
string area = (readStart / 10000) + "X";
int address = readStart % 10000 - 1;
```

`40001` → `4X` 区第 0 个寄存器。如果设备参数里 `AddressStartWithZero = false`，设备下发前会自己减 1 ——
那时配置里给的就是 1 基址的逻辑地址，不要再手减。

```csharp
AddressDescriptor readDescriptor = new()
{
    Id = $"read-{readStart}",
    Area = area,
    Address = address,
    DataType = DataType.UInt16,
    Count = 16,
};

ReadResult single = await readDevice.ReadAsync(new[] { readDescriptor });
```

`Count = 16` 是一次读 16 个寄存器：合并与数量上限由设备内部处理，见
[一次读一千个点位](read-a-thousand-points.md)。

## 4. 定时搬运，失败不中断 {#4-定时搬运失败不中断}

`PeriodicTimer` 是这套节奏最短的写法。每个搬运组独立 try/catch：一组失败不影响下一组，
也不结束进程。

```csharp
await readDevice.ConnectAsync();
await writeDevice.ConnectAsync();

using PeriodicTimer timer = new(TimeSpan.FromSeconds(10));

while (await timer.WaitForNextTickAsync())
{
    ReadResult moved = await readDevice.ReadAsync(new[] { readDescriptor });
    if (!moved.IsSuccess)
    {
        Console.WriteLine($"read failed: {moved.Error?.Code}");
        continue;
    }

    AddressDescriptor writeDescriptor = new()
    {
        Id = $"write-{readStart}",
        Area = area,
        Address = address,
        DataType = DataType.UInt16,
        Count = 16,
    };

    object values = moved.Values[readDescriptor.Id].RawValue
        ?? throw new InvalidOperationException("raw value missing");
    WriteResult write = await writeDevice.WriteAsync(new[] { new WriteRequest(writeDescriptor, values) });
    Console.WriteLine(write.IsSuccess ? "transferred 16 registers" : $"write failed: {write.Error?.Code}");
}
```

失败码怎么分流见 [从站离线时让告警而不是挂死](slave-offline-alert.md)。

## 5. 部署成 Windows 服务 {#5-部署成-windows-服务}

宿主用 `Microsoft.Extensions.Hosting.WindowsServices`：`UseWindowsService()` 让
`Host.CreateDefaultBuilder` 在服务模式下换掉工作目录与事件日志，`BackgroundService` 就是服务主体。

```bash
dotnet publish samples/ModbusTcpToRtu -c Release -r win-x64 --self-contained false
```

样例自带 `service.bat`，三条 `sc` 命令：删除旧服务、`sc create ... start= delayed-auto`、启动。
`delayed-auto` 让服务在开机后再等一会儿启动，避免和网络栈、串口驱动抢时序。

## 6. 协议级转发：TCP 从站接请求，RTU 总线拿数据 {#6-协议级转发tcp-从站接请求rtu-总线拿数据}

要让别的 TCP 主站直接连进来（而不是由本进程主动读），形态换成 TCP 从站 + 转发数据源：

```csharp
using Transport.Modbus.Server;

DataStore local = new();
ModbusTcpServer server = new(local, new ModbusTcpServerOptions { Port = 1502 });
await server.StartAsync();
```

[`ModbusTcpServer`](../reference/server.md#modbustcpserver) 收下的每个请求最终都落到
[`IModbusDataStore`](../reference/server.md#imodbusdatastore) 的区间原语上。把 `local` 换成一个
**转发实现**，请求就落到第 2 步那台 RTU 设备：四个区间读（`ReadCoils` / `ReadDiscreteInputs` /
`ReadInputRegisters` / `ReadHoldingRegisters`）走 `_rtu.ReadAsync`，两个区间写
（`WriteCoils` / `WriteHoldingRegisters`）走 `_rtu.WriteAsync`，其余成员（FIFO、文件记录、
设备标识、诊断）交给内层 [`DataStore`](../reference/server.md#datastore)。

代价是这个接口有 31 个成员 —— 转发类必须全实现。骨架：

```text
// 独立文件：RtuForwardingStore.cs（实现 IModbusDataStore，含类型声明，不能放进本页编译单元）
public sealed class RtuForwardingStore : IModbusDataStore
{
    private readonly DataStore _local = new();
    private readonly ModbusDevice _rtu;

    public RtuForwardingStore(ModbusDevice rtu) => _rtu = rtu;

    public ushort[] ReadHoldingRegisters(int startAddress, int count) =>
        ReadRegisters("4X", startAddress, count);

    public void WriteHoldingRegisters(int startAddress, ushort[] values) =>
        WriteRegisters("4X", startAddress, values);

    // ReadCoils / ReadDiscreteInputs / ReadInputRegisters / WriteCoils 同一样式，换 Area 即可。
    // 其余成员一律 => _local.Xxx(...)

    private ushort[] ReadRegisters(string area, int startAddress, int count)
    {
        AddressDescriptor descriptor = new()
        {
            Id = "forward", Area = area, Address = startAddress, Count = count,
        };

        ReadResult result = _rtu.ReadAsync(new[] { descriptor }).GetAwaiter().GetResult();
        if (!result.IsSuccess)
        {
            throw new TransportException(result.Error!.Code, result.Error.Message);
        }

        // Count == 1 交付标量，Count > 1 交付数组（DataValue.RawValue 的既有语义）。
        object raw = result.Values["forward"].RawValue;
        return count == 1 ? new[] { Convert.ToUInt16(raw) } : (ushort[])raw;
    }

    private void WriteRegisters(string area, int startAddress, ushort[] values)
    {
        AddressDescriptor descriptor = new()
        {
            Id = "forward", Area = area, Address = startAddress, Count = values.Length,
        };

        WriteResult result = _rtu.WriteAsync(new[] { new WriteRequest(descriptor, values) })
            .GetAwaiter().GetResult();
        if (!result.IsSuccess)
        {
            throw new TransportException(result.Error!.Code, result.Error.Message);
        }
    }
}
```

四件事必须知道：

- 转发方法在从站线程上是同步的，所以用 `GetAwaiter().GetResult()` 等异步读。串口一次只跑一个事务，
  这条路径不会并发抢端口；但别在 UI 线程上跑。
- 失败要抛 [`TransportException`](../reference/core.md#transportexception)，不要返回空数组 ——
  空数组会让主站把「设备离线」读成「值全是 0」。
- 一个 [`ModbusDevice`](../reference/modbus.md#modbusdevice) 绑一条 transport，[`ModbusTcpServer`](../reference/server.md#modbustcpserver) 允许多个客户端连接，所以转发到同一条
  RTU 总线的请求天然被串行化（[`FrameReader`](../reference/core.md#framereader) 的事务锁 + [`ComTransport`](../reference/core.md#comtransport) 的 IO 锁）。
- `RawValue` 的形状随 `Count` 变：`Count = 1` 是标量，`Count > 1` 是数组。转发层要自己抹平这个差别，
  否则主站读单个寄存器时会拿到 `InvalidCastException`。

## 下一步 {#下一步}

- 主站侧请求为什么能合并：[Learn · AddressMerger](../learn/advanced.md#addressmerger)。
- 从站的声明面怎么描述命令表：[Learn · Declaration surface](../learn/advanced.md#declaration-surface)。
- 三个 codec 的完整签名：[`Transport.Modbus` Reference](../reference/modbus.md)。
