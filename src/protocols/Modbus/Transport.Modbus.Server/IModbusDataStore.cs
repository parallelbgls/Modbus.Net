using Transport.Simulation;

namespace Transport.Modbus.Server
{

    /// <summary>
    ///     Modbus 数据存储接口
    /// </summary>
    public interface IModbusDataStore : ISimulatableDataStore
    {
        // ──────────────────────────────────────────────
        //  基础数据表（FC01-FC06, FC0F, FC10）
        // ──────────────────────────────────────────────

        /// <summary>
        ///     读取线圈 (0X area)
        /// </summary>
        /// <param name="startAddress">起始地址</param>
        /// <param name="count">数量</param>
        /// <returns>线圈值数组</returns>
        bool[] ReadCoils(int startAddress, int count);

        /// <summary>
        ///     写入单个线圈
        /// </summary>
        /// <param name="address">地址</param>
        /// <param name="value">值</param>
        void WriteCoil(int address, bool value);

        /// <summary>
        ///     批量写入线圈
        /// </summary>
        /// <param name="startAddress">起始地址</param>
        /// <param name="values">值数组</param>
        void WriteCoils(int startAddress, bool[] values);

        /// <summary>
        ///     读取离散输入 (1X area)
        /// </summary>
        /// <param name="startAddress">起始地址</param>
        /// <param name="count">数量</param>
        /// <returns>离散输入值数组</returns>
        bool[] ReadDiscreteInputs(int startAddress, int count);

        /// <summary>
        ///     设置单个离散输入（用于模拟数据）
        /// </summary>
        /// <param name="address">地址</param>
        /// <param name="value">值</param>
        void SetDiscreteInput(int address, bool value);

        /// <summary>
        ///     批量设置离散输入（用于模拟数据）
        /// </summary>
        /// <param name="startAddress">起始地址</param>
        /// <param name="values">值数组</param>
        void SetDiscreteInputs(int startAddress, bool[] values);

        /// <summary>
        ///     读取输入寄存器 (3X area)
        /// </summary>
        /// <param name="startAddress">起始地址</param>
        /// <param name="count">数量</param>
        /// <returns>输入寄存器值数组</returns>
        ushort[] ReadInputRegisters(int startAddress, int count);

        /// <summary>
        ///     设置单个输入寄存器（用于模拟数据）
        /// </summary>
        /// <param name="address">地址</param>
        /// <param name="value">值</param>
        void SetInputRegister(int address, ushort value);

        /// <summary>
        ///     批量设置输入寄存器（用于模拟数据）
        /// </summary>
        /// <param name="startAddress">起始地址</param>
        /// <param name="values">值数组</param>
        void SetInputRegisters(int startAddress, ushort[] values);

        /// <summary>
        ///     读取保持寄存器 (4X area)
        /// </summary>
        /// <param name="startAddress">起始地址</param>
        /// <param name="count">数量</param>
        /// <returns>保持寄存器值数组</returns>
        ushort[] ReadHoldingRegisters(int startAddress, int count);

        /// <summary>
        ///     写入单个保持寄存器
        /// </summary>
        /// <param name="address">地址</param>
        /// <param name="value">值</param>
        void WriteHoldingRegister(int address, ushort value);

        /// <summary>
        ///     批量写入保持寄存器
        /// </summary>
        /// <param name="startAddress">起始地址</param>
        /// <param name="values">值数组</param>
        void WriteHoldingRegisters(int startAddress, ushort[] values);

        // ──────────────────────────────────────────────
        //  FC07: Read Exception Status（串口专用）
        // ──────────────────────────────────────────────

        /// <summary>
        ///     读取异常状态字节
        /// </summary>
        /// <returns>异常状态字节（8 位标志）</returns>
        byte ReadExceptionStatus();

        /// <summary>
        ///     设置异常状态字节
        /// </summary>
        /// <param name="status">异常状态字节</param>
        void SetExceptionStatus(byte status);

        // ──────────────────────────────────────────────
        //  FC08: Diagnostics（串口专用）
        // ──────────────────────────────────────────────

        /// <summary>
        ///     执行诊断子功能并返回结果数据
        /// </summary>
        /// <param name="subFunction">子功能码 (0x0000-0x0014)</param>
        /// <param name="data">请求数据</param>
        /// <returns>响应数据</returns>
        ushort ExecuteDiagnostic(ushort subFunction, ushort data);

        // ──────────────────────────────────────────────
        //  FC0B (11): Get Comm Event Counter（串口专用）
        // ──────────────────────────────────────────────

        /// <summary>
        ///     获取通信事件计数器状态
        /// </summary>
        /// <returns>状态字</returns>
        ushort GetCommEventStatus();

        /// <summary>
        ///     获取通信事件计数
        /// </summary>
        /// <returns>事件计数</returns>
        ushort GetCommEventCount();

        // ──────────────────────────────────────────────
        //  FC0C (12): Get Comm Event Log（串口专用）
        // ──────────────────────────────────────────────

        /// <summary>
        ///     获取通信事件日志状态
        /// </summary>
        /// <returns>状态字</returns>
        ushort GetCommEventLogStatus();

        /// <summary>
        ///     获取通信事件总数
        /// </summary>
        /// <returns>事件总数</returns>
        ushort GetCommEventLogEventCount();

        /// <summary>
        ///     获取通信消息总数
        /// </summary>
        /// <returns>消息总数</returns>
        ushort GetCommEventLogMessageCount();

        /// <summary>
        ///     获取通信事件日志
        /// </summary>
        /// <returns>事件日志字节</returns>
        byte[] GetCommEventLogEvents();

        // ──────────────────────────────────────────────
        //  FC11 (17): Report Slave ID
        // ──────────────────────────────────────────────

        /// <summary>
        ///     获取从站 ID 数据
        /// </summary>
        /// <returns>从站 ID 数据字节</returns>
        byte[] GetSlaveIdData();

        /// <summary>
        ///     设置从站 ID 数据
        /// </summary>
        /// <param name="data">从站 ID 数据</param>
        void SetSlaveIdData(byte[] data);

        // ──────────────────────────────────────────────
        //  FC16 (22): Mask Write Register
        // ──────────────────────────────────────────────

        /// <summary>
        ///     读取保持寄存器（用于掩码写操作）
        /// </summary>
        /// <param name="address">寄存器地址</param>
        /// <returns>寄存器值</returns>
        ushort ReadHoldingRegisterForMask(int address);

        // ──────────────────────────────────────────────
        //  FC18 (24): Read FIFO Queue
        // ──────────────────────────────────────────────

        /// <summary>
        ///     读取 FIFO 队列
        /// </summary>
        /// <param name="fifoAddress">FIFO 指针地址</param>
        /// <returns>FIFO 值数组（16 位字）</returns>
        ushort[] ReadFifo(int fifoAddress);

        /// <summary>
        ///     设置 FIFO 队列数据
        /// </summary>
        /// <param name="fifoAddress">FIFO 指针地址</param>
        /// <param name="values">FIFO 值数组</param>
        void SetFifo(int fifoAddress, ushort[] values);

        // ──────────────────────────────────────────────
        //  FC20 (28): Read File Record
        //  FC21 (29): Write File Record
        // ──────────────────────────────────────────────

        /// <summary>
        ///     读取文件记录
        /// </summary>
        /// <param name="fileNumber">文件编号</param>
        /// <param name="recordNumber">记录编号</param>
        /// <param name="recordLength">记录长度（寄存器数）</param>
        /// <returns>记录数据字节（如果记录不存在返回 null）</returns>
        byte[]? ReadFileRecord(ushort fileNumber, ushort recordNumber, ushort recordLength);

        /// <summary>
        ///     写入文件记录
        /// </summary>
        /// <param name="fileNumber">文件编号</param>
        /// <param name="recordNumber">记录编号</param>
        /// <param name="data">记录数据字节</param>
        /// <returns>是否写入成功</returns>
        bool WriteFileRecord(ushort fileNumber, ushort recordNumber, byte[] data);

        // ──────────────────────────────────────────────
        //  FC2B (43): Read Device Identification (MEI)
        // ──────────────────────────────────────────────

        /// <summary>
        ///     读取设备标识对象
        /// </summary>
        /// <param name="level">信息级别</param>
        /// <param name="objectId">起始对象 ID</param>
        /// <returns>设备标识对象列表</returns>
        IReadOnlyList<ModbusDeviceIdentificationObject> ReadDeviceIdentification(
            ModbusDeviceInformationLevel level, byte objectId);

        /// <summary>
        ///     设置设备标识对象
        /// </summary>
        /// <param name="objectId">对象 ID</param>
        /// <param name="data">对象数据</param>
        void SetDeviceIdentificationObject(byte objectId, byte[] data);

        /// <summary>
        ///     清除所有数据
        /// </summary>
        void Clear();
    }
}
