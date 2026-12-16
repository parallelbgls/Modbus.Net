using Transport.Modbus.Server;

namespace MachineJob
{

    /// <summary>
    /// MachineJob 专用数据存储器
    /// 保持寄存器 0-9 用于模拟传感器数据 (10 个 Int16 值)
    /// </summary>
    public class MachineJobDataStore : DataStore
    {
        private readonly ILogger<MachineJobDataStore> _logger;

        public MachineJobDataStore(ILogger<MachineJobDataStore> logger)
        {
            _logger = logger;
            InitializeMockData();
        }

        public object Lock { get; } = new();

        private void InitializeMockData()
        {
            Random random = new Random(42);
            ushort[] values = new ushort[10];
            for (int i = 0; i < 10; i++)
            {
                values[i] = (ushort)(short)random.Next(-1000, 1000);
            }
            WriteHoldingRegisters(0, values);
            _logger.LogInformation("Initialized mock data in holding registers 0-9 (10 Int16 values)");
        }
    }
}
