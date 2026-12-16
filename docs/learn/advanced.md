# Learn · 第二段（深入） {#learn-第二段深入}

第一段走完一次读写；这一段回头讲每个环节为什么这样设计。按顺序读。

## Compiled channel {#compiled-channel}

**问题。** 把语料当成运行期解释的指令，每一帧都要做字段查找、字典取值、装箱比较。
成帧探针每帧都要回答「这帧多长」，解释器在这个热路径上分配太多。

**概念。** 编译式通道（ADR-0012 终态）：语料在**构建期**被生成器编译成 C#，运行期直接调生成代码。
`ModbusCompiledCodec.g.cs` 里有 `DecodeRoot`/`EncodeRoot`/`ComputeLength` 和三个帧长探针方法。
没有解释器、没有回退开关 —— 编解码只有这一条路径。

**工作。** 工程级 opt-in：

```xml
<PropertyGroup>
  <MSpecCompiledCodec>Transport.Modbus.Codec|ModbusCompiledCodec|ModbusADU</MSpecCompiledCodec>
</PropertyGroup>
```

未声明这个属性的工程行为零变化。

**解锁。** 生成器本身，下一节。

## CodeGen {#codegen}

**问题。** 生成代码必须和语料语义逐字对齐：`curPos` 相对类型起点、表达式优先级复刻、
`virtual` 字段不占线宽。生成器和解析器如果各写一套语义，两边迟早分叉。

**概念。** `MSpecCompiledEmitter` 与 [`MSpecParser`](../reference/mspec.md#mspecparser) 共用**同一份**解析器源码（分析器工程链入），
生成代码与解析期看到的是同一棵 AST。三条生成面互不替代：`ProtocolMetadataMap` 决定 Resources/包装 codec 形态；
`<MSpecCompiledCodec>` 决定编译式通道；服务端声明面有独立的构建期闸（`MSPEC100`）。

**坑。** `AdditionalFiles` 路径必须含子目录；`EMBEDDED` 资源名靠 `LogicalName` 冻结 ——
语料挪目录时资源名不变，否则 [`MSpecProtocolRegistry`](../reference/mspec.md#mspecprotocolregistry) 与全部测试同时漂移。

**解锁。** 程序怎么知道用哪个 codec？下一节。

## Registry {#registry}

**问题。** 一个进程可能装多个协议包。按协议名创建 codec 需要一张表，但这张表容易撒谎：
登记了没有语料资源的协议，运行时才 `FileNotFoundException`。

**概念。** [`MSpecProtocolRegistry`](../reference/mspec.md#mspecprotocolregistry) **只登记本仓真实嵌入资源的协议**
（现在是 modbus-only）。双向守卫测试同时校验「注册表 → 嵌入资源」与「嵌入资源 → 注册表」。
Modbus 的 codec 不走注册表的运行期解析 —— 它由编译式通道直接生成。

**解锁。** 协议层讲完，回到设备层：一次读很多点位时的地址合并。

## AddressMerger {#addressmerger}

**问题。** 一千个点位逐个发请求，一分钟只能轮一遍。相邻寄存器应该合并成一次 FC03，
但合并太激进会跨区、跨越上限、或把稀疏地址拼成巨大的帧。

**概念。** [`IAddressMerger`](../reference/core.md#iaddressmerger) 决定哪些地址合成一次请求。
内置策略：`Contiguous`（只合连续）、`FixedRegion`（固定窗口）、`NumericJump`（按寄存器数预算）、
`PercentageJump`（按字节百分比预算）、`Auto`（按协议选）。

**工作。** 结果按 `AddressDescriptor.Id` 拆回，调用方拿到的永远是点位级结果。

**解锁。** 请求要落到一条连接上，下一节。

## ConnectionPool {#connectionpool}

**问题。** 每台设备各开一条 TCP 连接，现场几十台设备就是几十条连接；
断线重连的时序还要和设备状态机对齐。

**概念。** 连接池按连接标识复用 [`ITransport`](../reference/core.md#itransport)，
`MaxConnectionsPerKey` 限每个键的并发、`IdleTimeout` 回收空闲连接。设备参数上的 `KeepConnect`
目前没有消费者，改它不影响连接。

**解锁。** 串口线还要配流控：下一节。

## Serial flow control {#serial-flow-control}

**问题。** 有些串口设备要求硬件流控：发之前等对端 CTS、收之前要求 DSR 有效；
RS-485 半双工还要宿主在每次发送期间手动拉高 RTS、发完放下。`SerialPort` 没有 DSR/CTS 开关，
手动 RTS 的时序也得宿主自己排。

**概念。** [`ComTransportOptions`](../reference/core.md#comtransportoptions) 的 `DtrControl` / `RtsControl`
（[`SerialDtrControl`](../reference/core.md#serialdtrcontrol) / [`SerialRtsControl`](../reference/core.md#serialrtscontrol)）
把 DTR / RTS 线映射到串口控制线；缺省 `Unspecified` 不碰线，旧行为不变。
`RtsControl = Manual` 是唯一的逐次改线模式：拉高 RTS → `RtsDelayBeforeSendMs` → 写 + flush → `RtsDelayAfterSendMs` → 释放。
`WaitForDsr` / `WaitForCts` 打开 DSR 敏感性与 CTS 门控：它们不在 `SerialPort` 属性上，只能读写 Win32 DCB
（`fDsrSensitivity` / `fOutxCtsFlow`），**仅 Windows 生效**；其它平台、无句柄或调用失败一律跳过并记日志。

**工作。**

```csharp
using System.IO.Ports;
using Transport.Configuration;

ComTransportOptions port = new()
{
    PortName = "COM3",
    BaudRate = 9600,
    Parity = Parity.None,
    DtrControl = SerialDtrControl.Enable,
    RtsControl = SerialRtsControl.Manual,
    RtsDelayBeforeSendMs = 5,
    RtsDelayAfterSendMs = 5,
    WaitForCts = true,
};
```

**解锁。** 谁来定时发起轮询，下一节。

## Scheduling {#scheduling}

**问题。** 轮询要按间隔跑，但上一次请求还没回来时不能叠发；进程挂起后醒来，
错过的触发点应该跳过而不是补跑十次。

**概念。** [`IWorkScheduler`](../reference/core.md#iworkscheduler) 跑 [`IScheduledWork`](../reference/core.md#ischeduledwork)，
[`ITrigger`](../reference/core.md#itrigger) 决定何时触发（Manual / Interval / Once），
[`IFailurePolicy`](../reference/core.md#ifailurepolicy) 决定连续失败后怎么退避。
misfire 语义：同一任务不重入，错过的时刻跳过。

**工作。** `services.AddScheduling()` 注册；虚拟时钟测试保证不依赖真实等待。

**解锁。** 这些组件怎么被装配起来，下一节。

## Endian {#endian}

**问题。** 一个 32 位值跨两个寄存器。字节在寄存器里怎么排、两个寄存器谁先谁后 ——
这两件事合起来有四种组合。猜错一个，读数就是错的，而且错得「看起来合理」。

**概念。** [`Endian`](../reference/core.md#endian) 把两件事分开：字节序（大端/小端）与字序
（低字在前/高字在前），四个值覆盖全部组合。它属于设备参数，不属于协议 ——
同一台 Modbus PLC，不同厂家的 32 位点位可以配不同值。

```csharp signature
BigEndianLsb,
BigEndianMsb,
LittleEndianLsb,
LittleEndianMsb
```

**工作。** 配置里写 `"Endian": "BigEndianLsb"`；它也是
[`ModbusDeviceParameters`](../reference/modbus.md#modbusdeviceparameters) 的默认值。
浮点数还多一层：`DataFormat` 决定何时按 `float` 解释。

**解锁。** 这些参数怎么从配置文件流到设备，下一节。

## Configuration {#configuration}

**问题。** 现场的设备清单在运维手里，不在开发者手里。改一台设备的 IP 不应该重新编译。

**概念。** [`TransportConfiguration`](../reference/core.md#transportconfiguration) 是配置模型：
`Global`（[`GlobalOptions`](../reference/core.md#globaloptions)） / 连接池段（[`ConnectionPoolOptions`](../reference/core.md#connectionpooloptions)） / `Devices`。`AddTransportConfiguration` 绑定配置、注册校验器、
传输工厂、设备工厂与热更新器。[`IConfigurationValidator`](../reference/core.md#iconfigurationvalidator)
在装配期拦截非法配置，[`IConfigurationReloader`](../reference/core.md#iconfigurationreloader) 做增量热更新。

**解锁。** 配置里的 `Protocol` 字符串怎么变成设备，下一节。

## DeviceFactory {#devicefactory}

**问题。** 配置只说「协议 = Modbus，参数 = 一段 JSON」。谁来把这段 JSON 变成 [`IDevice`](../reference/core.md#idevice)？

**概念。** [`IDeviceFactory`](../reference/core.md#idevicefactory) 按协议名查注册的创建器，
解析参数（[`IDeviceParameters`](../reference/core.md#ideviceparameters)），创建对应设备。
协议包通过 [`IDeviceProtocolRegistrar`](../reference/core.md#ideviceprotocolregistrar) 注册自己 ——
配置校验的协议白名单实时读这份注册，不再硬编码。
参数本身不是靠 `JsonElement` 解析的：`IConfiguration` 的 binder 不填 `JsonElement`，
配置驱动加载走 [`IDeviceParameterBinder`](../reference/core.md#ideviceparameterbinder) 的配置节原生绑定，
代码内构造的条目才退回 `JsonElement` 通道，统一入口是 [`DeviceParameterResolutionExtensions`](../reference/core.md#deviceparameterresolutionextensions)。

**解锁。** 反过来：让别人来读你，下一节。

## Server {#server}

**问题。** 现场调试需要一台「假设备」；真实网关有时也要当从站。主站代码不能直接复用成从站。

**概念。** [`IModbusServer`](../reference/server.md#imodbusserver) 是服务端接口；
[`IModbusDataStore`](../reference/server.md#imodbusdatastore) 是点位存储（四区各一段地址空间）；
PDU 由 [`ModbusPduHandler`](../reference/server.md#modbuspduhandler) 解析并回帧。三个传输（TCP/RTU/ASCII）共享同一套 PDU 逻辑。

**工作。** 快速起一个从站见 [Quick start · CLI](../quickstart/cli.md)。

**解锁。** 服务端的行为怎么用声明描述，下一节。

## Declaration surface {#declaration-surface}

**问题。** 服务端的命令表、路由、错误码如果写死在 switch 里，加一条命令就要改代码、改测试、
再祈祷线格式没漂移。

**概念。** 服务端声明面：`modbus-server.mspec` 用声明描述 profile、命令、路由路径、应答值树模板、
区间读写原语与错误表。构建期由 `MSPEC100` 闸校验（类型不存在 / 字段改名 / effect 不在词表 ⇒ 构建失败），
运行期由 [`MSpecServerRuntime`](../reference/mspec.md#mspecserverruntime) 执行。
[`ModbusPduHandler`](../reference/server.md#modbuspduhandler) 不再持有 case 名分派表。

**解锁。** 地址窗口与兼容开关，下一节。

## Address window {#address-window}

**问题。** 从站对外只服务一段地址。窗口外的请求若静默回 0，主站会当成读数；若回 `03`，
主站会当成「地址存在、值非法」—— 两种都让调用方走错分支。Modbus 的语义是：地址不在窗口内回 `02`
（ILLEGAL_DATA_ADDRESS），数量或数据值非法才回 `03`。

**概念。** [`IModbusAddressPolicy`](../reference/server.md#imodbusaddresspolicy) 是可选的地址窗口闸门：
[`DataStore`](../reference/server.md#datastore) 的 `AddressPolicy` 非空时，FC01–06 / 0F / 10 八个基础读写入口
在窗口外抛 [`MSpecServerRangeViolationException`](../reference/mspec.md#mspecserverrangeviolationexception)
（语义键 `range-unavailable`），由声明面按语义键查错误表回 `02`；`AddressPolicy` 为 null 时行为不变。
复刻宿主（ModSim 对齐样例）的开关在 [`ModbusServerCompatibilityOptions`](../reference/server.md#modbusservercompatibilityoptions)：
`UnboundedHoldingRegisterQuantity` 放开 FC03 的 1..125 数量上限（数量 0 回空响应），
`RequestGate` 按 unit id 拒答并走同一错误表回 `02`；默认全关即严格 Modbus。

**结束。** 回到 [Learn 入口](index.md)，或去 [Reference](../reference/index.md) 查具体签名。


