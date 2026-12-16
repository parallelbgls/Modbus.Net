using Transport.Modbus.Server;

namespace TripleAdd
{

    /// <summary>
    /// TripleAdd 专用数据存储器
    /// Modbus 保持寄存器布局: 0 = Add1, 1 = Add2, 2 = Add3, 3 = Ans
    /// </summary>
    public class TripleAddDataStore : DataStore
    {
        public object Lock { get; } = new();
    }
}
