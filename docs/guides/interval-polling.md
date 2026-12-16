# 给设备加按间隔轮询 {#给设备加按间隔轮询}

进程启动后按固定间隔读一批点位。上一次读没回来时不叠发；进程挂起后醒来，错过的触发点直接跳过，
不补跑。

## 前提 {#前提}

- 调度为什么是拉式、任务为什么不重入：[Learn · Scheduling](../learn/advanced.md#scheduling)
- 读失败为什么走返回值而不是异常：[Learn · Error model](../learn/index.md#error-model)
- 设备与点位长什么样：[Learn · Device](../learn/index.md#device)

## 1. 注册调度抽象 {#1-注册调度抽象}

`services.AddScheduling()` 注册三件东西：调度器（[`IWorkScheduler`](../reference/core.md#iworkscheduler)，
默认实现 [`WorkScheduler`](../reference/core.md#workscheduler)）、失败策略
（[`IFailurePolicy`](../reference/core.md#ifailurepolicy)，默认 [`SkipFailurePolicy`](../reference/core.md#skipfailurepolicy)）、
时钟（`TimeProvider`，默认系统时钟）。三者都走 `TryAddSingleton`：容器里已有实现时不再加默认那条，你自己 `AddSingleton` 的生效。

```csharp
using Microsoft.Extensions.DependencyInjection;
using Transport;
using Transport.Configuration;
using Transport.Modbus;
using Transport.Modbus.Configuration;
using Transport.Scheduling;

ServiceCollection services = new();
services.AddLogging();
services.AddModbusTcp();
services.AddScheduling();

await using ServiceProvider provider = services.BuildServiceProvider();
IWorkScheduler scheduler = provider.GetRequiredService<IWorkScheduler>();
```

## 2. 把一次读包成任务 {#2-把一次读包成任务}

任务是 [`IScheduledWork`](../reference/core.md#ischeduledwork)：名字、触发器、执行体。
包一次设备读用 [`ScheduledWork`](../reference/core.md#scheduledwork)`.PollDevice`：

```csharp
IDeviceFactory factory = provider.GetRequiredService<IDeviceFactory>();

await using IDevice device = await factory.CreateDeviceAsync(new ModbusDeviceParameters
{
    DeviceId = "line-1",
    Name = "Line 1",
    ConnectionType = ModbusConnectionType.Tcp,
    SlaveAddress = 1,
    TcpOptions = new TcpTransportOptions { Host = "192.168.1.10", Port = 502, ReadTimeoutMs = 1000 },
});

List<AddressDescriptor> points = new()
{
    new AddressDescriptor { Id = "temp", Area = "4X", Address = 0, DataType = DataType.UInt16 },
    new AddressDescriptor { Id = "pressure", Area = "4X", Address = 1, DataType = DataType.UInt16 },
};

IScheduledWork poll = ScheduledWork.PollDevice(
    device,
    points,
    new IntervalTrigger(TimeSpan.FromSeconds(1)),
    "poll:line-1");
```

`PollDevice` 的执行体就是 `device.ReadAsync(points, ct)`。读失败时它**不抛**：
`ReadResult.IsSuccess == false` 被当作一次正常完成，失败策略看不到它。要让策略介入，
任务体自己抛，见第 7 步。

## 3. 起停 {#3-起停}

```csharp
scheduler.Register(poll);
scheduler.Start();

await Task.Delay(TimeSpan.FromSeconds(5));

await scheduler.StopAsync();
```

三条硬性行为：

- 同名任务不能注册两次，第二次 `Register` 抛 `ArgumentException`。
- 调度器已经在跑时 `Register` 立即启动这条任务的循环；没跑时随下一次 `Start()` 启动。
- `StopAsync()` 取消全部循环并等它们收尾。`Stop()` 只取消、不等，进程退出前用前者。

## 4. 间隔与首次触发 {#4-间隔与首次触发}

[`IntervalTrigger`](../reference/core.md#intervaltrigger) 把越界的间隔 clamp 到固定区间，构造不抛异常。
边界值在它自己的条目里，这里只给实测：给 10ms 得 50ms，给 5 分钟得 60000ms。

首次触发默认**立即**（`initialDelay` 为零）：第一次 `GetNextOccurrence` 返回 `now` 本身。
要给设备留启动时间，传 `initialDelay`：

```csharp
IntervalTrigger warmup = new(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(5), DriftPolicy.FixedDelay);
DateTimeOffset firstDue = warmup.GetNextOccurrence(DateTimeOffset.UtcNow).Value;
Console.WriteLine($"首次触发在 5 秒后：{firstDue:HH:mm:ss}");
```

## 5. 漂移策略决定「按什么节奏」 {#5-漂移策略决定按什么节奏}

[`DriftPolicy`](../reference/core.md#driftpolicy) 两个值，默认 `FixedDelay`：

| 策略 | 节奏 | 慢设备时 |
|---|---|---|
| `FixedDelay`（默认） | 上次执行**完成**后再计间隔 | 实际周期 = 执行时长 + 间隔，不堆积 |
| `FixedRate` | 按预定时刻表（锚点 + n × 间隔） | 错过的时刻跳过并计入 `SkippedOccurrences` |

`FixedDelay` 的实际周期可以直接算：间隔 1 秒、任务体跑 300ms，那么下一次触发在
`0.3s + 1s = 1.3s`（实测：首次 `10:00:00.000`，体耗时 300ms 后返回 `10:00:01.300`）。
轮询设备的默认选择就是它 —— 设备慢的时候不能让请求越积越多。

`FixedRate` 适合「必须按整点/整秒对齐」的场合。间隔 100ms 时在 350ms 处再问一次，
返回的预定时刻是 400ms，`SkippedOccurrences` = 3（100 / 200 / 300 三个时刻被跨过）。

## 6. misfire 语义：错过就跳过 {#6-misfire-语义错过就跳过}

misfire 的定义在 [Learn · Scheduling](../learn/advanced.md#scheduling)，这一节是它在轮询里的样子。

调度器每个任务一个循环，循环里串行 `await` 执行体。因此同一任务**不可能重入**，执行期间到点的
触发按 misfire 处理：跳过，不排队补跑。

实测（间隔 100ms、任务体 350ms、跑 1.1 秒）：执行 `3` 次，`SkippedOccurrences = 7`，
重入 `0` 次。要自查这条语义，把 `SkippedOccurrences` 记进日志即可。

```csharp
IntervalTrigger strict = new(TimeSpan.FromMilliseconds(100), TimeSpan.Zero, DriftPolicy.FixedRate);
Console.WriteLine($"clamp 后间隔 {strict.Interval.TotalMilliseconds}ms，已跳过 {strict.SkippedOccurrences} 次");
```

## 7. 失败策略只在抛异常时介入 {#7-失败策略只在抛异常时介入}

`ReadAsync` 把失败放进返回值，所以 `PollDevice` 的默认任务体永远不会触发
[`IFailurePolicy`](../reference/core.md#ifailurepolicy)：设备不可达也只是「这一轮没读到」，任务继续按间隔跑。

要让策略介入，任务体自己抛 [`TransportException`](../reference/core.md#transportexception)（它带 [`ErrorCode`](../reference/core.md#errorcode)）。
两种做法的取舍、策略实现与实测数据在 [从站离线时让告警而不是挂死](slave-offline-alert.md)。

## 8. 停掉失败的循环 {#8-停掉失败的循环}

让一条任务停止有两条路：策略返回 [`FailureAction`](../reference/core.md#failureaction)`.Remove`，
或运行中调 `Remove(name)`。两条都只结束该任务的循环，其余任务照常跑。

```csharp
bool removed = scheduler.Remove("poll:line-1");
Console.WriteLine($"removed={removed}，剩余任务：{string.Join(",", scheduler.WorkNames)}");
```

## 完整程序 {#完整程序}

```csharp standalone
using Microsoft.Extensions.DependencyInjection;
using Transport;
using Transport.Configuration;
using Transport.Modbus;
using Transport.Modbus.Configuration;
using Transport.Scheduling;

ServiceCollection services = new();
services.AddLogging();
services.AddModbusTcp();
services.AddScheduling();

await using ServiceProvider provider = services.BuildServiceProvider();
IDeviceFactory factory = provider.GetRequiredService<IDeviceFactory>();
IWorkScheduler scheduler = provider.GetRequiredService<IWorkScheduler>();

await using IDevice device = await factory.CreateDeviceAsync(new ModbusDeviceParameters
{
    DeviceId = "line-1",
    Name = "Line 1",
    ConnectionType = ModbusConnectionType.Tcp,
    SlaveAddress = 1,
    TcpOptions = new TcpTransportOptions { Host = "192.168.1.10", Port = 502, ReadTimeoutMs = 1000 },
});

List<AddressDescriptor> points = new()
{
    new AddressDescriptor { Id = "temp", Area = "4X", Address = 0, DataType = DataType.UInt16 },
};

await device.ConnectAsync();

IntervalTrigger every = new(TimeSpan.FromSeconds(1));
scheduler.Register(ScheduledWork.PollDevice(device, points, every, "poll:line-1"));
scheduler.Start();

await Task.Delay(TimeSpan.FromSeconds(5));

await scheduler.StopAsync();
Console.WriteLine($"停了。触发间隔 {every.Interval.TotalSeconds}s，跳过 {every.SkippedOccurrences} 次");
await device.DisconnectAsync();
```

## 下一步 {#下一步}

- 失败怎么分级、策略怎么写：[从站离线时让告警而不是挂死](slave-offline-alert.md)
- 一个间隔里读一千个点位要几次请求：[一次读一千个点位](read-a-thousand-points.md)
- 调度器的完整签名：[`Transport.Core` Reference](../reference/core.md)
