using System;
using System.Collections.Generic;
using System.Linq;
using Transport.Modbus;
using Transport.MSpec.Runtime;
using Transport.MSpec.Server;

namespace Transport.Modbus.Server
{
    /// <summary>
    ///     Modbus 服务端的 **13 个宿主扩展点**（<c>effect='custom'</c> 的实现面）：FC05/06 两条写单命令 +
    ///     保留手写的 11 条复合命令。
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         🔴 **登记是常量表**（<see cref="MSpecServerCustomEffects.Add"/>，零反射）：语料的
    ///         <c>customEffect</c> 名与本文件的常量**逐字一致**，任何一个对不上都会在
    ///         <see cref="MSpecServerRuntime"/> 构造期抛（并把已登记的名字列出来）。
    ///         反射登记会让「声明里写了一个名字」变成「运行时随便哪个方法都能被调到」——
    ///         那正是分派表要堵的东西。
    ///     </para>
    ///     <para>
    ///         🔴 本文件只做「给定请求树 → 落到数据存储 / 算出输出值」：命名的命令身份来自语料
    ///         （<c>commandMap</c>），应答形状（哪些字段回显、哪些落原语输出、落哪个成员）也来自语料。
    ///         这里**没有**按 case 名的分派，也没有任何报文字节拼装 —— 返回的是**值**
    ///         （标量 / 数组 / 字典树），组帧全部由声明面的应答模板 + 编译式通道完成。
    ///     </para>
    ///     <para>
    ///         协议级失败一律抛 <see cref="MSpecServerRangeViolationException"/>（带错误表的语义键），
    ///         由声明面按 profile 的错误表产出异常 PDU —— 与手写时代 <c>ErrorValues(fc, code)</c> 逐字节相同。
    ///     </para>
    /// </remarks>
    internal static class ModbusCompositeEffects
    {
        /// <summary>写单线圈的扩展点名（与语料 <c>customEffect</c> 逐字一致）。</summary>
        internal const string WriteSingleCoilEffect = "modbus-write-single-coil";

        /// <summary>写单寄存器的扩展点名。</summary>
        internal const string WriteSingleRegisterEffect = "modbus-write-single-register";

        /// <summary>FC07 读异常状态。</summary>
        internal const string ReadExceptionStatusEffect = "modbus-read-exception-status";

        /// <summary>FC08 诊断。</summary>
        internal const string DiagnosticsEffect = "modbus-diagnostics";

        /// <summary>FC11 取通信事件计数器。</summary>
        internal const string GetCommEventCounterEffect = "modbus-get-comm-event-counter";

        /// <summary>FC12 取通信事件日志。</summary>
        internal const string GetCommEventLogEffect = "modbus-get-comm-event-log";

        /// <summary>FC17 报告从站标识。</summary>
        internal const string ReportServerIdEffect = "modbus-report-server-id";

        /// <summary>FC20 读文件记录。</summary>
        internal const string ReadFileRecordEffect = "modbus-read-file-record";

        /// <summary>FC21 写文件记录。</summary>
        internal const string WriteFileRecordEffect = "modbus-write-file-record";

        /// <summary>FC22 掩码写寄存器。</summary>
        internal const string MaskWriteRegisterEffect = "modbus-mask-write-register";

        /// <summary>FC23 读/写多寄存器。</summary>
        internal const string ReadWriteMultipleRegistersEffect = "modbus-read-write-multiple-registers";

        /// <summary>FC24 读 FIFO 队列。</summary>
        internal const string ReadFifoQueueEffect = "modbus-read-fifo-queue";

        /// <summary>FC43 读设备标识。</summary>
        internal const string ReadDeviceIdentificationEffect = "modbus-read-device-identification";

        /// <summary>FC05 的「通」电平（应用协议 §6.5：0xFF00 通 / 0x0000 断）。</summary>
        private const long CoilOnLevel = 0xFF00;

        /// <summary>FC08 接受的最高子功能码（应用协议 §6.8 串口链路重设为止）。</summary>
        private const long MaxDiagnosticSubFunction = 0x0014;

        /// <summary>FC17 附在从站标识字节后的运行指示位（PLC4X <c>ReportServerIdResponse</c> 形状）。</summary>
        private const byte RunningIndicator = 0xFF;

        /// <summary>建整张登记表（常量表，顺序无关：运行时按名字取）。</summary>
        /// <param name="store">Modbus 数据存储。</param>
        /// <returns>登记的宿主扩展点集合。</returns>
        internal static MSpecServerCustomEffects Build(IModbusDataStore store) =>
            MSpecServerCustomEffects.Empty
                .Add(WriteSingleCoilEffect, (_, tree) =>
                {
                    int address = ReadAddress(tree, "pdu.address");
                    store.WriteCoil(address, ReadInteger(tree, "pdu.value") == CoilOnLevel);
                    return null;
                })
                .Add(WriteSingleRegisterEffect, (_, tree) =>
                {
                    int address = ReadAddress(tree, "pdu.address");
                    store.WriteHoldingRegister(address, (ushort)ReadInteger(tree, "pdu.value"));
                    return null;
                })
                .Add(ReadExceptionStatusEffect, (_, _) => (int)store.ReadExceptionStatus())
                .Add(DiagnosticsEffect, (_, tree) =>
                {
                    long subFunction = ReadInteger(tree, "pdu.subFunction");
                    if (subFunction > MaxDiagnosticSubFunction)
                    {
                        // 手写时代是 `ErrorValues(0x08, IllegalFunction)`：错误表的 unknown-command
                        // 同样映射到 ILLEGAL_FUNCTION，字节相同。
                        throw new MSpecServerRangeViolationException(
                            "诊断子功能 0x" + subFunction.ToString("X4", System.Globalization.CultureInfo.InvariantCulture)
                            + " 超出支持范围（≤ 0x0014）。",
                            MSpecServerErrorKeys.UnknownCommand);
                    }

                    ushort result = store.ExecuteDiagnostic(
                        (ushort)subFunction,
                        (ushort)ReadInteger(tree, "pdu.data"));
                    return (int)result;
                })
                .Add(GetCommEventCounterEffect, (_, _) => new Dictionary<string, object?>
                {
                    ["status"] = (int)store.GetCommEventStatus(),
                    ["eventCount"] = (int)store.GetCommEventCount()
                })
                .Add(GetCommEventLogEffect, (_, _) => new Dictionary<string, object?>
                {
                    ["status"] = (int)store.GetCommEventLogStatus(),
                    ["eventCount"] = (int)store.GetCommEventLogEventCount(),
                    ["messageCount"] = (int)store.GetCommEventLogMessageCount(),
                    ["events"] = store.GetCommEventLogEvents()
                })
                .Add(ReportServerIdEffect, (_, _) =>
                {
                    // 值拼接（数据源字节 + 运行指示位），由语料写 byteCount 与数组 —— 非报文拼装。
                    byte[] value = [.. store.GetSlaveIdData(), RunningIndicator];
                    return value;
                })
                .Add(ReadFileRecordEffect, (_, tree) =>
                {
                    List<Dictionary<string, object?>> items = ToDictList(ReadValue(tree, "pdu.items"));
                    if (items.Count == 0 || ReadInteger(tree, "pdu.byteCount") != items.Count * 7)
                    {
                        throw new MSpecServerRangeViolationException(
                            "文件记录请求的 byteCount 与记录项数不符（项数 " + items.Count + "）。",
                            MSpecServerErrorKeys.BadValue);
                    }

                    List<object> responseItems = [];
                    foreach (Dictionary<string, object?> item in items)
                    {
                        int referenceType = (int)ReadInteger(item, "referenceType");
                        ushort fileNumber = (ushort)ReadInteger(item, "fileNumber");
                        ushort recordNumber = (ushort)ReadInteger(item, "recordNumber");
                        ushort recordLength = (ushort)ReadInteger(item, "recordLength");

                        byte[]? recordData = store.ReadFileRecord(fileNumber, recordNumber, recordLength);
                        if (recordData is null)
                        {
                            throw new MSpecServerRangeViolationException(
                                "文件 " + fileNumber + " 的记录 " + recordNumber + " 不存在。",
                                MSpecServerErrorKeys.BadAddress);
                        }

                        // dataLength 是语料的隐式字段（COUNT(data) + 1），不在这里写。
                        responseItems.Add(new Dictionary<string, object?>
                        {
                            ["referenceType"] = referenceType,
                            ["data"] = recordData
                        });
                    }

                    return responseItems;
                })
                .Add(WriteFileRecordEffect, (_, tree) =>
                {
                    List<Dictionary<string, object?>> items = ToDictList(ReadValue(tree, "pdu.items"));
                    if (items.Count == 0)
                    {
                        throw new MSpecServerRangeViolationException(
                            "写文件记录请求没有记录项。",
                            MSpecServerErrorKeys.BadValue);
                    }

                    List<object> responseItems = [];
                    foreach (Dictionary<string, object?> item in items)
                    {
                        int referenceType = (int)ReadInteger(item, "referenceType");
                        ushort fileNumber = (ushort)ReadInteger(item, "fileNumber");
                        ushort recordNumber = (ushort)ReadInteger(item, "recordNumber");
                        byte[] recordData = ToByteArray(item.GetValueOrDefault("recordData"));

                        if (!store.WriteFileRecord(fileNumber, recordNumber, recordData))
                        {
                            throw new MSpecServerRangeViolationException(
                                "文件 " + fileNumber + " 的记录 " + recordNumber + " 写不进去。",
                                MSpecServerErrorKeys.BadAddress);
                        }

                        // 应答是请求记录项的**回显**（应用协议 §6.15：响应 = 请求的字节镜像）；
                        // recordLength 由语料的隐式字段从 recordData 算出，不在这里写。
                        responseItems.Add(new Dictionary<string, object?>
                        {
                            ["referenceType"] = referenceType,
                            ["fileNumber"] = (int)fileNumber,
                            ["recordNumber"] = (int)recordNumber,
                            ["recordData"] = recordData
                        });
                    }

                    return responseItems;
                })
                .Add(MaskWriteRegisterEffect, (_, tree) =>
                {
                    int address = ReadAddress(tree, "pdu.referenceAddress");
                    ushort andMask = (ushort)ReadInteger(tree, "pdu.andMask");
                    ushort orMask = (ushort)ReadInteger(tree, "pdu.orMask");
                    ushort currentValue = store.ReadHoldingRegisterForMask(address);
                    ushort newValue = (ushort)((currentValue & andMask) | (orMask & ~andMask));
                    store.WriteHoldingRegister(address, newValue);
                    return null;
                })
                .Add(ReadWriteMultipleRegistersEffect, (_, tree) =>
                {
                    long readQuantity = ReadInteger(tree, "pdu.readQuantity");
                    long writeQuantity = ReadInteger(tree, "pdu.writeQuantity");
                    long declaredByteCount = ReadInteger(tree, "pdu.byteCount");
                    if (readQuantity < 1 || readQuantity > ModbusProtocolLimits.MaxRegisterReadQuantity)
                    {
                        throw new MSpecServerRangeViolationException(
                            "读数量 " + readQuantity + " 超出 [1, " + ModbusProtocolLimits.MaxRegisterReadQuantity + "]。",
                            MSpecServerErrorKeys.BadValue);
                    }

                    if (writeQuantity < 1 || writeQuantity > 121)
                    {
                        throw new MSpecServerRangeViolationException(
                            "写数量 " + writeQuantity + " 超出 [1, 121]。",
                            MSpecServerErrorKeys.BadValue);
                    }

                    if (declaredByteCount != writeQuantity * 2)
                    {
                        throw new MSpecServerRangeViolationException(
                            "byteCount " + declaredByteCount + " 与写数量 " + writeQuantity + " 不符。",
                            MSpecServerErrorKeys.BadValue);
                    }

                    byte[] data = ToByteArray(ReadValue(tree, "pdu.value"));
                    if (data.Length < declaredByteCount)
                    {
                        throw new MSpecServerRangeViolationException(
                            "值区只有 " + data.Length + " 字节，按 byteCount 需要 " + declaredByteCount + "。",
                            MSpecServerErrorKeys.BadValue);
                    }

                    int writeStartAddress = ReadAddress(tree, "pdu.writeStartingAddress");
                    int readStartAddress = ReadAddress(tree, "pdu.readStartingAddress");
                    store.WriteHoldingRegisters(writeStartAddress, BytesToRegisters(data));
                    ushort[] readValues = store.ReadHoldingRegisters(readStartAddress, (int)readQuantity);
                    return RegistersToBytes(readValues);
                })
                .Add(ReadFifoQueueEffect, (_, tree) =>
                {
                    int fifoAddress = ReadAddress(tree, "pdu.fifoPointerAddress");
                    return store.ReadFifo(fifoAddress);
                })
                .Add(ReadDeviceIdentificationEffect, (_, tree) =>
                {
                    // 级别非法已在声明面被 requireEnum 拒掉（0xAB 0x03）；这里取不到就是接线漂移。
                    string levelName = ReadText(tree, "pdu.level");
                    ModbusDeviceInformationLevel level = levelName switch
                    {
                        "BASIC" => ModbusDeviceInformationLevel.Basic,
                        "REGULAR" => ModbusDeviceInformationLevel.Regular,
                        "EXTENDED" => ModbusDeviceInformationLevel.Extended,
                        "INDIVIDUAL" => ModbusDeviceInformationLevel.Individual,
                        _ => throw new MSpecServerRangeViolationException(
                            "设备标识级别 '" + levelName + "' 不是已知成员。",
                            MSpecServerErrorKeys.BadValue)
                    };

                    byte objectId = (byte)ReadInteger(tree, "pdu.objectId");
                    IReadOnlyList<ModbusDeviceIdentificationObject> objects = store.ReadDeviceIdentification(level, objectId);

                    List<object> objectDicts = [];
                    foreach (ModbusDeviceIdentificationObject obj in objects)
                    {
                        objectDicts.Add(new Dictionary<string, object?>
                        {
                            ["objectId"] = (int)obj.ObjectId,
                            ["data"] = obj.Data
                        });
                    }

                    // level 由语料回显请求；这两个**设备属性**是枚举成员名，mspec 字符串字面量写不出来
                    // （见 modbus-server.mspec 文件头），所以随原语输出给。
                    return new Dictionary<string, object?>
                    {
                        ["conformityLevel"] = "BASIC_STREAM_ONLY",
                        ["moreFollows"] = "NO_MORE_OBJECTS_AVAILABLE",
                        ["objects"] = objectDicts
                    };
                });

        /// <summary>按路径取原始值（数组/结构字段；路径按 <c>MSpecServerPath</c> 逐段走，不做扁平键）。</summary>
        private static object? ReadValue(IReadOnlyDictionary<string, object?> tree, string pathText)
        {
            MSpecServerPath path = MSpecServerPath.Parse(pathText);
            if (!MSpecServerPath.TryResolveValue(tree, path, out object? value, out string? error))
            {
                throw new InvalidOperationException("请求树里取不到 '" + pathText + "'：" + (error ?? "值为 null"));
            }

            return value;
        }

        /// <summary>按路径取整数（缺字段 = 声明面与处理器的接线漂移，fail-loud）。</summary>
        private static long ReadInteger(IReadOnlyDictionary<string, object?> tree, string pathText)
        {
            MSpecServerPath path = MSpecServerPath.Parse(pathText);
            if (!MSpecServerPath.TryResolveValue(tree, path, out object? value, out string? error) || value is null)
            {
                throw new InvalidOperationException("请求树里取不到 '" + pathText + "'：" + (error ?? "值为 null"));
            }

            return MSpecExpressionEvaluator.ToLong(value);
        }

        /// <summary>按路径取文本（枚举成员名 / 文本字段）。</summary>
        private static string ReadText(IReadOnlyDictionary<string, object?> tree, string pathText)
        {
            MSpecServerPath path = MSpecServerPath.Parse(pathText);
            if (!MSpecServerPath.TryResolveValue(tree, path, out object? value, out string? error) || value is null)
            {
                throw new InvalidOperationException("请求树里取不到 '" + pathText + "'：" + (error ?? "值为 null"));
            }

            return MSpecServerPath.NormalizeValue(value) ?? string.Empty;
        }

        /// <summary>按路径取 16 位地址（值域与 <see cref="ModbusRangeDataSource"/> 同一口径）。</summary>
        private static int ReadAddress(IReadOnlyDictionary<string, object?> tree, string pathText)
        {
            long address = ReadInteger(tree, pathText);
            if (address < 0 || address > ushort.MaxValue)
            {
                throw new MSpecServerRangeViolationException(
                    "'" + pathText + "' = " + address + " 超出 Modbus 的 16 位地址域。",
                    MSpecServerErrorKeys.BadAddress);
            }

            return (int)address;
        }

        private static byte[] ToByteArray(object? value)
        {
            return value switch
            {
                byte[] bytes => bytes,
                List<object?> list => list.Select(item => (byte)MSpecExpressionEvaluator.ToLong(item)).ToArray(),
                _ => []
            };
        }

        private static List<Dictionary<string, object?>> ToDictList(object? value)
        {
            List<Dictionary<string, object?>> result = [];
            if (value is List<object?> list)
            {
                foreach (object? item in list)
                {
                    if (item is Dictionary<string, object?> dict)
                    {
                        result.Add(dict);
                    }
                }
            }

            return result;
        }

        /// <summary>
        ///     寄存器 → 大端字节串（应答 <c>value</c> 数组元素）。
        ///     <para>🔴 非报文拼装：这是值转换（B2 豁免）—— 帧头、byteCount、功能码、校验和全部
        ///     由 <c>modbus.mspec</c> 的 <c>ModbusPDURead*Response</c> 产出，本方法只决定「一个
        ///     寄存器在 value 数组里占哪两个字节」。</para>
        /// </summary>
        private static byte[] RegistersToBytes(ushort[] registers)
        {
            byte[] bytes = new byte[registers.Length * 2]; // 非报文拼装：寄存器 → 大端字节串（值转换）
            for (int i = 0; i < registers.Length; i++)
            {
                bytes[i * 2] = (byte)(registers[i] >> 8);
                bytes[i * 2 + 1] = (byte)(registers[i] & 0xFF);
            }

            return bytes;
        }

        private static ushort[] BytesToRegisters(byte[] data)
        {
            int count = data.Length / 2;
            ushort[] registers = new ushort[count];
            for (int i = 0; i < count; i++)
            {
                registers[i] = (ushort)((data[i * 2] << 8) | data[i * 2 + 1]);
            }

            return registers;
        }
    }
}
