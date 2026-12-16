using Microsoft.Extensions.Logging;

namespace MachineJob
{

    /// <summary>
    /// MachineJob 模拟服务
    /// 保持寄存器布局: 0-9 = 10 个 Int16 传感器值
    /// 模拟传感器数据波动
    /// </summary>
    public class MachineJobSimulationService
    {
        private readonly MachineJobDataStore _dataStore;
        private readonly ILogger<MachineJobSimulationService> _logger;
        private readonly Random _random = new(42);

        public MachineJobSimulationService(
            MachineJobDataStore dataStore,
            ILogger<MachineJobSimulationService> logger)
        {
            _dataStore = dataStore;
            _logger = logger;
        }

        public void ExecuteScanCycle()
        {
            lock (_dataStore.Lock)
            {
                ushort[] values = _dataStore.ReadHoldingRegisters(0, 10);

                for (int i = 0; i < 10; i++)
                {
                    short current = (short)values[i];
                    int delta = _random.Next(-50, 51);
                    short newValue = (short)Math.Clamp(current + delta, -1000, 1000);
                    _dataStore.WriteHoldingRegister(i, (ushort)newValue);
                }
            }
        }
    }
}
