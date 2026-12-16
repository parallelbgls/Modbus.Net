# 从站离线时让告警而不是挂死 {#从站离线时让告警而不是挂死}

从站不应答时，一次读在 `ReadTimeout` 内返回 `IsSuccess = false`，错误码是
[`ErrorCode`](../reference/core.md#errorcode)`.Timeout`（连接已经断了则是 `ConnectionLost`）。
进程不挂，调用方按码分级：告警、重连、或改点位。

## 前提 {#前提}

- 失败长什么样：[Learn · Error model](../learn/index.md#error-model)
- 超时是从哪一层冒出来的：[Learn · Transport](../learn/index.md#transport)
- 跨轮次的失败策略：[Learn · Scheduling](../learn/advanced.md#scheduling)

## 1. 先给超时一个数 {#1-先给超时一个数}

两个数决定一次离线读要等多久：连接超时与读超时。它们属于传输参数，不属于协议。

```csharp
using Transport;
using Transport.Configuration;
using Transport.Modbus;
using Transport.Modbus.Configuration;

ModbusDeviceParameters parameters = new()
{
    DeviceId = "slave-7",
    Name = "Slave 7",
    ConnectionType = ModbusConnectionType.Tcp,
    SlaveAddress = 7,
    TcpOptions = new TcpTransportOptions
    {
        Host = "192.168.1.20",
        Port = 502,
        ConnectTimeoutMs = 2000,
        ReadTimeoutMs = 1000,
    },
};
```

串口侧同名参数在 [`ComTransportOptions`](../reference/core.md#comtransportoptions)
（`ReadTimeoutMs` / `WriteTimeoutMs`，默认都是 3000）：

```csharp
ComTransportOptions comOptions = new()
{
    PortName = "COM3",
    BaudRate = 9600,
    ReadTimeoutMs = 800,
    WriteTimeoutMs = 800,
};
```

`ReadTimeoutMs` 就是「从站离线」的等待上界。定得比轮询间隔短，离线才不会把下一轮挤掉。

## 2. 按错误码分级 {#2-按错误码分级}

`ReadAsync` 不抛异常：所有失败都进 [`ReadResult`](../reference/core.md#readresult)`.Error`
（[`TransportError`](../reference/core.md#transporterror)）。`Error.Code` 而不是 `Message` 才是判据 ——
文案会随版本改。

| 错误码 | 现象 | 处置 |
|---|---|---|
| `InvalidParameter` | 区名不合法、`Count < 1`、位区叠 `BitAddress` | 没发帧。停读，改点位或参数 |
| `AddressOutOfRange` | 地址超出 `0..0xFFFF`（1 基址时 `1..0x10000`）、`BitAddress` 不在 `0..15` | 没发帧。改地址 |
| `Timeout` | 帧发出去了，`ReadTimeout` 内没回来 | 告警 + 有界重试；连续 N 次判离线 |
| `ConnectionLost` | 对端关闭 socket、串口 `IOException`、一帧读不满 | 断开重连再读，并告警 |
| `ConnectionFailed` | 没连上就发，或 connect 失败 | 先 `ConnectAsync`；查 IP、端口、端口占用 |
| `ProtocolError` | 从站回了异常应答（功能码置高位） | 别原样重试。按站内异常码改请求 |

```csharp
static string Classify(ReadResult result) => result.Error?.Code switch
{
    null => "ok",
    ErrorCode.Timeout => "offline-silent",
    ErrorCode.ConnectionLost => "link-lost",
    ErrorCode.ConnectionFailed => "not-connected",
    ErrorCode.ProtocolError => "rejected-by-slave",
    ErrorCode.InvalidParameter => "bad-request",
    ErrorCode.AddressOutOfRange => "bad-address",
    _ => "other",
};
```

`InvalidParameter` / `AddressOutOfRange` 在发帧前就失败了，`ProtocolError` 是从站明确拒了 ——
这三个重发同一帧只会重复失败，改请求才是处置。重试只对 `Timeout` / `ConnectionLost` /
`ConnectionFailed` 有意义。

## 3. 重试放在调用方，不放在设备里 {#3-重试放在调用方不放在设备里}

设备层**不重试**。[`ModbusDeviceParameters`](../reference/modbus.md#modbusdeviceparameters)`.MaxErrorCount`（默认 3）在
[`IConfigurationValidator`](../reference/core.md#iconfigurationvalidator) 里只被要求 ≥ 1，
没有任何代码拿它驱动重试 —— 一次 `ReadAsync` 就是一次事务。

调用方是唯一能按 [`ErrorCode`](../reference/core.md#errorcode) 分流的位置，有界重试写在这里：

```csharp
async Task<ReadResult> ReadWithRetryAsync(
    IDevice device,
    IReadOnlyList<AddressDescriptor> addresses,
    int attempts,
    int backoffMs,
    CancellationToken ct)
{
    ReadResult last = await device.ReadAsync(addresses, ct);
    for (int i = 1; i < attempts && !last.IsSuccess; i++)
    {
        if (last.Error?.Code is not (ErrorCode.Timeout or ErrorCode.ConnectionLost))
        {
            return last;
        }

        await Task.Delay(backoffMs * i, ct);
        last = await device.ReadAsync(addresses, ct);
    }

    return last;
}
```

跨轮次的失败交给调度器的失效策略。任务怎么注册、间隔怎么定、misfire 语义，
见 [给设备加按间隔轮询](interval-polling.md)；这里只说策略本身。

[`IFailurePolicy`](../reference/core.md#ifailurepolicy) 只在任务体抛异常时被调用。`ReadAsync` 返回失败
而不抛，所以 `PollDevice` 的默认任务体不会触发策略 —— 实测：设备不可达、连续 5 次 `ConnectionFailed`，
策略调用 0 次。要让策略工作，任务体自己抛，并且抛
[`TransportException`](../reference/core.md#transportexception)：它带 [`ErrorCode`](../reference/core.md#errorcode)，策略里还能看到码。

```csharp
using Transport.Scheduling;

static ScheduledWork ThrowOnFailure(IDevice device, IReadOnlyList<AddressDescriptor> points) =>
    new(
        "poll:slave-7",
        async ct =>
        {
            ReadResult result = await device.ReadAsync(points, ct);
            if (!result.IsSuccess)
            {
                throw new TransportException(result.Error!.Code, result.Error.Message);
            }
        },
        new IntervalTrigger(TimeSpan.FromSeconds(1)));
```

换成抛异常后，同样的错误每次都被策略看到，`consecutiveFailures` 逐次递增（实测 6 次执行对应 6 次调用，
最后一次计数 6）。

默认策略是 [`SkipFailurePolicy`](../reference/core.md#skipfailurepolicy)：跳过本次、不重试、
不影响下次触发时刻。要做到「连续失败 3 次就摘掉任务」，实现
[`IFailurePolicy`](../reference/core.md#ifailurepolicy) 并注册；它的签名是：

```csharp signature
FailureAction OnFailure(IScheduledWork work, Exception exception, int consecutiveFailures);
```

```text
// 独立文件：RemoveAfterFailures.cs
public sealed class RemoveAfterFailures : IFailurePolicy
{
    public FailureAction OnFailure(IScheduledWork work, Exception exception, int consecutiveFailures)
        => consecutiveFailures >= 3 ? FailureAction.Remove : FailureAction.Continue;
}
```

注册：`services.AddSingleton<IFailurePolicy>(new RemoveAfterFailures());`。`AddScheduling()` 用
`TryAddSingleton` 注册默认策略；你自己注册的那条才是解析结果。

这段是类型声明，不能放进本页的编译单元（编译单元是一个方法体），所以它按独立文件给你。

## 4. 串口：超时契约的实测边界 {#4-串口超时契约的实测边界}

三个 Modbus codec 都声明了语料帧长探针，所以主站收发走长度驱动的
[`FrameReader`](../reference/core.md#framereader) → `ReadExactAsync`：等满一整帧才返回，半帧不返回。
离线时拿到的是干净的 [`ErrorCode`](../reference/core.md#errorcode)`.Timeout`，不是半帧去解析出的错值。

逐方法的超时覆盖与错误码表在 [`ComTransport`](../reference/core.md#comtransport) 条目；为什么 Windows 上
不能直接 `await BaseStream.ReadAsync` 在 [Learn · Transport](../learn/index.md#transport)。

没有硬件要复现这条：[没有硬件也能测串口](no-hardware-serial-test.md)。

## 完整程序 {#完整程序}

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
    DeviceId = "slave-7",
    Name = "Slave 7",
    ConnectionType = ModbusConnectionType.Tcp,
    SlaveAddress = 7,
    TcpOptions = new TcpTransportOptions
    {
        Host = "192.168.1.20",
        Port = 502,
        ConnectTimeoutMs = 2000,
        ReadTimeoutMs = 1000,
    },
});

List<AddressDescriptor> points = new()
{
    new AddressDescriptor { Id = "temp", Area = "4X", Address = 0, DataType = DataType.UInt16 },
};

await device.ConnectAsync();

int consecutiveTimeouts = 0;
bool alerted = false;

for (int round = 0; round < 10; round++)
{
    ReadResult read = await device.ReadAsync(points);

    if (read.IsSuccess)
    {
        consecutiveTimeouts = 0;
        alerted = false;
        Console.WriteLine($"round {round}: temp={read.Values["temp"].RawValue}");
    }
    else if (read.Error?.Code == ErrorCode.ConnectionLost)
    {
        Console.WriteLine($"round {round}: link lost, reconnecting");
        await device.DisconnectAsync();
        await device.ConnectAsync();
    }
    else if (read.Error?.Code == ErrorCode.Timeout)
    {
        consecutiveTimeouts++;
        Console.WriteLine($"round {round}: timeout ({consecutiveTimeouts} in a row)");
        if (consecutiveTimeouts >= 3 && !alerted)
        {
            alerted = true;
            Console.WriteLine("ALERT: slave-7 offline");
        }
    }
    else
    {
        Console.WriteLine($"round {round}: give up on this request: {read.Error?.Code}");
        break;
    }

    await Task.Delay(1000);
}

await device.DisconnectAsync();
```

## 下一步 {#下一步}

- 让这段循环交给调度器跑，并靠策略处理失败：[Learn · Scheduling](../learn/advanced.md#scheduling)。
- 一次读一批点位、把请求数压下来：[一次读一千个点位](read-a-thousand-points.md)。
- 没有硬件也要复现这条超时：[Quick start · CLI](../quickstart/cli.md) 起一个从站模拟器。
