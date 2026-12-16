using Transport.Modbus.Server;

namespace CrossLamp
{

    /// <summary>
    /// CrossLamp 专用数据存储器
    /// Modbus 布局: 线圈 0-5 = 六个灯, 线圈 6 = Start, 保持寄存器 7 = Mode
    /// </summary>
    public class CrossLampDataStore : DataStore
    {
        public object Lock { get; } = new();
    }
}
