# Reference · Transport.Modbus.Server {#reference-transportmodbusserver}

`Transport.Modbus.Server` —— Modbus 从站：数据存储、PDU 处理、三种传输服务端。

回到 [Learn · Server](../learn/advanced.md#server)。

## 命名空间 Transport.Modbus.Server {#命名空间-transportmodbusserver}

Modbus 从站。

### ClientConnectionEventArgs {#clientconnectioneventargs}

```csharp signature
public class ClientConnectionEventArgs : EventArgs
public string ClientId { get; }
public DateTimeOffset Timestamp { get; }
public ClientConnectionEventArgs(string clientId)
```

从站的连接/断开事件载荷。声明见 `src/protocols/Modbus/Transport.Modbus.Server/ClientConnectionEventArgs.cs`。

- `ClientId`：客户端标识 —— TCP 是 `IP:Port`，串口是端口名（如 `COM3`）。
- `Timestamp`：事件发生时刻，`DateTimeOffset.Now`（**本机本地时间**，不是 UTC）。
- `ClientConnectionEventArgs(clientId)`：只赋两个属性，不校验 null、不抛异常。

串口从站没有真正的「客户端」，它在 `StartAsync` 成功与 `StopAsync` 时各发一次同一 `ClientId`（端口名）的事件，便于日志/统计统一处理。

概念：[Learn · Server](../learn/advanced.md#server)。

### DataStore {#datastore}

```csharp signature
public class DataStore : IModbusDataStore
public IModbusAddressPolicy? AddressPolicy { get; set; }
public ConcurrentDictionary<int, bool> Coils { get; } = new();
public ConcurrentDictionary<int, bool> DiscreteInputs { get; } = new();
public ConcurrentDictionary<int, ushort> InputRegisters { get; } = new();
public ConcurrentDictionary<int, ushort> HoldingRegisters { get; } = new();
public void Clear()
```

从站点位存储的内存实现。声明见 `src/protocols/Modbus/Transport.Modbus.Server/DataStore.cs`。

- `AddressPolicy`：可选的地址窗口闸门（见 [`IModbusAddressPolicy`](#imodbusaddresspolicy)）。为 null 时下方基础读写行为与旧版完全一致；给了策略后，八个基础读写入口（FC01/02/03/04/05/06/0F/10）在窗口外**抛 `MSpecServerRangeViolationException`（语义键 `range-unavailable`）**，不返回值、不静默回 0 —— 由声明面错误表折成该协议的「非法数据地址」（Modbus = `01 83 02`）。
- 四张区表（`Coils`/`DiscreteInputs`/`InputRegisters`/`HoldingRegisters`）都是公开的 `ConcurrentDictionary`，可直接读写。未写入的地址读出**默认值**（`false` / `0`），不是报错 —— 所以「地址没配」和「值是 0」在读出侧不可区分。
- 其余功能码各有承载：FC07 异常状态、FC08 诊断寄存器、FC0B/0C 通信事件状态/计数/消息数/事件日志、FC11 从站 ID（默认 `[0x01]`）、FC18 FIFO 队列（按 FIFO 指针寻址）、FC20/21 文件记录（`(fileNumber, recordNumber)` 为键）、FC2B 设备标识（按对象 ID）。
- 文件记录：`ReadFileRecord` 记录不存在返回 `null`；`WriteFileRecord` 恒返回 `true`（写法不校验长度/编号）。
- `ReadDeviceIdentification(level, objectId)`：按级别给出对象 ID 区间 —— `Basic` 0x00–0x02、`Regular` 0x00–0x07、`Extended` 0x00–0xFF、`Individual` 只取 `objectId`；返回该区间内**已设置**的对象。
- `Clear()`：清空四区、FIFO、文件记录、设备标识，并把 FC07/08/0B/0C 的状态与计数、从站 ID 复位到默认值。
- 批量写（`WriteCoils` / `WriteHoldingRegisters` / `SetInputRegisters` / `SetDiscreteInputs`）逐地址赋值，**不是原子操作**：并发读可能看到半数已写。

并发安全靠四张并发字典；通信事件日志（FC0C）另由一把 `lock` 保护。未设 `AddressPolicy` 时不抛异常；设了策略则窗口外的基础读写抛 `MSpecServerRangeViolationException`。

概念：[Learn · Server](../learn/advanced.md#server)。

### IModbusAddressPolicy {#imodbusaddresspolicy}

```csharp signature
public interface IModbusAddressPolicy
bool IsServed(byte functionCode, int startAddress, int quantity);
```

从站侧的「地址窗口闸门」：判断一条请求的地址窗口是否允许被应答。声明见 `src/protocols/Modbus/Transport.Modbus.Server/IModbusAddressPolicy.cs`。

- `IsServed(functionCode, startAddress, quantity)`：该请求是否在服务范围内；返回 `false` 时从站回 `fc | 0x80` + `0x02`（`IllegalDataAddress`）。
- 只在标准读写功能码上被调用（FC01–06、0F、10）：这些 PDU 的「起始地址 + 数量」位置是协议固定的，其它功能码语义各异、不参与判断。
- 可选注入：[`DataStore.AddressPolicy`](#datastore) 设为 null（默认）时行为与旧版完全一致；给了策略才裁剪区间（ModSim32「只应答已定义文档区间」的语义）。

概念：[Learn · Server](../learn/advanced.md#server)。

### IModbusDataStore {#imodbusdatastore}

```csharp signature
public interface IModbusDataStore : ISimulatableDataStore
bool[] ReadCoils(int startAddress, int count);
void WriteCoil(int address, bool value);
void WriteCoils(int startAddress, bool[] values);
bool[] ReadDiscreteInputs(int startAddress, int count);
void SetDiscreteInput(int address, bool value);
ushort[] ReadInputRegisters(int startAddress, int count);
void SetInputRegister(int address, ushort value);
ushort[] ReadHoldingRegisters(int startAddress, int count);
void WriteHoldingRegister(int address, ushort value);
void WriteHoldingRegisters(int startAddress, ushort[] values);
byte[]? ReadFileRecord(ushort fileNumber, ushort recordNumber, ushort recordLength);
bool WriteFileRecord(ushort fileNumber, ushort recordNumber, byte[] data);
IReadOnlyList<ModbusDeviceIdentificationObject> ReadDeviceIdentification(
void Clear();
```

从站的点位存储，四个区各一段地址空间。声明见 `src/protocols/Modbus/Transport.Modbus.Server/IModbusDataStore.cs`。

基础四区（FC01–FC06、FC15、FC16）：

| 区 | 读 | 写 | 类型 |
|---|---|---|---|
| `0X` 线圈 | `ReadCoils(startAddress, count)` | `WriteCoil` / `WriteCoils` | `bool` |
| `1X` 离散输入 | `ReadDiscreteInputs(startAddress, count)` | `SetDiscreteInput(s)`（给模拟用） | `bool` |
| `3X` 输入寄存器 | `ReadInputRegisters(startAddress, count)` | `SetInputRegister(s)`（给模拟用） | `ushort` |
| `4X` 保持寄存器 | `ReadHoldingRegisters(startAddress, count)` | `WriteHoldingRegister(s)` | `ushort` |

其余功能码各有对应成员：FC07 异常状态（`ReadExceptionStatus` / `SetExceptionStatus`）、FC08 诊断（`ExecuteDiagnostic`）、FC0B/0C 通信事件（`GetCommEvent*`）、FC11 从站 ID（`GetSlaveIdData` / `SetSlaveIdData`）、FC16 掩码写的读侧（`ReadHoldingRegisterForMask`）、FC18 FIFO（`ReadFifo` / `SetFifo`）、FC20/21 文件记录（`ReadFileRecord` 记录不存在返回 `null`、`WriteFileRecord` 返回是否成功）、FC2B 设备标识（`ReadDeviceIdentification(level, objectId)`，级别见 [`ModbusDeviceInformationLevel`](#modbusdeviceinformationlevel)）。

`Clear()` 清空全部数据。实现：[`DataStore`](#datastore)。

概念：[Learn · Server](../learn/advanced.md#server)。

### IModbusServer {#imodbusserver}

```csharp signature
public interface IModbusServer : IAsyncDisposable
bool IsRunning { get; }
IModbusDataStore DataStore { get; }
Task StartAsync(CancellationToken ct = default);
Task StopAsync(CancellationToken ct = default);
event EventHandler<ModbusRequestEventArgs>? RequestReceived;
event EventHandler<ModbusResponseEventArgs>? ResponseSent;
event EventHandler<ClientConnectionEventArgs>? ClientConnected;
event EventHandler<ClientConnectionEventArgs>? ClientDisconnected;
```

三个传输服务端共用的从站接口。声明见 `src/protocols/Modbus/Transport.Modbus.Server/IModbusServer.cs`。

- `IsRunning`：监听（TCP）或串口（RTU/ASCII）是否已开。
- `DataStore`：点位存储，见 [`IModbusDataStore`](#imodbusdatastore)。
- `StartAsync(ct)`：开始服务。已在运行抛 `InvalidOperationException`（`Server is already running`）；TCP 端口被占、串口打不开时异常上抛；已释放抛 `ObjectDisposedException`。
- `StopAsync(ct)`：停止并释放监听/串口，未运行时直接返回。
- `RequestReceived` / `ResponseSent`：每个请求/应答一对，见 [`ModbusRequestEventArgs`](#modbusrequesteventargs) 与 [`ModbusResponseEventArgs`](#modbusresponseeventargs)。
- `ClientConnected` / `ClientDisconnected`：TCP 每连接一次；串口在开/关时各一次，参数是端口名，见 [`ClientConnectionEventArgs`](#clientconnectioneventargs)。

实现：[`ModbusTcpServer`](#modbustcpserver)、[`ModbusRtuServer`](#modbusrtuserver)、[`ModbusAsciiServer`](#modbusasciiserver)。

概念：[Learn · Server](../learn/advanced.md#server)。

### ModbusAsciiServer {#modbusasciiserver}

```csharp signature
public class ModbusAsciiServer : IModbusServer
public ModbusAsciiServer(IModbusDataStore dataStore, ModbusAsciiServerOptions? options = null, ILogger<ModbusAsciiServer>? logger = null)
public Task StartAsync(CancellationToken ct = default)
public async Task StopAsync(CancellationToken ct = default)
```

串口 ASCII 从站。声明见 `src/protocols/Modbus/Transport.Modbus.Server/ModbusAsciiServer.cs`。

- `dataStore`：点位存储，必填。
- `options`：串口名、波特率、数据位（默认 7）、停止位、校验（默认 `Even`）、站号、帧间隔，见 [`ModbusAsciiServerOptions`](#modbusasciiserveroptions)。
- `logger`：可省。

`StartAsync` 预热 ASCII 声明面运行时后打开串口，失败时释放资源并原样上抛。已在运行抛 `InvalidOperationException`，已释放抛 `ObjectDisposedException`。

ASCII 帧以 `:` 起始、CRLF 结束，收发复用客户端的 hex/LRC 实现（`ModbusAsciiHexFraming`），两条路径不会各写一套编码。

概念：[Learn · Server](../learn/advanced.md#server)。

### ModbusAsciiServerOptions {#modbusasciiserveroptions}

```csharp signature
public class ModbusAsciiServerOptions
public string PortName { get; set; } = "COM1";
public int BaudRate { get; set; } = 9600;
public int DataBits { get; set; } = 7;
public StopBits StopBits { get; set; } = StopBits.One;
public Parity Parity { get; set; } = Parity.Even;
public byte UnitId { get; set; } = 1;
public int FrameTimeoutMs { get; set; } = 50;
public ModbusServerCompatibilityOptions? Compatibility { get; set; }
```

ASCII 从站的串口参数。声明见 `src/protocols/Modbus/Transport.Modbus.Server/ModbusAsciiServer.cs`。

- `PortName` / `BaudRate`：端口名与波特率，默认 `COM1` / 9600。
- `DataBits = 7`：ASCII 模式惯例是 7 位（可见 ASCII 只需 7 位）；`8` 也能用，取决于对端。
- `StopBits = One`、`Parity = Even`：ASCII 规范推荐的组合。
- `UnitId = 1`：本站站号；广播（站号 0）的请求会被处理但不应答。
- `FrameTimeoutMs = 50`：帧间隔，用于在没收到 CRLF 时判定这一帧结束。底层 `SerialPort.ReadTimeout` 取它的 2 倍，写超时固定 1000 ms。
- `Compatibility`：可选复刻层兼容开关（默认 `null` = 严格 Modbus 语义），见 [`ModbusServerCompatibilityOptions`](#modbusservercompatibilityoptions)。设了 `RequestGate` 时不再按 `UnitId` 静默丢弃非本站帧，改由闸门决定拒答。

纯数据，不抛异常；非法值在打开串口时由 `SerialPort` 报。见 [`ModbusAsciiServer`](#modbusasciiserver)。

概念：[Learn · Server](../learn/advanced.md#server)。

### ModbusDeviceIdentificationObject {#modbusdeviceidentificationobject}

```csharp signature
public class ModbusDeviceIdentificationObject
public byte ObjectId { get; set; }
public byte[] Data { get; set; } = Array.Empty<byte>();
```

FC2B（MEI 类型 0x0E）的设备标识对象。声明见 `src/protocols/Modbus/Transport.Modbus.Server/ModbusDataTypes.cs`。

- `ObjectId`：对象 ID（厂商名、产品码、版本号等，按规范编号）。
- `Data`：对象值，UTF-8 字符串的字节。

由 [`IModbusDataStore.ReadDeviceIdentification`](#imodbusdatastore) 返回。`DataStore` 按级别扫对象 ID 区间：`Basic` 扫 `0x00..0x02`、`Regular` 扫 `0x00..0x07`、`Extended` 扫 `0x00..0xFF`、`Individual` 只取请求给的那个 ID，未登记的 ID 跳过。

概念：[Learn · Server](../learn/advanced.md#server)。

### ModbusDeviceInformationConformityLevel {#modbusdeviceinformationconformitylevel}

```csharp signature
public enum ModbusDeviceInformationConformityLevel : byte
```

FC2B 应答里自报的一致性级别。声明见 `src/protocols/Modbus/Transport.Modbus.Server/ModbusDataTypes.cs`。

成员：`BasicStreamOnly`、`RegularStreamOnly`、`ExtendedStreamOnly`（`0x01`–`0x03`）。

它告诉主站「本从站支持到哪一级流」，与请求侧 [`ModbusDeviceInformationLevel`](#modbusdeviceinformationlevel) 是两件事：一个是我要读什么，一个是我能提供什么。

概念：[Learn · Server](../learn/advanced.md#server)。

### ModbusDeviceInformationLevel {#modbusdeviceinformationlevel}

```csharp signature
public enum ModbusDeviceInformationLevel : byte
```

FC2B 请求要读的信息级别。声明见 `src/protocols/Modbus/Transport.Modbus.Server/ModbusDataTypes.cs`。

成员：`Basic`、`Regular`、`Extended`、`Individual`（`0x01`–`0x04`，线上值即成员值）。

`DataStore` 用级别决定对象 ID 扫描区间：`Basic` = `0x00..0x02`（必读集合）、`Regular` = `0x00..0x07`、`Extended` = `0x00..0xFF`、`Individual` = 只取请求里的那个对象 ID。

概念：[Learn · Server](../learn/advanced.md#server)。

### ModbusErrorCode {#modbuserrorcode}

```csharp signature
public enum ModbusErrorCode : byte
IllegalFunction = 0x01,
IllegalDataAddress = 0x02,
IllegalDataValue = 0x03,
SlaveDeviceFailure = 0x04,
Acknowledge = 0x05,
SlaveDeviceBusy = 0x06,
NegativeAcknowledge = 0x07,
MemoryParityError = 0x08,
GatewayPathUnavailable = 0x0A,
GatewayTargetDeviceFailedToRespond = 0x0B
```

Modbus 异常码（应用协议规范 V1.1b）。声明见 `src/protocols/Modbus/Transport.Modbus.Server/ModbusErrorCode.cs`。

| 值 | 成员 | 含义 |
|---|---|---|
| `0x01` | `IllegalFunction` | 不支持该功能码 |
| `0x02` | `IllegalDataAddress` | 地址不在从站数据范围（含数据源按 `range-unavailable` 拒绝的窗口外请求） |
| `0x03` | `IllegalDataValue` | 数量/数据值非法 |
| `0x04` | `SlaveDeviceFailure` | 从站内部故障 |
| `0x05` | `Acknowledge` | 已受理，长耗时 |
| `0x06` | `SlaveDeviceBusy` | 从站忙 |
| `0x07` | `NegativeAcknowledge` | 否定确认 |
| `0x08` | `MemoryParityError` | 存储奇偶校验错 |
| `0x0A` | `GatewayPathUnavailable` | 网关路径不可用 |
| `0x0B` | `GatewayTargetDeviceFailedToRespond` | 网关目标设备无响应 |

规范里**没有 0x09**（历史空档），所以 `ExceptionCode` 为 9 是非法值而不是某个枚举成员。线上异常响应 = 功能码 `| 0x80` + 本枚举值一个字节；客户端侧从 `ProtocolResponse.ErrorCode` 读到同一数值。

概念：[Learn · Server](../learn/advanced.md#server)。

### ModbusFileRecord {#modbusfilerecord}

```csharp signature
public class ModbusFileRecord
public ushort FileNumber { get; set; }
public ushort RecordNumber { get; set; }
public byte[] Data { get; set; } = Array.Empty<byte>();
```

FC20/FC21 的文件记录形状。声明见 `src/protocols/Modbus/Transport.Modbus.Server/ModbusDataTypes.cs`。

- `FileNumber`：文件编号 `1..65535`。
- `RecordNumber`：记录编号 `0..9999`。
- `Data`：记录数据，长度为偶数（按 16 位寄存器成对）。

与 [`IModbusDataStore.ReadFileRecord`](#imodbusdatastore) / `WriteFileRecord` 的 `(fileNumber, recordNumber, data)` 三元组一一对应。

概念：[Learn · Server](../learn/advanced.md#server)。

### ModbusPduHandler {#modbuspduhandler}

```csharp signature
public class ModbusPduHandler
public ModbusPduHandler(
IModbusDataStore dataStore,
ILogger? logger = null,
ModbusServerCompatibilityOptions? compatibility = null)
public byte[] HandlePdu(byte[] pdu)
```

PDU 处理：请求 PDU 进，响应 PDU 出。声明见 `src/protocols/Modbus/Transport.Modbus.Server/ModbusPduHandler.cs`。

- `dataStore`：点位存储，必填。
- `logger`：可省，异常只记这里。
- `compatibility`：可选复刻层兼容开关（默认 `null` = 严格 Modbus 语义），见 [`ModbusServerCompatibilityOptions`](#modbusservercompatibilityoptions)；非空时请求先过 `RequestGate`，被拒的请求按错误表 `range-unavailable` 回异常 `02`。
- `HandlePdu(pdu)`：返回响应 PDU。空 PDU 返回 `IllegalFunction`；未声明的功能码按声明面错误表拒绝（同样是 `IllegalFunction`）；解不出（例如 `meiType` 与语料常量不符）或内部异常返回 `SlaveDeviceFailure`；数据源抛 `MSpecServerRangeViolationException` 时按语义键查错误表（Modbus 的 `range-unavailable` ⇒ `01 83 02`）。

本类不含命令分派表：19 条命令全部由 `transport/modbus-server.mspec` 声明面决定路由与应答模板，见 [Learn · Declaration surface](../learn/advanced.md#declaration-surface)。异常应答（`fc | 0x80` + 错误码）也由生成代码编码，手写兜底只覆盖「解不出」这类声明面之外的路径。

`HandlePdu` 不抛异常：所有失败都折成异常应答帧。错误码取值见 [`ModbusErrorCode`](#modbuserrorcode)。

概念：[Learn · Declaration surface](../learn/advanced.md#declaration-surface)。

### ModbusRangeDataSource {#modbusrangedatasource}

```csharp signature
public sealed class ModbusRangeDataSource : IMSpecServerRangeDataSource, IMSpecServerDataSource
public const string CoilSpace = "coil";
public const string DiscreteInputSpace = "discrete-input";
public const string InputRegisterSpace = "input-register";
public const string HoldingRegisterSpace = "holding-register";
public ModbusRangeDataSource(IModbusDataStore store)
public IReadOnlyList<string> ReadableSpaces => Sorted(_readers.Keys);
public IReadOnlyList<string> WritableSpaces => Sorted(_writers.Keys);
public bool TryReadRange(string space, long address, int count, out object[] values)
public void WriteRange(string space, long address, object[] values)
```

把 [`IModbusDataStore`](#imodbusdatastore) 适配成声明面要的区间数据源。声明见 `src/protocols/Modbus/Transport.Modbus.Server/ModbusRangeDataSource.cs`。

- 只有**四个**空间能按「起始地址 + 数量」寻址，空间名是常量：`coil`（0X，读写）、`discrete-input`（1X，只读）、`input-register`（3X，只读）、`holding-register`（4X，读写）。FIFO、文件记录、设备标识的寻址分别是「FIFO 指针」「文件号 + 记录号」「对象 ID」，不套进这套空间。
- `ModbusRangeDataSource(store)`：`store` 为 null 抛 `ArgumentNullException`。
- `TryReadRange(space, address, count, out values)`：空间未知、或 `count ≤ 0`、或 `address + count - 1 > 65535` 返回 `false`（`values` 为空数组）；位空间给 `bool` 装箱的 `object[]`，寄存器空间给 `int`（**不是 `ushort`**）。存储上设了 [`DataStore.AddressPolicy`](#datastore) 时，窗口外请求由存储抛 `MSpecServerRangeViolationException`（不在这里被吞成 `false`），运行时会按语义键查错误表转成异常应答。
- `WriteRange(space, address, values)`：`values` 为 null 抛 `ArgumentNullException`；地址域越界抛 `ArgumentOutOfRangeException`；写入只读或未知空间抛 `NotSupportedException` —— 把 `range-write` 声明到只读空间是**服务端声明错误**，不能折成异常应答（那会让「服务端配错」看起来像「客户端发错」）。
- 值域：位空间接受 `bool` 或整数（非 0 即 `true`），字符串/null 抛 `ArgumentException`；寄存器空间要求整数且落在 0–65535，越界抛 `ArgumentOutOfRangeException`，字符串/null 抛 `ArgumentException`。
- `Get` / `Set` / `GetAll`：恒抛 `NotSupportedException` —— Modbus 没有「字符串键 → 字符串值」的键值面，声明面出现 `put`/`lookup`/`dump` 就是声明错误，首次调用即报错而不是把寄存器折成十进制文本往返。
- `ReadableSpaces` / `WritableSpaces`：按序数排序的空间名列表，供诊断与反例断言。

```csharp
using Transport.Modbus.Server;

DataStore rangeStore = new();
rangeStore.WriteHoldingRegister(0, 7);
ModbusRangeDataSource rangeSource = new(rangeStore);
bool rangeOk = rangeSource.TryReadRange("holding-register", 0, 2, out object[] rangeValues);
```

概念：[Learn · Declaration surface](../learn/advanced.md#declaration-surface)。

### ModbusRequestEventArgs {#modbusrequesteventargs}

```csharp signature
public class ModbusRequestEventArgs : EventArgs
public byte[] RawBytes { get; }
public byte UnitId { get; }
public byte FunctionCode { get; }
public int StartAddress { get; }
public int Quantity { get; }
public DateTimeOffset Timestamp { get; }
public string? ClientId { get; }
public ModbusRequestEventArgs(byte[] rawBytes, byte unitId, byte functionCode, int startAddress, int quantity, string? clientId = null)
```

一条已受理请求的事件载荷。声明见 `src/protocols/Modbus/Transport.Modbus.Server/ModbusRequestEventArgs.cs`。

- `RawBytes`：完整 ADU 的**精确副本**（TCP 上是 MBAP+PDU，RTU 上是地址+PDU+CRC，ASCII 上是二进制 ADU）—— 服务端从池化缓冲切出来时已物化，可安全长期持有。
- `UnitId` / `FunctionCode` / `StartAddress` / `Quantity`：由声明面运行时解析出的请求要素；具体功能码没有抽象语义时后两项取自声明面的解释结果。
- `Timestamp`：`DateTimeOffset.Now`（本机本地时间）。
- `ClientId`：`IP:Port` 或串口端口名；构造时可省（`null`）。
- 构造函数不校验 null 与范围，不抛异常。

事件是**同步回调**：订阅方在此做耗时工作会直接拖慢从站应答（TCP 单连接是串行处理）。要做重活请自己入队。

概念：[Learn · Server](../learn/advanced.md#server)。

### ModbusResponseEventArgs {#modbusresponseeventargs}

```csharp signature
public class ModbusResponseEventArgs : EventArgs
public byte[] RawBytes { get; }
public byte UnitId { get; }
public byte FunctionCode { get; }
public bool IsError { get; }
public byte ErrorCode { get; }
public DateTimeOffset Timestamp { get; }
public string? ClientId { get; }
public ModbusResponseEventArgs(byte[] rawBytes, byte unitId, byte functionCode, bool isError, byte errorCode = 0, string? clientId = null)
```

已发出响应的事件载荷。声明见 `src/protocols/Modbus/Transport.Modbus.Server/ModbusResponseEventArgs.cs`。

- `RawBytes`：响应 ADU（异常响应的功能码已带 `0x80` 位）。
- `UnitId` / `FunctionCode`：站号与**去异常位前**的功能码字节（异常响应时就是 `fc | 0x80`）。
- `IsError`：是否异常应答（服务端自己判的 `IsErrorResponse`，不是靠读字节猜）。
- `ErrorCode`：异常码，仅 `IsError` 时有意义，默认 0；取值见 [`ModbusErrorCode`](#modbuserrorcode)。
- `Timestamp`：本地时间；`ClientId`：TCP 的 `IP:Port` 或串口端口名，可空。
- 构造函数不抛异常。

本事件在写回传输**之前**触发（服务端先发事件再 `WriteAsync`），所以订阅方看到的响应顺序与线上写入顺序一致，但「事件已发生」不等于「字节已发出」。

概念：[Learn · Server](../learn/advanced.md#server)。

### ModbusRtuServer {#modbusrtuserver}

```csharp signature
public class ModbusRtuServer : IModbusServer
public ModbusRtuServer(IModbusDataStore dataStore, ModbusRtuServerOptions? options = null, ILogger<ModbusRtuServer>? logger = null)
public Task StartAsync(CancellationToken ct = default)
public async Task StopAsync(CancellationToken ct = default)
```

串口 RTU 从站。声明见 `src/protocols/Modbus/Transport.Modbus.Server/ModbusRtuServer.cs`。

- `dataStore`：点位存储，必填。
- `options`：串口名、波特率、数据位、停止位、校验、站号、帧间隔，见 [`ModbusRtuServerOptions`](#modbusrtuserveroptions)。
- `logger`：可省。

`StartAsync` 先预热 RTU 声明面运行时，再按 `FrameTimeoutMs * 2` 设读超时、`1000 ms` 设写超时打开串口；打开失败会释放串口与取消源后原样上抛。已在运行抛 `InvalidOperationException`，已释放抛 `ObjectDisposedException`。

帧边界靠 `FrameTimeoutMs` 的静默间隔判定，不用长度字段。

概念：[Learn · Server](../learn/advanced.md#server)。

### ModbusRtuServerOptions {#modbusrtuserveroptions}

```csharp signature
public class ModbusRtuServerOptions
public string PortName { get; set; } = "COM1";
public int BaudRate { get; set; } = 9600;
public int DataBits { get; set; } = 8;
public StopBits StopBits { get; set; } = StopBits.One;
public Parity Parity { get; set; } = Parity.None;
public byte UnitId { get; set; } = 1;
public int FrameTimeoutMs { get; set; } = 50;
public ModbusServerCompatibilityOptions? Compatibility { get; set; }
```

RTU 从站的串口参数。声明见 `src/protocols/Modbus/Transport.Modbus.Server/ModbusRtuServer.cs`。

- `PortName` / `BaudRate` / `DataBits` / `StopBits` / `Parity`：默认 `COM1` / 9600 / 8 / `One` / `None`。
- `UnitId = 1`：本站站号，必须设置（RTU 不支持广播应答）；站号 0 的广播请求会被处理但**不应答**。
- `FrameTimeoutMs = 50`：帧间隔，用于在没有长度字段的 RTU 帧上判边界（收到字节后静默超过该时长即认为整帧到齐）。底层 `SerialPort.ReadTimeout` 取它的 2 倍，写超时固定 1000 ms。
- `Compatibility`：可选复刻层兼容开关（默认 `null` = 严格 Modbus 语义），见 [`ModbusServerCompatibilityOptions`](#modbusservercompatibilityoptions)。设了 `RequestGate` 时不再按 `UnitId` 静默丢弃非本站帧，改由闸门决定拒答。

纯数据，不抛异常；端口打不开在 `StartAsync` 时原样上抛。见 [`ModbusRtuServer`](#modbusrtuserver)。

概念：[Learn · Server](../learn/advanced.md#server)。

### ModbusServerCompatibilityOptions {#modbusservercompatibilityoptions}

```csharp signature
public sealed class ModbusServerCompatibilityOptions
public bool UnboundedHoldingRegisterQuantity { get; set; }
public Func<byte, byte, int, int, bool>? RequestGate { get; set; }
```

从站的可选复刻层兼容开关（默认全部关闭 = 严格 Modbus 规范语义）。声明见 `src/protocols/Modbus/Transport.Modbus.Server/ModbusServerCompatibilityOptions.cs`。

- `UnboundedHoldingRegisterQuantity`：`true` 时 FC03 读保持寄存器跳过 `1..125` 数量上限，且数量 0 返回正常空应答（`03 00`）；地址/区间策略仍生效。
- `RequestGate`：逐请求闸门 `(unitId, functionCode, startAddress, quantity) => served`；返回 `false` 的请求按 profile 错误表的 `range-unavailable` 回 `ILLEGAL_DATA_ADDRESS`（`02`），而不是被静默忽略。

由 [`ModbusTcpServerOptions`](#modbustcpserveroptions) / [`ModbusRtuServerOptions`](#modbusrtuserveroptions) / [`ModbusAsciiServerOptions`](#modbusasciiserveroptions) 的 `Compatibility` 传入，或直接传给 [`ModbusPduHandler`](#modbuspduhandler)。

概念：[Learn · Server](../learn/advanced.md#server)。

### ModbusServerServiceCollectionExtensions {#modbusserverservicecollectionextensions}

```csharp signature
public static class ModbusServerServiceCollectionExtensions
public static IServiceCollection AddModbusServer(this IServiceCollection services)
public static IServiceCollection AddModbusTcpServer(this IServiceCollection services, Action<ModbusTcpServerOptions>? configure = null)
public static IServiceCollection AddModbusRtuServer(this IServiceCollection services, Action<ModbusRtuServerOptions>? configure = null)
public static IServiceCollection AddModbusAsciiServer(this IServiceCollection services, Action<ModbusAsciiServerOptions>? configure = null)
```

从站服务器的 DI 入口。声明见 `src/protocols/Modbus/Transport.Modbus.Server/ModbusServerServiceCollectionExtensions.cs`。

- 四个方法都先 `TryAddSingleton<DataStore>()` + `TryAddSingleton<IModbusDataStore>(同一实例)` —— 存储是共享单例，注入 `DataStore` 还是 `IModbusDataStore` 拿到的是同一个对象。
- `AddModbusServer()`：只注册存储，不自带 `IModbusServer`（自己 `new` 服务器、或只用存储做测试时用）。
- `AddModbusTcpServer(configure = null)` / `AddModbusRtuServer(…)` / `AddModbusAsciiServer(…)`：再 `TryAddSingleton<IModbusServer>` 注册对应服务器；`configure` 走 `services.Configure<T>` 设置 options（省则用 options 类默认值）。
- `IModbusServer` 只有一个槽位，且用 `TryAddSingleton`：同一容器里先注册的变体赢，混装两个传输变体只有第一个生效。
- 不抛异常，返回同一个 `IServiceCollection`。

```csharp
using Microsoft.Extensions.DependencyInjection;
using Transport.Modbus.Server;

ServiceCollection serverServices = new();
serverServices.AddModbusTcpServer(o => o.Port = 15502);
```

概念：[Learn · Server](../learn/advanced.md#server)。

### ModbusTcpServer {#modbustcpserver}

```csharp signature
public class ModbusTcpServer : IModbusServer
public ModbusTcpServer(IModbusDataStore dataStore, ModbusTcpServerOptions? options = null, ILogger<ModbusTcpServer>? logger = null)
public Task StartAsync(CancellationToken ct = default)
public async Task StopAsync(CancellationToken ct = default)
```

TCP 从站。声明见 `src/protocols/Modbus/Transport.Modbus.Server/ModbusTcpServer.cs`。

- `dataStore`：点位存储，必填。
- `options`：端口（默认 502）、监听地址（默认 Any）、最大并发连接数（默认 32）、从站 ID（`0` = 应答所有 ID），见 [`ModbusTcpServerOptions`](#modbustcpserveroptions)；省略用默认值。
- `logger`：可省。

`StartAsync` 先在监听之前预热声明面运行时（首次构建要解析两份语料，冷启动约 1.7 s，留到第一帧会吃掉客户端读超时），再 `TcpListener.Start()`。抛 `InvalidOperationException`（已在运行）、`ObjectDisposedException`（已释放）；端口被占由 `TcpListener` 原样上抛。

`StopAsync` 取消接受循环、停监听并释放所有连接，未运行时直接返回。

```csharp
using Transport.Modbus.Server;

DataStore store = new();
store.WriteHoldingRegister(0, 42);
await using ModbusTcpServer server = new(store, new ModbusTcpServerOptions { Port = 15502, UnitId = 1 });
await server.StartAsync();
```

概念：[Learn · Server](../learn/advanced.md#server)。

### ModbusTcpServerOptions {#modbustcpserveroptions}

```csharp signature
public class ModbusTcpServerOptions
public int Port { get; set; } = 502;
public IPAddress ListenAddress { get; set; } = IPAddress.Any;
public int MaxConnections { get; set; } = 32;
public byte UnitId { get; set; } = 0;
public ModbusServerCompatibilityOptions? Compatibility { get; set; }
```

TCP 从站的监听参数。声明见 `src/protocols/Modbus/Transport.Modbus.Server/ModbusTcpServer.cs`。

- `Port = 502`：监听端口；`0` 可让 OS 分配（实际端口从服务器实例读）。
- `ListenAddress = IPAddress.Any`：监听地址，默认所有网卡；只想本地可见就设 `IPAddress.Loopback`。
- `MaxConnections = 32`：并发连接上限。超限时**新连接被直接关闭并记 Warning**，不排队、不拒绝已有连接。
- `UnitId = 0`：0 表示应答所有单元号；非 0 只应答匹配的连接请求，其余静默丢弃（不回异常应答，保持连接）。
- `Compatibility`：可选复刻层兼容开关（默认 `null` = 严格 Modbus 语义），见 [`ModbusServerCompatibilityOptions`](#modbusservercompatibilityoptions)。

纯数据，不抛异常。见 [`ModbusTcpServer`](#modbustcpserver)。

概念：[Learn · Server](../learn/advanced.md#server)。
