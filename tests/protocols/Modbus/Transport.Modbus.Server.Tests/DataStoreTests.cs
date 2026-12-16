namespace Transport.Modbus.Server.Tests
{

    public class DataStoreTests
    {
        [Fact]
        public void ReadCoils_EmptyStore_ReturnsFalse()
        {
            DataStore store = new DataStore();
            bool[] values = store.ReadCoils(0, 10);
            Assert.Equal(10, values.Length);
            Assert.All(values, v => Assert.False(v));
        }

        [Fact]
        public void WriteCoil_ThenRead_ReturnsValue()
        {
            DataStore store = new DataStore();
            store.WriteCoil(5, true);
            bool[] values = store.ReadCoils(5, 1);
            Assert.Single(values);
            Assert.True(values[0]);
        }

        [Fact]
        public void WriteCoils_BatchRead_ReturnsAllValues()
        {
            DataStore store = new DataStore();
            store.WriteCoils(0, [true, false, true, true, false]);
            bool[] values = store.ReadCoils(0, 5);
            Assert.Equal([true, false, true, true, false], values);
        }

        [Fact]
        public void ReadDiscreteInputs_EmptyStore_ReturnsFalse()
        {
            DataStore store = new DataStore();
            bool[] values = store.ReadDiscreteInputs(0, 5);
            Assert.Equal(5, values.Length);
            Assert.All(values, v => Assert.False(v));
        }

        [Fact]
        public void SetDiscreteInput_ThenRead_ReturnsValue()
        {
            DataStore store = new DataStore();
            store.SetDiscreteInput(3, true);
            bool[] values = store.ReadDiscreteInputs(3, 1);
            Assert.True(values[0]);
        }

        [Fact]
        public void ReadHoldingRegisters_EmptyStore_ReturnsZero()
        {
            DataStore store = new DataStore();
            ushort[] values = store.ReadHoldingRegisters(0, 5);
            Assert.Equal(5, values.Length);
            Assert.All(values, v => Assert.Equal((ushort)0, v));
        }

        [Fact]
        public void WriteHoldingRegister_ThenRead_ReturnsValue()
        {
            DataStore store = new DataStore();
            store.WriteHoldingRegister(10, 12345);
            ushort[] values = store.ReadHoldingRegisters(10, 1);
            Assert.Equal((ushort)12345, values[0]);
        }

        [Fact]
        public void WriteHoldingRegisters_BatchRead_ReturnsAllValues()
        {
            DataStore store = new DataStore();
            store.WriteHoldingRegisters(0, [100, 200, 300, 400, 500]);
            ushort[] values = store.ReadHoldingRegisters(0, 5);
            Assert.Equal((ushort[])[100, 200, 300, 400, 500], values);
        }

        [Fact]
        public void ReadInputRegisters_EmptyStore_ReturnsZero()
        {
            DataStore store = new DataStore();
            ushort[] values = store.ReadInputRegisters(0, 5);
            Assert.Equal(5, values.Length);
            Assert.All(values, v => Assert.Equal((ushort)0, v));
        }

        [Fact]
        public void SetInputRegister_ThenRead_ReturnsValue()
        {
            DataStore store = new DataStore();
            store.SetInputRegister(7, 54321);
            ushort[] values = store.ReadInputRegisters(7, 1);
            Assert.Equal((ushort)54321, values[0]);
        }

        [Fact]
        public void Clear_RemovesAllData()
        {
            DataStore store = new DataStore();
            store.WriteCoil(0, true);
            store.WriteHoldingRegister(0, 1234);
            store.SetInputRegister(0, 5678);
            store.SetDiscreteInput(0, true);

            store.Clear();

            Assert.Empty(store.Coils);
            Assert.Empty(store.HoldingRegisters);
            Assert.Empty(store.InputRegisters);
            Assert.Empty(store.DiscreteInputs);
        }

        [Fact]
        public void ReadCoils_PartialOverlap_ReturnsCorrectValues()
        {
            DataStore store = new DataStore();
            store.WriteCoils(5, [true, true, true]);

            bool[] values = store.ReadCoils(3, 7);
            Assert.Equal(7, values.Length);
            Assert.False(values[0]);
            Assert.False(values[1]);
            Assert.True(values[2]);
            Assert.True(values[3]);
            Assert.True(values[4]);
            Assert.False(values[5]);
            Assert.False(values[6]);
        }

        [Fact]
        public void ReadExceptionStatus_Default_ReturnsZero()
        {
            DataStore store = new DataStore();
            byte status = store.ReadExceptionStatus();
            Assert.Equal(0x00, status);
        }

        [Fact]
        public void ExecuteDiagnostic_ReturnQueryData_EchoesData()
        {
            DataStore store = new DataStore();
            ushort result = store.ExecuteDiagnostic(0x0000, 0x1234);
            Assert.Equal((ushort)0x1234, result);
        }

        [Fact]
        public void ExecuteDiagnostic_RestartComm_ReturnsZero()
        {
            DataStore store = new DataStore();
            ushort result = store.ExecuteDiagnostic(0x0001, 0x0000);
            Assert.Equal((ushort)0x0000, result);
        }

        [Fact]
        public void GetCommEventStatus_Default_ReturnsZero()
        {
            DataStore store = new DataStore();
            ushort status = store.GetCommEventStatus();
            Assert.Equal((ushort)0x0000, status);
        }

        [Fact]
        public void GetCommEventCount_Default_ReturnsZero()
        {
            DataStore store = new DataStore();
            ushort count = store.GetCommEventCount();
            Assert.Equal((ushort)0x0000, count);
        }

        [Fact]
        public void GetCommEventLogStatus_Default_ReturnsZero()
        {
            DataStore store = new DataStore();
            ushort status = store.GetCommEventLogStatus();
            Assert.Equal((ushort)0x0000, status);
        }

        [Fact]
        public void GetSlaveIdData_Default_ReturnsNonEmpty()
        {
            DataStore store = new DataStore();
            byte[] data = store.GetSlaveIdData();
            Assert.NotNull(data);
            Assert.True(data.Length > 0);
        }

        [Fact]
        public void SetAndGetSlaveIdData_RoundTrip()
        {
            DataStore store = new DataStore();
            store.SetSlaveIdData([0x01, 0x02, 0x03]);
            byte[] data = store.GetSlaveIdData();
            Assert.Equal([0x01, 0x02, 0x03], data);
        }

        [Fact]
        public void ReadHoldingRegisterForMask_ReturnsValue()
        {
            DataStore store = new DataStore();
            store.WriteHoldingRegister(5, 0xABCD);
            ushort value = store.ReadHoldingRegisterForMask(5);
            Assert.Equal((ushort)0xABCD, value);
        }

        [Fact]
        public void SetFifo_ThenReadFifo_ReturnsData()
        {
            DataStore store = new DataStore();
            store.SetFifo(100, [10, 20, 30]);
            ushort[] values = store.ReadFifo(100);
            Assert.Equal((ushort[])[10, 20, 30], values);
        }

        [Fact]
        public void ReadFifo_NonExistent_ReturnsEmpty()
        {
            DataStore store = new DataStore();
            ushort[] values = store.ReadFifo(999);
            Assert.Empty(values);
        }

        [Fact]
        public void SetAndReadDeviceIdentification_RoundTrip()
        {
            DataStore store = new DataStore();
            store.SetDeviceIdentificationObject(0x00, "TestVendor"u8.ToArray());
            store.SetDeviceIdentificationObject(0x01, "TestCode"u8.ToArray());
            IReadOnlyList<ModbusDeviceIdentificationObject> objects = store.ReadDeviceIdentification(ModbusDeviceInformationLevel.Basic, 0);
            Assert.NotNull(objects);
            Assert.True(objects.Count >= 2);
        }

        [Fact]
        public void ReadDeviceIdentification_ExtendedLevel_ReturnsMore()
        {
            DataStore store = new DataStore();
            store.SetDeviceIdentificationObject(0x00, "V"u8.ToArray());
            store.SetDeviceIdentificationObject(0x01, "P"u8.ToArray());
            store.SetDeviceIdentificationObject(0x02, "1.0"u8.ToArray());
            IReadOnlyList<ModbusDeviceIdentificationObject> basic = store.ReadDeviceIdentification(ModbusDeviceInformationLevel.Basic, 0);
            IReadOnlyList<ModbusDeviceIdentificationObject> extended = store.ReadDeviceIdentification(ModbusDeviceInformationLevel.Extended, 0);
            Assert.True(extended.Count >= basic.Count);
        }

        [Fact]
        public void WriteFileRecord_ThenRead_Succeeds()
        {
            DataStore store = new DataStore();
            bool result = store.WriteFileRecord(1, 0, [0x00, 0x01, 0x00, 0x02]);
            Assert.True(result);
            byte[]? data = store.ReadFileRecord(1, 0, 2);
            Assert.NotNull(data);
            Assert.Equal([0x00, 0x01, 0x00, 0x02], data);
        }

        [Fact]
        public void ReadFileRecord_NonExistent_ReturnsNull()
        {
            DataStore store = new DataStore();
            byte[]? data = store.ReadFileRecord(255, 0, 1);
            Assert.Null(data);
        }

        [Fact]
        public void SetInputRegisters_Batch_ReadsCorrectly()
        {
            DataStore store = new DataStore();
            store.SetInputRegisters(0, [10, 20, 30]);
            ushort[] values = store.ReadInputRegisters(0, 3);
            Assert.Equal((ushort[])[10, 20, 30], values);
        }

        [Fact]
        public void SetDiscreteInputs_Batch_ReadsCorrectly()
        {
            DataStore store = new DataStore();
            store.SetDiscreteInputs(0, [true, false, true]);
            bool[] values = store.ReadDiscreteInputs(0, 3);
            Assert.Equal([true, false, true], values);
        }

        [Fact]
        public void ReadCoils_AddressNearMax_ReturnsEmpty()
        {
            DataStore store = new DataStore();
            store.WriteCoil(65535, true);
            bool[] values = store.ReadCoils(65535, 1);
            Assert.Single(values);
            Assert.True(values[0]);
        }
    }
}
