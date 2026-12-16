using System.Collections.Concurrent;
using Transport.MSpec.Server;

namespace Transport.Modbus.Server
{

    /// <summary>
    ///     Modbus 寄存器数据存储
    /// </summary>
    public class DataStore : IModbusDataStore
    {
        /// <summary>
        ///     可选的地址窗口闸门（ModSim32 语义）：窗口外的读写**抛
        ///     <see cref="MSpecServerRangeViolationException"/> 并带
        ///     <see cref="MSpecServerErrorKeys.RangeUnavailable"/>**，由声明面错误表折成
        ///     该协议的「非法数据地址」（Modbus = <c>01 83 02</c>）。
        ///     为 null 时行为与旧版完全一致。
        /// </summary>
        public IModbusAddressPolicy? AddressPolicy { get; set; }

        /// <summary>窗口外即抛 range-unavailable（不返回值、不静默回 0）。</summary>
        private void EnsureServed(byte functionCode, int startAddress, int count)
        {
            if (AddressPolicy is not null && !AddressPolicy.IsServed(functionCode, startAddress, count))
            {
                throw new MSpecServerRangeViolationException(
                    "地址窗口外的请求：FC" + functionCode.ToString("X2", System.Globalization.CultureInfo.InvariantCulture)
                    + " 起址 " + startAddress.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + " 数量 " + count.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + " 不在从站已定义文档区间内。",
                    MSpecServerErrorKeys.RangeUnavailable);
            }
        }

        // ──────────────────────────────────────────────
        //  基础数据表
        // ──────────────────────────────────────────────

        /// <summary>
        ///     线圈 (0X area): 布尔值，位寻址，可读写
        /// </summary>
        public ConcurrentDictionary<int, bool> Coils { get; } = new();

        /// <summary>
        ///     离散输入 (1X area): 只读布尔值
        /// </summary>
        public ConcurrentDictionary<int, bool> DiscreteInputs { get; } = new();

        /// <summary>
        ///     输入寄存器 (3X area): 只读 16 位整数
        /// </summary>
        public ConcurrentDictionary<int, ushort> InputRegisters { get; } = new();

        /// <summary>
        ///     保持寄存器 (4X area): 读写 16 位整数
        /// </summary>
        public ConcurrentDictionary<int, ushort> HoldingRegisters { get; } = new();

        // ──────────────────────────────────────────────
        //  FC07: Exception Status
        // ──────────────────────────────────────────────

        private byte _exceptionStatus = 0x00;

        // ──────────────────────────────────────────────
        //  FC08: Diagnostics
        // ──────────────────────────────────────────────

        private ushort _diagnosticRegister = 0x0000;

        // ──────────────────────────────────────────────
        //  FC0B/0C: Comm Event Counter/Log
        // ──────────────────────────────────────────────

        private ushort _commEventStatus = 0x0000;
        private ushort _commEventCount = 0x0000;
        private ushort _commMessageCount = 0x0000;
        private readonly List<byte> _commEventLog = new();
        private readonly object _commEventLock = new();

        // ──────────────────────────────────────────────
        //  FC11: Slave ID
        // ──────────────────────────────────────────────

        private byte[] _slaveIdData = [0x01]; // 默认从站 ID（数据源默认值，非报文）

        // ──────────────────────────────────────────────
        //  FC18: FIFO Queue
        // ──────────────────────────────────────────────

        private readonly ConcurrentDictionary<int, ushort[]> _fifoQueues = new();

        // ──────────────────────────────────────────────
        //  FC20/21: File Records
        // ──────────────────────────────────────────────

        private readonly ConcurrentDictionary<(ushort fileNumber, ushort recordNumber), byte[]> _fileRecords = new();

        // ──────────────────────────────────────────────
        //  FC2B: Device Identification
        // ──────────────────────────────────────────────

        private readonly ConcurrentDictionary<byte, byte[]> _deviceIdentification = new();

        // ──────────────────────────────────────────────
        //  基础数据表操作
        // ──────────────────────────────────────────────

        /// <summary>
        ///     读取线圈
        /// </summary>
        public bool[] ReadCoils(int startAddress, int count)
        {
            EnsureServed(0x01, startAddress, count);
            bool[] values = new bool[count];
            for (int i = 0; i < count; i++)
            {
                Coils.TryGetValue(startAddress + i, out values[i]);
            }

            return values;
        }

        /// <summary>
        ///     写入线圈
        /// </summary>
        public void WriteCoil(int address, bool value)
        {
            EnsureServed(0x05, address, 1);
            Coils[address] = value;
        }

        /// <summary>
        ///     批量写入线圈
        /// </summary>
        public void WriteCoils(int startAddress, bool[] values)
        {
            EnsureServed(0x0F, startAddress, values.Length);
            for (int i = 0; i < values.Length; i++)
            {
                Coils[startAddress + i] = values[i];
            }
        }

        /// <summary>
        ///     读取离散输入
        /// </summary>
        public bool[] ReadDiscreteInputs(int startAddress, int count)
        {
            EnsureServed(0x02, startAddress, count);
            bool[] values = new bool[count];
            for (int i = 0; i < count; i++)
            {
                DiscreteInputs.TryGetValue(startAddress + i, out values[i]);
            }

            return values;
        }

        /// <summary>
        ///     读取输入寄存器
        /// </summary>
        public ushort[] ReadInputRegisters(int startAddress, int count)
        {
            EnsureServed(0x04, startAddress, count);
            ushort[] values = new ushort[count];
            for (int i = 0; i < count; i++)
            {
                InputRegisters.TryGetValue(startAddress + i, out values[i]);
            }

            return values;
        }

        /// <summary>
        ///     读取保持寄存器
        /// </summary>
        public ushort[] ReadHoldingRegisters(int startAddress, int count)
        {
            EnsureServed(0x03, startAddress, count);
            ushort[] values = new ushort[count];
            for (int i = 0; i < count; i++)
            {
                HoldingRegisters.TryGetValue(startAddress + i, out values[i]);
            }

            return values;
        }

        /// <summary>
        ///     写入保持寄存器
        /// </summary>
        public void WriteHoldingRegister(int address, ushort value)
        {
            EnsureServed(0x06, address, 1);
            HoldingRegisters[address] = value;
        }

        /// <summary>
        ///     批量写入保持寄存器
        /// </summary>
        public void WriteHoldingRegisters(int startAddress, ushort[] values)
        {
            EnsureServed(0x10, startAddress, values.Length);
            for (int i = 0; i < values.Length; i++)
            {
                HoldingRegisters[startAddress + i] = values[i];
            }
        }

        /// <summary>
        ///     设置输入寄存器（用于模拟数据）
        /// </summary>
        public void SetInputRegister(int address, ushort value)
        {
            InputRegisters[address] = value;
        }

        /// <summary>
        ///     批量设置输入寄存器
        /// </summary>
        public void SetInputRegisters(int startAddress, ushort[] values)
        {
            for (int i = 0; i < values.Length; i++)
            {
                InputRegisters[startAddress + i] = values[i];
            }
        }

        /// <summary>
        ///     设置离散输入（用于模拟数据）
        /// </summary>
        public void SetDiscreteInput(int address, bool value)
        {
            DiscreteInputs[address] = value;
        }

        /// <summary>
        ///     批量设置离散输入
        /// </summary>
        public void SetDiscreteInputs(int startAddress, bool[] values)
        {
            for (int i = 0; i < values.Length; i++)
            {
                DiscreteInputs[startAddress + i] = values[i];
            }
        }

        // ──────────────────────────────────────────────
        //  FC07: Read Exception Status
        // ──────────────────────────────────────────────

        /// <inheritdoc />
        public byte ReadExceptionStatus()
        {
            return _exceptionStatus;
        }

        /// <inheritdoc />
        public void SetExceptionStatus(byte status)
        {
            _exceptionStatus = status;
        }

        // ──────────────────────────────────────────────
        //  FC08: Diagnostics
        // ──────────────────────────────────────────────

        /// <inheritdoc />
        public ushort ExecuteDiagnostic(ushort subFunction, ushort data)
        {
            return subFunction switch
            {
                0x0000 => data,
                0x0001 => 0x0000,
                0x0002 => _diagnosticRegister,
                0x0003 => _diagnosticRegister = data,
                0x0004 => 0x0000,
                0x000A => ClearDiagnosticCounters(),
                0x000B => _commMessageCount,
                0x000C => _commEventCount,
                0x000D => _commEventCount,
                0x000E => _commMessageCount,
                0x000F or 0x0010 or 0x0011 or 0x0012 or 0x0014 => 0x0000,
                _ => data
            };
        }

        private ushort ClearDiagnosticCounters()
        {
            _diagnosticRegister = 0x0000;
            lock (_commEventLock)
            {
                _commEventCount = 0x0000;
                _commMessageCount = 0x0000;
                _commEventLog.Clear();
            }
            return 0x0000;
        }

        // ──────────────────────────────────────────────
        //  FC0B: Get Comm Event Counter
        // ──────────────────────────────────────────────

        /// <inheritdoc />
        public ushort GetCommEventStatus()
        {
            return _commEventStatus;
        }

        /// <inheritdoc />
        public ushort GetCommEventCount()
        {
            return _commEventCount;
        }

        // ──────────────────────────────────────────────
        //  FC0C: Get Comm Event Log
        // ──────────────────────────────────────────────

        /// <inheritdoc />
        public ushort GetCommEventLogStatus()
        {
            return _commEventStatus;
        }

        /// <inheritdoc />
        public ushort GetCommEventLogEventCount()
        {
            return _commEventCount;
        }

        /// <inheritdoc />
        public ushort GetCommEventLogMessageCount()
        {
            return _commMessageCount;
        }

        /// <inheritdoc />
        public byte[] GetCommEventLogEvents()
        {
            lock (_commEventLock)
            {
                return _commEventLog.ToArray();
            }
        }

        // ──────────────────────────────────────────────
        //  FC11: Report Slave ID
        // ──────────────────────────────────────────────

        /// <inheritdoc />
        public byte[] GetSlaveIdData()
        {
            return _slaveIdData;
        }

        /// <inheritdoc />
        public void SetSlaveIdData(byte[] data)
        {
            _slaveIdData = data;
        }

        // ──────────────────────────────────────────────
        //  FC16: Mask Write Register
        // ──────────────────────────────────────────────

        /// <inheritdoc />
        public ushort ReadHoldingRegisterForMask(int address)
        {
            HoldingRegisters.TryGetValue(address, out ushort value);
            return value;
        }

        // ──────────────────────────────────────────────
        //  FC18: Read FIFO Queue
        // ──────────────────────────────────────────────

        /// <inheritdoc />
        public ushort[] ReadFifo(int fifoAddress)
        {
            if (_fifoQueues.TryGetValue(fifoAddress, out ushort[]? fifo))
            {
                return fifo;
            }
            return Array.Empty<ushort>();
        }

        /// <inheritdoc />
        public void SetFifo(int fifoAddress, ushort[] values)
        {
            _fifoQueues[fifoAddress] = values;
        }

        // ──────────────────────────────────────────────
        //  FC20: Read File Record
        // ──────────────────────────────────────────────

        /// <inheritdoc />
        public byte[]? ReadFileRecord(ushort fileNumber, ushort recordNumber, ushort recordLength)
        {
            if (_fileRecords.TryGetValue((fileNumber, recordNumber), out byte[]? data))
            {
                return data;
            }
            return null;
        }

        // ──────────────────────────────────────────────
        //  FC21: Write File Record
        // ──────────────────────────────────────────────

        /// <inheritdoc />
        public bool WriteFileRecord(ushort fileNumber, ushort recordNumber, byte[] data)
        {
            _fileRecords[(fileNumber, recordNumber)] = data;
            return true;
        }

        // ──────────────────────────────────────────────
        //  FC2B: Read Device Identification
        // ──────────────────────────────────────────────

        /// <inheritdoc />
        public IReadOnlyList<ModbusDeviceIdentificationObject> ReadDeviceIdentification(
            ModbusDeviceInformationLevel level, byte objectId)
        {
            List<ModbusDeviceIdentificationObject> result = new List<ModbusDeviceIdentificationObject>();

            // 标准对象 ID 范围
            byte startId = level switch
            {
                ModbusDeviceInformationLevel.Basic => 0x00,
                ModbusDeviceInformationLevel.Regular => 0x00,
                ModbusDeviceInformationLevel.Extended => 0x00,
                ModbusDeviceInformationLevel.Individual => objectId,
                _ => 0x00
            };

            byte endId = level switch
            {
                ModbusDeviceInformationLevel.Basic => 0x02,
                ModbusDeviceInformationLevel.Regular => 0x07,
                ModbusDeviceInformationLevel.Extended => 0xFF,
                ModbusDeviceInformationLevel.Individual => objectId,
                _ => 0x02
            };

            for (int id = startId; id <= endId; id++)
            {
                if (_deviceIdentification.TryGetValue((byte)id, out byte[]? data))
                {
                    result.Add(new ModbusDeviceIdentificationObject
                    {
                        ObjectId = (byte)id,
                        Data = data
                    });
                }
            }

            return result;
        }

        /// <inheritdoc />
        public void SetDeviceIdentificationObject(byte objectId, byte[] data)
        {
            _deviceIdentification[objectId] = data;
        }

        // ──────────────────────────────────────────────
        //  清除所有数据
        // ──────────────────────────────────────────────

        /// <summary>
        ///     清除所有数据
        /// </summary>
        public void Clear()
        {
            Coils.Clear();
            DiscreteInputs.Clear();
            InputRegisters.Clear();
            HoldingRegisters.Clear();
            _fifoQueues.Clear();
            _fileRecords.Clear();
            _deviceIdentification.Clear();
            _exceptionStatus = 0x00;
            _diagnosticRegister = 0x0000;
            _commEventStatus = 0x0000;
            _commEventCount = 0x0000;
            _commMessageCount = 0x0000;
            lock (_commEventLock)
            {
                _commEventLog.Clear();
            }
            _slaveIdData = [0x01];
        }
    }
}
