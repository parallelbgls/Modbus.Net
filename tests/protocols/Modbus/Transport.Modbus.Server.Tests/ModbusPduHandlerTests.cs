namespace Transport.Modbus.Server.Tests
{

    /// <summary>
    ///     测试新增功能码的 PDU 处理器
    /// </summary>
    public class ModbusPduHandlerTests
    {
        private readonly DataStore _dataStore = new();
        private readonly ModbusPduHandler _handler;

        public ModbusPduHandlerTests()
        {
            _handler = new ModbusPduHandler(_dataStore);
        }

        // ──────────────────────────────────────────────
        //  FC07: Read Exception Status
        // ──────────────────────────────────────────────

        [Fact]
        public void ReadExceptionStatus_ReturnsStatusByte()
        {
            byte[] request = new byte[] { 0x07 };

            byte[] response = _handler.HandlePdu(request);

            Assert.NotNull(response);
            Assert.Equal(2, response.Length);
            Assert.Equal(0x07, response[0]);
            // Status byte is returned (default 0x00)
        }

        // ──────────────────────────────────────────────
        //  FC08: Diagnostics
        // ──────────────────────────────────────────────

        [Fact]
        public void Diagnostics_ReturnQueryData_EchoesData()
        {
            // Sub-function 0x00: Return Query Data
            byte[] request = new byte[] { 0x08, 0x00, 0x00, 0x12, 0x34 };

            byte[] response = _handler.HandlePdu(request);

            Assert.NotNull(response);
            Assert.Equal(5, response.Length);
            Assert.Equal(0x08, response[0]);
            Assert.Equal(0x00, response[1]);
            Assert.Equal(0x00, response[2]);
            Assert.Equal(0x12, response[3]);
            Assert.Equal(0x34, response[4]);
        }

        [Fact]
        public void Diagnostics_InvalidSubFunction_ReturnsError()
        {
            // Sub-function 0x00FF is invalid
            byte[] request = new byte[] { 0x08, 0x00, 0xFF, 0x00, 0x00 };

            byte[] response = _handler.HandlePdu(request);

            Assert.NotNull(response);
            Assert.Equal(2, response.Length);
            Assert.Equal(0x88, response[0]); // 0x08 | 0x80
            Assert.Equal(0x01, response[1]); // Illegal data value
        }

        // ──────────────────────────────────────────────
        //  FC0B: Get Comm Event Counter
        // ──────────────────────────────────────────────

        [Fact]
        public void GetCommEventCounter_ReturnsStatusAndCount()
        {
            byte[] request = new byte[] { 0x0B };

            byte[] response = _handler.HandlePdu(request);

            Assert.NotNull(response);
            Assert.Equal(5, response.Length);
            Assert.Equal(0x0B, response[0]);
            // Status (2 bytes) + Event count (2 bytes)
        }

        // ──────────────────────────────────────────────
        //  FC0C: Get Comm Event Log
        // ──────────────────────────────────────────────

        [Fact]
        public void GetCommEventLog_ReturnsLogData()
        {
            byte[] request = new byte[] { 0x0C };

            byte[] response = _handler.HandlePdu(request);

            Assert.NotNull(response);
            Assert.True(response.Length >= 2);
            Assert.Equal(0x0C, response[0]);
            byte byteCount = response[1];
            Assert.Equal(response.Length - 2, byteCount);
        }

        // ──────────────────────────────────────────────
        //  FC11: Report Slave ID
        // ──────────────────────────────────────────────

        [Fact]
        public void ReportSlaveId_ReturnsSlaveData()
        {
            byte[] request = new byte[] { 0x11 };

            byte[] response = _handler.HandlePdu(request);

            Assert.NotNull(response);
            Assert.True(response.Length >= 2);
            Assert.Equal(0x11, response[0]);
            byte byteCount = response[1];
            Assert.True(byteCount > 0);
        }

        // ──────────────────────────────────────────────
        //  FC16: Mask Write Register
        // ──────────────────────────────────────────────

        [Fact]
        public void MaskWriteRegister_AppliesMaskCorrectly()
        {
            // Set initial value
            _dataStore.WriteHoldingRegister(10, 0x00FF);

            // AND mask = 0x00F0, OR mask = 0x000F
            // Result = (0x00FF & 0x00F0) | (0x000F & ~0x00F0)
            //        = 0x00F0 | 0x000F = 0x00FF
            byte[] request = new byte[] { 0x16, 0x00, 0x0A, 0x00, 0xF0, 0x00, 0x0F };

            byte[] response = _handler.HandlePdu(request);

            Assert.NotNull(response);
            Assert.Equal(7, response.Length);
            Assert.Equal(0x16, response[0]);

            ushort[] values = _dataStore.ReadHoldingRegisters(10, 1);
            Assert.Equal((ushort)0x00FF, values[0]);
        }

        [Fact]
        public void MaskWriteRegister_ClearsBitsWithAndMask()
        {
            _dataStore.WriteHoldingRegister(5, 0xFFFF);

            // AND mask = 0xFF00, OR mask = 0x0000
            // Result = (0xFFFF & 0xFF00) | (0x0000 & ~0xFF00) = 0xFF00
            byte[] request = new byte[] { 0x16, 0x00, 0x05, 0xFF, 0x00, 0x00, 0x00 };

            byte[] response = _handler.HandlePdu(request);

            Assert.NotNull(response);
            ushort[] values = _dataStore.ReadHoldingRegisters(5, 1);
            Assert.Equal((ushort)0xFF00, values[0]);
        }

        [Fact]
        public void MaskWriteRegister_SetsBitsWithOrMask()
        {
            _dataStore.WriteHoldingRegister(3, 0x0000);

            // AND mask = 0xFFFF, OR mask = 0x00FF
            // Formula: Result = (Current AND And_Mask) OR (Or_Mask AND (NOT And_Mask))
            // = (0x0000 & 0xFFFF) | (0x00FF & ~0xFFFF)
            // = 0x0000 | (0x00FF & 0x0000)
            // = 0x0000 | 0x0000
            // = 0x0000
            // To set bits, use AND mask = 0x0000, OR mask = 0x00FF
            byte[] request = new byte[] { 0x16, 0x00, 0x03, 0x00, 0x00, 0x00, 0xFF };

            byte[] response = _handler.HandlePdu(request);

            Assert.NotNull(response);
            ushort[] values = _dataStore.ReadHoldingRegisters(3, 1);
            // Result = (0x0000 & 0x0000) | (0x00FF & ~0x0000) = 0x0000 | 0x00FF = 0x00FF
            Assert.Equal((ushort)0x00FF, values[0]);
        }

        // ──────────────────────────────────────────────
        //  FC17: Read/Write Multiple Registers
        // ──────────────────────────────────────────────

        [Fact]
        public void ReadWriteMultipleRegisters_WritesThenReads()
        {
            // Pre-populate read area
            _dataStore.WriteHoldingRegisters(0, [100, 200, 300]);

            // Write [10, 20] to address 10, then read 3 registers from address 0
            byte[] request = new byte[]
            {
            0x17,
            0x00, 0x00,  // Read start address: 0
            0x00, 0x03,  // Read quantity: 3
            0x00, 0x0A,  // Write start address: 10
            0x00, 0x02,  // Write quantity: 2
            0x04,        // Write byte count: 4
            0x00, 0x0A,  // Write value 1: 10
            0x00, 0x14   // Write value 2: 20
            };

            byte[] response = _handler.HandlePdu(request);

            Assert.NotNull(response);
            Assert.Equal(0x17, response[0]);
            byte byteCount = response[1];
            Assert.Equal(6, byteCount); // 3 registers * 2 bytes

            // Verify write happened
            ushort[] writtenValues = _dataStore.ReadHoldingRegisters(10, 2);
            Assert.Equal((ushort)10, writtenValues[0]);
            Assert.Equal((ushort)20, writtenValues[1]);

            // Verify read data (from pre-populated area)
            ushort reg0 = (ushort)((response[2] << 8) | response[3]);
            ushort reg1 = (ushort)((response[4] << 8) | response[5]);
            ushort reg2 = (ushort)((response[6] << 8) | response[7]);
            Assert.Equal((ushort)100, reg0);
            Assert.Equal((ushort)200, reg1);
            Assert.Equal((ushort)300, reg2);
        }

        [Fact]
        public void ReadWriteMultipleRegisters_InvalidReadQuantity_ReturnsError()
        {
            byte[] request = new byte[]
            {
            0x17,  // Read/Write Multiple Registers
            0x00, 0x00,  // Read starting address
            0x00, 0x7E,  // Read quantity (126, invalid)
            0x00, 0x00,  // Write starting address
            0x00, 0x01,  // Write quantity
            0x02,        // Write byte count
            0x00, 0x01   // Write values
            };

            byte[] response = _handler.HandlePdu(request);

            Assert.Equal(0x97, response[0]); // 0x17 | 0x80
            Assert.Equal(0x03, response[1]); // Illegal data value
        }

        // ──────────────────────────────────────────────
        //  FC18: Read FIFO Queue
        // ──────────────────────────────────────────────

        [Fact]
        public void ReadFifoQueue_ReturnsFifoData()
        {
            // Set up FIFO queue
            _dataStore.SetFifo(100, [111, 222, 333]);

            byte[] request = new byte[] { 0x18, 0x00, 0x64 };

            byte[] response = _handler.HandlePdu(request);

            Assert.NotNull(response);
            Assert.Equal(0x18, response[0]);

            ushort fifoByteCount = (ushort)((response[1] << 8) | response[2]);
            ushort fifoCount = (ushort)((response[3] << 8) | response[4]);

            Assert.Equal(3, fifoCount);
            // mspec: byteCount = COUNT(fifoValue)*2 + 2 (includes the fifoCount field itself)
            Assert.Equal(8, fifoByteCount);

            ushort val0 = (ushort)((response[5] << 8) | response[6]);
            ushort val1 = (ushort)((response[7] << 8) | response[8]);
            ushort val2 = (ushort)((response[9] << 8) | response[10]);

            Assert.Equal((ushort)111, val0);
            Assert.Equal((ushort)222, val1);
            Assert.Equal((ushort)333, val2);
        }

        [Fact]
        public void ReadFifoQueue_EmptyFifo_ReturnsZeroCount()
        {
            byte[] request = new byte[] { 0x18, 0x00, 0x00 };

            byte[] response = _handler.HandlePdu(request);

            Assert.NotNull(response);
            Assert.Equal(0x18, response[0]);
            ushort fifoCount = (ushort)((response[3] << 8) | response[4]);
            Assert.Equal(0, fifoCount);
        }

        // ──────────────────────────────────────────────
        //  FC14: Read File Record
        // ──────────────────────────────────────────────

        [Fact]
        public void ReadFileRecord_ReturnsRecordData()
        {
            // Write file record first
            byte[] data = new byte[] { 0x00, 0x01, 0x00, 0x02 };
            _dataStore.WriteFileRecord(1, 0, data);

            // Read file record: file 1, record 0, length 2 (registers)
            byte[] request = new byte[]
            {
            0x14,
            0x07,        // Request byte count
            0x06,        // Reference type
            0x00, 0x01,  // File number: 1
            0x00, 0x00,  // Record number: 0
            0x00, 0x02   // Record length: 2
            };

            byte[] response = _handler.HandlePdu(request);

            Assert.NotNull(response);
            Assert.Equal(0x14, response[0]);
            byte respByteCount = response[1];
            Assert.True(respByteCount > 0);
        }

        [Fact]
        public void ReadFileRecord_NonExistentFile_ReturnsError()
        {
            byte[] request = new byte[]
            {
            0x14,
            0x07,        // Request byte count
            0x06,        // Reference type
            0x00, 0xFF,  // File number: 255 (doesn't exist)
            0x00, 0x00,  // Record number: 0
            0x00, 0x01   // Record length: 1
            };

            byte[] response = _handler.HandlePdu(request);

            Assert.Equal(0x94, response[0]); // 0x14 | 0x80
            Assert.Equal(0x02, response[1]); // Illegal data address
        }

        // ──────────────────────────────────────────────
        //  FC15: Write File Record
        // ──────────────────────────────────────────────

        [Fact]
        public void WriteFileRecord_WritesDataSuccessfully()
        {
            byte[] request = new byte[]
            {
            0x15,
            0x0B,        // Request byte count
            0x06,        // Reference type
            0x00, 0x01,  // File number: 1
            0x00, 0x00,  // Record number: 0
            0x00, 0x02,  // Record length: 2 (registers)
            0x00, 0x0A,  // Data: 10
            0x00, 0x14   // Data: 20
            };

            byte[] response = _handler.HandlePdu(request);

            Assert.NotNull(response);
            Assert.Equal(0x15, response[0]);

            // Verify data was written
            byte[]? readData = _dataStore.ReadFileRecord(1, 0, 2);
            Assert.NotNull(readData);
            Assert.Equal(4, readData.Length);
            Assert.Equal(0x00, readData[0]);
            Assert.Equal(0x0A, readData[1]);
            Assert.Equal(0x00, readData[2]);
            Assert.Equal(0x14, readData[3]);
        }

        // ──────────────────────────────────────────────
        //  FC2B: Read Device Identification (MEI)
        // ──────────────────────────────────────────────

        [Fact]
        public void ReadDeviceIdentification_BasicLevel_ReturnsBasicInfo()
        {
            // Set up device identification
            _dataStore.SetDeviceIdentificationObject(0x00, "TestVendor"u8.ToArray());
            _dataStore.SetDeviceIdentificationObject(0x01, "TestProduct"u8.ToArray());

            byte[] request = new byte[]
            {
            0x2B,        // MEI function code
            0x0E,        // MEI type: Read Device Identification
            0x01,        // Read level: Basic
            0x00         // Object ID: 0
            };

            byte[] response = _handler.HandlePdu(request);

            Assert.NotNull(response);
            Assert.Equal(0x2B, response[0]);
            Assert.Equal(0x0E, response[1]);
            Assert.Equal(0x01, response[2]); // Read level
        }

        [Fact]
        public void ReadDeviceIdentification_InvalidLevel_ReturnsError()
        {
            byte[] request = new byte[]
            {
            0x2B,  // Read Device Identification
            0x0E,  // MEI type
            0xFF,  // Invalid level
            0x00
            };

            byte[] response = _handler.HandlePdu(request);

            Assert.Equal(0xAB, response[0]); // 0x2B | 0x80
            Assert.Equal(0x03, response[1]); // Illegal data value
        }

        [Fact]
        public void ReadDeviceIdentification_InvalidMeiType_ReturnsError()
        {
            byte[] request = new byte[]
            {
            0x2B,
            0xFF,  // Invalid MEI type
            0x01,
            0x00
            };

            byte[] response = _handler.HandlePdu(request);

            Assert.Equal(0xAB, response[0]);
            // meiType 0xFF violates the mspec const field (0x0E): the engine rejects
            // the frame, which maps to SlaveDeviceFailure.
            Assert.Equal(0x04, response[1]);
        }

        // ──────────────────────────────────────────────
        //  Error handling tests
        // ──────────────────────────────────────────────

        [Fact]
        public void HandlePdu_EmptyRequest_ReturnsIllegalFunction()
        {
            byte[] request = Array.Empty<byte>();

            byte[] response = _handler.HandlePdu(request);

            Assert.Equal(2, response.Length);
            Assert.Equal(0x80, response[0]); // Error response
            Assert.Equal(0x01, response[1]); // Illegal function
        }

        [Fact]
        public void HandlePdu_UnsupportedFunctionCode_ReturnsIllegalFunction()
        {
            byte[] request = new byte[] { 0x7F }; // Unsupported function code

            byte[] response = _handler.HandlePdu(request);

            Assert.Equal(2, response.Length);
            Assert.Equal(0xFF, response[0]); // 0x7F | 0x80
            Assert.Equal(0x01, response[1]); // Illegal function
        }

        [Fact]
        public void HandleReadCoils_ReadsCoilsCorrectly()
        {
            _dataStore.WriteCoils(0, [true, false, true, false]);
            byte[] request = new byte[] { 0x01, 0x00, 0x00, 0x00, 0x04 };
            byte[] response = _handler.HandlePdu(request);
            Assert.Equal(0x01, response[0]);
            Assert.Equal(1, response[1]);
            Assert.Equal(0x05, response[2]);
        }

        [Fact]
        public void HandleReadDiscreteInputs_ReadsInputsCorrectly()
        {
            _dataStore.SetDiscreteInput(0, true);
            _dataStore.SetDiscreteInput(2, true);
            byte[] request = new byte[] { 0x02, 0x00, 0x00, 0x00, 0x04 };
            byte[] response = _handler.HandlePdu(request);
            Assert.Equal(0x02, response[0]);
            Assert.Equal(1, response[1]);
            Assert.Equal(0x05, response[2]);
        }

        [Fact]
        public void HandleReadHoldingRegisters_ReadsRegistersCorrectly()
        {
            _dataStore.WriteHoldingRegisters(10, [100, 200]);
            byte[] request = new byte[] { 0x03, 0x00, 0x0A, 0x00, 0x02 };
            byte[] response = _handler.HandlePdu(request);
            Assert.Equal(0x03, response[0]);
            Assert.Equal(4, response[1]);
            Assert.Equal(0x00, response[2]); Assert.Equal(0x64, response[3]);
            Assert.Equal(0x00, response[4]); Assert.Equal(0xC8, response[5]);
        }

        [Fact]
        public void HandleReadInputRegisters_ReadsRegistersCorrectly()
        {
            _dataStore.SetInputRegister(5, 54321);
            byte[] request = new byte[] { 0x04, 0x00, 0x05, 0x00, 0x01 };
            byte[] response = _handler.HandlePdu(request);
            Assert.Equal(0x04, response[0]);
            Assert.Equal(2, response[1]);
            Assert.Equal(0xD4, response[2]); Assert.Equal(0x31, response[3]);
        }

        [Fact]
        public void HandleWriteSingleCoil_WritesOn()
        {
            byte[] request = new byte[] { 0x05, 0x00, 0x0A, 0xFF, 0x00 };
            byte[] response = _handler.HandlePdu(request);
            Assert.Equal(0x05, response[0]);
            bool[] values = _dataStore.ReadCoils(10, 1);
            Assert.True(values[0]);
        }

        [Fact]
        public void HandleWriteSingleCoil_WritesOff()
        {
            _dataStore.WriteCoil(10, true);
            byte[] request = new byte[] { 0x05, 0x00, 0x0A, 0x00, 0x00 };
            byte[] response = _handler.HandlePdu(request);
            Assert.Equal(0x05, response[0]);
            bool[] values = _dataStore.ReadCoils(10, 1);
            Assert.False(values[0]);
        }

        [Fact]
        public void HandleWriteSingleRegister_WritesValue()
        {
            byte[] request = new byte[] { 0x06, 0x00, 0x05, 0x12, 0x34 };
            byte[] response = _handler.HandlePdu(request);
            Assert.Equal(0x06, response[0]);
            ushort[] values = _dataStore.ReadHoldingRegisters(5, 1);
            Assert.Equal((ushort)0x1234, values[0]);
        }

        [Fact]
        public void HandleWriteMultipleCoils_WritesMultipleCoils()
        {
            byte[] request = new byte[] { 0x0F, 0x00, 0x00, 0x00, 0x05, 0x01, 0x15 };
            byte[] response = _handler.HandlePdu(request);
            Assert.Equal(0x0F, response[0]);
            bool[] values = _dataStore.ReadCoils(0, 5);
            Assert.Equal([true, false, true, false, true], values);
        }

        [Fact]
        public void HandleWriteMultipleRegisters_WritesMultipleRegisters()
        {
            byte[] request = new byte[] { 0x10, 0x00, 0x00, 0x00, 0x02, 0x04, 0x00, 0x64, 0x00, 0xC8 };
            byte[] response = _handler.HandlePdu(request);
            Assert.Equal(0x10, response[0]);
            ushort[] values = _dataStore.ReadHoldingRegisters(0, 2);
            Assert.Equal((ushort)100, values[0]);
            Assert.Equal((ushort)200, values[1]);
        }

        [Fact]
        public void HandleReadCoils_QuantityZero_ReturnsError()
        {
            byte[] request = new byte[] { 0x01, 0x00, 0x00, 0x00, 0x00 };
            byte[] response = _handler.HandlePdu(request);
            Assert.Equal(0x81, response[0]);
            Assert.Equal(0x03, response[1]);
        }

        [Fact]
        public void HandleReadCoils_QuantityExceedsMax_ReturnsError()
        {
            byte[] request = new byte[] { 0x01, 0x00, 0x00, 0x07, 0xD1 };
            byte[] response = _handler.HandlePdu(request);
            Assert.Equal(0x81, response[0]);
            Assert.Equal(0x03, response[1]);
        }

        [Fact]
        public void HandleReadCoils_QuantityAtMax_ReturnsSuccess()
        {
            byte[] request = new byte[] { 0x01, 0x00, 0x00, 0x07, 0xD0 };
            byte[] response = _handler.HandlePdu(request);
            Assert.Equal(0x01, response[0]);
        }

        [Fact]
        public void HandleReadHoldingRegisters_QuantityExceedsMax_ReturnsError()
        {
            byte[] request = new byte[] { 0x03, 0x00, 0x00, 0x00, 0x7E };
            byte[] response = _handler.HandlePdu(request);
            Assert.Equal(0x83, response[0]);
            Assert.Equal(0x03, response[1]);
        }

        [Fact]
        public void HandleWriteSingleCoil_InvalidValue_ReturnsError()
        {
            byte[] request = new byte[] { 0x05, 0x00, 0x00, 0x00, 0x01 };
            byte[] response = _handler.HandlePdu(request);
            Assert.Equal(0x85, response[0]);
            Assert.Equal(0x03, response[1]);
        }

        [Fact]
        public void HandleWriteMultipleCoils_QuantityExceedsMax_ReturnsError()
        {
            byte[] request = new byte[] { 0x0F, 0x00, 0x00, 0x07, 0xB1, 0x01, 0x00 };
            byte[] response = _handler.HandlePdu(request);
            Assert.Equal(0x8F, response[0]);
            Assert.Equal(0x03, response[1]);
        }

        [Fact]
        public void HandleWriteMultipleCoils_ByteCountMismatch_ReturnsError()
        {
            byte[] request = new byte[] { 0x0F, 0x00, 0x00, 0x00, 0x05, 0x02, 0x15, 0x00 };
            byte[] response = _handler.HandlePdu(request);
            Assert.Equal(0x8F, response[0]);
            Assert.Equal(0x03, response[1]);
        }

        [Fact]
        public void HandleWriteMultipleRegisters_QuantityExceedsMax_ReturnsError()
        {
            byte[] request = new byte[] { 0x10, 0x00, 0x00, 0x00, 0x7C, 0x02, 0x00, 0x00 };
            byte[] response = _handler.HandlePdu(request);
            Assert.Equal(0x90, response[0]);
            Assert.Equal(0x03, response[1]);
        }

        [Fact]
        public void HandleWriteMultipleRegisters_ByteCountMismatch_ReturnsError()
        {
            byte[] request = new byte[] { 0x10, 0x00, 0x00, 0x00, 0x02, 0x03, 0x00, 0x01, 0x02 };
            byte[] response = _handler.HandlePdu(request);
            Assert.Equal(0x90, response[0]);
            Assert.Equal(0x03, response[1]);
        }

        [Fact]
        public void Diagnostics_SubFunctionBoundary_ValidatesCorrectly()
        {
            byte[] request = new byte[] { 0x08, 0x00, 0x14, 0x00, 0x00 };
            byte[] response = _handler.HandlePdu(request);
            Assert.Equal(0x08, response[0]);

            byte[] request2 = new byte[] { 0x08, 0x00, 0x15, 0x00, 0x00 };
            byte[] response2 = _handler.HandlePdu(request2);
            Assert.Equal(0x88, response2[0]);
            Assert.Equal(0x01, response2[1]);
        }

        // ──────────────────────────────────────────────
        //  读数量上限（与客户端守卫共用 ModbusProtocolLimits，单一来源）
        // ──────────────────────────────────────────────

        [Fact]
        public void ReadCoils_AtMaxQuantity_ReturnsData()
        {
            // 2000 = ModbusProtocolLimits.MaxBitReadQuantity：边界内必须正常响应
            byte[] request = new byte[]
            {
                0x01,        // Read Coils
                0x00, 0x00,  // Starting address
                0x07, 0xD0   // Quantity 2000
            };

            byte[] response = _handler.HandlePdu(request);

            Assert.Equal(0x01, response[0]);
            Assert.Equal(250, response[1]);   // 2000 / 8 字节
        }

        [Fact]
        public void ReadCoils_QuantityExceedsMax_ReturnsIllegalDataValue()
        {
            byte[] request = new byte[]
            {
                0x01,        // Read Coils
                0x00, 0x00,  // Starting address
                0x07, 0xD1   // Quantity 2001 (> 2000)
            };

            byte[] response = _handler.HandlePdu(request);

            Assert.Equal(0x81, response[0]);
            Assert.Equal(0x03, response[1]);   // Illegal data value
        }

        [Fact]
        public void ReadHoldingRegisters_QuantityExceedsMax_ReturnsIllegalDataValue()
        {
            byte[] request = new byte[]
            {
                0x03,        // Read Holding Registers
                0x00, 0x00,  // Starting address
                0x00, 0x7E   // Quantity 126 (> 125)
            };

            byte[] response = _handler.HandlePdu(request);

            Assert.Equal(0x83, response[0]);
            Assert.Equal(0x03, response[1]);
        }
    }
}
