# Reference · Transport.Core {#reference-transportcore}

`Transport.Core` —— 协议无关的设备、传输、连接池、地址合并、调度与配置装配。

回到 [Learn · Device](../learn/index.md#device)。

## 命名空间 Transport {#命名空间-transport}

设备、协议与传输的核心契约。

### AddressDescriptor {#addressdescriptor}

```csharp signature
public class AddressDescriptor
public string Id { get; set; } = string.Empty;
public string Name { get; set; } = string.Empty;
public string Area { get; set; } = string.Empty;
public int Address { get; set; }
public int BitAddress { get; set; }
public DataType DataType { get; set; } = DataType.UInt16;
public int Count { get; set; } = 1;
public double Scale { get; set; } = 1.0;
public int DecimalPlaces { get; set; }
public string Unit { get; set; } = string.Empty;
public bool Writable { get; set; } = true;
public string? CommunicationTag { get; set; }
```

一个点位的完整定义：哪个区、第几个、按什么类型解释。声明见 `src/Transport.Core/Device/AddressDescriptor.cs`。

- `Id`：结果字典 [`ReadResult.Values`](#readresult) 的键，也是合并读之后拆回点位的依据。
- `Name`、`Unit`：只供展示。
- `Area`：区名。Modbus 只接受 `0X`、`1X`、`3X`、`4X` 四个词法，大小写不敏感、忽略两端空白、不接受别名，非法区名在发第一帧之前就被拒。
- `Address`：区内偏移。设备参数 `AddressStartWithZero=false` 时按 1 基址解释，下发前减 1。
- `BitAddress`：寄存器内位序号 `0..15`；`0` 表示不按位寻址。位区（`0X`/`1X`）的地址本身就是一个位，再设位址属歧义输入，直接拒绝。
- `DataType`：字节解释方式，默认 `UInt16`。
- `Count`：连续读取的单元数，默认 1；带 `BitAddress` 时必须为 1。
- `Scale`、`DecimalPlaces`：工程量换算（乘法后四舍五入），见 [`DataValue`](#datavalue)。
- `Writable`：配置侧标记，热更新时用于判断点位定义是否变化；可写性本身由区决定（只有 `0X`、`4X` 有写功能码）。
- `CommunicationTag`：可选，用自定义键替代地址做通讯标识。

非法字段不在 `AddressDescriptor` 构造时校验：第一次读写时才判，错误进 [`ReadResult`](#readresult) 或 [`WriteResult`](#writeresult)。

概念：[Learn · AddressDescriptor](../learn/index.md#addressdescriptor)。

### AddressMergerServiceCollectionExtensions {#addressmergerservicecollectionextensions}

```csharp signature
public static class AddressMergerServiceCollectionExtensions
public static IServiceCollection AddAutoAddressMerger(this IServiceCollection services, int maxAddressSpan = 125)
public static IServiceCollection AddContiguousAddressMerger(this IServiceCollection services, int maxLength = 250)
public static IServiceCollection AddNumericJumpAddressMerger(this IServiceCollection services, int jumpBytes, int maxLength = 250)
public static IServiceCollection AddPercentageJumpAddressMerger(this IServiceCollection services, double percentage, int maxLength = 250)
public static IServiceCollection AddFixedRegionMerger(this IServiceCollection services, params ReadRegion[] regions)
```

地址合并策略的 DI 注册入口，五个策略各一个扩展方法。声明见 `src/Transport.Core/Configuration/ServiceCollectionExtensions.cs`。

- 五个方法都只做 `TryAddSingleton<IAddressMerger>`：**先注册的赢**，不会覆盖调用方已选的策略（与 `AddModbusTcp/Rtu/Ascii` 的 `RemoveAll` 语义相反）。
- `AddAutoAddressMerger(maxAddressSpan = 125)`：窗口式自动合并，默认推荐。`maxAddressSpan` 是窗口右界跨度（地址单位），不是 gap 阈值。
- `AddContiguousAddressMerger(maxLength = 250)`：gap 式连续合并。`maxLength` 是单次读取字节上界，250 = 125 寄存器 × 2 字节。
- `AddNumericJumpAddressMerger(jumpBytes, maxLength = 250)`：固定字节跳跃预算；`jumpBytes = 0` 退化为纯连续合并。
- `AddPercentageJumpAddressMerger(percentage, maxLength = 250)`：跳跃预算按总字节数的百分比算（0–100）。
- `AddFixedRegionMerger(regions)`：固定区域合并；地址落在所有区域之外时，`Merge` 抛 [`TransportException`](#transportexception)（`InvalidParameter`）。

每个方法都返回同一个 `IServiceCollection`，可链式调用；注册期不创建实例（首次解析 `IAddressMerger` 时才 new）。参数不做范围校验，非法值（负的 `percentage`、负的 `maxLength`）在 `Merge` 期才表现为退化或异常。

概念：[Learn · AddressMerger](../learn/advanced.md#addressmerger)。

### AutoAddressMerger {#autoaddressmerger}

```csharp signature
public class AutoAddressMerger : IAddressMerger
public static readonly AutoAddressMerger Default = new();
public int MaxAddressSpan { get; set; } = 125;
public IReadOnlyList<ReadPlan> Merge(IReadOnlyList<AddressDescriptor> addresses)
```

贪心滑动窗口合并（对齐上游 PLC4X `ModbusReadOptimizer` 的窗口语义）。声明见 `src/Transport.Core/Device/AutoAddressMerger.cs`。

- 算法：按 `Area`（转大写）分组 → 组内按 `Address` 排序 → 以首个地址为窗口起点、右界 = 起点 + `MaxAddressSpan` → 后续地址只要 `Address + Count ≤ 右界` 就并入当前 [`ReadPlan`](#readplan)，超界就关窗开新窗。
- `Default`：`MaxAddressSpan = 125` 的共享只读实例（125 = Modbus 单次最大寄存器数）。
- `MaxAddressSpan`：窗口跨度（地址单位）。窗口内的空洞会被一次大块读取覆盖 —— 这是有意的取舍：请求数少、单帧大；对方只认固定大块命令时反而必须先知道块边界（那时用 [`FixedRegionMerger`](#fixedregionmerger)）。
- `Merge(addresses)`：返回合并后的读取计划；空输入返回空数组。不抛异常，也不校验区名与地址范围（越界由 Device 在发帧前判）。

概念：[Learn · AddressMerger](../learn/advanced.md#addressmerger)。

### CodecMemoryHelper {#codecmemoryhelper}

```csharp signature
public static class CodecMemoryHelper
public static byte[] ToArray(ReadOnlyMemory<byte> data)
```

codec 层 `ReadOnlyMemory<byte>` → `byte[]` 物化策略的唯一实现，接口默认实现与 `MSpecProtocolCodec` 共用。声明见 `src/Transport.Core/Protocol/CodecMemoryHelper.cs`。

- `ToArray(data)` 有两条路径：
  - **零拷贝**：ROM 恰好整体包裹一个数组（`offset == 0` 且 `count == array.Length`）→ 直接交出**同一个数组实例**。安全前提是解码全程只读（解出来的值不写回缓冲）。
  - **切片复制**：ROM 是池化缓冲的一段（`ArrayPool` 的典型形态）→ 复制出**长度正好等于 `count`** 的新数组。必须精确复制：解码侧用 `Buffer.Length` 推算数据单元长度，把整个池化数组交进去会算错帧边界。
- 不抛异常：`MemoryMarshal.TryGetArray` 失败只意味着走复制路径。

注意零拷贝路径的代价：返回值与入参共享存储，调用方若长期持有又改写原数组，读到的是改写后的内容。

概念：[Learn · ProtocolCodec](../learn/index.md#protocolcodec)。

### ComTransport {#comtransport}

```csharp signature
public class ComTransport : ITransport, IDisposable
public ComTransport(ComTransportOptions options, ILogger<ComTransport>? logger = null)
public ComTransport(
public ComTransport(SerialPort serialPort, ILogger<ComTransport>? logger = null)
public void Dispose()
```

串口传输。声明见 `src/Transport.Core/Transport/ComTransport.cs`。

- `ComTransport(options, logger)`：按 [`ComTransportOptions`](#comtransportoptions) 建 `SerialPort`；`logger` 可省。
- `ComTransport(portName, baudRate = 9600, dataBits = 8, stopBits = One, parity = None, readTimeoutMs = 3000, writeTimeoutMs = 3000)`：逐参数形态，内部转成 `SerialPort`。
- `ComTransport(serialPort, logger = null)`：交出已配置好的 `SerialPort`。
- `ConnectAsync`：打开端口后按 [`ComTransportOptions`](#comtransportoptions) 的 `DtrControl`/`RtsControl`/`WaitForDsr`/`WaitForCts` 落地 modem 线与 DCB 两位（顺序：先 DTR/RTS/Handshake，后 DCB）。
- `Dispose()`：关串口并释放 IO 锁；`DisposeAsync` 转调它。

超时语义有一处与 TCP 不同：`ReceiveAsync` 不发起阻塞读，而是在读之前轮询 `BytesToRead`，到 `ReadTimeout` 仍无字节即抛 `Timeout`（Windows 上 `BaseStream.ReadAsync` 既不认 `ReadTimeout` 也不认取消令牌，直接 await 会永久挂住）。

抛出（[`TransportException`](#transportexception)）：

| 方法 | 错误码 | 触发 |
|---|---|---|
| `SendAsync` | `ConnectionFailed` | 串口未打开 |
| `SendAsync` | `Timeout` / `ConnectionLost` | 写超时 / 写异常 |
| `ReceiveAsync` | `Timeout` | `ReadTimeout` 内无字节 |
| `ReadExactAsync` | `Timeout` | 等满 `count` 字节超过 `ReadTimeout`（部分数据不构成帧，不吞超时） |
| `ReadExactAsync` | `ConnectionLost` | 串口在读到 `count` 前关闭 |
| `ReadExactAsync` | `ArgumentOutOfRangeException` | `count` 大于 `buffer.Length` |

`SendReceiveAsync` 在事务锁内先 `DiscardInBuffer()` 再写，避免上一帧残留被当成响应。

概念：[Learn · Transport](../learn/index.md#transport)。

### ConnectionPool {#connectionpool}

```csharp signature
public class ConnectionPool : IConnectionPool
public ConnectionPool(
public async Task<IConnectionLease> AcquireAsync(string connectionKey, CancellationToken ct = default)
public ConnectionPoolStatus GetStatus()
public async ValueTask DisposeAsync()
```

按连接标识复用传输的连接池（每键一把 `SemaphoreSlim` + 一个空闲队列）。声明见 `src/Transport.Core/Pool/ConnectionPool.cs`。

- `ConnectionPool(transportFactory, options, logger)`：`options` 是 `IOptions<ConnectionPoolOptions>`，三参数都必填（构造期不判 null）。
- `AcquireAsync(connectionKey, ct = default)`：先取空闲连接，仅当 `IsHealthy && Transport.IsConnected` 才复用；不健康者 `DisposeAsync` 后丢弃。活跃数已达 `MaxConnectionsPerKey` → 抛 [`TransportException`](#transportexception)（`ConnectionPoolExhausted`）。新建连接 `ConnectAsync` 失败时先释放传输、再把异常原样上抛。池已释放 → `ObjectDisposedException`。
- `GetStatus()`：`ActiveConnections`（已借出未归还）、`IdleConnections`（空闲总数）、`TotalCreated`（累计创建）、`TotalDestroyed`（累计销毁）的快照，见 [`ConnectionPoolStatus`](#connectionpoolstatus)。
- 归还走 [`IConnectionLease.DisposeAsync`](#iconnectionlease)：`IsHealthy == false` 或传输已断则销毁，不进池。池内**没有**并发上限之外的排队：超限直接失败，不等待。
- `DisposeAsync()`：关闭全部空闲连接、清空计数与每键锁；幂等。

`ConnectionPoolOptions.IdleTimeout` 与 `HealthCheckInterval` 当前无消费者：空闲连接不按时间淘汰，也没有后台健康检查 —— 健康只在「借用」与「归还」两个时刻判定。

概念：[Learn · ConnectionPool](../learn/advanced.md#connectionpool)。

### ConnectionPoolOptions {#connectionpooloptions}

```csharp signature
public class ConnectionPoolOptions
public int MaxConnectionsPerKey { get; set; } = 4;
public TimeSpan IdleTimeout { get; set; } = TimeSpan.FromMinutes(5);
public TimeSpan HealthCheckInterval { get; set; } = TimeSpan.FromSeconds(30);
```

连接池的上限与时间参数。声明见 `src/Transport.Core/Pool/ConnectionPool.cs`。

- `MaxConnectionsPerKey = 4`：每个连接标识允许的**活跃**连接上限；超出时 `AcquireAsync` 抛 `TransportException`（`ConnectionPoolExhausted`），不排队等待。
- `IdleTimeout = 5min`：空闲连接超时。**已声明、当前实现未消费** —— 空闲连接不会因超时被淘汰，只有 `DisposeAsync` 或归还时判定不健康才销毁。
- `HealthCheckInterval = 30s`：健康检查间隔。**已声明、当前实现未消费** —— 没有后台巡检，健康靠借用/归还时的 `IsHealthy` 与 `Transport.IsConnected` 判定。

由 [`AddTransport`](#servicecollectionextensions) 把 `TransportOptions` 的前两项映射进来；`HealthCheckInterval` 不在映射内，只能用 DI 的 `Configure<ConnectionPoolOptions>` 设。

概念：[Learn · ConnectionPool](../learn/advanced.md#connectionpool)。

### ConnectionPoolStatus {#connectionpoolstatus}

```csharp signature
public record ConnectionPoolStatus(
int ActiveConnections,
int IdleConnections,
int TotalCreated,
int TotalDestroyed
```

连接池状态快照。声明见 `src/Transport.Core/Pool/IConnectionPool.cs`。

- `ActiveConnections`：已借出、尚未归还的租约数（按连接标识累加）。
- `IdleConnections`：所有空闲队列的长度之和。
- `TotalCreated` / `TotalDestroyed`：进程内累计创建 / 销毁的连接数，`Interlocked` 递增，是 `int` ⇒ 长时间运行会回绕（只作趋势指标，不能当唯一计数）。

`ConnectionPool.GetStatus()` 每次实时求和，不做缓存：活跃数是 `AddOrUpdate` 维护的计数器，空闲数是队列长度求和。

概念：[Learn · ConnectionPool](../learn/advanced.md#connectionpool)。

### ContiguousAddressMerger {#contiguousaddressmerger}

```csharp signature
public class ContiguousAddressMerger : IAddressMerger
public int MaxLength { get; set; } = 250;
public IReadOnlyList<ReadPlan> Merge(IReadOnlyList<AddressDescriptor> addresses)
```

gap 式连续合并：**任何**间隙都拆开。声明见 `src/Transport.Core/Device/ContiguousAddressMerger.cs`。

- 算法：按 `Area`（大写）分组 → 组内按 `Address` 排序 → 相邻地址不连续（`下一起始 > 上一末尾`）就拆 → 合并结果超过 `MaxLength` 字节再按单元切段。
- `MaxLength = 250`：单次读取字节上界。位区（`0X`/`1X`）按 1 字节/单元、寄存器区按 2 字节/单元换算成最大单元数（250 字节 = 125 寄存器）。
- `Merge(addresses)`：空输入返回空数组；切段时 `Members` 按地址区间重新筛选，各段不共享成员数组。不抛异常（区名与地址范围由 Device 判）。

与 [`AutoAddressMerger`](#autoaddressmerger) 的差别：本策略绝不跨越空洞，读得准、帧数多；窗口式反过来。想「允许少量空洞以少发帧」用 [`NumericJumpAddressMerger`](#numericjumpaddressmerger) 或 [`PercentageJumpAddressMerger`](#percentagejumpaddressmerger)。

概念：[Learn · AddressMerger](../learn/advanced.md#addressmerger)。

### Crc16Helper {#crc16helper}

```csharp signature
public static class Crc16Helper
public static ushort Calculate(byte[] data, int offset, int length)
```

CRC-16/MODBUS 校验：多项式 `0x8005`（反射 `0xA001`）、初值 `0xFFFF`、无末尾异或，逐位实现（不查表）。声明见 `src/Transport.Core/Checksum/Crc16Helper.cs`。

- `data`：源数组；`offset`：起始下标；`length`：参与计算的字节数。
- 返回 16 位校验值。线上低字节先发的排布由调用方决定（RTU 帧尾是 CRC 低字节在前）。
- 抛：`ArgumentNullException`（`data` 为 null）、`ArgumentOutOfRangeException`（`offset` 或 `length` 为负，或 `offset + length` 越界）。

```csharp
using Transport;

byte[] crcFrame = { 0x01, 0x03, 0x00, 0x00, 0x00, 0x01 };
ushort crcValue = Crc16Helper.Calculate(crcFrame, 0, crcFrame.Length);
```

概念：[Learn · Framing](../learn/index.md#framing)。

### DataType {#datatype}

```csharp signature
public enum DataType
```

点位值的字节解释方式，`AddressDescriptor.DataType` 用它，避免运行时 `Type` 查找。声明见 `src/Transport.Core/Conversion/DataType.cs`。

| 成员 | 宽度 | 成员 | 宽度 |
|---|---|---|---|
| `Bool` | 1 字节 | `Int32` / `UInt32` | 4 字节 |
| `Int8` / `UInt8` | 1 字节 | `Int64` / `UInt64` | 8 字节 |
| `Int16` / `UInt16` | 2 字节 | `Float32` / `Float64` | 4 / 8 字节 |
| `String` / `Bytes` | 变长 | | |

`Bool` 的 1 字节是**存储宽度**；位寻址里的「1 位」语义来自区（`0X`/`1X`）与 [`AddressDescriptor.BitAddress`](#addressdescriptor)，不是这个枚举。变长类型没有固定宽度，宽度查询见 [`DataTypeExtensions.GetByteSize`](#datatypeextensions)。

概念：[Learn · AddressDescriptor](../learn/index.md#addressdescriptor)。

### DataTypeExtensions {#datatypeextensions}

```csharp signature
public static class DataTypeExtensions
public static int GetByteSize(this DataType dataType) => dataType switch
public static bool IsFixedSize(this DataType dataType) => dataType switch
```

[`DataType`](#datatype) 的宽度查询。声明见 `src/Transport.Core/Conversion/DataType.cs`。

- `GetByteSize()`：返回固定字节数（`Bool`/`Int8`/`UInt8` = 1，`Int16`/`UInt16` = 2，32 位 = 4，64 位 = 8）。
- 抛 `NotSupportedException`：`String`、`Bytes` 是变长类型，没有固定字节数（消息 `DataType … has variable size`）。
- `IsFixedSize()`：`String`/`Bytes` 返回 `false`，其余 `true`。永不抛异常。

先判 `IsFixedSize()` 再调 `GetByteSize()` 是唯一安全的顺序；反着写会在变长类型上炸。

```csharp
using Transport;

int typeWidth = DataType.UInt32.GetByteSize();
bool typeFixed = DataType.String.IsFixedSize();
```

概念：[Learn · AddressDescriptor](../learn/index.md#addressdescriptor)。

### DataValue {#datavalue}

```csharp signature
public class DataValue
public object? RawValue { get; set; }
public double ScaledValue { get; set; }
public AddressDescriptor? Descriptor { get; set; }
public DateTimeOffset Timestamp { get; set; } = DateTimeOffset.UtcNow;
public static DataValue Create(object? rawValue, AddressDescriptor? descriptor = null)
```

一个点位的读数：线上原值 + 换算后的工程量。声明见 `src/Transport.Core/Device/DataValue.cs`。

- `RawValue`：保留原始类型（`ushort`、`float`、`bool[]` 等），不统一转成 `double`。
- `ScaledValue`：`RawValue` 乘 `Descriptor.Scale`，再按 `Descriptor.DecimalPlaces` 四舍五入。数组取第一个元素作代表值，完整数组留在 `RawValue`。
- `Descriptor`：回指点位定义。
- `Timestamp`：创建时刻，UTC。
- `Create(rawValue, descriptor)`：唯一构造入口。`descriptor` 为 `null` 时 `ScaledValue` 等于原值的 `double` 形式，不做缩放与舍入。

抛：[`TransportException`](#transportexception)，错误码 `DataConversionFailed` —— 原值无法转成 `double`（类型不支持、格式错、溢出）。

```csharp
using Transport;

AddressDescriptor tempDescriptor = new()
{
    Id = "temp",
    Area = "4X",
    Address = 0,
    DataType = DataType.UInt16,
    Scale = 0.1,
    DecimalPlaces = 1,
};
DataValue tempValue = DataValue.Create((ushort)123, tempDescriptor);   // ScaledValue == 12.3
```

概念：[Learn · DataValue](../learn/index.md#datavalue)。

### DeviceRegistry {#deviceregistry}

```csharp signature
public class DeviceRegistry : IDeviceRegistry
public async Task<IDevice> GetOrCreateAsync(string deviceId, Func<string, Task<IDevice>> factory, CancellationToken ct = default)
public IDevice Get(string deviceId)
public bool TryGet(string deviceId, out IDevice? device)
public bool Register(string deviceId, IDevice device)
public async Task<bool> RemoveAsync(string deviceId)
public IEnumerable<string> GetAllDeviceIds()
public void RegisterAddresses(string deviceId, IEnumerable<AddressDescriptor> addresses)
public IReadOnlyList<AddressDescriptor> GetAddresses(string deviceId)
public bool TryGetAddresses(string deviceId, out IReadOnlyList<AddressDescriptor>? addresses)
```

进程内设备表：设备字典 + 每键锁 + 地址表（都是 `ConcurrentDictionary`）。声明见 `src/Transport.Core/Device/DeviceRegistry.cs`。

- `GetOrCreateAsync(deviceId, factory, ct)`：双检 + 每键锁；工厂并发重复创建时，后到者的实例会被 `DisposeAsync` 释放，返回先到的那个。工厂异常原样上抛；`ct` 取消抛 `OperationCanceledException`。
- `Get(deviceId)`：不存在抛 [`TransportException`](#transportexception)（`DeviceNotReady`）。
- `TryGet`、`GetAllDeviceIds`：只读查询，不抛。
- `Register(deviceId, device)`：`TryAdd` 语义 —— 已存在返回 `false`，**不覆盖也不释放**旧设备（覆盖语义由配置重载器先 `RemoveAsync` 再 `Register` 实现）。
- `RemoveAsync(deviceId)`：摘除并 `DisposeAsync` 该设备，同时清掉它的锁与地址表；不存在返回 `false`。
- `RegisterAddresses`：整表替换该设备的地址集合（拷进 `List`）。`GetAddresses` 缺失时抛 `TransportException`（`DeviceNotReady`）；`TryGetAddresses` 缺失返回 `false`。

概念：[Learn · Device](../learn/index.md#device)。

### ErrorCode {#errorcode}

```csharp signature
public enum ErrorCode
```

统一错误码，数值按来源分段。声明见 `src/Transport.Core/Error/ErrorCode.cs`。

成员：`Success`、`UnknownError`、`InvalidParameter`、`OperationCancelled`、`Timeout`、`ConnectionFailed`、`ConnectionLost`、`ConnectionRefused`、`ConnectionPoolExhausted`、`ProtocolError`、`InvalidFrame`、`ChecksumMismatch`、`FrameTooLarge`、`UnsupportedFunction`、`DeviceNotReady`、`DeviceBusy`、`AddressOutOfRange`、`DataTypeNotSupported`、`WriteNotAllowed`、`DataLengthMismatch`、`DataConversionFailed`、`PartialRead`。

| 段 | 来源 | 代表值 |
|---|---|---|
| 0–99 | 通用 | `Success`、`InvalidParameter`、`OperationCancelled`、`Timeout` |
| 100–199 | 连接 | `ConnectionFailed`、`ConnectionLost`、`ConnectionRefused`、`ConnectionPoolExhausted` |
| 200–299 | 协议 | `ProtocolError`、`InvalidFrame`、`ChecksumMismatch`、`FrameTooLarge`、`UnsupportedFunction` |
| 300–399 | 设备与地址 | `DeviceNotReady`、`DeviceBusy`、`AddressOutOfRange`、`DataTypeNotSupported`、`WriteNotAllowed` |
| 400–499 | 数据 | `DataLengthMismatch`、`DataConversionFailed`、`PartialRead` |

常见映射：等不到响应是 `Timeout`；对端关闭或读不满指定字节是 `ConnectionLost`；帧结构、配对号、功能码回显不符是 `InvalidFrame`；CRC/LRC 失配是 `ChecksumMismatch`；从站回异常应答是 `ProtocolError`。

概念：[Learn · Error model](../learn/index.md#error-model)。

### ErrorSeverity {#errorseverity}

```csharp signature
public enum ErrorSeverity
```

错误严重级别，配合 [`TransportError.Severity`](#transporterror) 使用。声明见 `src/Transport.Core/Error/ErrorCode.cs`。

- `Info`：不影响后续操作（`TransportError.Success()` 用它）。
- `Warning`：操作可能受影响。
- `Error`：当前操作失败，`TransportError.Severity` 的默认值。
- `Fatal`：连接需重建。

库内除 `TransportError.ToString()` 的 `[Severity]` 前缀外**不按级别分支**：级别是给日志、告警与运维判据消费的标记，不改变控制流。数值顺序即严重度顺序（`Info` < `Warning` < `Error` < `Fatal`），可以直接比较。

概念：[Learn · Error model](../learn/index.md#error-model)。

### FixedRegionMerger {#fixedregionmerger}

```csharp signature
public class FixedRegionMerger : IAddressMerger
public IReadOnlyList<ReadRegion> Regions { get; init; } = Array.Empty<ReadRegion>();
public IReadOnlyList<ReadPlan> Merge(IReadOnlyList<AddressDescriptor> addresses)
```

按用户显式声明的固定读取区域分组（对齐 Modbus.Net `AddressCombinerStatic`）。声明见 `src/Transport.Core/Device/FixedRegionMerger.cs`。

- 适用场景：非标设备只认几条固定大块命令（如 40001×128、40201×128），点位分散在这些块里。
- `Regions`：固定区域列表，`init` 设定，见 [`ReadRegion`](#readregion)。为空时 `Merge` 抛 [`TransportException`](#transportexception)（`InvalidParameter`，提示设置 `Regions`）。
- `Merge(addresses)`：每个地址只归**第一个**匹配的区域（`StartAddress ≤ Address < StartAddress + Quantity`）；每个有成员的区域产出一个覆盖整段区的 [`ReadPlan`](#readplan)，没成员的区域跳过（不发请求）。
- 抛：`TransportException`（`InvalidParameter`）—— `Regions` 为空，或有地址不在任何区域内（消息列出 `Area:Address (Id=…)`）。这是配置错误，不是通讯错误，所以要抛而不是静默跳过。

概念：[Learn · AddressMerger](../learn/advanced.md#addressmerger)。

### FrameCheckResult {#framecheckresult}

```csharp signature
public enum FrameCheckResult
```

[`IProtocolCodec.CheckFrame`](#iprotocolcodec) 的三态判定结果。声明见 `src/Transport.Core/Protocol/IProtocolCodec.cs`。

成员：`Complete`、`Incomplete`、`Invalid`。

- `Complete`：缓冲里已是一帧完整数据，可以解码。
- `Incomplete`：还不够，继续收。
- `Invalid`：这堆字节不构成本协议的消息开头（校验失败或结构不符）。

`GetFrameLength` 的默认实现把它映射成 `availableBytes` / `NeedMoreData` / `Desynchronized`，见 [Learn · Framing](../learn/index.md#framing)。

概念：[Learn · Framing](../learn/index.md#framing)。

### FrameFraming {#frameframing}

```csharp signature
public static class FrameFraming
public const int NeedMoreData = -1;
public const int Desynchronized = -2;
```

三态成帧的两个哨兵值，`IProtocolCodec.GetFrameLength` 的负返回值就在这里定义（对齐上游 `MessageCodecBase.NEED_MORE_DATA / DESYNCHRONIZED`）。声明见 `src/Transport.Core/Protocol/FrameFraming.cs`。

- `NeedMoreData = -1`：长度字段（或分隔符）还没到齐，**算不出**帧长。调用方必须原样保留缓冲、不消费字节、继续等。
- `Desynchronized = -2`：这些字节不是消息开头。调用方按 [`FramingFailureMode`](#framingfailuremode) 决定抛错还是重同步。
- 任何 `≤ Desynchronized` 的返回值都按失步处理；正数是**整帧总长（含帧头）**，允许大于当前已到达字节数 —— 「够不够」由接收循环判断，把「声明长度超过我方容量」折叠成 `NeedMoreData` 会造成永久等待。

概念：[Learn · Framing](../learn/index.md#framing)。

### FrameReader {#framereader}

```csharp signature
public sealed class FrameReader : IDisposable
public FrameReader(ITransport transport, IProtocolCodec codec, FramingFailureMode mode = FramingFailureMode.Throw)
public int BufferedBytes => _held;
public async ValueTask<byte[]> ReadFrameAsync(CancellationToken ct = default)
public async ValueTask<byte[]> SendAndReceiveFrameAsync(ReadOnlyMemory<byte> request, CancellationToken ct = default)
public void Dispose() => _transactionLock.Dispose();
```

长度驱动成帧接收器：把三态定长、`ReadExactAsync`、接收容量上界与双模式串成可用接收路径。声明见 `src/Transport.Core/Transport/FrameReader.cs`。

- `FrameReader(transport, codec, mode = Throw)`：`transport`/`codec` 为 null 抛 `ArgumentNullException`；`transport.ReceiveCapacity ≤ 0` 抛 `ArgumentOutOfRangeException`（容量 0 会让「读 0 字节」变成活锁）。
- `ReadFrameAsync(ct)`：读一条完整帧，返回**精确长度的 owned `byte[]`**；粘包余量留在内部缓冲，下次直接切帧。抛 [`TransportException`](#transportexception)：`InvalidFrame`（Throw 模式下畸形帧，消息带前导字节 hex）、`FrameTooLarge`（声明长度超容量，或容量内定不出长）；`Timeout` / `ConnectionLost` 由传输层原样上抛。
- `SendAndReceiveFrameAsync(request, ct)`：事务锁内 `SetPendingRequest` → `SendAsync`（零拷贝 span）→ 读满一帧，保证并发下请求-响应严格配对；异常时锁仍在 `finally` 释放，后续事务不会被卡死。
- `BufferedBytes`：缓冲里已收未消费的字节数（诊断与测试）。
- `Dispose()`：释放事务锁。实例持有接收缓冲状态，**同一实例的调用必须串行**（并发接收本就不是合法用法）。

流式传输按 1 字节增量补数据（长度未知时唯一安全粒度），消息型（UDP）按整报补数据（跨报拼接会把两条粘成一帧）。

概念：[Learn · Framing](../learn/index.md#framing)。

### FramingFailureMode {#framingfailuremode}

```csharp signature
public enum FramingFailureMode
```

帧畸形（失步）时的处置模式。声明见 `src/Transport.Core/Protocol/FramingFailureMode.cs`。

成员：`Throw`、`Resynchronize`。

- `Throw = 0`（默认）：抛 [`TransportException`](#transportexception)，断链语义，异常信息里带前导字节的 hex。
- `Resynchronize = 1`：丢弃无法成帧的前导字节后重试。codec 给了 `ResyncMagicBytes` 就跳到下一个 magic 并保留末尾 1 字节，没给就丢 1 字节（保证接收循环必定前进）。

两种模式共用同一套三态判定 `GetFrameLength`，只在「判失步」「帧长超过 `ReceiveCapacity`」「帧长小于 `MinimumHeaderSize`」三类事件上分叉。

默认畸形即报错是有意的偏离：工控一问一答场景下，静默重同步会把接线错误、波特率不匹配、站号写错表现成「读不到数据」。

概念：[Learn · Framing](../learn/index.md#framing)。

### IAddressMerger {#iaddressmerger}

```csharp signature
public interface IAddressMerger
IReadOnlyList<ReadPlan> Merge(IReadOnlyList<AddressDescriptor> addresses);
```

把点位列表合成若干「一次大块读」。声明见 `src/Transport.Core/Device/IAddressMerger.cs`。

- `addresses`：原始点位列表，不做修改。
- 返回：每个 [`ReadPlan`](#readplan) 对应一次读请求，内含合并后的起址、数量与该块涵盖的所有原始 [`AddressDescriptor`](#addressdescriptor)。

合并的代价与边界由实现决定：窗口过大跨越协议上限、窗口过小退化成逐点读。合并之后仍按 `AddressDescriptor.Id` 拆回点位级结果，调用方拿到的永远是点位而不是块。

内置实现见 [`ContiguousAddressMerger`](#contiguousaddressmerger)、[`FixedRegionMerger`](#fixedregionmerger)、[`NumericJumpAddressMerger`](#numericjumpaddressmerger)、[`PercentageJumpAddressMerger`](#percentagejumpaddressmerger)、[`AutoAddressMerger`](#autoaddressmerger)。

`Merge` 不抛异常：非法地址由设备在合并前后各自校验。

概念：[Learn · AddressMerger](../learn/advanced.md#addressmerger)。

### IConnectionLease {#iconnectionlease}

```csharp signature
public interface IConnectionLease : IAsyncDisposable
ITransport Transport { get; }
bool IsHealthy { get; set; }
```

一次连接借出（租约）。声明见 `src/Transport.Core/Pool/IConnectionPool.cs`。

- `Transport`：底层传输实例，借贷期间直接用它发帧。
- `IsHealthy`：可读写。调用方发现连接不可用（反复 CRC 失配、帧错位、对端半关闭）时置 `false`；归还时池据此销毁而不是回收。
- `DisposeAsync()`（继承自 `IAsyncDisposable`）：归还连接。**必须归还**——不归还等于永久占用一个 `MaxConnectionsPerKey` 名额。

租约不负责串行化：同一连接上并发发帧由传输自己的 IO 锁与 [`FrameReader`](#framereader) 的事务锁保证。

概念：[Learn · ConnectionPool](../learn/advanced.md#connectionpool)。

### IConnectionPool {#iconnectionpool}

```csharp signature
public interface IConnectionPool : IAsyncDisposable
Task<IConnectionLease> AcquireAsync(string connectionKey, CancellationToken ct = default);
ConnectionPoolStatus GetStatus();
```

连接池契约。声明见 `src/Transport.Core/Pool/IConnectionPool.cs`。

- `AcquireAsync(connectionKey, ct = default)`：借一个 [`IConnectionLease`](#iconnectionlease)。连接标识的语法由 `ITransportFactory.Create` 解释（`tcp://host:port`、`udp://host:port`、`com://COM3`、裸 `host:port`）。
- `GetStatus()`：同步快照（[`ConnectionPoolStatus`](#connectionpoolstatus)），不做 IO、不阻塞。
- 继承 `IAsyncDisposable`：`DisposeAsync()` 关闭空闲连接。

池化只对「同一标识可反复重建连接」的传输有意义；串口是独占设备，典型用法是直接持有传输而不经池。实现见 [`ConnectionPool`](#connectionpool)。

概念：[Learn · ConnectionPool](../learn/advanced.md#connectionpool)。

### IDevice {#idevice}

```csharp signature
public interface IDevice : IAsyncDisposable
string DeviceId { get; }
string Name { get; }
string ProtocolName { get; }
bool IsConnected { get; }
Task<ReadResult> ReadAsync(IEnumerable<AddressDescriptor> addresses, CancellationToken ct = default);
Task<WriteResult> WriteAsync(IEnumerable<WriteRequest> writes, CancellationToken ct = default);
Task ConnectAsync(CancellationToken ct = default);
Task DisconnectAsync(CancellationToken ct = default);
```

设备侧唯一入口：一组点位进，一组值出。声明见 `src/Transport.Core/Device/IDevice.cs`。

- `DeviceId`、`Name`：来自配置的身份，也是结果字典与日志里的键。
- `ProtocolName`：实现类自报的协议名，Modbus 设备取 codec 的 `ModbusTcp` / `ModbusRtu` / `ModbusAscii`。
- `IsConnected`：传输层当前是否连着，不做连接尝试。
- `ReadAsync(addresses, ct)`：按 [`AddressDescriptor`](#addressdescriptor) 列表读，返回 [`ReadResult`](#readresult)；空列表返回成功的空结果，不发帧。
- `WriteAsync(writes, ct)`：按 [`WriteRequest`](#writerequest) 列表写，返回 [`WriteResult`](#writeresult)；一批里只要有一个地址非法就整批拒绝，不会写了前半再报错。
- `ConnectAsync` / `DisconnectAsync`：建链与断链，不读写数据。
- `DisposeAsync`：释放底层传输与 codec。

读写失败走结果不走异常：`ReadResult.Error` / `WriteResult.Error` 带 [`TransportError`](#transporterror)。建链失败由 `ConnectAsync` 抛 [`TransportException`](#transportexception)，错误码 `ConnectionFailed` 或 `Timeout`。

概念：[Learn · Device](../learn/index.md#device)。

### IDeviceRegistry {#ideviceregistry}

```csharp signature
public interface IDeviceRegistry
Task<IDevice> GetOrCreateAsync(string deviceId, Func<string, Task<IDevice>> factory, CancellationToken ct = default);
IDevice Get(string deviceId);
bool TryGet(string deviceId, out IDevice? device);
bool Register(string deviceId, IDevice device);
Task<bool> RemoveAsync(string deviceId);
IEnumerable<string> GetAllDeviceIds();
```

进程内的设备实例表。声明见 `src/Transport.Core/Device/DeviceRegistry.cs`。

- `GetOrCreateAsync(deviceId, factory, ct)`：有就返回已有的，没有就调 `factory` 建。同一 `deviceId` 并发创建走 per-key 锁 + 双重检查，只有一个实例活下来，多余的当场 `DisposeAsync`。
- `Get(deviceId)`：取设备。抛 [`TransportException`](#transportexception)，错误码 `DeviceNotReady`（不存在）。
- `TryGet(deviceId, out device)`：不抛版本。
- `Register(deviceId, device)`：`TryAdd` 语义，同名已存在时返回 `false` 且不覆盖、不释放传入实例。
- `RemoveAsync(deviceId)`：移除并 `DisposeAsync`，同时清掉该设备的锁与地址表；不存在返回 `false`。
- `GetAllDeviceIds()`：当前所有键。

地址表部分（`RegisterAddresses` / `GetAddresses` / `TryGetAddresses`）是可选能力：接口默认实现抛 `NotSupportedException` 或返回空，[`DeviceRegistry`](#deviceregistry) 完整实现。

概念：[Learn · DeviceFactory](../learn/advanced.md#devicefactory)。

### IProtocolCodec {#iprotocolcodec}

```csharp signature
public interface IProtocolCodec
string ProtocolName { get; }
byte[] Encode(ProtocolRequest request);
ProtocolResponse Decode(byte[] data);
FrameCheckResult CheckFrame(byte[] buffer, int offset, int length);
```

协议编解码：业务请求 ⇄ 字节流，外加帧边界判定。声明见 `src/Transport.Core/Protocol/IProtocolCodec.cs`。

- `ProtocolName`：协议名，写给日志与配置校验用的白名单比对。
- `Encode(request)`：把 [`ProtocolRequest`](#protocolrequest) 编成一帧待发字节。抛 [`TransportException`](#transportexception)（`InvalidParameter` 参数越界、`UnsupportedFunction` 功能码不支持）。
- `Decode(data)`：把一帧字节解成 [`ProtocolResponse`](#protocolresponse)。解码失败不抛，返回 `IsSuccess = false` 的响应，由设备层决定是否上抛。
- `CheckFrame(buffer, offset, length)`：判定缓冲里这一段是否已构成完整帧，返回 [`FrameCheckResult`](#framecheckresult)。

默认实现与钩子（实现类按需覆写）：

```csharp signature
void SetPendingRequest(ReadOnlyMemory<byte> request)
ProtocolResponse Decode(ReadOnlyMemory<byte> data) => Decode(CodecMemoryHelper.ToArray(data));
int MinimumHeaderSize => 1;
byte[]? ResyncMagicBytes => null;
bool SupportsLengthDrivenFraming => false;
int GetFrameLength(ReadOnlySpan<byte> buffer, int availableBytes)
```

- `SetPendingRequest(request)`：发送前把请求帧交给 codec，供「响应定帧依赖请求帧」的协议用；默认空实现。
- `Decode(ReadOnlyMemory<byte>)`：池化缓冲切片直接解码，默认物化后转调 `Decode(byte[])`。
- `MinimumHeaderSize`：**判定帧长所需**的最少字节，默认 1。接收循环在 `availableBytes < MinimumHeaderSize` 时直接等更多数据，不调用 `GetFrameLength`。它小于「最小完整帧」（如 Modbus TCP 是 6，最小完整帧 7）。
- `ResyncMagicBytes`：失步重扫要跳到的 magic 字节；`null` 表示逐字节丢弃重扫。
- `SupportsLengthDrivenFraming`：`true` 表示 `GetFrameLength` 给的是真实帧长，设备可以让 [`FrameReader`](#framereader) 长度驱动收发；默认 `false`，设备继续走聚合读。
- `GetFrameLength(buffer, availableBytes)`：三态成帧 —— 返回整帧总长（可大于 `availableBytes`）、`FrameFraming.NeedMoreData`、或 `FrameFraming.Desynchronized`。默认实现桥接 `CheckFrame`。

概念：[Learn · ProtocolCodec](../learn/index.md#protocolcodec)。

### ISerialPortContext {#iserialportcontext}

```csharp signature
public interface ISerialPortContext : IDisposable
string PortName { get; }
bool IsOpen { get; }
void Open();
void Close();
void DiscardInBuffer();
int BytesToRead { get; }
int ReadTimeout { get; set; }
int WriteTimeout { get; set; }
Stream BaseStream { get; }
```

串口最小面：让 [`ComTransport`](#comtransport) 不直接依赖 `SerialPort`，测试可注入虚拟串口。声明见 `src/Transport.Core/Transport/ISerialPortContext.cs`。

- `PortName` / `IsOpen`：端口标识与打开状态。
- `Open()` / `Close()`：开关端口；失败语义交给实现（`SerialPort` 会抛 `UnauthorizedAccessException`、`IOException` 等）。
- `DiscardInBuffer()`：丢弃输入缓冲。`SendReceiveAsync` 在事务锁内先调它，避免上一帧的残留字节被当成响应。
- `BytesToRead`：输入缓冲待读字节数 —— [`ComTransport.ReceiveAsync`](#comtransport) 靠轮询它实现读超时（Windows 上 `BaseStream.ReadAsync` 既不认 `ReadTimeout` 也不认取消令牌）。
- `ReadTimeout` / `WriteTimeout`：毫秒。
- `BaseStream`：异步读写用的数据流。

生产实现是 `SystemSerialPortContext`（包 `System.IO.Ports.SerialPort`），测试实现是 `tests/Transport.Core.Tests` 里的虚拟串口。

概念：[Learn · Transport](../learn/index.md#transport)。

### ITransport {#itransport}

```csharp signature
public interface ITransport : IAsyncDisposable
string ConnectionToken { get; }
bool IsConnected { get; }
Task ConnectAsync(CancellationToken ct = default);
Task DisconnectAsync(CancellationToken ct = default);
Task SendAsync(byte[] data, CancellationToken ct = default);
ValueTask DiscardInputBufferAsync(CancellationToken ct = default) => ValueTask.CompletedTask;
ValueTask<int> ReceiveAsync(Memory<byte> buffer, CancellationToken ct = default);
```

字节流的收发抽象，不认帧、不认协议。声明见 `src/Transport.Core/Transport/ITransport.cs`。

抽象成员：

- `ConnectionToken`：连接标识（`host:port` 或串口名），只用于日志与错误消息。
- `IsConnected`：当前是否可收发。
- `ConnectAsync(ct)`：建链。抛 [`TransportException`](#transportexception)：`ConnectionFailed`（拒绝、解析失败）或 `Timeout`（超过连接超时）。
- `DisconnectAsync(ct)`：断链；重复调用无副作用。
- `SendAsync(data, ct)`：只发不收。抛 `Timeout`（写超时）或 `ConnectionLost`。
- `DiscardInputBufferAsync(ct)`：丢弃驱动侧已收但未读的字节（清输入缓冲）。默认无操作；[`ComTransport`](#comtransport) 原生覆写为 `DiscardInBuffer()`（IO 锁内、端口未开直接返回）。主站用它在 RTU/ASCII 发帧前排除上一轮的迟到应答。
- `ReceiveAsync(buffer, ct)`：尽力聚合读，返回实际写入 `buffer` 的字节数。抛 `Timeout`（首段无数据）或 `ConnectionLost`（对端 EOF）。

默认实现（接口方法，实现类可覆写成零拷贝原生路径）：

```csharp signature
int ReceiveCapacity => TransportDefaults.DefaultReceiveCapacity;
bool IsMessageOriented => false;
async ValueTask<int> ReadExactAsync(Memory<byte> buffer, int count, CancellationToken ct = default)
async ValueTask<int> SendReceiveAsync(ReadOnlyMemory<byte> data, Memory<byte> responseBuffer, CancellationToken ct = default)
```

- `ReceiveCapacity`：帧长上界，codec 声明的帧长超过它按 [`FramingFailureMode`](#framingfailuremode) 处理，默认 65536。
- `IsMessageOriented`：`true` 表示一次接收就是一条完整消息（UDP），默认 `false`（TCP/串口）。
- `ReadExactAsync(buffer, count, ct)`：读满 `count` 字节，`count == 0` 立即返回 0；读不满就抛 `ConnectionLost`，等不够就抛 `Timeout`。长度驱动成帧靠它收尾，见 [`FrameReader`](#framereader)。
- `SendReceiveAsync(data, responseBuffer, ct)`：一次事务内先发后收，三个真实传输都在 IO 锁内原生实现，保证一问一答不与其他事务交错。

概念：[Learn · Transport](../learn/index.md#transport)。

### NumericJumpAddressMerger {#numericjumpaddressmerger}

```csharp signature
public class NumericJumpAddressMerger : IAddressMerger
public int MaxLength { get; set; } = 250;
public int JumpBytes { get; set; }
public IReadOnlyList<ReadPlan> Merge(IReadOnlyList<AddressDescriptor> addresses)
```

在连续合并的结果上按固定字节预算跨空洞合并。声明见 `src/Transport.Core/Device/NumericJumpAddressMerger.cs`。

- 流程：先跑 [`ContiguousAddressMerger`](#contiguousaddressmerger)（继承其 `MaxLength`）→ 按 `Area` 分组 → 把相邻计划之间的 gap 按从小到大排序 → 依次尝试合并。
- `MaxLength = 250`：单次读取字节上界。合并后超长的组合直接放弃。
- `JumpBytes`：总跳跃预算（字节）。每次跳过一个 gap 就按单元字节数扣（位区 1、寄存器区 2）；预算扣成负数即停止后续合并。默认 0＝不跨空洞。
- `Merge(addresses)`：空输入返回空数组；不抛异常。合并只按 gap 最小优先，不做全局最优。

概念：[Learn · AddressMerger](../learn/advanced.md#addressmerger)。

### PercentageJumpAddressMerger {#percentagejumpaddressmerger}

```csharp signature
public class PercentageJumpAddressMerger : IAddressMerger
public int MaxLength { get; set; } = 250;
public double Percentage { get; set; }
public IReadOnlyList<ReadPlan> Merge(IReadOnlyList<AddressDescriptor> addresses)
```

跳跃预算按「总字节数 × `Percentage` / 100」算，其余转交 [`NumericJumpAddressMerger`](#numericjumpaddressmerger)。声明见 `src/Transport.Core/Device/PercentageJumpAddressMerger.cs`。

- `Percentage`：0–100 的百分比。0 = 不跨空洞（等价连续合并）；100 = 允许跳过与有效数据等量的空洞。
- `MaxLength = 250`：单次读取字节上界，原样传给内部合并器。
- `Merge(addresses)`：先算所有地址的总字节（位区 1 字节/单元、寄存器区 2 字节/单元），四舍五入取整后作为 `JumpBytes`；空输入返回空数组。
- 不抛异常，**不校验取值范围**：负数等价于 0，`> 100` 等价于更大的预算（会合并出更多空洞）。

适合「点位密度在设备之间差异大」的场景：一个百分比同时适配稀疏与密集地址表，不用为每台设备调字节数。

概念：[Learn · AddressMerger](../learn/advanced.md#addressmerger)。

### ProtocolRequest {#protocolrequest}

```csharp signature
public class ProtocolRequest
public byte FunctionCode { get; set; }
public byte SlaveAddress { get; set; }
public int StartAddress { get; set; }
public int Quantity { get; set; }
public byte[]? WriteData { get; set; }
public Dictionary<string, object>? Extensions { get; set; }
```

与协议无关的请求描述，`IProtocolCodec.Encode` 的输入单位。声明见 `src/Transport.Core/Protocol/ProtocolRequest.cs`。

- `FunctionCode`：功能码（Modbus 是 `0x01`–`0x10` 与 raw 通道的高位码）。
- `SlaveAddress`：从站 / 单元号（TCP 上是 MBAP 的 unitId）。
- `StartAddress` / `Quantity`：起始地址与数量。单位由协议决定 —— Modbus 读寄存器是「寄存器个数」，读线圈是「位数」，文件记录又是「记录数」，codec 负责解释。
- `WriteData`：写请求的数据段；读请求为 `null`。
- `Extensions`：协议私有参数（键名大小写敏感），codec 自行解释，其它协议忽略。

本类只是数据载体：不校验、不抛异常。合法性在编码前判（Modbus 数量上限见 [`ModbusProtocolLimits`](modbus.md#modbusprotocollimits)，地址与区名由 Device 判）。

概念：[Learn · ProtocolCodec](../learn/index.md#protocolcodec)。

### ProtocolResponse {#protocolresponse}

```csharp signature
public class ProtocolResponse
public bool IsSuccess { get; set; }
public byte ErrorCode { get; set; }
public Memory<byte>? Data { get; set; }
public Dictionary<string, object>? Extensions { get; set; }
```

codec 的解码结果。声明见 `src/Transport.Core/Protocol/ProtocolResponse.cs`。

- `IsSuccess`：解码是否成功。`false` 时 `Data` 通常为 `null`，失败原因另留在 `ErrorCode` 与 `Extensions`。
- `ErrorCode`：**协议级**错误（Modbus 是异常码 `0x01`–`0x0B`，见 [`ModbusErrorCode`](server.md#modbuserrorcode)），与 `Transport.ErrorCode` 枚举不是同一个东西。
- `Data`：响应数据。类型是 `Memory<byte>?`，可能是池化缓冲或入参数组的**切片视图**；要长期持有（存进 `DataValue.RawValue`、写进 store）必须 `.ToArray()` 物化，否则会被后续收帧覆盖。
- `Extensions`：协议私有附加信息（如异常码原文、从站地址回显）。

不抛异常；`Data` 赋值侧 `byte[] → Memory<byte>` 是隐式转换。

概念：[Learn · ProtocolCodec](../learn/index.md#protocolcodec)。

### ReadPlan {#readplan}

```csharp signature
public class ReadPlan
public string Area { get; init; } = string.Empty;
public int StartAddress { get; init; }
public int Quantity { get; init; }
public IReadOnlyList<AddressDescriptor> Members { get; init; } = Array.Empty<AddressDescriptor>();
```

一次合并读取计划：把 N 个点位压成「区 + 起始地址 + 数量」，并记住成员以便把结果切回去。声明见 `src/Transport.Core/Device/ReadPlan.cs`。

- `Area`：区名。Modbus 是 `0X`/`1X`/`3X`/`4X`，其它协议可以是 `DB1` 这类区段标识。
- `StartAddress`：合并后的起始地址（区内偏移，不含 1 基址修正）。
- `Quantity`：要读取的单元数（寄存器数或线圈/位数）。
- `Members`：被合并的原始 [`AddressDescriptor`](#addressdescriptor)，保留各自 `DataType`/`Scale`/`DecimalPlaces` —— 结果切片回点位时按它解释，不按计划的粒度。

由 `IAddressMerger.Merge` 产出、Device 消费；纯数据对象（全部 `init`），不抛异常。一次读取的数量必须落在协议上限内（Modbus 见 `ModbusProtocolLimits`）。

概念：[Learn · AddressMerger](../learn/advanced.md#addressmerger)。

### ReadRegion {#readregion}

```csharp signature
public class ReadRegion
public string Area { get; init; } = string.Empty;
public int StartAddress { get; init; }
public int Quantity { get; init; }
```

[`FixedRegionMerger`](#fixedregionmerger) 的输入：一条「固定大块读」声明。声明见 `src/Transport.Core/Device/FixedRegionMerger.cs`。

- `Area`：区名（`4X`、`3X`、`0X`、`1X`）。
- `StartAddress`：区内起始地址。
- `Quantity`：该块一次读多少个单元。

匹配规则是左闭右开：地址必须满足 `StartAddress ≤ Address < StartAddress + Quantity`。落在所有区域之外的地址会让 `FixedRegionMerger.Merge` 抛 `TransportException`（`InvalidParameter`），所以区域声明要覆盖全部点位。三个属性都是 `init`，构造后不可变。

概念：[Learn · AddressMerger](../learn/advanced.md#addressmerger)。

### ReadResult {#readresult}

```csharp signature
public class ReadResult
public bool IsSuccess { get; set; }
public TransportError? Error { get; set; }
public Dictionary<string, DataValue> Values { get; set; } = new();
public static ReadResult CreateSuccess(Dictionary<string, DataValue> values)
public static ReadResult CreateFailure(TransportError error)
```

一次读的返回值。声明见 `src/Transport.Core/Device/ReadResult.cs`。

- `IsSuccess`：整次读是否成功。
- `Values`：键为 [`AddressDescriptor.Id`](#addressdescriptor)，值为 [`DataValue`](#datavalue)。Modbus 设备失败时不填部分结果：一个合并计划失败即整次失败，`Values` 为空。
- `Error`：失败原因（[`TransportError`](#transporterror)），成功时为 `null`。
- `CreateSuccess(values)` / `CreateFailure(error)`：只做字段组装，不抛异常。

失败的错误码保留原始来源：地址校验失败是 `InvalidParameter` / `AddressOutOfRange` / `DataTypeNotSupported`，传输失败是 `Timeout` / `ConnectionLost`，从站异常应答是 `ProtocolError`。调用方按错误码分流，不按 `Message` 文案判断。

```csharp
ReadResult okResult = ReadResult.CreateSuccess(new Dictionary<string, DataValue>());
ReadResult failedResult = ReadResult.CreateFailure(
    TransportError.Create(ErrorCode.Timeout, "no reply within 3000ms"));
bool timedOut = failedResult.Error?.Code == ErrorCode.Timeout;
```

概念：[Learn · Error model](../learn/index.md#error-model)。

### ServiceCollectionExtensions {#servicecollectionextensions}

```csharp signature
public static class ServiceCollectionExtensions
public static IServiceCollection AddTransport(this IServiceCollection services, Action<TransportOptions>? configure = null)
```

核心服务的 DI 入口。声明见 `src/Transport.Core/Configuration/ServiceCollectionExtensions.cs`。

- `configure`：可选，注册前对 [`TransportOptions`](#transportoptions) 赋值。
- 注册项（全部 `TryAddSingleton`，先注册者赢）：`AddLogging()`、`ITransportFactory → TransportFactory`、`IConnectionPool → ConnectionPool`、`IDeviceRegistry → DeviceRegistry`。
- 把 `TransportOptions.MaxConnectionsPerKey` 与 `IdleTimeout` 映射进 `ConnectionPoolOptions`（`HealthCheckInterval` 不在映射内）。
- 不抛异常，返回同一个 `IServiceCollection`。

本方法只管「协议无关的管道」：设备工厂、配置系统、协议家族由 [`AddTransportConfiguration`](#configurationservicecollectionextensions) 与各家族的 `AddModbus*` 补齐。

概念：[Learn · Configuration](../learn/advanced.md#configuration)。

### TcpTransport {#tcptransport}

```csharp signature
public class TcpTransport : ITransport
public TcpTransport(TcpTransportOptions options, ILogger<TcpTransport> logger)
public async Task ConnectAsync(CancellationToken ct = default)
public async Task DisconnectAsync(CancellationToken ct = default)
public async Task SendAsync(byte[] data, CancellationToken ct = default)
public async ValueTask<int> ReceiveAsync(Memory<byte> buffer, CancellationToken ct = default)
public async ValueTask<int> ReadExactAsync(Memory<byte> buffer, int count, CancellationToken ct = default)
public async ValueTask<int> SendReceiveAsync(ReadOnlyMemory<byte> data, Memory<byte> responseBuffer, CancellationToken ct = default)
```

TCP 传输。声明见 `src/Transport.Core/Transport/TcpTransport.cs`。

- `options`：连接参数，见 [`TcpTransportOptions`](#tcptransportoptions)。
- `logger`：必填，连接/断连与异常记在这里。

`ConnectAsync` 建 `TcpClient`：`NoDelay = true`，`KeepAlive` 按选项开关，Socket 级 `SendTimeout`/`ReceiveTimeout` 用于兜住 Span 同步发送路径；连接超时用 `ConnectTimeoutMs` 的取消源判定。

各方法抛出的异常（均为 [`TransportException`](#transportexception)）：

| 方法 | 错误码 | 触发 |
|---|---|---|
| `ConnectAsync` | `Timeout` | 超过 `ConnectTimeoutMs` |
| `ConnectAsync` | `ConnectionFailed` | 拒绝连接、地址解析失败 |
| `SendAsync` | `Timeout` | 超过 `WriteTimeoutMs` |
| `SendAsync` | `ConnectionLost` | 对端断开（Span 路径的 `IOException`） |
| `ReceiveAsync` | `Timeout` | `ReadTimeoutMs` 内首段无数据 |
| `ReceiveAsync` | `ConnectionLost` | 对端 EOF |
| `ReadExactAsync` | `ArgumentOutOfRangeException` | `count` 大于 `buffer.Length` |
| `ReadExactAsync` | `Timeout` / `ConnectionLost` | 等满 `count` 字节超时 / 中途断开 |

`SendAsync`、`ReceiveAsync`、`SendReceiveAsync`、`ReadExactAsync` 共用一把 IO 锁，收发不会与其他事务交错。已释放后调用任一方法抛 `ObjectDisposedException`。

`ReceiveAsync` 是尽力聚合：首段读到至少 1 字节后，以 50 ms inter-byte 间隔继续收，缓冲写满即停。`ReadExactAsync` 不用这个启发式：长度既已由 codec 算出，就按 `ReadTimeoutMs` 全程读满。

概念：[Learn · Transport](../learn/index.md#transport)。

### TcpTransportOptions {#tcptransportoptions}

```csharp signature
public class TcpTransportOptions
public string Host { get; set; } = "127.0.0.1";
public int Port { get; set; } = 502;
public int ConnectTimeoutMs { get; set; } = 5000;
public int ReadTimeoutMs { get; set; } = 3000;
public int WriteTimeoutMs { get; set; } = 3000;
public bool KeepAlive { get; set; } = true;
public int ReceiveBufferSize { get; set; }
```

[`TcpTransport`](#tcptransport) 的连接参数，全部带默认值。声明见 `src/Transport.Core/Transport/TcpTransport.cs`。

- `Host`、`Port`：对端地址，默认 `127.0.0.1:502`。
- `ConnectTimeoutMs`：建链超时，超时抛 `Timeout` 而不是无限等。
- `ReadTimeoutMs`：`ReceiveAsync` 首段与 `ReadExactAsync` 全程的等待上限。
- `WriteTimeoutMs`：写超时，同时写进 Socket 的 `SendTimeout` 兜住同步发送。
- `KeepAlive`：是否开 TCP keep-alive。
- `ReceiveBufferSize`：即 [`ITransport.ReceiveCapacity`](#itransport)；`<= 0` 取 81920（`TransportDefaults.TcpReceiveCapacity`），不抛异常。

配置里从 `ModbusDeviceParameters.TcpOptions` 进来，见 [`ModbusDeviceParameters`](../reference/modbus.md#modbusdeviceparameters)。

概念：[Learn · Transport](../learn/index.md#transport)。

### TransportDefaults {#transportdefaults}

```csharp signature
public static class TransportDefaults
public const int DefaultReceiveCapacity = 65536;
public const int TcpReceiveCapacity = 81920;
public const int UdpReceiveCapacity = 65507;
public const int ComReceiveCapacity = 65536;
public static int NormalizeReceiveBufferSize(int configured, int transportDefault) =>
```

传输层共享默认值与归一化规则，集中一处以避免三套传输各写一遍、各漏一遍。声明见 `src/Transport.Core/Transport/TransportDefaults.cs`。

- `DefaultReceiveCapacity = 65536`：`ITransport.ReceiveCapacity` 的接口默认值。**有意不取 `int.MaxValue`**：取有限值后，忘记覆写容量的实现仍受上界保护（宁可偶发误判「装不下」，也不要静默永久等待）。
- `TcpReceiveCapacity = 81920`：TCP 默认（对齐上游 `TcpTransportInstance.DEFAULT_BUFFER_SIZE`）。
- `UdpReceiveCapacity = 65507`：UDP 单帧上界（IPv4 最大载荷）。UDP 数据报是原子的，这个数是「单帧上界声明」而非累积缓冲。
- `ComReceiveCapacity = 65536`：串口默认（对齐上游 serial 的 `DEFAULT_BUFFER_SIZE`）。
- `NormalizeReceiveBufferSize(configured, transportDefault)`：`configured ≤ 0` 表示「用默认值」，恒返回 `> 0`（容量 0 会让接收循环读 0 字节而活锁）。

全静态、纯函数，不抛异常。`ComTransportOptions.ReceiveBufferSize`、`TcpTransportOptions`/`UdpTransportOptions` 的同名项都经它归一化。

概念：[Learn · Transport](../learn/index.md#transport)。

### TransportError {#transporterror}

```csharp signature
public class TransportError
public ErrorCode Code { get; set; }
public string Message { get; set; } = string.Empty;
public Exception? InnerException { get; set; }
public ErrorSeverity Severity { get; set; } = ErrorSeverity.Error;
public static TransportError Success() => new()
public static TransportError Create(ErrorCode code, string message, Exception? innerException = null, ErrorSeverity severity = ErrorSeverity.Error)
```

失败原因：机器可判的错误码 + 人读的说明。声明见 `src/Transport.Core/Error/TransportError.cs`。

- `Code`：见 [`ErrorCode`](#errorcode)。
- `Message`：现场排障用的说明，措辞不保证稳定，不要按文案分支。
- `InnerException`：底层异常（socket、CRC 失配等）。
- `Severity`：`Info` / `Warning` / `Error` / `Fatal`，默认 `Error`。
- `Success()`：`Code = Success`、`Severity = Info` 的实例。
- `Create(code, message, innerException = null, severity = Error)`：失败侧构造入口，不抛异常。

概念：[Learn · Error model](../learn/index.md#error-model)。

### TransportException {#transportexception}

```csharp signature
public class TransportException : Exception
public ErrorCode ErrorCode { get; }
public TransportException(ErrorCode errorCode, string message, Exception? innerException = null)
```

传输与协议层的统一异常类型。声明见 `src/Transport.Core/Error/TransportException.cs`。

- `ErrorCode`：机器可判的错误码，见 [`ErrorCode`](#errorcode)。调用方按它分支：`Timeout` 可重试、`ConnectionLost`/`ConnectionFailed` 需重连、`InvalidFrame`/`ChecksumMismatch` 是帧错位、`InvalidParameter` 是调用方给的参数不合法。
- `message`：现场信息，可能带前导字节 hex、声明长度、连接标识；**措辞不承诺稳定**，不要按文本分支。
- `innerException`：底层异常（socket、`SerialPort`、MSpec 校验异常）原样挂在 `InnerException` 上。
- 构造函数 `(errorCode, message, innerException = null)`：不校验参数，直接转给 `Exception(message, innerException)`。

Device 层捕获它之后转成 [`ReadResult`](#readresult) / [`WriteResult`](#writeresult) 的失败结果（失败结果只带 `TransportError`，不带值）；直接调用传输层的代码则自己决定重试或上抛。

概念：[Learn · Error model](../learn/index.md#error-model)。

### TransportOptions {#transportoptions}

```csharp signature
public class TransportOptions
public int MaxConnectionsPerKey { get; set; } = 4;
public TimeSpan IdleTimeout { get; set; } = TimeSpan.FromMinutes(5);
```

`AddTransport(Action<TransportOptions>)` 的配置面，只承载连接池两项。声明见 `src/Transport.Core/Configuration/ServiceCollectionExtensions.cs`。

- `MaxConnectionsPerKey = 4`：映射到 `ConnectionPoolOptions.MaxConnectionsPerKey`，即每个连接标识的活跃连接上限。
- `IdleTimeout = 5min`：映射到 `ConnectionPoolOptions.IdleTimeout`（该值当前无消费者，见 [`ConnectionPoolOptions`](#connectionpooloptions)）。

没有 `HealthCheckInterval`：要改这一项只能直接 `Configure<ConnectionPoolOptions>`。不抛异常，纯数据。

概念：[Learn · Configuration](../learn/advanced.md#configuration)。

### UdpTransport {#udptransport}

```csharp signature
public class UdpTransport : ITransport
public UdpTransport(UdpTransportOptions options, ILogger<UdpTransport> logger)
```

UDP 传输。声明见 `src/Transport.Core/Transport/UdpTransport.cs`。

- `options`：连接参数，见 [`UdpTransportOptions`](#udptransportoptions)。
- `logger`：必填。

`IsMessageOriented` 为 `true`：一次接收就是一条完整数据报，帧边界由数据报保留。

`ReadExactAsync` 只收**一个**数据报，不做跨数据报拼接（拼接会把两条独立消息粘成一条），三种失败都是 [`TransportException`](#transportexception)：

| 情形 | 错误码 |
|---|---|
| 一个数据报都没收到 | `ConnectionLost` |
| 数据报短于 `count` | `InvalidFrame` |
| 数据报长于 `count`（socket 丢弃该报，多余字节不可恢复） | `InvalidFrame` |
| 超过 `ReadTimeoutMs` | `Timeout` |

`count` 大于 `buffer.Length` 抛 `ArgumentOutOfRangeException`。推论：UDP 上调用方必须按 [`ITransport.ReceiveCapacity`](#itransport)（默认 65507）分配缓冲。

`ConnectAsync` 建 `UdpClient(LocalPort)` 并连到对端，失败抛 `ConnectionFailed`；`SendAsync` 抛 `Timeout` / `ConnectionLost`。

概念：[Learn · Transport](../learn/index.md#transport)。

### UdpTransportOptions {#udptransportoptions}

```csharp signature
public class UdpTransportOptions
public string Host { get; set; } = "127.0.0.1";
public int Port { get; set; } = 502;
public int LocalPort { get; set; } = 0;
public int ReadTimeoutMs { get; set; } = 3000;
public int WriteTimeoutMs { get; set; } = 3000;
public int ReceiveBufferSize { get; set; }
```

[`UdpTransport`](#udptransport) 的连接参数。声明见 `src/Transport.Core/Transport/UdpTransport.cs`。

- `Host`、`Port`：对端地址。
- `LocalPort`：本地绑定端口，`0` 表示由系统分配。
- `ReadTimeoutMs`、`WriteTimeoutMs`：单次收/发的等待上限。
- `ReceiveBufferSize`：**单帧上界**而非累积缓冲；`<= 0` 取 65507（`TransportDefaults.UdpReceiveCapacity`）。

概念：[Learn · Transport](../learn/index.md#transport)。

### WriteRequest {#writerequest}

```csharp signature
public class WriteRequest
public AddressDescriptor Address { get; }
public object Value { get; }
public WriteRequest(AddressDescriptor address, object value)
```

一次写入：点位定义 + 值。声明见 `src/Transport.Core/Device/WriteRequest.cs`。

- `Address`：目标点位。本类不判区是否可写 —— 可写性由区决定（Modbus 只有 `0X`、`4X` 有写功能码），判定发生在 Device 层。
- `Value`：原值。类型由 `Address.DataType` 解释，用 `object` 承载（`ushort`、`bool`、`byte[]` 都可以），不统一成 `double`。
- `WriteRequest(address, value)`：`address` 为 null 抛 `ArgumentNullException`；`value` 为 null 也抛 `ArgumentNullException`（要写 0 就传 `0`，不能传 null）。

两个属性只读（构造后不可替换），符合「一次写入 = 一个不可变请求」的用法。

概念：[Learn · Device](../learn/index.md#device)。

### WriteResult {#writeresult}

```csharp signature
public class WriteResult
public bool IsSuccess { get; set; }
public TransportError? Error { get; set; }
public Dictionary<string, bool> ItemResults { get; set; } = new();
public static WriteResult CreateSuccess(Dictionary<string, bool>? itemResults = null)
public static WriteResult CreateFailure(TransportError error)
```

一次写的返回值。声明见 `src/Transport.Core/Device/WriteResult.cs`。

- `IsSuccess`：整批写是否完成。
- `ItemResults`：键为 [`AddressDescriptor.Id`](#addressdescriptor)，值为该点位是否写入成功。单个点位失败不会让整批抛错，失败点位在这里是 `false`。
- `Error`：整批失败的原因（[`TransportError`](#transporterror)）；成功时为 `null`。
- `CreateSuccess(itemResults = null)`：`itemResults` 省略时用空字典；`CreateFailure(error)`：失败侧组装。

写前的全量校验是整批性的：只要有一个地址非法（区名未知、只读区、位址用法错），整批返回失败且一帧都不发。

概念：[Learn · Error model](../learn/index.md#error-model)。

## 命名空间 Transport.Configuration {#命名空间-transportconfiguration}

配置装配、校验与热更新。

### ComTransportOptions {#comtransportoptions}

```csharp signature
public class ComTransportOptions
public string PortName { get; set; } = "COM1";
public int BaudRate { get; set; } = 9600;
public int DataBits { get; set; } = 8;
public StopBits StopBits { get; set; } = StopBits.One;
public Parity Parity { get; set; } = Parity.None;
public int ReadTimeoutMs { get; set; } = 3000;
public int WriteTimeoutMs { get; set; } = 3000;
public int ReceiveBufferSize { get; set; }
public SerialDtrControl DtrControl { get; set; }
public SerialRtsControl RtsControl { get; set; }
public int RtsDelayBeforeSendMs { get; set; }
public int RtsDelayAfterSendMs { get; set; }
public bool WaitForDsr { get; set; }
public bool WaitForCts { get; set; }
```

[`ComTransport`](#comtransport) 的连接参数（命名空间 `Transport.Configuration`）。声明见 `src/Transport.Core/Configuration/ComTransportOptions.cs`。

- `PortName`：串口名，Windows 是 `COM3`，Linux 是 `/dev/ttyUSB0`。
- `BaudRate`、`DataBits`、`StopBits`、`Parity`：串口帧格式。本仓样例与默认值取 `9600 / 8 / One / None`；Modbus ASCII 用 `7 / One / Even`。
- `ReadTimeoutMs`、`WriteTimeoutMs`：读写等待上限。
- `ReceiveBufferSize`：即 [`ITransport.ReceiveCapacity`](#itransport)；`<= 0` 取 65536（`TransportDefaults.ComReceiveCapacity`）。
- `DtrControl` / `RtsControl`：DTR 三态、RTS 五态（[`SerialDtrControl`](#serialdtrcontrol) / [`SerialRtsControl`](#serialrtscontrol)）；默认 `Unspecified` 不触碰对应的线。`Handshake` / `Toggle` 都映射成 `Handshake.RequestToSend`（.NET `SerialPort` 没有独立的 Toggle 通道）；`RtsControl = Manual` 时逐次改线，用下面两个延时。
- `RtsDelayBeforeSendMs` / `RtsDelayAfterSendMs`：仅 `RtsControl = Manual` 生效，拉高 RTS 后到写之前、写完 flush 后到释放 RTS 之前的等待（毫秒，负值按 0）。两个 `WriteWithRts*` 路径都按这条时序走。
- `WaitForDsr` / `WaitForCts`：接收仅在 DSR 有效时进行（DCB `fDsrSensitivity`）/ 发送等 CTS 有效（DCB `fOutxCtsFlow`）。`SerialPort` 没有公开开关，只能改 Win32 DCB，故**仅 Windows 生效**；非 Windows、拿不到原生句柄、`GetCommState`/`SetCommState` 失败都跳过并记日志，不抛异常。两者默认 `false`。

Win32 DCB 一律「先 `GetCommState` 读出、只翻目标位、再 `SetCommState` 写回」，其余位（DTR/RTS 控制位、XON/XOFF、校验位）保持驱动原值；并在 `ConnectAsync` 里晚于 `DtrEnable`/`RtsEnable`/`Handshake` 赋值应用（`SerialPort` 的属性 setter 会用自己缓存的 DCB 整体重写设备状态），写回后同步宿主的 DCB 缓存。

概念：[Learn · Transport](../learn/index.md#transport)。

### ConfigurationChangedEventArgs {#configurationchangedeventargs}

```csharp signature
public class ConfigurationChangedEventArgs : EventArgs
public TransportConfiguration OldConfiguration { get; }
public TransportConfiguration NewConfiguration { get; }
public IReadOnlyList<string> ChangedDeviceIds { get; }
public ConfigurationChangedEventArgs(
```

配置热更新事件的载荷。声明见 `src/Transport.Core/Configuration/ConfigurationReloader.cs`。

- `OldConfiguration`：变更前的整份配置。首次加载时传的是新配置本身（重载器用 `_currentConfiguration ?? newConfig` 兜底），所以订阅方不能假设它「一定不同」。
- `NewConfiguration`：变更后的整份配置。
- `ChangedDeviceIds`：被判定变化的设备 ID 列表 —— 新增、参数变化、地址变化、删除都算。
- 构造函数三个参数都必传，不校验 null。

事件只在**确实有设备变化**时触发：配置节缺失或内容未变不会发事件。

概念：[Learn · Configuration](../learn/advanced.md#configuration)。

### ConfigurationReloader {#configurationreloader}

```csharp signature
public class ConfigurationReloader : IConfigurationReloader
public event EventHandler<ConfigurationChangedEventArgs>? ConfigurationChanged;
public async Task ReloadAsync(CancellationToken ct = default)
public async ValueTask DisposeAsync()
```

监听 `IConfiguration` 的 reload token，对比新旧配置后逐设备更新或删除。声明见 `src/Transport.Core/Configuration/ConfigurationReloader.cs`。

- 构造时（`configuration`、`deviceRegistry`、`deviceFactory`、`logger`）即注册变更回调；之后的变更由回调触发，回调是 `async void`，内部异常只记日志、**不向调用方抛**。
- `ConfigurationChanged`：只在有设备变化时触发，载荷见 [`ConfigurationChangedEventArgs`](#configurationchangedeventargs)。
- `ReloadAsync(ct)`：读 `Transport` 节；该节缺失只记 Warning 并返回（不删设备）。绑定后立刻为每个条目取 `ParametersSnapshot`，变化判定 = 参数比快照（无快照的代码内条目退回 `JsonElement.GetRawText()` 原文比较）+ 地址逐字段比较；变化设备重建（先 `RemoveAsync` 旧的再 `Register` 新的），删除设备移除并释放。**单个设备失败只记日志并继续下一个**，不中断整轮。
- `DisposeAsync()`：注销变更回调、释放重载锁；幂等。

配置对象本身来自 `IConfiguration` 的重载（典型是 `appsettings.json` 变更通知），重载器不自己轮询文件。

概念：[Learn · Configuration](../learn/advanced.md#configuration)。

### ConfigurationServiceCollectionExtensions {#configurationservicecollectionextensions}

```csharp signature
public static class ConfigurationServiceCollectionExtensions
public static IServiceCollection AddTransportConfiguration(
public static async Task LoadDevicesFromConfigurationAsync(
```

配置驱动的装配入口。声明见 `src/Transport.Core/Configuration/ConfigurationServiceCollectionExtensions.cs`。

- `AddTransportConfiguration(configuration)`：把 `Transport` 节绑定到 `TransportConfiguration`；`TryAddSingleton` 注册 `IConfigurationValidator`、`ITransportFactory`、`DeviceFactory`（同时以 `IDeviceFactory` 与 [`IDeviceParameterBinder`](#ideviceparameterbinder) 暴露**同一实例**）、`IConfigurationReloader`。
- `LoadDevicesFromConfigurationAsync(ct)`：先遍历所有 [`IDeviceProtocolRegistrar`](#ideviceprotocolregistrar) 调 `Register`（协议白名单因此非空）→ 校验 → 逐设备 [`ResolveParameters`](#deviceparameterresolutionextensions) + `CreateDeviceAsync` + `RegisterAddresses`（该设备有地址时）+ `Register`。
- 抛 `InvalidOperationException`：配置校验失败（消息拼上全部 `ValidationResult.Errors`）；某设备创建失败（消息带设备 ID，原异常放进 `InnerException`）。
- `Transport` 节不存在时直接返回，不建任何设备。

顺序很关键：注册协议 → 校验 → 建设备。反过来会出现「校验通过但创建抛 `NotSupportedException`」的假承诺。

概念：[Learn · Configuration](../learn/advanced.md#configuration)。

### ConfigurationValidator {#configurationvalidator}

```csharp signature
public class ConfigurationValidator : IConfigurationValidator
public ConfigurationValidator(IDeviceFactory deviceFactory)
public ValidationResult Validate(TransportConfiguration configuration)
public ValidationResult ValidateDeviceParameters(IDeviceParameters parameters)
```

配置校验器。协议白名单**实时读取** `IDeviceFactory.RegisteredProtocols`，不硬编码协议名。声明见 `src/Transport.Core/Configuration/ConfigurationValidator.cs`。

- `ConfigurationValidator(deviceFactory)`：白名单来源，必填。
- `Validate(configuration)` 的规则：
  - `Global.DefaultMaxErrorCount ≥ 1`、`ConnectionPool.MaxConnectionsPerKey ≥ 1`。
  - 设备 ID 非空；`Protocol` 非空；白名单**非空**时协议必须在册（大小写不敏感）。
  - `Parameters` 必须存在：[`HasParameters`](#deviceconfigurationentry)（配置节存在，或 `JsonElement` 不是 `Undefined`）。
  - 每个地址：`Id` 非空且不重复、`Area` 非空、`Count ≥ 1`。
- 白名单为空时跳过协议检查（例如未经 DI 直接调 `Validate`），让后续 `ParseParameters`/`CreateDeviceAsync` 报精确的 `NotSupportedException`。
- `ValidateDeviceParameters(parameters)`：`DeviceId`、`Name` 非空，`MaxErrorCount ≥ 1`。
- 返回 [`ValidationResult`](#validationresult)：一次给全所有错误，不做早退（设备级问题 `continue` 到下一设备）。

本类不抛异常 —— 校验失败是「结果」不是「异常」。

概念：[Learn · Configuration](../learn/advanced.md#configuration)。

### DeviceConfigurationEntry {#deviceconfigurationentry}

```csharp signature
public class DeviceConfigurationEntry
public string Protocol { get; set; } = string.Empty;
public JsonElement Parameters { get; set; }
public IConfigurationSection? ParametersSection { get; set; }
public string? ParametersSnapshot { get; private set; }
public List<AddressDescriptor> Addresses { get; set; } = new();
public bool HasParameters =>
public void CaptureParametersSnapshot()
```

配置里的一台设备。声明见 `src/Transport.Core/Configuration/TransportConfiguration.cs`。

- `Protocol`：协议名，必须与运行时注册的名字逐字相等（本开源仓是 `Modbus`），否则配置校验失败或创建设备抛 `NotSupportedException`。
- `Parameters`：原样保留的 JSON 对象，由协议包的解析器转成该协议的 [`IDeviceParameters`](#ideviceparameters)。**只服务代码内构造配置与 STJ 反序列化通道** —— `IConfiguration` 的 binder 不填 `JsonElement`，配置驱动加载后它停在 `Undefined`。
- `ParametersSection`：同一配置键 `Parameters` 的原始配置节（`[ConfigurationKeyName("Parameters")]`，binder 跳过 `JsonElement` 填它）。带着配置里的真实类型，[`IDeviceParameterBinder`](#ideviceparameterbinder) 用它做原生绑定。只有从 `IConfiguration` 绑定出来的条目才有值。
- `ParametersSnapshot`：绑定期扁平快照（`IConfigurationSection` 是活引用，文件重载后旧条目持有的节会就地变成新值 ⇒ 直接比节永远相等）。由 `CaptureParametersSnapshot()` 在每次绑定后立刻填充。
- `HasParameters`：判参数是否给全 —— 配置节存在（`Exists()`）或 `JsonElement` 不是 `Undefined`。binder 在配置里没有 `Parameters` 键时也可能塞一个不存在的节，所以必须以 `Exists()` 为准。
- `Addresses`：点位清单，见 [`AddressDescriptor`](#addressdescriptor)；可空。

`ParametersSection` / `ParametersSnapshot` / `HasParameters` 都带 `[JsonIgnore]`：STJ 序列化条目时不能把整棵配置树牵进来。

`Addresses` 参与热更新的变更判定：参数或点位定义任一变化，该设备就被视为变更并重建。

概念：[Learn · Configuration](../learn/advanced.md#configuration)。

### DeviceFactory {#devicefactory}

```csharp signature
public class DeviceFactory : IDeviceFactory, IDeviceParameterBinder
public IReadOnlyCollection<string> RegisteredProtocols
public void RegisterCreator(string protocolName, Func<IDeviceParameters, CancellationToken, Task<IDevice>> creator)
public void RegisterParameterParser(string protocolName, Func<JsonElement, IDeviceParameters> parser)
public IDeviceParameters ParseParameters(string protocolName, JsonElement parameters)
public void RegisterParameterType(string protocolName, Type parameterType)
public bool CanBind(string protocolName) => _parameterTypes.ContainsKey(protocolName);
public IDeviceParameters Bind(string protocolName, IConfigurationSection section)
public async Task<IDevice> CreateDeviceAsync(IDeviceParameters parameters, CancellationToken ct = default)
```

协议名 → 创建器 / 参数解析器 / 参数类型的注册表。声明见 `src/Transport.Core/Configuration/DeviceFactory.cs`。同一个单例既是 [`IDeviceFactory`](#idevicefactory) 又是 [`IDeviceParameterBinder`](#ideviceparameterbinder)。

- `RegisteredProtocols`：键的**快照数组**（拷贝一份，避免调用方枚举时被并发注册影响）。配置校验器的白名单就是它。
- `RegisterCreator` / `RegisterParameterParser`：同协议名重复注册是覆盖，不抛异常。
- `ParseParameters(protocolName, parameters)`：找不到解析器抛 `NotSupportedException`（消息带协议名）。
- `RegisterParameterType(protocolName, parameterType)`：登记该协议的参数 CLR 类型；类型不实现 [`IDeviceParameters`](#ideviceparameters) 抛 `ArgumentException`。同名覆盖。
- `CanBind(protocolName)`：该协议是否已登记参数类型。
- `Bind(protocolName, section)`：把设备 `Parameters` 节按登记的类型做 binder 原生绑定（数字/布尔/枚举按目标属性类型转换，字符串枚举与数字枚举写法都收）。未登记抛 `NotSupportedException`；绑定结果不是 `IDeviceParameters` 抛 `InvalidOperationException`。
- `CreateDeviceAsync(parameters, ct)`：按 `parameters.ProtocolName` 找创建器，缺失抛 `NotSupportedException`；创建器自身的异常原样上抛（不包装）。
- 构造函数 `(serviceProvider, transportFactory, logger)` 三参数必填。

注册方是各家族的 `IDeviceProtocolRegistrar`（Modbus 侧由 `ModbusDeviceProtocolRegistrar` 挂 `"Modbus"`，实现同时调 `RegisterParameterParser` / `RegisterCreator`，并在容器里有 binder 时登记 `ModbusDeviceParameters` 类型）。

概念：[Learn · DeviceFactory](../learn/advanced.md#devicefactory)。

### DeviceParameterJson {#deviceparameterjson}

```csharp signature
public static class DeviceParameterJson
public static JsonSerializerOptions Options { get; } = CreateOptions();
```

设备参数的 JSON 反序列化选项（共享只读单例）。声明见 `src/Transport.Core/Configuration/DeviceParameterJson.cs`。

- `Options`：单例里注册了 `JsonStringEnumConverter` —— 配置文件里的枚举写的是**名字**（`"Tcp"` / `"BigEndianLsb"` / `"UInt16"`），STJ 默认只认数字，会对每个字符串枚举抛 `JsonException`。
- `JsonStringEnumConverter` 默认 `allowIntegerValues: true`，所以**数字枚举写法仍然可读**：两种写法都收，端到端测试双向锁住。
- 必须是共享单例：`JsonSerializerOptions` 首次使用后即冻结（可安全跨线程复用），每个解析器各自 `new` 一份只会白白丢掉元数据缓存。

各协议 `ParseParameters` 的 `json.Deserialize<T>(DeviceParameterJson.Options)` 走它。

概念：[Learn · Configuration](../learn/advanced.md#configuration)。

### DeviceParameterResolutionExtensions {#deviceparameterresolutionextensions}

```csharp signature
public static class DeviceParameterResolutionExtensions
public static IDeviceParameters ResolveParameters(this IDeviceFactory factory, DeviceConfigurationEntry entry)
```

设备参数解析的统一入口。声明见 `src/Transport.Core/Configuration/DeviceParameterResolutionExtensions.cs`。

- `ResolveParameters(entry)`：条目有配置节（`Exists()`）且工厂实现了 [`IDeviceParameterBinder`](#ideviceparameterbinder) 且该协议登记了参数类型时走 `Bind`；否则退回 `IDeviceFactory.ParseParameters(Protocol, Parameters)` 的 `JsonElement` 通道。
- 优先级理由：配置驱动加载时 `Parameters` 恒为 `Undefined`（binder 不填 `JsonElement`），只有 `ParametersSection` 带真实类型。
- 退回的三种情形：条目没有配置节（代码内构造 / STJ 反序列化）、工厂不是 `IDeviceParameterBinder`（自定义实现）、该协议没登记参数类型（只注册了 `JsonElement` 解析器的第三方协议）。
- 加载器与热更新器统一走它，不各自决定优先级。

概念：[Learn · Configuration](../learn/advanced.md#configuration)。

### Endian {#endian}

```csharp signature
public enum Endian
```

端格式：字节序与字序的组合，四个取值。声明见 `src/Transport.Core/Configuration/GlobalOptions.cs`。

| 成员 | 声明含义 |
|---|---|
| `BigEndianLsb`（默认） | 大端字节序，低字在前 |
| `BigEndianMsb` | 大端字节序，高字在前 |
| `LittleEndianLsb` | 小端字节序，低字在前 |
| `LittleEndianMsb` | 小端字节序，高字在前 |

- 「大/小端」管每个 16 位字内部的字节顺序，「Lsb/Msb」管多字（32/64 位）类型里哪个字在前。
- 🔴 **Modbus 设备侧只实现两态**：`FromEndian` 把 `LittleEndian*` 折成 `ModbusDataFormat.LittleEndian`、其余折成 `ModbusDataFormat.BigEndian`，线上不是 ABCD 就是 DCBA —— `BigEndianLsb` 与 `BigEndianMsb` 的读写结果逐字节相同，`LittleEndianLsb` 与 `LittleEndianMsb` 同理（测试 `LegacyEndianReadCases` / `LegacyEndianWriteCases` 锁定这条折叠）。要 BADC / CDAB 这类组合，用 `ModbusDataFormat` 的 `MidBigEndian` / `MidLittleEndian` 显式指定，不要指望 `Endian` 的后缀。
- 默认值来自 [`GlobalOptions.DefaultEndian`](#globaloptions)；Modbus 设备参数里还有一份自己的 `Endian`（设备级覆盖全局）。

概念：[Learn · Endian](../learn/advanced.md#endian)。

### GlobalOptions {#globaloptions}

```csharp signature
public class GlobalOptions
public int DefaultMaxErrorCount { get; set; } = 3;
public bool DefaultKeepConnect { get; set; } = true;
public Endian DefaultEndian { get; set; } = Endian.BigEndianLsb;
```

配置里的全局默认值（`TransportConfiguration.Global`）。声明见 `src/Transport.Core/Configuration/GlobalOptions.cs`。

- `DefaultMaxErrorCount = 3`：设备 `MaxErrorCount` 的缺省来源。当前**只有** `ConfigurationValidator` 读它做「≥ 1」校验，运行时不消费（没有自动重连/降级逻辑读它）。
- `DefaultKeepConnect = true`：当前无消费者 —— 保留为配置面，改成 `false` 不会改变任何运行时行为。
- `DefaultEndian = BigEndianLsb`：字节序缺省，见 [`Endian`](#endian)。

三项都是「配置里能写、运行时要自己确认有没有人读」的典型：写进文档的目的是避免读者误以为改了就生效。

概念：[Learn · Configuration](../learn/advanced.md#configuration)。

### IConfigurationReloader {#iconfigurationreloader}

```csharp signature
public interface IConfigurationReloader : IAsyncDisposable
event EventHandler<ConfigurationChangedEventArgs>? ConfigurationChanged;
Task ReloadAsync(CancellationToken ct = default);
```

配置热更新。声明见 `src/Transport.Core/Configuration/ConfigurationReloader.cs`。

- `ConfigurationChanged`：有设备新增、修改或删除时触发，事件参数带新旧配置与变更的设备 ID 列表。
- `ReloadAsync(ct)`：重读配置，逐个设备更新。单台设备更新失败只记日志、不影响其他设备，也不从 `ReloadAsync` 抛出。

没有设备变更时不触发事件，只刷新内部快照。实现类构造时注册 `IConfiguration` 的重载回调，所以配置文件改动会自动走这条路径，见图 [Learn · Configuration](../learn/advanced.md#configuration)。

概念：[Learn · Configuration](../learn/advanced.md#configuration)。

### IConfigurationValidator {#iconfigurationvalidator}

```csharp signature
public interface IConfigurationValidator
ValidationResult Validate(TransportConfiguration configuration);
ValidationResult ValidateDeviceParameters(IDeviceParameters parameters);
```

装配期配置校验。声明见 `src/Transport.Core/Configuration/IConfigurationValidator.cs`。

- `Validate(configuration)`：校验整份 [`TransportConfiguration`](#transportconfiguration)（全局选项、连接池选项、每台设备的协议名与地址），返回 [`ValidationResult`](#validationresult)。
- `ValidateDeviceParameters(parameters)`：校验单个设备的参数对象，返回同样的结果类型。

协议名白名单不是硬编码表：实现在每次调用时读 [`IDeviceFactory.RegisteredProtocols`](#idevicefactory)，让「校验通过」与「能建设备」是同一份事实。白名单为空时跳过协议检查，把精确异常留给创建阶段。

不抛异常：失败以 `ValidationResult.IsValid = false` 加 `Errors` 返回。

概念：[Learn · Configuration](../learn/advanced.md#configuration)。

### IDeviceFactory {#idevicefactory}

```csharp signature
public interface IDeviceFactory
Task<IDevice> CreateDeviceAsync(IDeviceParameters parameters, CancellationToken ct = default);
void RegisterCreator(string protocolName, Func<IDeviceParameters, CancellationToken, Task<IDevice>> creator);
void RegisterParameterParser(string protocolName, Func<JsonElement, IDeviceParameters> parser);
IDeviceParameters ParseParameters(string protocolName, JsonElement parameters);
IReadOnlyCollection<string> RegisteredProtocols { get; }
```

按协议名把配置变成设备。声明见 `src/Transport.Core/Configuration/IDeviceFactory.cs`。

- `CreateDeviceAsync(parameters, ct)`：按 `parameters.ProtocolName` 查创建器并建设备。抛 `NotSupportedException`（该协议没有注册创建器）。
- `RegisterCreator(protocolName, creator)`：协议包注册自己的设备构造；同名后注册覆盖先注册。
- `RegisterParameterParser(protocolName, parser)`：协议包注册 `JsonElement → IDeviceParameters` 的解析器。
- `ParseParameters(protocolName, parameters)`：解析配置里的参数节点。抛 `NotSupportedException`（该协议没有注册解析器）。
- `RegisteredProtocols`：已注册创建器的协议名快照，实时反映注册状态；配置校验的协议白名单就读它，见 [`IConfigurationValidator`](#iconfigurationvalidator)。

概念：[Learn · DeviceFactory](../learn/advanced.md#devicefactory)。

### IDeviceParameterBinder {#ideviceparameterbinder}

```csharp signature
public interface IDeviceParameterBinder
void RegisterParameterType(string protocolName, Type parameterType);
bool CanBind(string protocolName);
IDeviceParameters Bind(string protocolName, IConfigurationSection section);
```

配置节 → 强类型设备参数的绑定注册表。声明见 `src/Transport.Core/Configuration/IDeviceParameterBinder.cs`。

- 存在的理由：`DeviceConfigurationEntry.Parameters` 是 `JsonElement`，而 `Microsoft.Extensions.Configuration` 的 binder **不填充** `JsonElement` 属性 —— 绑定后它停在 `JsonValueKind.Undefined`，配置驱动的每台设备都被 [`ConfigurationValidator`](#configurationvalidator) 报 `Parameters are required`。
- 换成无类型中间容器也救不了：binder 绑 `Dictionary<string, object?>` 时叶子全退化成字符串、嵌套节（如 `TcpOptions`）丢成空对象，数字/布尔/枚举类型不可恢复。唯一保留真实类型的路径是让 binder 直接绑定原始配置节到协议自己的参数 CLR 类型。
- `RegisterParameterType(protocolName, parameterType)`：协议登记参数类型（必须实现 [`IDeviceParameters`](#ideviceparameters)）；键与 `IDeviceFactory.RegisterParameterParser` 一致。
- `CanBind(protocolName)`：查询是否已登记。
- `Bind(protocolName, section)`：从配置节绑定出强类型参数；未登记抛 `NotSupportedException`，绑定结果不是 `IDeviceParameters` 抛 `InvalidOperationException`。
- 登记缺失时调用方退回 `IDeviceFactory.ParseParameters` 的 `JsonElement` 通道，见 [`DeviceParameterResolutionExtensions`](#deviceparameterresolutionextensions)。

实现方是 [`DeviceFactory`](#devicefactory)（同一单例的两个门面，容器里 `IDeviceParameterBinder → DeviceFactory`）。

概念：[Learn · DeviceFactory](../learn/advanced.md#devicefactory)。

### IDeviceParameters {#ideviceparameters}

```csharp signature
public interface IDeviceParameters
string DeviceId { get; }
string Name { get; }
string ProtocolName { get; }
bool KeepConnect { get; }
int MaxErrorCount { get; }
```

所有设备参数的基接口。声明见 `src/Transport.Core/Configuration/IDeviceParameters.cs`。

- `DeviceId`：设备唯一标识，也是 [`IDeviceRegistry`](#ideviceregistry) 的键。
- `Name`：人读名称。
- `ProtocolName`：协议名，必须与向 [`IDeviceFactory`](#idevicefactory) 注册的名字一致，否则创建时抛 `NotSupportedException`。
- `KeepConnect`：声明为「事务结束后是否保留连接」。本仓 `src` 内没有消费者，改它不影响连接的去留。
- `MaxErrorCount`：声明为连续错误上限，默认 3。本仓 `src` 内只被 `ConfigurationValidator` 要求 `>= 1`，
  不驱动重试也不驱动断链。

实现类见 [`ModbusDeviceParameters`](../reference/modbus.md#modbusdeviceparameters)。

概念：[Learn · DeviceFactory](../learn/advanced.md#devicefactory)。

### IDeviceProtocolRegistrar {#ideviceprotocolregistrar}

```csharp signature
public interface IDeviceProtocolRegistrar
void Register(IDeviceFactory factory);
```

协议家族向设备工厂挂创建器与参数解析器的扩展点。声明见 `src/Transport.Core/Configuration/IDeviceProtocolRegistrar.cs`。

- `Register(factory)`：在工厂上 `RegisterParameterParser` + `RegisterCreator`，协议名自定（Modbus 用 `"Modbus"`）。
- 调用时机：`LoadDevicesFromConfigurationAsync` 在**校验之前**遍历全部实现调用一遍 —— 这是「协议白名单非空」的前提。
- 注册进容器的方式通常是 `TryAddEnumerable(ServiceDescriptor.Singleton<IDeviceProtocolRegistrar, XxxRegistrar>())`（多个家族共存，不会互相覆盖）。

实现方应是幂等的：重复 `Register` 只会覆盖同名条目，不应抛出。

概念：[Learn · DeviceFactory](../learn/advanced.md#devicefactory)。

### ITransportFactory {#itransportfactory}

```csharp signature
public interface ITransportFactory
ITransport Create(string connectionKey);
ITransport CreateTcpTransport(TcpTransportOptions options);
ITransport CreateUdpTransport(UdpTransportOptions options);
ITransport CreateComTransport(ComTransportOptions options);
```

传输构造契约。声明见 `src/Transport.Core/Configuration/ITransportFactory.cs`。

- `Create(connectionKey)`：按连接标识建传输，供连接池使用。标识语法由实现定义，见 [`TransportFactory`](#transportfactory)（`tcp://host:port`、`udp://`、`com://COMx`、裸 `host:port`）。
- `CreateTcpTransport(options)` / `CreateUdpTransport(options)` / `CreateComTransport(options)`：按各自 options 建实例，`options` 必填。
- 接口不含释放语义：实例由调用方（池或设备）负责 `DisposeAsync`。新建的传输处于**未连接**状态，`ConnectAsync` 由使用方发起。

概念：[Learn · Transport](../learn/index.md#transport)。

### SchedulingServiceCollectionExtensions {#schedulingservicecollectionextensions}

```csharp signature
public static class SchedulingServiceCollectionExtensions
public static IServiceCollection AddScheduling(this IServiceCollection services)
```

调度系统的 DI 入口。声明见 `src/Transport.Core/Configuration/SchedulingServiceCollectionExtensions.cs`。

- 注册三件（全部 `TryAddSingleton`，用户先 `AddSingleton` 的自定义实现优先）：
  - `TimeProvider.System` → `TimeProvider`（测试可覆盖成假时钟）。
  - `SkipFailurePolicy.Default` → `IFailurePolicy`。
  - `WorkScheduler` → `IWorkScheduler`（注入上面两者与可选 `ILogger<WorkScheduler>`）。
- 返回同一个 `IServiceCollection`，可链式；不抛异常。

与 `IAddressMerger` 的注册风格一致：`TryAdd` 默认 + 可覆盖，不做 `RemoveAll`。

概念：[Learn · Scheduling](../learn/advanced.md#scheduling)。

### SerialDtrControl {#serialdtrcontrol}

```csharp signature
public enum SerialDtrControl
```

DTR 线控制模式（`Unspecified` / `Disable` / `Enable` / `Handshake`），由 [`ComTransportOptions.DtrControl`](#comtransportoptions) 携带。声明见 `src/Transport.Core/Configuration/SerialFlowControl.cs`。

- `Unspecified = 0`：默认值，不触碰 DTR 线（保持 `SerialPort` 自身默认，向后兼容）。
- `Disable` / `Enable`：DTR 保持无效 / 有效。
- `Handshake`：移交驱动按握手维护（线的当前状态与 `Enable` 同）。

概念：[Learn · Transport](../learn/index.md#transport)。

### SerialRtsControl {#serialrtscontrol}

```csharp signature
public enum SerialRtsControl
```

RTS 线控制模式（`Unspecified` / `Disable` / `Enable` / `Handshake` / `Toggle` / `Manual`），由 [`ComTransportOptions.RtsControl`](#comtransportoptions) 携带。声明见 `src/Transport.Core/Configuration/SerialFlowControl.cs`。

- `Unspecified = 0`：默认值，不触碰 RTS 线。
- `Disable` / `Enable`：RTS 保持无效 / 有效（`Handshake = None`）。
- `Handshake` / `Toggle`：都映射成 `Handshake.RequestToSend`——.NET `SerialPort` 没有独立的 Toggle 通道，两者在驱动层的差异本库表达不了。
- `Manual`：唯一逐次改线的模式。每次发送按「拉高 RTS → `RtsDelayBeforeSendMs` → 写 + flush → `RtsDelayAfterSendMs` → 释放 RTS」执行；同步 Span 路径用 `Thread.Sleep`，异步路径用 `Task.Delay`。

概念：[Learn · Transport](../learn/index.md#transport)。

### TransportConfiguration {#transportconfiguration}

```csharp signature
public class TransportConfiguration
public GlobalOptions Global { get; set; } = new();
public ConnectionPoolOptions ConnectionPool { get; set; } = new();
public Dictionary<string, DeviceConfigurationEntry> Devices { get; set; } = new();
```

配置模型根节点，对应 `appsettings.json` 的 `Transport` 段。声明见 `src/Transport.Core/Configuration/TransportConfiguration.cs`。

- `Global`：全局选项，见 [`GlobalOptions`](#globaloptions)。
- `ConnectionPool`：连接池选项，见 [`ConnectionPoolOptions`](#connectionpooloptions)。
- `Devices`：设备清单，键是设备 ID，值是 [`DeviceConfigurationEntry`](#deviceconfigurationentry)。

绑定与热更新由 `AddTransportConfiguration` 装好，见 [Quick start · 配置](../quickstart/configuration.md)。

概念：[Learn · Configuration](../learn/advanced.md#configuration)。

### TransportFactory {#transportfactory}

```csharp signature
public class TransportFactory : ITransportFactory
public TransportFactory(IServiceProvider serviceProvider)
public ITransport Create(string connectionKey)
public ITransport CreateTcpTransport(TcpTransportOptions options)
public ITransport CreateUdpTransport(UdpTransportOptions options)
public ITransport CreateComTransport(ComTransportOptions options)
```

传输工厂实现：解析连接标识、从 DI 取日志、构造传输。声明见 `src/Transport.Core/Configuration/TransportFactory.cs`。

- `Create(connectionKey)`：`tcp://host:port`、`udp://host:port`（缺省端口 502）、`com://COM3`；裸 `host:port` 按 TCP；含 `://` 的其它 scheme 直接拒绝。IPv6 用 `[::1]:502` 形式。
- 抛：`ArgumentException`（标识为 null/空白）、[`TransportException`](#transportexception)（`InvalidParameter`）—— COM 名为空、端口不在 1–65535、IPv6 缺 `]`、主机名为空、未知 scheme。消息里带原始标识，便于定位配置写错的那一行。
- `CreateTcpTransport` / `CreateUdpTransport` / `CreateComTransport`：从容器取 `ILogger<TcpTransport>` / `ILogger<UdpTransport>` / `ILogger<ComTransport>` 后 `new`，不做参数校验。
- 返回的传输**未连接**，`ConnectAsync` 由调用方发起。

概念：[Learn · Transport](../learn/index.md#transport)。

### ValidationResult {#validationresult}

```csharp signature
public class ValidationResult
public bool IsValid { get; set; }
public List<string> Errors { get; set; } = new();
public static ValidationResult Success() => new() { IsValid = true };
public static ValidationResult Failure(params string[] errors) => new()
```

配置校验结果。声明见 `src/Transport.Core/Configuration/IConfigurationValidator.cs`。

- `IsValid`：是否通过。
- `Errors`：人读的错误列表；`Success()` 时为空列表（不是 null）。
- `Success()`：通过侧构造入口。
- `Failure(params string[] errors)`：失败侧构造入口，参数转成 `List<string>`；传空数组也能得到 `IsValid == false` 但无错误文案的结果。

不抛异常。`Errors` 的文案会直接进 `LoadDevicesFromConfigurationAsync` 抛出的 `InvalidOperationException` 消息，**不要按文案分支**（措辞不承诺稳定），要判就判 `IsValid`。

概念：[Learn · Configuration](../learn/advanced.md#configuration)。

## 命名空间 Transport.Scheduling {#命名空间-transportscheduling}

调度器、触发器与失败策略。

### DriftPolicy {#driftpolicy}

```csharp signature
public enum DriftPolicy
FixedDelay = 0,
FixedRate = 1,
```

间隔触发器的排期口径。声明见 `src/Transport.Core/Scheduling/DriftPolicy.cs`。

- `FixedDelay = 0`（默认）：上次执行**完成**后再计间隔，实际周期 = 执行时长 + interval。设备慢响应时不堆积，是工业轮询惯例（旧 `ModScanEngine` 手写循环 `PollOnce → Task.Delay` 就是这个行为）。
- `FixedRate = 1`：按注册时锚定的时刻表触发，预定时刻 = 锚点 + n × interval。执行耗时被「追赶」：跨过的时刻按 misfire **跳过**（不排队补跑），下一个未来时刻照常触发。

两种口径的差别只在「执行时长是否挤占周期」：点位多、单轮慢时用 `FixedDelay`；要求固定采样间隔（如做趋势/积分）时用 `FixedRate`，但要接受丢帧。

概念：[Learn · Scheduling](../learn/advanced.md#scheduling)。

### FailureAction {#failureaction}

```csharp signature
public enum FailureAction
Continue = 0,
Remove = 1,
```

失败策略的返回值，调度器据此决定任务去留。声明见 `src/Transport.Core/Scheduling/IFailurePolicy.cs`。

- `Continue = 0`：跳过本次失败，任务保留，下次触发时刻照常按触发器计算 —— 不重试、不加惩罚性延迟。
- `Remove = 1`：结束该任务的调度循环（等价于在执行中调 `Remove(name)`），之后不再触发。

注意这不是「重试策略」：要重试得自己实现 `IFailurePolicy` 并在策略里做退避与重新注册，调度器只负责按返回值继续或移除。默认实现在 [`SkipFailurePolicy`](#skipfailurepolicy)。

概念：[Learn · Scheduling](../learn/advanced.md#scheduling)。

### IFailurePolicy {#ifailurepolicy}

```csharp signature
public interface IFailurePolicy
FailureAction OnFailure(IScheduledWork work, Exception exception, int consecutiveFailures);
```

任务执行失败后的处置决策。声明见 `src/Transport.Core/Scheduling/IFailurePolicy.cs`。

- `work`：失败的任务。
- `exception`：任务体抛出的异常（取消不算失败）。
- `consecutiveFailures`：该任务当前连续失败次数，`>= 1`，成功后归零。
- 返回：`FailureAction.Continue`（保留任务，下次触发时刻照常）或 `FailureAction.Remove`（结束该任务循环）。

实现自身抛出的异常会被调度器吞掉并按 `Continue` 处理，策略故障不拖垮调度循环。默认实现 [`SkipFailurePolicy`](#skipfailurepolicy) 恒返回 `Continue`；自定义策略经 DI 覆盖同一个单例。

概念：[Learn · Scheduling](../learn/advanced.md#scheduling)。

### IScheduledWork {#ischeduledwork}

```csharp signature
public interface IScheduledWork
string Name { get; }
ITrigger Trigger { get; }
Func<CancellationToken, Task> ExecuteAsync { get; }
```

一条被调度的工作：名字 + 触发器 + 执行体。声明见 `src/Transport.Core/Scheduling/IScheduledWork.cs`。

- `Name`：任务名，用于日志与 `Remove` 定位，同一调度器内唯一。
- `Trigger`：何时执行，见 [`ITrigger`](#itrigger)；返回 `null` 后调度器结束该任务的循环。
- `ExecuteAsync(ct)`：执行体。取消令牌在调度器停止或任务被移除时触发，实现应把它传进底层 I/O 调用。

执行体抛出的非取消异常被调度器捕获并交 [`IFailurePolicy`](#ifailurepolicy)，不会中断其他任务。任务体包一台设备还是一片地址由调用方决定，调度层不感知协议。

概念：[Learn · Scheduling](../learn/advanced.md#scheduling)。

### ITrigger {#itrigger}

```csharp signature
public interface ITrigger
DateTimeOffset? GetNextOccurrence(DateTimeOffset now);
```

拉式触发器：调度器问「下一次什么时候」。声明见 `src/Transport.Core/Scheduling/ITrigger.cs`。

- `now`：当前时刻，由调度器从时钟读出来传入。
- 返回：下一次触发的绝对时刻；`null` 表示不再触发，调度器据此结束该任务循环。

触发器可以是有状态的：[`IntervalTrigger`](#intervaltrigger) 记下次到期时刻与跳过计数，[`OnceTrigger`](#oncetrigger) 记是否已触发，[`ManualTrigger`](#manualtrigger) 记排队信号数。实现必须是线程安全的（调度循环与外部 `Signal`/改间隔可能并发）。

内置实现见 [`IntervalTrigger`](#intervaltrigger)、[`ManualTrigger`](#manualtrigger)、[`OnceTrigger`](#oncetrigger)。

概念：[Learn · Scheduling](../learn/advanced.md#scheduling)。

### IWorkScheduler {#iworkscheduler}

```csharp signature
public interface IWorkScheduler : IAsyncDisposable
bool IsRunning { get; }
IReadOnlyList<string> WorkNames { get; }
void Register(IScheduledWork work);
bool Remove(string name);
void Start();
void Stop();
Task StopAsync();
```

按触发器驱动任务的调度器。声明见 `src/Transport.Core/Scheduling/IWorkScheduler.cs`。

- `IsRunning`：`Start()` 之后、`Stop()` 之前为 `true`。
- `WorkNames`：已注册任务名的快照。
- `Register(work)`：注册一个 [`IScheduledWork`](#ischeduledwork)。同名已存在抛 `ArgumentException`，`work` 为 `null` 抛 `ArgumentNullException`，已释放抛 `ObjectDisposedException`。调度器运行中注册会立即启动该任务循环。
- `Remove(name)`：移除并取消其循环，找到返回 `true`。
- `Start()`：启动全部任务循环，非阻塞，重复调用无效果，已释放抛 `ObjectDisposedException`。
- `Stop()`：同步取消全部循环并释放内部取消源，不等待任务收尾。
- `StopAsync()`：取消并等全部循环结束，适合进程退出。
- `DisposeAsync()`：等价于 `StopAsync` 并置为已释放。

每任务一个 `Task.Delay` 循环：询问触发器拿下次时刻 → 等到点 → 执行 → 再询问。同一任务不重入，执行期间到点的触发按 misfire 跳过。延时走可注入的 `TimeProvider`，测试用假时钟推进。执行体异常交 [`IFailurePolicy`](#ifailurepolicy) 决策，单任务失败不影响其他任务。

概念：[Learn · Scheduling](../learn/advanced.md#scheduling)。

### IntervalTrigger {#intervaltrigger}

```csharp signature
public sealed class IntervalTrigger : ITrigger
public const int MinIntervalMs = 50;
public const int MaxIntervalMs = 60000;
public IntervalTrigger(TimeSpan interval)
public IntervalTrigger(int intervalMs, int initialDelayMs = 0, DriftPolicy driftPolicy = DriftPolicy.FixedDelay)
public IntervalTrigger(TimeSpan interval, TimeSpan initialDelay, DriftPolicy driftPolicy)
public TimeSpan InitialDelay { get; }
public DriftPolicy DriftPolicy { get; }
public TimeSpan Interval
public long SkippedOccurrences => Interlocked.Read(ref _skipped);
public static TimeSpan ClampInterval(TimeSpan interval)
```

首次延时 + 固定间隔的轮询触发器。声明见 `src/Transport.Core/Scheduling/IntervalTrigger.cs`。

- `interval` / `intervalMs`：触发间隔，构造时 clamp 到 `[50ms, 60000ms]`（`ClampInterval` 是同一口径的公开入口）。
- `initialDelay` / `initialDelayMs`：首次触发延时，零或负值表示注册后立即执行一次。
- `driftPolicy`：默认 `DriftPolicy.FixedDelay`（上次**完成**后再计间隔，实际周期 = 执行时长 + 间隔）；`DriftPolicy.FixedRate` 按预定时刻表触发，错过的时刻跳过并计入 `SkippedOccurrences`。
- `Interval`：可读写，运行中修改下个周期生效，写入时同样 clamp。
- `SkippedOccurrences`：fixed-rate 下被跳过的时刻数，fixed-delay 下恒为 0。

构造不抛异常：非法间隔被 clamp，负延时按 0 处理。

```csharp
using Transport.Scheduling;

IntervalTrigger pollTrigger = new(intervalMs: 1000, initialDelayMs: 0);
ManualTrigger manualTrigger = new();
manualTrigger.Signal();
DateTimeOffset? firstDue = pollTrigger.GetNextOccurrence(DateTimeOffset.UtcNow);
```

概念：[Learn · Scheduling](../learn/advanced.md#scheduling)。

### ManualTrigger {#manualtrigger}

```csharp signature
public sealed class ManualTrigger : ITrigger
public ManualTrigger()
public ManualTrigger(int initialSignals)
public int PendingSignals => Volatile.Read(ref _queuedSignals);
public void Signal(int count = 1)
```

只由显式信号触发的触发器。声明见 `src/Transport.Core/Scheduling/ManualTrigger.cs`。

- `initialSignals`：初始排队信号数，负值按 0 处理。
- `PendingSignals`：当前排队待触发的信号数。
- `Signal(count = 1)`：排队 `count` 次触发，线程安全，`count <= 0` 无效果。

`GetNextOccurrence` 消费一个排队信号并立即返回 `now`；队列为空返回 `null`，因此调度器在该任务循环结束后就不再触发它 —— 需要再跑一次时重新 `Signal` 并重新注册。

它也是不依赖真实时钟的测试基线：触发时机完全由调用代码决定。

概念：[Learn · Scheduling](../learn/advanced.md#scheduling)。

### OnceTrigger {#oncetrigger}

```csharp signature
public sealed class OnceTrigger : ITrigger
public OnceTrigger(TimeSpan delay)
public OnceTrigger(int delayMs)
public TimeSpan Delay { get; }
```

一次性延时触发器。声明见 `src/Transport.Core/Scheduling/OnceTrigger.cs`。

- `delay` / `delayMs`：触发延时，负值按 `TimeSpan.Zero`（立即）处理。
- `Delay`：构造后的延时，不可变，已归零。

首次 `GetNextOccurrence` 返回 `now + Delay`，此后恒返回 `null`，任务执行一次后调度器结束其循环。一次性触发不做 `[50, 60000]` clamp —— 那个下限是周期轮询防打爆设备的惯例，一次性没有这个风险。

概念：[Learn · Scheduling](../learn/advanced.md#scheduling)。

### ScheduledWork {#scheduledwork}

```csharp signature
public sealed class ScheduledWork : IScheduledWork
public ScheduledWork(string name, Func<CancellationToken, Task> executeAsync, ITrigger trigger)
public string Name { get; }
public ITrigger Trigger { get; }
public Func<CancellationToken, Task> ExecuteAsync { get; }
public static IScheduledWork PollDevice(
```

`IScheduledWork` 的默认不可变实现：任务名 + 执行体 + 触发器。声明见 `src/Transport.Core/Scheduling/ScheduledWork.cs`。

- `ScheduledWork(name, executeAsync, trigger)`：`name` 为空白抛 `ArgumentException`；`executeAsync` 或 `trigger` 为 null 抛 `ArgumentNullException`。
- `Name`：调度器内唯一，`IWorkScheduler.Remove` 按它定位。
- `ExecuteAsync`：执行体，停止/移除时传入的令牌被取消；抛 `OperationCanceledException` 且令牌已取消时按正常停止处理，其它异常进失败策略。
- `Trigger`：`GetNextOccurrence(now)` 返回 `null` 时该任务循环结束（`OnceTrigger` 已触发、`ManualTrigger` 信号耗尽）。
- `PollDevice(device, addresses, trigger, name = null)`：便捷工厂，任务体就是 `device.ReadAsync(addresses, ct)`，`name` 缺省 `poll:{DeviceId}`。读取失败（`ReadResult.IsSuccess == false`）**不抛**（设备层已记日志），传输异常照常冒泡给失败策略。`device`/`addresses`/`trigger` 为 null 抛 `ArgumentNullException`。

调度层不碰地址合并：合并是 Device 内部事务，`PollDevice` 原样把地址集合交给 `ReadAsync`。

概念：[Learn · Scheduling](../learn/advanced.md#scheduling)。

### SkipFailurePolicy {#skipfailurepolicy}

```csharp signature
public sealed class SkipFailurePolicy : IFailurePolicy
public static SkipFailurePolicy Default { get; } = new();
public FailureAction OnFailure(IScheduledWork work, Exception exception, int consecutiveFailures)
```

默认失败策略：跳过本次失败、不重试、任务保留，失败不影响下次触发时刻（对齐旧轮询循环的「catch → LogWarning → 继续下一轮」）。声明见 `src/Transport.Core/Scheduling/IFailurePolicy.cs`。

- `Default`：无状态共享单例，`AddScheduling` 就注册它。
- `OnFailure(work, exception, consecutiveFailures)`：**恒返回** [`FailureAction.Continue`](#failureaction)，忽略三个参数。
- 不记日志：`LogWarning` 由调度器在调用策略之前打（带连续失败次数），所以换成自定义策略也不会丢日志。
- 不抛异常。

连续失败次数由调度器维护（成功即归零），本策略不看它；要「连续 N 次后移除」就实现自己的 `IFailurePolicy` 并用 `AddSingleton` 覆盖。

概念：[Learn · Scheduling](../learn/advanced.md#scheduling)。

### WorkScheduler {#workscheduler}

```csharp signature
public sealed class WorkScheduler : IWorkScheduler
public WorkScheduler(
public bool IsRunning
public IReadOnlyList<string> WorkNames
public void Register(IScheduledWork work)
public bool Remove(string name)
public void Start()
public void Stop()
public async Task StopAsync()
public async ValueTask DisposeAsync()
```

`IWorkScheduler` 的默认实现：**每任务一个 `Task.Delay` 循环**（`PeriodicTimer` 表达不了 per-任务独立间隔与 fixed-delay 语义），内部 `_gate` 保证线程安全。声明见 `src/Transport.Core/Scheduling/IWorkScheduler.cs`。

- `WorkScheduler(failurePolicy = null, timeProvider = null, logger = null)`：三者可省，缺省 `SkipFailurePolicy.Default` / `TimeProvider.System` / `NullLogger`。
- `IsRunning` / `WorkNames`：运行标志与已注册任务名快照（都在锁内拷贝，可安全枚举）。
- `Register(work)`：`work` 为 null 抛 `ArgumentNullException`；重名抛 `ArgumentException`；调度器已释放抛 `ObjectDisposedException`。运行中注册立即启动该任务循环。
- `Remove(name)`：找到即取消循环并返回 `true`，不存在返回 `false`；循环异步收尾，不等待。
- `Start()`：非阻塞启动全部已注册任务；重复调用无效果；已释放抛 `ObjectDisposedException`。`Stop()` 之后可以再 `Start()`。
- `Stop()`：取消并释放运行级令牌源后立即返回；`StopAsync()`：同上并等待所有循环任务退出（吞掉正常取消的 `OperationCanceledException`）。
- `DisposeAsync()`：`StopAsync()` + 之后禁止 `Start`/`Register`；幂等。

执行体异常交 [`IFailurePolicy`](#ifailurepolicy) 决策；**策略自己抛出的异常会被吞掉并按 `Continue` 处理** —— 策略故障不得拖垮调度循环。单任务失败不影响其它任务（异常隔离）。

概念：[Learn · Scheduling](../learn/advanced.md#scheduling)。

## 命名空间 Transport.Server {#命名空间-transportserver}

Echo 系服务端基类。

### EchoDataStore {#echodatastore}

```csharp signature
public class EchoDataStore
public byte[]? Read(string key) { _store.TryGetValue(key, out byte[]? v); return v; }
public void Write(string key, byte[] data) { _store[key] = data; }
```

echo 系服务端共用的键值字节库（`ConcurrentDictionary<string, byte[]>`）。声明见 `src/Transport.Core/Server/EchoDataStore.cs`。

- `Read(key)`：不存在返回 `null`。**返回的是存进去的同一个数组实例**，不是副本 —— 调用方不得改写返回的数组。
- `Write(key, data)`：整值替换，`data` 原样存入、不复制。调用方之后改这个数组，store 里的内容跟着变。

不抛异常。字符串键由服务端自己定（[`EchoTcpServer`](#echotcpserver) 用常量键 `"last"` 存最近一帧解码结果）。

概念：[Learn · Server](../learn/advanced.md#server)。

### EchoTcpServer {#echotcpserver}

```csharp signature
public abstract class EchoTcpServer : IDisposable
protected abstract string DisplayName { get; }
public bool IsRunning { get; private set; }
public EchoDataStore Store => _store;
public int Port { get; }
public int ActualPort => _listener is not null
protected EchoTcpServer(IProtocolCodec codec, EchoDataStore store, ILogger logger, int port)
public void Start()
public Task StartAsync(CancellationToken ct = default)
public void Stop() { IsRunning = false; _cts?.Cancel(); _listener?.Stop(); }
public void Dispose() { Stop(); _listener?.Dispose(); _cts?.Dispose(); }
```

echo 系服务端的公共基类：读一帧 → codec 解码 → 成功则把解码数据写进 store 并把原始请求回显。声明见 `src/Transport.Core/Server/EchoTcpServer.cs`。

- `EchoTcpServer(codec, store, logger, port)`：`protected`，四个参数必填（基类不判 null）。`port = 0` 表示让 OS 分配。
- `DisplayName`：子类提供的名字，只用于日志。
- `Port`：请求的端口；`ActualPort`：`Start()` 之后真实绑定的端口（端口 0 时从这里读实际值）。
- `Start()`：`TcpListener.Start()` 后把接受循环放到后台跑（即返，同一形态的 fire-and-forget 见 `ModbusTcpServer`）；`StartAsync` 就是 `Start()` + `Task.CompletedTask`。
- 帧处理：`codec.Decode(frame)` → `IsSuccess && Data != null` 时 `Store.Write("last", Data.Value.ToArray())`（**必须物化**，store 长期持有切片会被后续收帧覆盖）→ 成功则回显原始请求帧，失败不回包。
- `Stop()`：置 `IsRunning = false`、取消令牌、停监听。`Dispose()`：`Stop()` + 释放监听器与令牌源。
- 接受循环吞掉 `OperationCanceledException` / `ObjectDisposedException` / `SocketException`（都是停止路径）；客户端处理异常只记 `LogDebug`。

概念：[Learn · Server](../learn/advanced.md#server)。

## 命名空间 Transport.Simulation {#命名空间-transportsimulation}

设备模拟。

### ISimulatableDataStore {#isimulatabledatastore}

```csharp signature
public interface ISimulatableDataStore
void SimulateScanCycle()
int GetScanCycleCount()
```

可仿真数据源的附加契约（[`IModbusDataStore`](server.md#imodbusdatastore) 继承它）。声明见 `src/Transport.Core/Simulation/ISimulatableDataStore.cs`。

- `SimulateScanCycle()`：执行一个 PLC 扫描周期，实现方按模拟逻辑更新内部状态。接口默认实现（DIM）是空方法 —— 既有实现不实现也能编过。
- `GetScanCycleCount()`：当前扫描周期计数。默认实现返回 0。

两个成员都是接口默认实现：调用方可以在任意 `ISimulatableDataStore` 上调它们，不需要「实现了再说」的判定；要做仿真就覆写，不做仿真就当无操作。

概念：[Learn · Server](../learn/advanced.md#server)。
