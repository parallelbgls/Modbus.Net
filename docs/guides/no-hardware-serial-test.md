# 没有硬件也能测串口 {#没有硬件也能测串口}

一台机器上跑一对虚拟串口，锁住两件事：对端静默时 [`ComTransport`](../reference/core.md#comtransport)
按 `ReadTimeout` 抛 `Timeout`；对端发满字节时精确读回。全程不需要真实 PLC，也不需要串口线。

## 前提 {#前提}

- 串口为什么不能用 `BaseStream.ReadAsync` 收数据：[Learn · Transport](../learn/index.md#transport)
- 帧长为什么必须精确读满：[Learn · Framing](../learn/index.md#framing)

## 1. 三条路，选一条 {#1-三条路选一条}

| 方式 | 在哪用 | 需要什么 |
|---|---|---|
| 仓内 `VirtualSerialPortPair` | 本仓测试工程 | 无 —— 进程内虚拟串口，随测试创建 |
| com0com | 自己的 Windows 机器 | 装一次驱动，配一对 `COM11` ↔ `COM12` |
| VSPD（Virtual Serial Port Driver） | 自己的 Windows 机器 | 商业软件，效果同上 |

三条路产出的都是「一对交叉连接的串口」：写进 `COM11` 的字节出现在 `COM12` 的接收缓冲里，反之亦然。

## 2. 仓内：`VirtualSerialPortPair` {#2-仓内-virtualserialportpair}

`tests/Transport.Core.Tests/VirtualSerialPortPair.cs` 在进程内造一对虚拟串口，默认名
`COM_A` / `COM_B`、9600-8-N-1、`ReadTimeout = 3000ms`。它把两个端口暴露成
[`ISerialPortContext`](../reference/core.md#iserialportcontext)（`PortA` / `PortB`）与原始流
（`RawPortA` / `RawPortB`）。

[`ComTransport`](../reference/core.md#comtransport) 接受 [`ISerialPortContext`](../reference/core.md#iserialportcontext) 的那个构造函数是 **internal**：它只对
`InternalsVisibleTo` 里的程序集可见（`Transport.Core.Tests` 就在名单上）。所以这段骨架必须放在
`tests/Transport.Core.Tests/`，不能放进产品工程：

```text
// 独立文件：tests/Transport.Core.Tests/ComTimeoutTests.cs
using Microsoft.Extensions.Logging.Abstractions;

public sealed class ComTimeoutTests
{
    [Fact]
    public async Task SilentPeer_ReadExactAsync_ThrowsTimeout()
    {
        using VirtualSerialPortPair pair = new(readTimeoutMs: 400);
        pair.Open();
        await using ComTransport port = new(pair.PortA, NullLogger<ComTransport>.Instance);
        await port.ConnectAsync();

        byte[] buffer = new byte[16];
        TransportException ex = await Assert.ThrowsAsync<TransportException>(
            () => port.ReadExactAsync(buffer, 5).AsTask());

        Assert.Equal(ErrorCode.Timeout, ex.ErrorCode);
    }

    [Fact]
    public async Task PartialFrame_ReadExactAsync_ThrowsTimeoutNotPartialResult()
    {
        using VirtualSerialPortPair pair = new(readTimeoutMs: 400);
        pair.Open();
        await using ComTransport port = new(pair.PortA, NullLogger<ComTransport>.Instance);
        await port.ConnectAsync();

        await pair.RawPortB.WriteAsync(new byte[] { 0x01, 0x03, 0x00 });

        byte[] buffer = new byte[16];
        TransportException ex = await Assert.ThrowsAsync<TransportException>(
            () => port.ReadExactAsync(buffer, 5).AsTask());

        Assert.Equal(ErrorCode.Timeout, ex.ErrorCode);
    }

    [Fact]
    public async Task FullFrame_ReadExactAsync_ReturnsCount()
    {
        using VirtualSerialPortPair pair = new(readTimeoutMs: 1000);
        pair.Open();
        await using ComTransport port = new(pair.PortA, NullLogger<ComTransport>.Instance);
        await port.ConnectAsync();

        await pair.RawPortB.WriteAsync(new byte[] { 0x01, 0x03, 0x02, 0x00, 0x64 });

        byte[] buffer = new byte[16];
        int read = await port.ReadExactAsync(buffer, 5);

        Assert.Equal(5, read);
    }
}
```

这三条的等价程序实测过（400ms 静默 → `Timeout` 422ms；先给 3 字节再等 5 字节 →
`Timeout` 416ms；对端发满 5 字节 → 返回 `5`，内容 `0103020064`）。仓内另有两个回归锁，
`ReceiveAsync_WhenNoDataArrives_ShouldThrowTimeoutWithinReadTimeout` 与
`ReadExactAsync_WhenNoDataArrives_ShouldThrowTimeoutWithinReadTimeout`。

## 3. 自己的机器：com0com 或 VSPD {#3-自己的机器com0com-或-vspd}

装好虚拟串口驱动、配一对 `COM11` ↔ `COM12`，然后只用公开 API —— 两个 [`ComTransport`](../reference/core.md#comtransport)
各自绑一个端口，一个当主站、一个当对端：

```csharp standalone
using System.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Transport;
using Transport.Configuration;

await using ComTransport master = new(
    new ComTransportOptions { PortName = "COM11", BaudRate = 9600, ReadTimeoutMs = 400 },
    NullLogger<ComTransport>.Instance);

await using ComTransport peer = new(
    new ComTransportOptions { PortName = "COM12", BaudRate = 9600, ReadTimeoutMs = 400 },
    NullLogger<ComTransport>.Instance);

await master.ConnectAsync();
await peer.ConnectAsync();

byte[] buffer = new byte[16];

// ① 对端沉默：ReadTimeout 到点即 Timeout
Stopwatch clock = Stopwatch.StartNew();
try
{
    await master.ReadExactAsync(buffer, 5);
    Console.WriteLine("no timeout — 对端不是沉默的，检查虚拟串口对是否交叉连接");
}
catch (TransportException ex)
{
    clock.Stop();
    Console.WriteLine($"{ex.ErrorCode} after {clock.ElapsedMilliseconds}ms");
}

// ② 对端发满 5 字节：精确读回
await peer.SendAsync(new byte[] { 0x01, 0x03, 0x02, 0x00, 0x64 }.AsSpan());
int read = await master.ReadExactAsync(buffer, 5);
Console.WriteLine($"{read} bytes: {Convert.ToHexString(buffer, 0, read)}");
```

期望输出两行：`Timeout after 4xx ms` 与 `5 bytes: 0103020064`。`ReadExactAsync` 的完整错误码表在
[`ComTransport`](../reference/core.md#comtransport) 条目里，不在这里重抄。

## 4. 断言写什么 {#4-断言写什么}

静默与半帧都必须是 `ErrorCode.Timeout`，不是「读到多少算多少」：半帧去解析会得到错值，
比失败更难查。

| 场景 | 期望 |
|---|---|
| 对端一个字节都不发 | [`TransportException`](../reference/core.md#transportexception)，[`ErrorCode`](../reference/core.md#errorcode)`.Timeout` |
| 只收到 `count` 的一部分 | 同上 —— 部分数据不构成帧 |
| 收满 `count` | 返回 `count`，缓冲前 `count` 字节是有效数据 |
| 等字节期间串口被关 | `ErrorCode.ConnectionLost` |

## 5. 两个坑 {#5-两个坑}

- **`ReadTimeout` 与轮询间隔要成对定。** 一个离线从站会把整轮读的时间吃满 `ReadTimeout`；
  两参数的配法见 [从站离线时让告警而不是挂死](slave-offline-alert.md)。
- **不要用 `BaseStream.ReadAsync` 做自己的封装。** Windows 上它既不认 `ReadTimeout`
  也不认取消令牌；机理与实测记录在 [Learn · Transport](../learn/index.md#transport)。
  [`ComTransport`](../reference/core.md#comtransport) 的两个读方法已经绕开它。

## 下一步 {#下一步}

- 串口离线时怎么分级处置：[从站离线时让告警而不是挂死](slave-offline-alert.md)
- 用命令行从站当对端做端到端自检：[Quick start · CLI](../quickstart/cli.md)
- 串口全部错误码：[`ComTransport` Reference](../reference/core.md#comtransport)
