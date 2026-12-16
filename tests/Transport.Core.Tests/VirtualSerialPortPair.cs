using RJCP.IO.Ports;
using RJCP.IO.Ports.Serial;

namespace Transport.Core.Tests
{

    /// <summary>
    ///     虚拟串口对，模拟两个通过交叉缓冲区全双工连接的串口。
    ///     数据写入 Port A 会出现在 Port B 的读取缓冲区，反之亦然。
    /// </summary>
    /// <example>
    /// <code>
    /// using var pair = new VirtualSerialPortPair();
    /// pair.Open();
    /// var transportA = new ComTransport(pair.PortA);
    /// var transportB = new ComTransport(pair.PortB);
    /// </code>
    /// </example>
    public sealed class VirtualSerialPortPair : IDisposable
    {
        private readonly VirtualNativeSerial _nativeA;
        private readonly VirtualNativeSerial _nativeB;
        private readonly SerialPortStream _rawPortA;
        private readonly SerialPortStream _rawPortB;
        private readonly RjcpVirtualSerialPortContext _contextA;
        private readonly RjcpVirtualSerialPortContext _contextB;
        private bool _disposed;

        private const int DefaultBaudRate = 9600;
        private const int DefaultDataBits = 8;

        /// <summary>
        ///     创建一对虚拟串口（COM_A ↔ COM_B）
        /// </summary>
        /// <param name="portAName">端口 A 名称（默认 "COM_A"）</param>
        /// <param name="portBName">端口 B 名称（默认 "COM_B"）</param>
        /// <param name="baudRate">波特率（默认 9600）</param>
        /// <param name="readTimeoutMs">读取超时（默认 3000ms）</param>
        public VirtualSerialPortPair(
            string portAName = "COM_A",
            string portBName = "COM_B",
            int baudRate = DefaultBaudRate,
            int readTimeoutMs = 3000)
        {
            _nativeA = new VirtualNativeSerial { PortName = portAName };
            _nativeB = new VirtualNativeSerial { PortName = portBName };

            CrossConnect(_nativeA, _nativeB);

            _rawPortA = CreateSerialPortStream(portAName, baudRate, _nativeA, readTimeoutMs);
            _rawPortB = CreateSerialPortStream(portBName, baudRate, _nativeB, readTimeoutMs);

            _contextA = new RjcpVirtualSerialPortContext(_rawPortA, _nativeA);
            _contextB = new RjcpVirtualSerialPortContext(_rawPortB, _nativeB);
        }

        /// <summary>
        ///     端口 A（ISerialPortContext，可直接注入 ComTransport）
        /// </summary>
        public ISerialPortContext PortA => _contextA;

        /// <summary>
        ///     端口 B（ISerialPortContext，可直接注入 ComTransport）
        /// </summary>
        public ISerialPortContext PortB => _contextB;

        /// <summary>
        ///     底层 SerialPortStream A（需要直接操作流时使用）
        /// </summary>
        public SerialPortStream RawPortA => _rawPortA;

        /// <summary>
        ///     底层 SerialPortStream B（需要直接操作流时使用）
        /// </summary>
        public SerialPortStream RawPortB => _rawPortB;

        /// <summary>
        ///     打开两个端口
        /// </summary>
        public void Open()
        {
            _rawPortA.Open();
            _rawPortB.Open();
        }

        /// <summary>
        ///     关闭两个端口
        /// </summary>
        public void Close()
        {
            SafeClose(_rawPortA);
            SafeClose(_rawPortB);
        }

        private static void SafeClose(SerialPortStream port)
        {
            try
            {
                if (port.IsOpen) port.Close();
            }
            catch (ObjectDisposedException)
            {
                // Port already disposed (e.g., by ComTransport.Dispose)
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;

            Close();
            _rawPortA.Dispose();
            _rawPortB.Dispose();
        }

        /// <summary>
        ///     交叉连接两个虚拟串口的缓冲区：
        ///     - Port A 写入的数据 → Port B 的接收缓冲区
        ///     - Port B 写入的数据 → Port A 的接收缓冲区
        /// </summary>
        private static void CrossConnect(VirtualNativeSerial a, VirtualNativeSerial b)
        {
            IVirtualSerialBuffer bufA = a.VirtualBuffer;
            IVirtualSerialBuffer bufB = b.VirtualBuffer;
            byte[] relayBuf = new byte[4096];

            bufA.WriteEvent += (_, _) => Relay(bufA, bufB, relayBuf);
            bufB.WriteEvent += (_, _) => Relay(bufB, bufA, relayBuf);
        }

        private static void Relay(IVirtualSerialBuffer source, IVirtualSerialBuffer target, byte[] buffer)
        {
            int read = source.ReadSentData(buffer, 0, buffer.Length);
            if (read > 0)
            {
                target.WriteReceivedData(buffer, 0, read);
            }
        }

        private static SerialPortStream CreateSerialPortStream(string name, int baudRate,
            VirtualNativeSerial native, int readTimeoutMs)
        {
            return new SerialPortStream((INativeSerial)native)
            {
                PortName = name,
                BaudRate = baudRate,
                DataBits = DefaultDataBits,
                Parity = Parity.None,
                StopBits = StopBits.One,
                ReadTimeout = readTimeoutMs,
                WriteTimeout = readTimeoutMs
            };
        }
    }
}
