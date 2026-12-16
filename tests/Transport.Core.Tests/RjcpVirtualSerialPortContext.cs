using RJCP.IO.Ports;
using RJCP.IO.Ports.Serial;
using Transport;

namespace Transport.Core.Tests
{

    /// <summary>
    ///     RJCP <see cref="SerialPortStream"/> 的 <see cref="ISerialPortContext"/> 适配器，
    ///     用于虚拟串口测试。由于 SerialPortStream 本身继承 Stream，BaseStream 直接返回自身。
    /// </summary>
    internal sealed class RjcpVirtualSerialPortContext : ISerialPortContext
    {
        private readonly SerialPortStream _port;
        private readonly VirtualNativeSerial _native;

        public RjcpVirtualSerialPortContext(SerialPortStream port, VirtualNativeSerial native)
        {
            _port = port ?? throw new ArgumentNullException(nameof(port));
            _native = native ?? throw new ArgumentNullException(nameof(native));
        }

        /// <summary>
        ///     获取底层 VirtualNativeSerial，用于访问 VirtualBuffer 进行交叉连接。
        /// </summary>
        public VirtualNativeSerial Native => _native;

        public string PortName => _port.PortName;

        public bool IsOpen => _port.IsOpen;

        public int BytesToRead => _port.BytesToRead;

        public int ReadTimeout
        {
            get => _port.ReadTimeout;
            set => _port.ReadTimeout = value;
        }

        public int WriteTimeout
        {
            get => _port.WriteTimeout;
            set => _port.WriteTimeout = value;
        }

        /// <summary>
        ///     SerialPortStream 自身就是 Stream，直接返回自身。
        /// </summary>
        public Stream BaseStream => _port;

        public void Open() => _port.Open();

        public void Close() => _port.Close();

        public void DiscardInBuffer() => _port.DiscardInBuffer();

        public void Dispose() => _port.Dispose();
    }
}
