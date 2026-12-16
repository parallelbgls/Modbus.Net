using System.IO.Ports;

namespace Transport
{

    /// <summary>
    ///     串口 modem 线的可选能力面：只有支持 DTR/RTS/Handshake 的串口上下文才实现它。
    ///     与 <see cref="ISerialPortContext" /> 分开，是为了给公开接口加能力时不破坏既有实现。
    /// </summary>
    internal interface ISerialFlowControl
    {
        /// <summary>DTR 线状态。</summary>
        bool DtrEnable { get; set; }

        /// <summary>RTS 线状态。</summary>
        bool RtsEnable { get; set; }

        /// <summary>流控握手模式。</summary>
        Handshake Handshake { get; set; }
    }
}
