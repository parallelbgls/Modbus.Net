using Microsoft.Extensions.Logging;

namespace TripleAdd
{

    /// <summary>
    /// TripleAdd 模拟服务
    /// 保持寄存器布局: 0 = Add1, 1 = Add2, 2 = Add3, 3 = Ans
    /// </summary>
    public class TripleAddSimulationService
    {
        private readonly TripleAddDataStore _dataStore;
        private readonly ILogger<TripleAddSimulationService> _logger;

        public TripleAddSimulationService(
            TripleAddDataStore dataStore,
            ILogger<TripleAddSimulationService> logger)
        {
            _dataStore = dataStore;
            _logger = logger;
        }

        public void ExecuteScanCycle()
        {
            lock (_dataStore.Lock)
            {
                ushort[] values = _dataStore.ReadHoldingRegisters(0, 3);

                ushort add1 = values[0];
                ushort add2 = values[1];
                ushort add3 = values[2];
                ushort ans = (ushort)(add1 + add2 + add3);
                _dataStore.WriteHoldingRegister(3, ans);
            }
        }
    }
}
