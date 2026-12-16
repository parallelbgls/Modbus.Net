# Quick start · 桌面工具 {#quick-start-桌面工具}

在这条路径结束时，你会用 Avalonia 桌面程序当主站扫点位、当从站模拟设备 —— 不用写代码。

## 三件套 {#三件套}

| 程序 | 作用 | 启动 |
|---|---|---|
| **ModScanSharp** | Modbus 主站，复刻经典 ModScan32 的布局与工作流 | `dotnet run --project samples/ModScanSharp` |
| **ModSimSharp** | Modbus 从站模拟器（ModSim32 的孪生） | `dotnet run --project samples/ModSimSharp` |
| **ModbusTool** | 主站/从站双窗口工具：`ModbusTool.Master` / `ModbusTool.Slave` | `dotnet run --project samples/ModbusTool/ModbusTool.Master` |

三者都建在同一套协议栈上；ModScanSharp 与 ModSimSharp 共享无 UI 的核心 `samples/ModCommon`。
原版 WinTECH 是 MDI 程序，Avalonia 没有 MDI ⇒ 复刻件把每个「子文档」做成独立窗口（`File ▸ New` 可开多份），
布局、术语与对话流按原版 1:1 复刻；视觉全部原样重绘，不含 WinTECH 的图标素材。

## 1. 起从站 {#1-起从站}

一个终端跑 ModSimSharp，主窗口标题是 `ModSim32 - ModSim1`。在窗口里：

- `Connection ▸ Connect ▸ Modbus/TCP Svr` → 弹出 **Select Service Port** 对话框（默认 `502`，
  想免管理员权限就填一个高位端口，例如 `1502`）→ `OK`，状态栏变成 `ModSim32 - LISTENING on port …`；
  `Disconnect ▸ Modbus/TCP Svr` 停服。串口从站走 `Connection ▸ Connect ▸ Port 1…9`。
- 配置行 `Device Id:` / `Address:` / `MODBUS Point Type` / `Length:` 描述当前文档的一个区间；
  每个打开的文档就是一个区间，**从站只应答所有已打开文档区间的并集** —— 区间外（含两文档之间的空洞）
  回异常 `02`（IllegalDataAddress），没有对应文档的功能码一并拒（与经典 ModSim32 实测一致，
  底层是 [`DataStore.AddressPolicy`](../reference/server.md#datastore)）。

也可以用 `ModbusTool.Slave` 代替 ModSimSharp；两者都建在 `Transport.Modbus.Server` 上。

## 2. 起主站并扫描 {#2-起主站并扫描}

另一个终端跑 ModScanSharp，主窗口标题是 `ModScan32 - ModSca1`。

1. `Connection ▸ Connect` 打开 **Connection Details** 对话框：
   - `Connect Using:` 选 TCP（`IP Address` + `Service Port`）或 `RTU on Serial Port`
     （`Port Name` / `Baud Rate` / `Parity`，字长固定 8、停止位 1）；
   - `Hardware Flow Control` 子组：`Wait for DSR from slave` / `Wait for CTS from slave` 两个开关 +
     `DTR Control`（Disable / Enable / Handshake）与 `RTS Control`
     （Disable / Enable / Handshake / Toggle / Manual），以及 RTS 拉高前 / 释放前两段延时（毫秒）；
   - `Protocol Selections…` 二级对话框（`Modbus Protocol Selections`）。
   对话框的值存在 `settings.json` 里；`Connection ▸ QuickConnect` 跳过对话框，直接按上次参数连。
2. **连上就开始轮询**（原版行为：界面没有 Start 按钮，轮询间隔 1 s）。上一次请求没回来时不会叠发。
3. 定义扫描行：`Address`（默认 `0001`）、`Length`（默认 `100`）、`Device Id`（默认 `1`）、
   `MODBUS Point Type`（`01: COIL STATUS` / `02: INPUT STATUS` / `03: HOLDING REGISTER` /
   `04: INPUT REGISTER`，也可用第二排工具条的数字按钮 `01`…`08`）。值刷进黑色数据区
   （`40001: <00000>` 风格）。
4. `Setup ▸ Display Options` 切 `Show Data` / `Show Traffic`、二进制 / 十六进制 / 无符号十进制、
   `Integer` / `Long Integer` / `Floating Point` / `Double Float`（各带 `AB CD` / `DC BA` /
   `BA DC` / `CD AB` 字节序级联）与 `Hex Addresses`；状态栏计 `Number of Polls` 与
   `Valid Slave Responses`，`Setup ▸ Reset Ctrs` 清零。

`Wait for DSR / CTS` 与其它字段不同：`System.IO.Ports.SerialPort` 没有对应开关，`DtrControl` /
`RtsControl` / 延时落到 [`ComTransportOptions`](../reference/core.md#comtransportoptions)，
而两个 wait 开关只能改 Win32 DCB 位（`fDsrSensitivity` / `fOutxCtsFlow`）——所以它**只在 Windows 生效**，
其它平台静默跳过并记日志。

## 自动连接与 Auto-Start {#自动连接与-auto-start}

`Connection ▸ Auto-Start` 是一条级联：`Enable` / `Disable` / `Save Config` / `Restore Now`。

- `Save Config` 把当前所有打开的文档（未存盘会先问文件名）连同当时的连接参数写成一个
  `.modscanauto` 配置文件（版本化 JSON；参考件是二进制 blob，这里按可读文档落地）。
- `Enable` 记住这个配置文件：下次启动时自动恢复连接参数并把文档摆回保存时的位置；
  `Restore Now` 立即恢复，`Disable` 只是停用（记住的路径保留）。
- 取消任何一步文件选择器，整条命令就中止 —— 不会留下半写的配置文件。

## 3. 写一个寄存器 {#3-写一个寄存器}

在主站窗口里**双击**数据区的某一格 → 弹出经典 **Write Register** 对话框（`Node:` / `Address:` /
`Value:` + `Update` / `Cancel`），写入走 FC 05（单线圈）或 FC 06（单保持寄存器），底层是
[`ModbusDevice.WriteAsync`](../reference/modbus.md#modbusdevice)，失败时数据区保留原值并标记错误。

在 `ModSimSharp` 一侧双击数据格写的是从站存储（[`DataStore`](../reference/server.md#datastore)，线程安全），下一次主站轮询立刻能看到；
对话框里的 **Auto Simulation** 按定时器自动改变值。

## 要自己接一台真实设备时 {#要自己接一台真实设备时}

桌面工具的 Connection Details 字段与库里的 [`ModbusDeviceParameters`](../reference/modbus.md#modbusdeviceparameters)、
[`ComTransportOptions`](../reference/core.md#comtransportoptions) 一一对应：Host/Port、串口参数、
从站地址、字节序，以及 `DtrControl` / `RtsControl` / `WaitForDsr` / `WaitForCts`。把界面上的值抄进
`appsettings.json`，同一台设备就能被 [配置驱动](configuration.md)的无头进程接管。

## 下一步 {#下一步}

- 字节序与寄存器宽度的坑，见 [Learn · Endian](../learn/advanced.md#endian)。
- 轮询与调度语义，见 [Learn · Scheduling](../learn/advanced.md#scheduling)。
