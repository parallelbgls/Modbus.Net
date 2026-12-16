using Microsoft.Extensions.Logging;

namespace AnyType
{

    /// <summary>
    /// AnyType 模拟服务
    /// 周期性更新保持寄存器中的数值，模拟传感器数据波动
    /// </summary>
    public class AnyTypeSimulationService
    {
        private readonly AnyTypeDataStore _dataStore;
        private readonly ILogger<AnyTypeSimulationService> _logger;
        private readonly Random _random = new(42);

        public AnyTypeSimulationService(
            AnyTypeDataStore dataStore,
            ILogger<AnyTypeSimulationService> logger)
        {
            _dataStore = dataStore;
            _logger = logger;
        }

        public void ExecuteScanCycle()
        {
            try
            {
                ushort v1 = (ushort)(_dataStore.HoldingRegisters.TryGetValue(1, out ushort r1) ? r1 : 1234);
                ushort v2 = (ushort)(_dataStore.HoldingRegisters.TryGetValue(2, out ushort r2) ? r2 : 5678);

                int delta1 = _random.Next(-100, 101);
                int delta2 = _random.Next(-100, 101);
                _dataStore.WriteHoldingRegister(1, (ushort)Math.Clamp(v1 + delta1, 0, 65535));
                _dataStore.WriteHoldingRegister(2, (ushort)Math.Clamp(v2 + delta2, 0, 65535));

                short iv1 = _dataStore.HoldingRegisters.TryGetValue(3, out ushort r3) ? (short)r3 : (short)-100;
                short iv2 = _dataStore.HoldingRegisters.TryGetValue(4, out ushort r4) ? (short)r4 : (short)200;
                _dataStore.WriteHoldingRegister(3, (ushort)Math.Clamp(iv1 + _random.Next(-20, 21), -32768, 32767));
                _dataStore.WriteHoldingRegister(4, (ushort)Math.Clamp(iv2 + _random.Next(-20, 21), -32768, 32767));

                bool b1 = _dataStore.Coils.TryGetValue(1, out bool c1) && c1;
                bool b2 = _dataStore.Coils.TryGetValue(2, out bool c2) && c2;
                if (_random.Next(0, 10) < 3)
                {
                    _dataStore.WriteCoil(1, !b1);
                }
                if (_random.Next(0, 10) < 3)
                {
                    _dataStore.WriteCoil(2, !b2);
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error in AnyType simulation cycle");
            }
        }
    }
}
