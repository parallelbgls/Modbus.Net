/*
 * Modbus 服务端声明面（server declaration face）—— 19 条命令全部声明。
 *
 * 本文件承担四项职责：
 *   ① **路由**：请求帧解码后，命令身份从判别字段路径取（`pdu.functionFlag`），再由命令映射表
 *      `commandMap` 归一成 op 名（判别值 3 → read-holding-registers / 16 → write-multiple-registers）。
 *   ② **构建期路径校验**：`MSpecServerDeclaration.Build` 逐段走 AST 校验路径，语料里
 *      `functionFlag` 改名 / 挪层 / 错别字 ⇒ CodeGen 报 MSPEC100，`dotnet build` 直接失败。
 *   ③ **业务语义**：区间读写原语、约束四件套、应答值树模板、拒绝与错误表。
 *   ④ **命令条目期望**：`expectedOps` 与命令表逐值一致，少一条即构建红。
 *
 * 命令表与范围
 * -----------------------
 *   19 条命令**全部**在本文件声明，服务端 C# 侧不再有按 case 名的分派：
 *     · 读区间 4 条（FC01/02/03/04）       → `range-read`
 *     · 写多   2 条（FC15/16）             → `range-write`
 *     · 写单   2 条（FC05/06）             → `custom`（请求只有标量，见下）
 *     · 复合  11 条（FC07/08/11/12/17/20/21/22/23/24/43） → `custom`
 *
 * 🔴 「无分派机制」的正确读法：归零的是**分派机制** —— 「哪条命令归谁处理」由本文件的
 * `commandMap` + 命令表决定，C# 里没有 `caseName switch`、也没有按命令码的字典分派。**不等于**
 * 「全部语义都在语料」：`custom` 原语的**副作用与取值**仍在宿主处理器里（`MSpecServerCustomEffects`
 * 的常量登记表），语料只声明「这条命令存在、它的应答长什么样、它把哪些落点回显/落到哪里」。
 *
 * 🔴 FC05/06 为什么是 `custom` 而不是 `put` / `range-write`
 * ---------------------------------------------------------
 * 这两条请求的 PDU 只有 `address` + **标量** `value`（`modbus.mspec`：
 * `ModbusPDUWriteSingleCoilRequest` / `ModbusPDUWriteSingleRegisterRequest`），没有数量字段、也没有值区数组。
 *   - `range-write` 要求 `quantityPath`（数量从请求字段取）与 `valuePath` 指向**数组**；两条都缺 ⇒
 *     声明不出来（`ResolveWireValues` 会在数组判定处拒绝标量），把数量写成常量属词表外的能力，本卡不做。
 *   - `put` 的语义是「把请求的**摊平字段路径**（`pdu.address` / `pdu.value`）写进键值数据源」，
 *     那是文本键值模型，与 Modbus 的 16 位地址空间是两套寻址（同一个寄存器会同时有「键」和「地址」两个身份）。
 *   ⇒ 取词表里唯一诚实的形态：`effect='custom'` + 显式登记的宿主扩展点（`modbus-write-single-coil` /
 *   `modbus-write-single-register`，登记在 `MSpecServerCustomEffects`）。约束（FC05 的电平只许
 *   `0xFF00`/`0x0000`）**仍留在声明面**（`requireEnum`），失败帧也由声明面的拒绝模板产出。
 *
 * 🔴 11 条复合命令为什么也只是 `custom`（而不是新原语）
 * ---------------------------------------------------
 * 它们的语义是「按协议文档执行一段设备内部动作」（诊断寄存器的子功能分派、文件记录的读写、FIFO 指针、
 * 设备标识对象表）—— 那是**数据存储**的行为，不是「地址 → 数据」的区间原语，也不是键值模型。
 * 这类命令**保留手写实现**，但**必须登记**在封闭的 `customEffect` 常量表里（零反射），
 * 于是「有哪些命令」仍然只由本文件决定，C# 侧只剩「给定请求树怎么做」。
 * 应答形状（哪些字段回显请求、哪些字段落原语输出、落哪个成员）**全部在本文件**声明。
 *
 * 🔴 `$data.<成员路径>`（右值形态）
 * ---------------------------------------------------------------
 * 一条命令的原语可能产出**多个应答字段**（FC11 的状态 + 事件计数、FC12 再加消息计数与事件数组、
 * FC43 的一致性等级与后续标志都来自数据源/设备属性）。裸 `$data` 只能落一个落点，所以右值多出一种
 * 「在同一份原语输出里点成员」的形态：`pdu.status=$data.status`。
 *   · 来源仍是**原语输出**（不是新的一类右值），只是把落点细化到成员；
 *   · 成员路径不走 `replyRootType` 的 AST 校验（输出面由宿主处理器决定），运行期取不到即 fail-loud；
 *   · 允许出现多次，但裸 `$data` 仍只许一次且落点必须等于 `outputPath`。
 *
 * 🔴 为什么 FC43 的 `conformityLevel` / `moreFollows` 走 `$data` 而不是字面量
 * -----------------------------------------------------------------------
 * mspec 的字符串字面量**不能含双引号**（`STRING_CHARACTER : ~["\\\r\n]`），而应答模板的文本字面量
 * 必须写成 `"NO_MORE_OBJECTS_AVAILABLE"` —— 两者在语料里无法共存。数值字面量也不行：数值枚举的
 * 编码通道是「成员名 → 线上常量」（`EnumWire_`），数字会被当成未知成员写成 0。
 * ⇒ 这两个**设备属性**由宿主处理器的输出提供（`$data.conformityLevel` / `$data.moreFollows`），
 * 落点仍由本文件声明。`individualAccess`（位）与 `nextObjectId`（数值）用字面量即可。
 *
 * 三份 profile 与 `replyEnvelopeFields`
 * ----------------------------------------
 * TCP / RTU / ASCII 的差别不只是成帧层：**应答外壳的字段集本身就随传输变**
 * （TCP 回显 `transactionIdentifier` + `unitIdentifier`，RTU/ASCII 只有 `address`）。
 * 而命令级 `replyTemplate` 是「整份覆盖」，三份 profile 又共用**同一张命令表**（同一批 op 类型）
 * —— 把某一种外壳回显写进命令模板，另外两份 profile 的应答就编不出来（回显路径取不到值 ⇒ 组帧失败）。
 * 所以外壳回显放在 profile 级的新字段 `replyEnvelopeFields`（**恒定追加**、在命令模板之前应用），
 * 命令模板只描述 PDU 形状。这样三维（driver / 命令 / 成功-拒绝）互不纠缠：
 *   - profile：外壳回显（`replyEnvelopeFields`）+ 错误面（`errorTable` / `errorReply*`）+ 拒绝模板（`reject*`）
 *   - 命令：PDU 形状（`replyCase` + `replyTemplate`）
 *
 * 与 .g4 的关系：**零改动**。发现位用属性（`serverProfile` / `serverOp`），取值位用 mspec 1.0
 * 既有的 `[const]` 字段默认值文本；路径只是 `[const string]` 的取值，解析器原样回读。
 */

// 服务端 profile —— 二进制封套（envelope='binary'）
//
// 必填集（BuildBinaryEnvelope）：requestRootType / responseRootType / successCode /
// requestTypeParams / responseTypeParams / commandIdentity（+ commandPath 或 commandCasePath）
// + replyTemplate / replyCase / outputPath。
// 🔴 文本封套那 20 个字段在这里**不许出现**（两套模型并存会让「身份从哪来」有两个答案）。

[type ModbusTcpServerProfile
    serverProfile='"modbus-tcp"'
    [const string 16  envelope             "binary"]

    // 根：ModbusADU 本身就是判别类型（driverType 选 TCP/RTU/ASCII 信封）。
    [const string 32  requestRootType      "ModbusADU"]
    [const string 32  responseRootType     "ModbusADU"]

    // 判别参数是**解码/编码前置**：不传 ⇒ 判别取缺省值（探针实测 parameters=null 时 Decode 返回 null）。
    [const string 96  requestTypeParams    "driverType=MODBUS_TCP,response=false"]
    [const string 96  responseTypeParams   "driverType=MODBUS_TCP,response=true"]

    // 应答模板缺省（被每条命令的 `replyCase`/`replyTemplate` 整体覆盖）：
    // 二进制必填集要求 profile 有这三项，这里给读寄存器的形状作为可读的缺省。
    [const string 1024 replyTemplate       "pdu.value=$data"]
    [const string 96  replyCase            "ModbusPDUReadHoldingRegistersResponse"]
    [const string 96  outputPath           "pdu.value"]

    // 🔴 应答**外壳**固定项：TCP 的事务号与站号必须回显请求值（应用协议 §4.1），
    //    而语料没有隐含机制替我们做这件事 —— 不给就编出 0000。放在 profile 上是因为它随 driver 变。
    [const string 512 replyEnvelopeFields  "transactionIdentifier=@transactionIdentifier;unitIdentifier=@unitIdentifier"]

    // 拒绝应答：约束违反 ⇒ 异常 PDU。异常 case 是 `errorFlag=true` 选中的 `ModbusPDUError`
    // （只有一个 `exceptionCode`），与成功应答不是同一棵树，所以 case/模板都必须单独声明。
    [const string 96  rejectCase           "ModbusPDUError"]
    [const string 1024 rejectTemplate      "pdu.errorFlag=true;pdu.functionFlag=@pdu.functionFlag;pdu.exceptionCode=$data"]

    // 错误面：未知命令 / 数据源侧失败 ⇒ 同样按异常 PDU 应答（码值来自错误表）。
    [const string 96  errorReplyCase       "ModbusPDUError"]
    [const string 96  errorCodePaths       "pdu.exceptionCode"]
    [const string 512 errorReplyFields     "pdu.errorFlag=true;pdu.functionFlag=@pdu.functionFlag"]
    [const string 1024 errorTable          "unknown-command=ILLEGAL_FUNCTION;bad-address=ILLEGAL_DATA_ADDRESS;bad-quantity=ILLEGAL_DATA_VALUE;bad-byte-count=ILLEGAL_DATA_VALUE;bad-value=ILLEGAL_DATA_VALUE;range-unavailable=ILLEGAL_DATA_ADDRESS"]

    // 命令身份：判别字段路径（uint 7 functionFlag ⇒ 解码成整数 3/16/…，不是「位切片」）。
    [const string 64  commandIdentity      "field-path"]
    [const string 64  commandPath          "pdu.functionFlag"]

    // 判别值 → op 名（serverOp）。**19 条全部登记**：表外判别值不属于声明面，
    // 服务端据此按错误表的 `unknown-command` 拒绝（没有第二套 C# 分派可以回落）。
    [const string 1024 commandMap          "1=read-coils;2=read-discrete-inputs;3=read-holding-registers;4=read-input-registers;5=write-single-coil;6=write-single-register;7=read-exception-status;8=diagnostics;11=get-comm-event-counter;12=get-comm-event-log;15=write-multiple-coils;16=write-multiple-registers;17=report-server-id;20=read-file-record;21=write-file-record;22=mask-write-register;23=read-write-multiple-registers;24=read-fifo-queue;43=read-device-identification"]

    [const string 16  successCode          "0"]

    // 命令条目期望：命令码清单，必须与 serverOp 表完全一致。
    [const string 96  expectedOps          "1,2,3,4,5,6,7,8,11,12,15,16,17,20,21,22,23,24,43"]
]

[type ModbusRtuServerProfile
    serverProfile='"modbus-rtu"'
    [const string 16  envelope             "binary"]
    [const string 32  requestRootType      "ModbusADU"]
    [const string 32  responseRootType     "ModbusADU"]
    [const string 96  requestTypeParams    "driverType=MODBUS_RTU,response=false"]
    [const string 96  responseTypeParams   "driverType=MODBUS_RTU,response=true"]
    [const string 1024 replyTemplate       "pdu.value=$data"]
    [const string 96  replyCase            "ModbusPDUReadHoldingRegistersResponse"]
    [const string 96  outputPath           "pdu.value"]

    // RTU 的 ADU 只有站号（`address`）：**没有** transactionIdentifier / unitIdentifier ——
    // 这正是外壳回显必须留在 profile 上的原因（三份 profile 共用同一张命令表）。
    [const string 512 replyEnvelopeFields  "address=@address"]

    [const string 96  rejectCase           "ModbusPDUError"]
    [const string 1024 rejectTemplate      "pdu.errorFlag=true;pdu.functionFlag=@pdu.functionFlag;pdu.exceptionCode=$data"]
    [const string 96  errorReplyCase       "ModbusPDUError"]
    [const string 96  errorCodePaths       "pdu.exceptionCode"]
    [const string 512 errorReplyFields     "pdu.errorFlag=true;pdu.functionFlag=@pdu.functionFlag"]
    [const string 1024 errorTable          "unknown-command=ILLEGAL_FUNCTION;bad-address=ILLEGAL_DATA_ADDRESS;bad-quantity=ILLEGAL_DATA_VALUE;bad-byte-count=ILLEGAL_DATA_VALUE;bad-value=ILLEGAL_DATA_VALUE;range-unavailable=ILLEGAL_DATA_ADDRESS"]

    [const string 64  commandIdentity      "field-path"]
    [const string 64  commandPath          "pdu.functionFlag"]
    [const string 1024 commandMap          "1=read-coils;2=read-discrete-inputs;3=read-holding-registers;4=read-input-registers;5=write-single-coil;6=write-single-register;7=read-exception-status;8=diagnostics;11=get-comm-event-counter;12=get-comm-event-log;15=write-multiple-coils;16=write-multiple-registers;17=report-server-id;20=read-file-record;21=write-file-record;22=mask-write-register;23=read-write-multiple-registers;24=read-fifo-queue;43=read-device-identification"]
    [const string 16  successCode          "0"]
    [const string 96  expectedOps          "1,2,3,4,5,6,7,8,11,12,15,16,17,20,21,22,23,24,43"]
]

[type ModbusAsciiServerProfile
    serverProfile='"modbus-ascii"'
    [const string 16  envelope             "binary"]
    [const string 32  requestRootType      "ModbusADU"]
    [const string 32  responseRootType     "ModbusADU"]
    [const string 96  requestTypeParams    "driverType=MODBUS_ASCII,response=false"]
    [const string 96  responseTypeParams   "driverType=MODBUS_ASCII,response=true"]
    [const string 1024 replyTemplate       "pdu.value=$data"]
    [const string 96  replyCase            "ModbusPDUReadHoldingRegistersResponse"]
    [const string 96  outputPath           "pdu.value"]

    // ASCII 的二进制 ADU 与 RTU 同形（address + PDU + LRC）：hex 折叠由服务端/客户端 codec 做，
    // 声明面只看折叠后的二进制帧。
    [const string 512 replyEnvelopeFields  "address=@address"]

    [const string 96  rejectCase           "ModbusPDUError"]
    [const string 1024 rejectTemplate      "pdu.errorFlag=true;pdu.functionFlag=@pdu.functionFlag;pdu.exceptionCode=$data"]
    [const string 96  errorReplyCase       "ModbusPDUError"]
    [const string 96  errorCodePaths       "pdu.exceptionCode"]
    [const string 512 errorReplyFields     "pdu.errorFlag=true;pdu.functionFlag=@pdu.functionFlag"]
    [const string 1024 errorTable          "unknown-command=ILLEGAL_FUNCTION;bad-address=ILLEGAL_DATA_ADDRESS;bad-quantity=ILLEGAL_DATA_VALUE;bad-byte-count=ILLEGAL_DATA_VALUE;bad-value=ILLEGAL_DATA_VALUE;range-unavailable=ILLEGAL_DATA_ADDRESS"]

    [const string 64  commandIdentity      "field-path"]
    [const string 64  commandPath          "pdu.functionFlag"]
    [const string 1024 commandMap          "1=read-coils;2=read-discrete-inputs;3=read-holding-registers;4=read-input-registers;5=write-single-coil;6=write-single-register;7=read-exception-status;8=diagnostics;11=get-comm-event-counter;12=get-comm-event-log;15=write-multiple-coils;16=write-multiple-registers;17=report-server-id;20=read-file-record;21=write-file-record;22=mask-write-register;23=read-write-multiple-registers;24=read-fifo-queue;43=read-device-identification"]
    [const string 16  successCode          "0"]
    [const string 96  expectedOps          "1,2,3,4,5,6,7,8,11,12,15,16,17,20,21,22,23,24,43"]
]

// 命令表（三份 profile 共用同一张表）
//
// effect 词表（封闭原语集）：ack | put | lookup | lookup-or-put | dump | range-read | range-write | custom。
// 数量上下界取 Modbus 应用协议 V1.1b3 的规范值：
//   读位 2000（§6.1/§6.2）、读寄存器 125（§6.3/§6.4）、写位 1968（§6.11）、写寄存器 123（§6.12）。

// FC01 读线圈（§6.1）：位空间，LSB-first 打包
[type ModbusServerOpReadCoils
    serverOp='"read-coils"'
    [const string 16  requestCn       "1"]
    [const string 32  effect          "range-read"]
    [const string 32  space           "coil"]
    [const string 96  addressPath     "pdu.startingAddress"]
    [const string 96  quantityPath    "pdu.quantity"]
    [const string 16  elementPacking  "bit-lsb"]
    [const string 16  elementWidth    "1"]
    [const string 32  minCount        "1"]
    [const string 32  maxCount        "2000"]
    [const string 32  violationCode   "ILLEGAL_DATA_VALUE"]
    [const string 96  replyCase       "ModbusPDUReadCoilsResponse"]
    [const string 1024 replyTemplate  "pdu.value=$data"]
]

// FC02 读离散输入（§6.2）：位空间，LSB-first 打包（只读空间，数据源侧没有写入口）
[type ModbusServerOpReadDiscreteInputs
    serverOp='"read-discrete-inputs"'
    [const string 16  requestCn       "2"]
    [const string 32  effect          "range-read"]
    [const string 32  space           "discrete-input"]
    [const string 96  addressPath     "pdu.startingAddress"]
    [const string 96  quantityPath    "pdu.quantity"]
    [const string 16  elementPacking  "bit-lsb"]
    [const string 16  elementWidth    "1"]
    [const string 32  minCount        "1"]
    [const string 32  maxCount        "2000"]
    [const string 32  violationCode   "ILLEGAL_DATA_VALUE"]
    [const string 96  replyCase       "ModbusPDUReadDiscreteInputsResponse"]
    [const string 1024 replyTemplate  "pdu.value=$data"]
]

// FC03 读保持寄存器（§6.3）：寄存器空间，大端 2 字节元素
[type ModbusServerOpReadHoldingRegisters
    serverOp='"read-holding-registers"'
    [const string 16  requestCn       "3"]
    [const string 32  effect          "range-read"]
    [const string 32  space           "holding-register"]
    [const string 96  addressPath     "pdu.startingAddress"]
    [const string 96  quantityPath    "pdu.quantity"]
    [const string 16  elementPacking  "byte"]
    [const string 16  elementWidth    "2"]
    [const string 32  minCount        "1"]
    [const string 32  maxCount        "125"]
    [const string 32  violationCode   "ILLEGAL_DATA_VALUE"]
    [const string 96  replyCase       "ModbusPDUReadHoldingRegistersResponse"]
    [const string 1024 replyTemplate  "pdu.value=$data"]
]

// FC04 读输入寄存器（§6.4）
[type ModbusServerOpReadInputRegisters
    serverOp='"read-input-registers"'
    [const string 16  requestCn       "4"]
    [const string 32  effect          "range-read"]
    [const string 32  space           "input-register"]
    [const string 96  addressPath     "pdu.startingAddress"]
    [const string 96  quantityPath    "pdu.quantity"]
    [const string 16  elementPacking  "byte"]
    [const string 16  elementWidth    "2"]
    [const string 32  minCount        "1"]
    [const string 32  maxCount        "125"]
    [const string 32  violationCode   "ILLEGAL_DATA_VALUE"]
    [const string 96  replyCase       "ModbusPDUReadInputRegistersResponse"]
    [const string 1024 replyTemplate  "pdu.value=$data"]
]

// FC05 写单线圈（§6.5）：请求只有 address + 标量 value（0xFF00 通 / 0x0000 断）
//   - requireEnum 留在声明面：电平非法 ⇒ 声明面的拒绝模板产出 0x85 0x03
//   - 写副作用走登记的宿主扩展点（见文件头「为什么是 custom」）
//   - 应答是**回显**请求的 address + value（不是 $data：本命令没有原语输出）
[type ModbusServerOpWriteSingleCoil
    serverOp='"write-single-coil"'
    [const string 16  requestCn       "5"]
    [const string 32  effect          "custom"]
    [const string 64  customEffect    "modbus-write-single-coil"]
    [const string 96  requireEnum     "pdu.value=0xFF00|0x0000"]
    [const string 32  violationCode   "ILLEGAL_DATA_VALUE"]
    [const string 96  replyCase       "ModbusPDUWriteSingleCoilResponse"]
    [const string 1024 replyTemplate  "pdu.address=@pdu.address;pdu.value=@pdu.value"]
]

// FC06 写单寄存器（§6.6）：请求只有 address + 标量 value（无约束）
[type ModbusServerOpWriteSingleRegister
    serverOp='"write-single-register"'
    [const string 16  requestCn       "6"]
    [const string 32  effect          "custom"]
    [const string 64  customEffect    "modbus-write-single-register"]
    [const string 96  replyCase       "ModbusPDUWriteSingleRegisterResponse"]
    [const string 1024 replyTemplate  "pdu.address=@pdu.address;pdu.value=@pdu.value"]
]

// FC15 写多线圈（§6.11）：位空间写，byteCount 与数量交叉校验
[type ModbusServerOpWriteMultipleCoils
    serverOp='"write-multiple-coils"'
    [const string 16  requestCn       "15"]
    [const string 32  effect          "range-write"]
    [const string 32  space           "coil"]
    [const string 96  addressPath     "pdu.startingAddress"]
    [const string 96  quantityPath    "pdu.quantity"]
    [const string 96  valuePath       "pdu.value"]
    [const string 96  byteCountPath   "pdu.byteCount"]
    [const string 16  elementPacking  "bit-lsb"]
    [const string 16  elementWidth    "1"]
    [const string 32  minCount        "1"]
    [const string 32  maxCount        "1968"]
    [const string 32  violationCode   "ILLEGAL_DATA_VALUE"]
    [const string 96  replyCase       "ModbusPDUWriteMultipleCoilsResponse"]
    [const string 1024 replyTemplate  "pdu.startingAddress=@pdu.startingAddress;pdu.quantity=@pdu.quantity"]
]

// FC16 写多寄存器（§6.12）：byteCount = 数量 × 2
[type ModbusServerOpWriteMultipleRegisters
    serverOp='"write-multiple-registers"'
    [const string 16  requestCn       "16"]
    [const string 32  effect          "range-write"]
    [const string 32  space           "holding-register"]
    [const string 96  addressPath     "pdu.startingAddress"]
    [const string 96  quantityPath    "pdu.quantity"]
    [const string 96  valuePath       "pdu.value"]
    [const string 96  byteCountPath   "pdu.byteCount"]
    [const string 16  elementPacking  "byte"]
    [const string 16  elementWidth    "2"]
    [const string 32  minCount        "1"]
    [const string 32  maxCount        "123"]
    [const string 32  violationCode   "ILLEGAL_DATA_VALUE"]
    [const string 96  replyCase       "ModbusPDUWriteMultipleHoldingRegistersResponse"]
    [const string 1024 replyTemplate  "pdu.startingAddress=@pdu.startingAddress;pdu.quantity=@pdu.quantity"]
]

// 11 条复合命令（语义保留手写实现，**声明面登记**为 custom）
//
// 每条都必须给出：effect='custom' + customEffect（与宿主常量登记表逐字一致）+ replyCase +
// replyTemplate（成功应答的完整 PDU 形状；外壳回显在 profile 的 replyEnvelopeFields 里）。
// 失败路径（非法地址 / 非法数量 / 未知子功能码 …）由宿主处理器抛
// MSpecServerRangeViolationException(语义键)，帧来自 profile 的错误表 —— 与手写时代的
// `ErrorValues(fc, code)` 逐字节相同，本文件不重复声明异常 PDU 的模板。

// FC07 读异常状态（§6.7，串口专用）：应答只有 1 个状态字节，值来自数据源。
[type ModbusServerOpReadExceptionStatus
    serverOp='"read-exception-status"'
    [const string 16  requestCn       "7"]
    [const string 32  effect          "custom"]
    [const string 64  customEffect    "modbus-read-exception-status"]
    [const string 96  replyCase       "ModbusPDUReadExceptionStatusResponse"]
    [const string 96  outputPath      "pdu.value"]
    [const string 1024 replyTemplate  "pdu.value=$data"]
]

// FC08 诊断（§6.8，串口专用）：子功能回显 + 诊断结果数据。
//   子功能 > 0x14 时宿主按错误表的 `unknown-command`（= ILLEGAL_FUNCTION）应答，
//   与手写时代 `ErrorValues(0x08, IllegalFunction)` 同字节。
[type ModbusServerOpDiagnostics
    serverOp='"diagnostics"'
    [const string 16  requestCn       "8"]
    [const string 32  effect          "custom"]
    [const string 64  customEffect    "modbus-diagnostics"]
    [const string 96  replyCase       "ModbusPDUDiagnosticResponse"]
    [const string 96  outputPath      "pdu.data"]
    [const string 1024 replyTemplate  "pdu.subFunction=@pdu.subFunction;pdu.data=$data"]
]

// FC11 取通信事件计数器（§6.9，串口专用）：状态字 + 事件计数**两个**都来自数据源
//   ⇒ 多字段输出走 `$data.<成员>`（见文件头那段说明）。
[type ModbusServerOpGetCommEventCounter
    serverOp='"get-comm-event-counter"'
    [const string 16  requestCn       "11"]
    [const string 32  effect          "custom"]
    [const string 64  customEffect    "modbus-get-comm-event-counter"]
    [const string 96  replyCase       "ModbusPDUGetComEventCounterResponse"]
    [const string 1024 replyTemplate  "pdu.status=$data.status;pdu.eventCount=$data.eventCount"]
]

// FC12 取通信事件日志（§6.10，串口专用）：状态 / 事件计数 / 消息计数 / 事件字节数组
[type ModbusServerOpGetCommEventLog
    serverOp='"get-comm-event-log"'
    [const string 16  requestCn       "12"]
    [const string 32  effect          "custom"]
    [const string 64  customEffect    "modbus-get-comm-event-log"]
    [const string 96  replyCase       "ModbusPDUGetComEventLogResponse"]
    [const string 1024 replyTemplate  "pdu.status=$data.status;pdu.eventCount=$data.eventCount;pdu.messageCount=$data.messageCount;pdu.events=$data.events"]
]

// FC17 报告从站标识（§6.13，串口专用）：从站标识字节 + 运行指示位 0xFF（宿主拼值，非报文拼装）
[type ModbusServerOpReportServerId
    serverOp='"report-server-id"'
    [const string 16  requestCn       "17"]
    [const string 32  effect          "custom"]
    [const string 64  customEffect    "modbus-report-server-id"]
    [const string 96  replyCase       "ModbusPDUReportServerIdResponse"]
    [const string 96  outputPath      "pdu.value"]
    [const string 1024 replyTemplate  "pdu.value=$data"]
]

// FC20 读文件记录（§6.14）：应答是「记录项数组」，每项 dataLength/ referenceType / data 由语料算出
//   文件/记录不存在 ⇒ 宿主按错误表的 `bad-address`（= ILLEGAL_DATA_ADDRESS）应答。
[type ModbusServerOpReadFileRecord
    serverOp='"read-file-record"'
    [const string 16  requestCn       "20"]
    [const string 32  effect          "custom"]
    [const string 64  customEffect    "modbus-read-file-record"]
    [const string 96  replyCase       "ModbusPDUReadFileRecordResponse"]
    [const string 96  outputPath      "pdu.items"]
    [const string 1024 replyTemplate  "pdu.items=$data"]
]

// FC21 写文件记录（§6.15）：应答是**请求的记录项回显**（应用协议：响应 = 请求的字节镜像）
//   ⇒ 宿主把「回显项」作为原语输出返回（整数组回显 `@pdu.items` 不被路径文法接受：数组要带下标），写失败由宿主按 `bad-address` 应答。
[type ModbusServerOpWriteFileRecord
    serverOp='"write-file-record"'
    [const string 16  requestCn       "21"]
    [const string 32  effect          "custom"]
    [const string 64  customEffect    "modbus-write-file-record"]
    [const string 96  replyCase       "ModbusPDUWriteFileRecordResponse"]
    [const string 96  outputPath      "pdu.items"]
    [const string 1024 replyTemplate  "pdu.items=$data"]
]

// FC22 掩码写寄存器（§6.16）：应答 = 请求的三个字段**原样回显**（含掩码），副作用在宿主里
[type ModbusServerOpMaskWriteRegister
    serverOp='"mask-write-register"'
    [const string 16  requestCn       "22"]
    [const string 32  effect          "custom"]
    [const string 64  customEffect    "modbus-mask-write-register"]
    [const string 96  replyCase       "ModbusPDUMaskWriteHoldingRegisterResponse"]
    [const string 1024 replyTemplate  "pdu.referenceAddress=@pdu.referenceAddress;pdu.andMask=@pdu.andMask;pdu.orMask=@pdu.orMask"]
]

// FC23 读/写多寄存器（§6.17）：先按请求写、再从读区取数（宿主完成两件事），应答只有读到的值区
[type ModbusServerOpReadWriteMultipleRegisters
    serverOp='"read-write-multiple-registers"'
    [const string 16  requestCn       "23"]
    [const string 32  effect          "custom"]
    [const string 64  customEffect    "modbus-read-write-multiple-registers"]
    [const string 96  replyCase       "ModbusPDUReadWriteMultipleHoldingRegistersResponse"]
    [const string 96  outputPath      "pdu.value"]
    [const string 1024 replyTemplate  "pdu.value=$data"]
]

// FC24 读 FIFO 队列（§6.18）：应答的 byteCount / fifoCount 都是隐式字段（语料按 COUNT(fifoValue) 算）
[type ModbusServerOpReadFifoQueue
    serverOp='"read-fifo-queue"'
    [const string 16  requestCn       "24"]
    [const string 32  effect          "custom"]
    [const string 64  customEffect    "modbus-read-fifo-queue"]
    [const string 96  replyCase       "ModbusPDUReadFifoQueueResponse"]
    [const string 96  outputPath      "pdu.fifoValue"]
    [const string 1024 replyTemplate  "pdu.fifoValue=$data"]
]

// FC43 读设备标识（§6.21，MEI 0x0E）：级别回显请求，其余是设备属性 + 对象表。
//   - 级别非法（无对应枚举成员）⇒ requireEnum 拒绝 ⇒ 0xAB 0x03（与手写时代一致）
//   - meiType 是语料 `[const]`（0x0E），由编码器写，不在模板里
//   - conformityLevel / moreFollows 的成员名由宿主输出提供（见文件头那段：mspec 字符串字面量不能含双引号）
[type ModbusServerOpReadDeviceIdentification
    serverOp='"read-device-identification"'
    [const string 16  requestCn       "43"]
    [const string 32  effect          "custom"]
    [const string 64  customEffect    "modbus-read-device-identification"]
    [const string 96  requireEnum     "pdu.level=BASIC|REGULAR|EXTENDED|INDIVIDUAL"]
    [const string 32  violationCode   "ILLEGAL_DATA_VALUE"]
    [const string 96  replyCase       "ModbusPDUReadDeviceIdentificationResponse"]
    [const string 96  outputPath      "pdu.objects"]
    [const string 1024 replyTemplate  "pdu.level=@pdu.level;pdu.individualAccess=false;pdu.conformityLevel=$data.conformityLevel;pdu.moreFollows=$data.moreFollows;pdu.nextObjectId=0;pdu.objects=$data.objects"]
]