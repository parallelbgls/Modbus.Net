# Learn {#learn}

按顺序读，每节一个问题。第一段（本页）建立「一次读写」的全貌；[第二段](advanced.md)回头讲每个环节的深度。

## 学习图 {#学习图}

概念之间的依赖（A → B 表示 B 需要先懂 A）：

```text
一段（本页）
  Device → AddressDescriptor → Modbus area → DataValue → Error model
  Device → Transport → ProtocolCodec → Framing
  ProtocolCodec → MSpec corpus

二段（advanced.md）
  MSpec corpus → Compiled channel → CodeGen → Registry
  Device → AddressMerger → ConnectionPool → Serial flow control → Scheduling
  Configuration → DeviceFactory → Server → Declaration surface → Address window
```

## Device {#device}

**问题。** 现场有几十台设备，协议、端口、字节序各不相同。业务代码如果直接拼帧，
每换一台设备就要改一次调用方。

**概念。** [`IDevice`](../reference/core.md#idevice) 是所有设备的统一读写入口：给一组点位，拿回一组值。
协议差异在设备内部被吸收，调用方只面对「地址进、值出」。

```csharp signature
Task<ReadResult> ReadAsync(IEnumerable<AddressDescriptor> addresses, CancellationToken ct = default);
Task<WriteResult> WriteAsync(IEnumerable<WriteRequest> writes, CancellationToken ct = default);
```

**工作。** 见 [Quick start · 库 API](../quickstart/library.md)。

**解锁。** 读什么、怎么写地址，下一节。

## AddressDescriptor {#addressdescriptor}

**问题。** 「读 40001」这句话里混了三种信息：哪个区、第几个寄存器、按什么类型解释。
只传一个整数，迟早会在边界上出错。

**概念。** [`AddressDescriptor`](../reference/core.md#addressdescriptor) 把这三件事分开：
`Area`（`0X`/`1X`/`3X`/`4X`）、`Address`（区内偏移）、[`DataType`](../reference/core.md#datatype)（怎么解释字节）。
外加 `Id` 做结果键、`Scale`/`DecimalPlaces` 做工程量换算、`BitAddress` 做位寻址。

```csharp
using Transport;

AddressDescriptor temp = new()
{
    Id = "temp",
    Area = "4X",
    Address = 0,
    DataType = DataType.UInt16,
    Scale = 0.1,
};
```

**解锁。** `Area` 的取值不是自由字符串，见下一节。

## Modbus area {#modbus-area}

**问题。** Modbus 有四个地址空间，功能码各不同。把 `COIL`、`coil`、`HR` 都当别名接受，
等于允许客户把错地址静默读成「某个保持寄存器」——比失败更危险。

**概念。** 仓内只接受四个词法：`0X` 线圈、`1X` 离散输入、`3X` 输入寄存器、`4X` 保持寄存器。
大小写不敏感、忽略两端空白，**不接受任何别名**；非白名单输入按
[`ErrorCode`](../reference/core.md#errorcode)`.InvalidParameter` 失败，不发帧。

| Area | 读 | 写 | 地址单位 |
|---|---|---|---|
| `0X` | FC01 | FC05 / FC15 | 位 |
| `1X` | FC02 | — | 位 |
| `3X` | FC04 | — | 16 位寄存器 |
| `4X` | FC03 | FC06 / FC16 | 16 位寄存器 |

**解锁。** 读回来的值怎么表示，下一节。

## DataValue {#datavalue}

**问题。** 同一个寄存器，运维要看工程量（0.1 吨），调试要看线上原值（`0x0064`）。
只给一个数，总有一方要自己换算。

**概念。** [`DataValue`](../reference/core.md#datavalue) 同时给两样：`RawValue` 是线上原值，
`ScaledValue` 是按 `Scale` 换算后的工程量。`Descriptor` 回指点位定义，`Timestamp` 记录采集时刻。

**解锁。** 读失败时给什么，下一节。

## Error model {#error-model}

**问题。** 设备离线、超时、帧失步、从站回异常码 —— 这些都是「没读到」，
但处置不同：有的重试、有的告警、有的直接换设备。调用方需要机器可判的类型。

**概念。** 读/写返回 [`ReadResult`](../reference/core.md#readresult) / [`WriteResult`](../reference/core.md#writeresult)，
带 `IsSuccess` 与 [`TransportError`](../reference/core.md#transporterror)（含 [`ErrorCode`](../reference/core.md#errorcode)）。
超时是 `Timeout`、连接断开是 `ConnectionLost`、参数错是 `InvalidParameter`。

**工作。** 失败结果不带值：`Values` 为空，错误只在 `Error` 里。要让一部分点位先落地，把点位拆成多次 `ReadAsync`。

**解锁。** 值从哪来：下一节讲字节是怎么进出的。

## Transport {#transport}

**问题。** 同一条协议能跑在 TCP、UDP、串口上。编解码不该关心自己坐在哪种管道上。

**概念。** [`ITransport`](../reference/core.md#itransport) 只有收发：连接、发送、接收、精确读 N 字节、
容量上限。三种实现：[`TcpTransport`](../reference/core.md#tcptransport)、
[`UdpTransport`](../reference/core.md#udptransport)、[`ComTransport`](../reference/core.md#comtransport)。

**坑。** 串口的 `BaseStream.ReadAsync` 在 Windows 上既不认 `ReadTimeout` 也不认取消令牌，
对端静默时会永久挂住。[`ComTransport`](../reference/core.md#comtransport) 因此改成
`BytesToRead` 轮询 + 同步读，超时在发起读之前判定。

**解锁。** 字节到了，怎么知道一帧结束？下一节。

## ProtocolCodec {#protocolcodec}

**问题。** 字节流没有天然边界。Modbus TCP 有长度字段、RTU 按功能码定长、ASCII 有分隔符。
这段「切帧 + 编解码」的逻辑如果写在设备里，每加一种协议就改一次设备。

**概念。** [`IProtocolCodec`](../reference/core.md#iprotocolcodec) 负责请求编码、响应解码、帧边界判定。
设备只拼点位，不碰字节。编解码的实现由协议包提供：Modbus 的三个 codec 都是
[`MSpecProtocolCodec`](../reference/mspec.md#mspecprotocolcodec) 的派生类。

**解锁。** 帧边界的具体判定，下一节。

## Framing {#framing}

**问题。** 缓冲里可能只有半个帧。这时必须回答三件事：够判定了吗、整帧多长、这堆字节根本不是本协议吗。
答错一个，接收循环就会截断、重扫或活锁。

**概念。** [`GetFrameLength`](../reference/core.md#iprotocolcodec) 是三态返回值：正数是整帧长度、
`-1` 是「不够、继续等」、`-2` 是「这堆字节不是本协议」。Modbus 的帧长规则住在**语料**里（`ModbusTcpFraming` 等探针类型），
codec 只做三态映射 —— 帧长只有一处定义。

**解锁。** 下一个大问题：语料到底是什么。

## MSpec corpus {#mspec-corpus}

**问题。** 十几个 Modbus 功能码，每个的请求/响应字段、常量、校验各不相同。
手写编解码器意味着每加一个功能码就写一次字段拆分、写一次测试。

**概念。** 语料（`.mspec`）是 PLC4X 的 mspec 1.0 格式：用声明式语法描述报文结构、字段宽度、
常量、校验算法与成帧规则。本仓的 Modbus 语料是一份 `modbus.mspec`（rootType `ModbusADU`），
[`MSpecParser`](../reference/mspec.md#mspecparser) 解析成 AST，[`MSpecValidator`](../reference/mspec.md#mspecvalidator) 在构造期校验。看语料而不是猜协议，是这套库的第一原则。

**解锁。** 语料怎么变成可执行代码，[第二段](advanced.md#compiled-channel)继续。
