# Reference · Transport.Modbus {#reference-transportmodbus}

`Transport.Modbus` —— Modbus TCP/RTU/ASCII 主站。

回到 [Learn · ProtocolCodec](../learn/index.md#protocolcodec)。

## 命名空间 Transport.Modbus {#命名空间-transportmodbus}

Modbus 设备面。

### IModbusRawFrameCodec {#imodbusrawframecodec}

```csharp signature
public interface IModbusRawFrameCodec
byte[] WrapPdu(ReadOnlySpan<byte> pdu, byte slaveAddress);
ModbusRawResponse UnwrapPdu(ReadOnlySpan<byte> requestFrame, ReadOnlySpan<byte> responseFrame);
```

任意 PDU 的框架层：把一条原始 PDU 包成完整 ADU，再从响应 ADU 里剥出 PDU。声明见 `src/protocols/Modbus/Transport.Modbus/ModbusRawFrames.cs`。

- `WrapPdu(pdu, slaveAddress)`：`pdu` 是功能码起始的 PDU，长度 1–253 字节；`slaveAddress` 在 TCP 上是 MBAP 的 unitId。返回可直接写传输层的完整 ADU（TCP 加 MBAP、RTU 加 CRC16、ASCII 加 LRC 与 hex 包装）。长度非法抛 `TransportException`（`InvalidParameter`）。
- `UnwrapPdu(requestFrame, responseFrame)`：校验帧长下界、地址/单元号配对、事务号（TCP）与校验和，剥出响应 PDU。结构不符抛 `TransportException`（`InvalidFrame`）；CRC/LRC 失配抛 `TransportException`（`ChecksumMismatch`）。
- 返回 [`ModbusRawResponse`](#modbusrawresponse)：完整 ADU + 剥出的 PDU，异常位与异常码已解析好。

raw 通道**不经过 MSpec 解码**，响应 PDU 原样交给调用方。用途是覆盖类型化入口没有的功能码（FC07/08/0B/0C/11/18/20/21/2B 等），入口是 `ModbusDevice.TransceiveRawAsync`。

概念：[Learn · ProtocolCodec](../learn/index.md#protocolcodec)。

### ModbusDevice {#modbusdevice}

```csharp signature
public class ModbusDevice : IDevice
public ModbusDevice(
public virtual async Task ConnectAsync(CancellationToken ct = default)
public async Task<ReadResult> ReadAsync(IEnumerable<AddressDescriptor> addresses, CancellationToken ct = default)
public async Task<WriteResult> WriteAsync(IEnumerable<WriteRequest> writes, CancellationToken ct = default)
public async Task<ModbusRawResponse> TransceiveRawAsync(ReadOnlyMemory<byte> pdu, CancellationToken ct = default)
public async Task<bool> MaskWriteRegisterAsync(
public async Task<ushort[]> ReadWriteMultipleRegistersAsync(
```

Modbus 主站设备：[`IDevice`](../reference/core.md#idevice) 的实现，吸收 Modbus 的区、功能码、字节序与成帧差异。声明见 `src/protocols/Modbus/Transport.Modbus/ModbusDevice.cs`。

构造参数（`ModbusDevice(deviceId, name, transport, codec, logger, addressMerger = null, slaveAddress = 1, endian = BigEndianLsb, splitOversizedReads = false, registerReadBatchLength = 125, dataFormat = null, addressStartWithZero = true)`）：

| 参数 | 含义 |
|---|---|
| `deviceId`、`name` | 设备身份，`null` 抛 `ArgumentNullException` |
| `transport` | 传输层（TCP/UDP/串口），`null` 抛 `ArgumentNullException` |
| `codec` | 三个 Modbus codec 之一；`SupportsLengthDrivenFraming` 为 `true` 时走长度驱动收发 |
| `addressMerger` | 地址合并策略，省略取 `AutoAddressMerger.Default` |
| `slaveAddress` | 从站地址，默认 1 |
| `endian` | 字节序，默认 `BigEndianLsb`；只在没给 `dataFormat` 时用来推导字序 |
| `splitOversizedReads` | 单次读超协议上限（位区 2000 / 寄存器区 125）时是否自动分片，默认 `false` = 失败且不发帧 |
| `registerReadBatchLength` | 寄存器区分批长度，构造时 clamp 到 `[1, 125]`，只能收紧不能放宽 |
| `dataFormat` | 显式字序（ABCD / BADC / CDAB / DCBA），优先于 `endian` |
| `addressStartWithZero` | `true` = 地址原样上线；`false` = 1 基址，下发前减 1 |

方法的行为：

- `ReadAsync`：校验区名与量程 → 合并 → 逐计划收发 → 按点位切片。空列表返回成功的空结果。**不抛异常**：地址错误与传输错误都收进 [`ReadResult.Error`](../reference/core.md#readresult)（`InvalidParameter`、`AddressOutOfRange`、`DataTypeNotSupported`、`ProtocolError`、`Timeout`…）。
- `WriteAsync`：先全量校验（区名、量程、是否可写），有一个非法就整批失败且不发帧。`4X` + `Bool` + `Count=1` 走 FC03 读-改-写回，其余走 FC05/FC06/FC15/FC16。**不抛异常**，错误进 [`WriteResult.Error`](../reference/core.md#writeresult)。
- `TransceiveRawAsync(pdu, ct)`：发一条原始 PDU（1..253 字节，功能码起始），返回剥壳后的响应 PDU 与线上原样 ADU。抛 [`TransportException`](../reference/core.md#transportexception)：`InvalidParameter`（PDU 长度非法）、`InvalidFrame`（结构/配对号/功能码回显不符）、`ChecksumMismatch`（CRC/LRC 失配）、`UnsupportedFunction`（codec 未实现 `IModbusRawFrameCodec`）。
- `MaskWriteRegisterAsync(address, andMask, orMask, ct)`：掩码写（功能码 `0x16`），目标值 = `(当前值 AND andMask) OR (orMask AND NOT andMask)`。抛 `TransportException`：设备回异常应答（`ProtocolError`）或回显与请求不符（`InvalidFrame`）。
- `ReadWriteMultipleRegistersAsync(readAddress, readQuantity, writeAddress, writeValues, ct)`：FC23 一次事务内先写后读。抛 `TransportException`：`InvalidParameter`（读不在 1..125、写不在 1..121）、`ProtocolError`（异常应答）、`DataLengthMismatch`（响应字节数与读数量不符）。
- `ConnectAsync` / `DisconnectAsync`：转调传输层；已释放抛 `ObjectDisposedException`。

概念：[Learn · Device](../learn/index.md#device)。

### ModbusProtocolLimits {#modbusprotocollimits}

```csharp signature
public static class ModbusProtocolLimits
public const int MaxBitReadQuantity = 2000;
public const int MaxRegisterReadQuantity = 125;
public static bool IsBitArea(string area) => area.ToUpperInvariant() is "0X" or "1X";
public static int GetMaxReadQuantity(string area) =>
```

Modbus 请求侧数量上限的**单一来源**，客户端裁剪与服务端校验共用（不在两处各写一份字面量）。声明见 `src/protocols/Modbus/Transport.Modbus/ModbusProtocolLimits.cs`。

- `MaxBitReadQuantity = 2000`：位区（`0X`/`1X`，FC01/FC02）单次最大位数。
- `MaxRegisterReadQuantity = 125`：寄存器区（`3X`/`4X`，FC03/FC04）单次最大寄存器数。
- `IsBitArea(area)`：大小写不敏感的 `0X`/`1X` 判定；其余（含未知区）按寄存器区处理，与 Device 的功能码映射一致。
- `GetMaxReadQuantity(area)`：按区返回 2000 或 125。

超限请求在线上非法：从站按 Illegal Data Value 拒绝，或者更糟 —— 静默截断。所以客户端必须在组帧前就把读取计划裁到上限内。

```csharp
using Transport.Modbus;

int maxWords4X = ModbusProtocolLimits.GetMaxReadQuantity("4X");   // 125
bool coilsAreBitArea = ModbusProtocolLimits.IsBitArea("0X");       // true
```

概念：[Learn · Modbus area](../learn/index.md#modbus-area)。

### ModbusRawResponse {#modbusrawresponse}

```csharp signature
public sealed class ModbusRawResponse
public ModbusRawResponse(byte[] frame, byte[] pdu)
public byte[] Frame { get; }
public byte[] Pdu { get; }
public byte FunctionCode { get; }
public bool IsException { get; }
public byte ExceptionCode { get; }
```

raw 通道的响应：完整 ADU + 剥出的 PDU + 预解析的异常位。声明见 `src/protocols/Modbus/Transport.Modbus/ModbusRawFrames.cs`。

- `ModbusRawResponse(frame, pdu)`：`frame` 或 `pdu` 为 null 抛 `ArgumentNullException`；`pdu` 长度 0（没有功能码字节）抛 `ArgumentException`。一般只由 codec 的 `UnwrapPdu` 调用。
- `Frame` / `Pdu`：都是 **owned 副本**，可以长期持有；`Pdu` 首字节是功能码，异常响应带 `0x80` 位。
- `FunctionCode`：去掉异常位（`& 0x7F`）后的功能码。
- `IsException`：`pdu[0] & 0x80 != 0`。
- `ExceptionCode`：异常码；非异常响应恒为 0，异常响应缺第二个字节时也是 0。

调用方应先看 `IsException` 再读 `ExceptionCode`，不要把「非异常响应的 0」当成异常码 0 使用（规范里没有 0 号异常码）。

概念：[Learn · ProtocolCodec](../learn/index.md#protocolcodec)。

### ModbusServiceCollectionExtensions {#modbusservicecollectionextensions}

```csharp signature
public static partial class ModbusServiceCollectionExtensions
public static IServiceCollection AddModbus(this IServiceCollection services)
public static IServiceCollection AddModbusTcp(this IServiceCollection services)
public static IServiceCollection AddModbusRtu(this IServiceCollection services)
public static IServiceCollection AddModbusAscii(this IServiceCollection services)
```

Modbus 的 DI 入口，两种注册语义。声明见 `src/protocols/Modbus/Transport.Modbus/ModbusServiceCollectionExtensions.cs`。

- `AddModbus()`：设备管线 + **默认** TCP/MBAP codec；用 `TryAddSingleton<IProtocolCodec, ModbusTcpMSpecCodec>`，不覆盖调用方已显式选择的 codec。
- `AddModbusTcp()` / `AddModbusRtu()` / `AddModbusAscii()`：设备管线 + **显式** codec；先 `RemoveAll<IProtocolCodec>()` 再 `AddSingleton`，所以「后调用的显式变体赢」，且每个变体都能单独调用（不依赖先调 `AddModbus()`）。
- 管线（`AddModbusPipeline`）= `AddAutoAddressMerger()` + `TryAddTransient<ModbusDevice>()` + `TryAddEnumerable` 注册 `ModbusDeviceProtocolRegistrar`；全部幂等，重复调用只留一份。
- `ModbusDeviceProtocolRegistrar.Register` 先挂 `RegisterParameterParser`（`JsonElement` 通道，用 `DeviceParameterJson.Options` 收字符串与数字枚举）与 `RegisterCreator`，容器里装配了配置系统时再向 [`IDeviceParameterBinder`](core.md#ideviceparameterbinder) 登记 `ModbusDeviceParameters` 类型 —— 配置驱动加载走节绑定。
- 设备创建时 fail-fast：codec 形态承载不了设备的 `ConnectionType` → 抛 `InvalidOperationException`（消息点名该用哪个 `AddModbus*`），且发生在选传输、开端口之前。非 Modbus 家族的 `IProtocolCodec` 不参与这项校验。

`IProtocolCodec` 在容器里只有一个槽位：同一容器混装多协议时，显式变体调用会把「最后一次调用者」作为最终的 codec。

```csharp
using Microsoft.Extensions.DependencyInjection;
using Transport.Modbus;

ServiceCollection modbusServices = new();
modbusServices.AddModbusRtu();   // 显式选 RTU：清掉默认 TCP codec 后注册
```

概念：[Learn · Configuration](../learn/advanced.md#configuration)。

## 命名空间 Transport.Modbus.Codec {#命名空间-transportmodbuscodec}

Modbus 编解码。

### ModbusAsciiMSpecCodec {#modbusasciimspeccodec}

```csharp signature
public class ModbusAsciiMSpecCodec : ModbusRtuMSpecCodec
public ModbusAsciiMSpecCodec()
public virtual bool SupportsConnectionType(ModbusConnectionType connectionType) =>
public override byte[] WrapPdu(ReadOnlySpan<byte> pdu, byte slaveAddress)
public override ModbusRawResponse UnwrapPdu(ReadOnlySpan<byte> requestFrame, ReadOnlySpan<byte> responseFrame)
```

Modbus ASCII 编解码：`:` + hex(站号 + PDU + LRC) + CRLF。声明见 `src/protocols/Modbus/Transport.Modbus/Codec/ModbusAsciiMSpecCodec.cs`。

- 无参构造：协议名 `ModbusAscii`，语料根类型同为 `ModbusADU`（ASCII 判别值）。
- `SupportsConnectionType`：只有 `Ascii` 返回 `true`。
- `WrapPdu(pdu, slaveAddress)`：拼二进制 ADU（站号 + PDU + LRC），再整体 hex 编码。LRC = 各字节和的二补数。
- `UnwrapPdu(requestFrame, responseFrame)`：校验 `:` 起始、CRLF 结尾、hex 合法性、站号配对与 LRC，抛 `TransportException`：`InvalidFrame`（包装/hex/站号）、`ChecksumMismatch`（LRC）。

ASCII 是文本协议，所以帧长规则与 RTU 的二进制功能码表无关：语料 `ModbusAsciiFraming` 用「起始 `:` 到 CRLF **之后**」定总长，含分隔符，否则下一轮会把 CRLF 当新帧头。

概念：[Learn · ProtocolCodec](../learn/index.md#protocolcodec)。

### ModbusRtuMSpecCodec {#modbusrtumspeccodec}

```csharp signature
public class ModbusRtuMSpecCodec : MSpecProtocolCodec, IModbusRawFrameCodec
public ModbusRtuMSpecCodec()
public virtual byte[] WrapPdu(ReadOnlySpan<byte> pdu, byte slaveAddress)
public virtual ModbusRawResponse UnwrapPdu(ReadOnlySpan<byte> requestFrame, ReadOnlySpan<byte> responseFrame)
public virtual bool SupportsConnectionType(ModbusConnectionType connectionType) =>
```

Modbus RTU 编解码：站号 + PDU + CRC16/MODBUS。声明见 `src/protocols/Modbus/Transport.Modbus/Codec/ModbusRtuMSpecCodec.cs`。

- 无参构造：解析仓内 `modbus.mspec`，根类型 `ModbusADU`，协议名 `ModbusRtu`；同时把 CRC 计算绑到生成代码的编码通道。
- `SupportsConnectionType`：只有 `Rtu` 返回 `true`。
- `WrapPdu(pdu, slaveAddress)`：拼站号 + PDU + CRC（低字节先发）。PDU 非法抛 `TransportException`（`InvalidParameter`）。
- `UnwrapPdu(requestFrame, responseFrame)`：校验最小长度、`ModbusRawFrame.MaxAduSize` 上界、站号配对与 CRC，抛 `TransportException`：`InvalidFrame`（长度/站号）、`ChecksumMismatch`（CRC）。

`Decode` 用校验和做方向判别：先按响应方向解，CRC 不符再按请求方向解一次，两次都失败返回错误响应而不是抛异常。帧长规则在语料 `ModbusRtuFraming`（按功能码分表），CRC 不在成帧阶段校验。

TCP 与 ASCII 变体都继承本类，只覆写 `DriverTypeValue`、`AduCaseName`、`FrameLengthTypeName` 与 `MinimumHeaderSize`。

概念：[Learn · ProtocolCodec](../learn/index.md#protocolcodec)。

### ModbusTcpMSpecCodec {#modbustcpmspeccodec}

```csharp signature
public class ModbusTcpMSpecCodec : ModbusRtuMSpecCodec
public override byte[] Encode(ProtocolRequest request)
public override ProtocolResponse Decode(byte[] data)
public override int MinimumHeaderSize => 6;
public override bool SupportsConnectionType(ModbusConnectionType connectionType) =>
public virtual byte[] WrapPdu(ReadOnlySpan<byte> pdu, byte slaveAddress)
public override ModbusRawResponse UnwrapPdu(ReadOnlySpan<byte> requestFrame, ReadOnlySpan<byte> responseFrame)
```

Modbus TCP（含 UDP）编解码：MBAP 头 + PDU，无校验字段。声明见 `src/protocols/Modbus/Transport.Modbus/Codec/ModbusTcpMSpecCodec.cs`。

- `MinimumHeaderSize` = 6：判帧长只需要 MBAP 头，与最小完整帧 7 差 1。
- `SupportsConnectionType`：`Tcp`、`Udp` 返回 `true`，其余 `false`。
- `WrapPdu(pdu, slaveAddress)`：包 `事务号 / 协议号 0x0000 / 长度 = PDU+1 / unitId`。PDU 长度非法抛 `TransportException`（`InvalidParameter`）。
- `UnwrapPdu(requestFrame, responseFrame)`：校验帧长下界、协议号、MBAP 长度字段、事务号配对、unitId 配对，任一不符抛 `TransportException`（`InvalidFrame`）。

事务号由内部计数器单调递增，类型化 `Encode` 与 `WrapPdu` 共用同一个计数器，两条路径不会重号。帧长规则住在语料 `ModbusTcpFraming` 里（总长 = `length + 6`，上界 260、下界 7），codec 只做三态映射。

```csharp
using Transport.Modbus;
using Transport.Modbus.Codec;

ModbusTcpMSpecCodec tcpCodec = new();
byte[] readPdu = { 0x03, 0x00, 0x00, 0x00, 0x01 };
byte[] adu = tcpCodec.WrapPdu(readPdu, slaveAddress: 1);
ModbusRawResponse unwrapped = tcpCodec.UnwrapPdu(adu, adu);
```

概念：[Learn · ProtocolCodec](../learn/index.md#protocolcodec)。

## 命名空间 Transport.Modbus.Configuration {#命名空间-transportmodbusconfiguration}

Modbus 设备参数。

### ModbusConnectionType {#modbusconnectiontype}

```csharp signature
public enum ModbusConnectionType
```

设备声明的连接形态。声明见 `src/protocols/Modbus/Transport.Modbus/Configuration/ModbusConnectionType.cs`。

成员：`Tcp`、`Rtu`、`Ascii`、`Udp`。

取值决定两件事：建哪种传输（`Tcp`/`Udp` 走 [`TcpTransport`](../reference/core.md#tcptransport)/[`UdpTransport`](../reference/core.md#udptransport)，`Rtu`/`Ascii` 走 [`ComTransport`](../reference/core.md#comtransport)），以及选哪个 codec。codec 与连接类型是「类型即形态」的对应，错配在建设备时就失败，不会出现「串口上发 MBAP 帧」：

| 连接类型 | codec | 依据 |
|---|---|---|
| `Tcp`、`Udp` | [`ModbusTcpMSpecCodec`](#modbustcpmspeccodec) | MBAP 头同样给 UDP 定帧 |
| `Rtu` | [`ModbusRtuMSpecCodec`](#modbusrtumspeccodec) | 站号 + PDU + CRC |
| `Ascii` | [`ModbusAsciiMSpecCodec`](#modbusasciimspeccodec) | `:` + hex + LRC + CRLF |

概念：[Learn · Transport](../learn/index.md#transport)。

### ModbusDataFormat {#modbusdataformat}

```csharp signature
public enum ModbusDataFormat
```

32/64 位数值在 Modbus 寄存器中的排列。声明见 `src/protocols/Modbus/Transport.Modbus/Configuration/ModbusDataFormat.cs`。

成员：`BigEndian`、`MidBigEndian`、`MidLittleEndian`、`LittleEndian`。

排列由两级正交规则决定：**字序**（16 位寄存器之间谁在高位）与**字内字节序**（单个寄存器内两字节谁在前）。

| 成员 | 布局 | 字序 | 字内字节 |
|---|---|---|---|
| `BigEndian` | AB CD | 高字在前 | 顺序 |
| `MidBigEndian` | BA DC | 高字在前 | 交换 |
| `MidLittleEndian` | CD AB | 反转 | 顺序 |
| `LittleEndian` | DC BA | 反转 | 交换 |

16 位类型只有一级规则可用，所以 `BigEndian` 与 `MidLittleEndian` 等价，`MidBigEndian` 与 `LittleEndian` 等价。设备参数里为 `null` 时按 [`Endian`](../reference/core.md#endian) 推导（大端族 → `BigEndian`，小端族 → `LittleEndian`）。

概念：[Learn · Endian](../learn/advanced.md#endian)。

### ModbusDeviceParameters {#modbusdeviceparameters}

```csharp signature
public class ModbusDeviceParameters : IDeviceParameters
public string DeviceId { get; set; } = string.Empty;
public string Name { get; set; } = string.Empty;
public string ProtocolName => "Modbus";
public bool KeepConnect { get; set; } = true;
public int MaxErrorCount { get; set; } = 3;
public byte SlaveAddress { get; set; } = 1;
public byte MasterAddress { get; set; } = 0;
public ModbusConnectionType ConnectionType { get; set; } = ModbusConnectionType.Tcp;
public Endian Endian { get; set; } = Endian.BigEndianLsb;
public ModbusDataFormat? DataFormat { get; set; }
public bool AddressStartWithZero { get; set; } = true;
public int AddressCombinerMaxCount { get; set; } = 100;
public bool SplitOversizedReads { get; set; }
public int RegisterReadBatchLength { get; set; } = ModbusProtocolLimits.MaxRegisterReadQuantity;
public TcpTransportOptions? TcpOptions { get; set; }
public ComTransportOptions? ComOptions { get; set; }
public UdpTransportOptions? UdpOptions { get; set; }
```

Modbus 设备的配置参数，由 JSON 解析而来。声明见 `src/protocols/Modbus/Transport.Modbus/Configuration/ModbusDeviceParameters.cs`。

- `DeviceId`、`Name`、`KeepConnect`、`MaxErrorCount`：见 [`IDeviceParameters`](../reference/core.md#ideviceparameters)。
- `ProtocolName`：恒为 `Modbus`，与设备工厂注册名一致。
- `SlaveAddress`：站号；`MasterAddress`：主站地址（仅部分握手场景用）。
- `ConnectionType`：决定建哪种传输和哪个 codec，见 [`ModbusConnectionType`](#modbusconnectiontype)。
- `Endian`：字节序；`DataFormat` 给了就优先，见 [`ModbusDataFormat`](#modbusdataformat)，以及 [Learn · Endian](../learn/advanced.md#endian)。
- `AddressStartWithZero`：`true`（默认）= 地址从 0 开始原样上线；`false` = 地址从 1 开始，下发前减 1，此时逻辑地址必须是 1..65536。
- `AddressCombinerMaxCount`：声明为参与一次合并的最大点位数，默认 100。本仓 `src` 内没有消费者，
  改它不影响请求数；真正生效的是合并器的窗口（`MaxAddressSpan` / `MaxLength`）。
- `SplitOversizedReads`：默认 `false` = 超协议上限时失败且不发帧；`true` = 按上限切片顺序读再拼回同一块。
- `RegisterReadBatchLength`：寄存器区分批长度，构造 [`ModbusDevice`](#modbusdevice) 时 clamp 到 `[1, 125]`。
- `TcpOptions` / `ComOptions` / `UdpOptions`：对应传输的参数，按 `ConnectionType` 取其一。

配置样例见 [Quick start · 配置](../quickstart/configuration.md)。

概念：[Learn · Endian](../learn/advanced.md#endian)。
