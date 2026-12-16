using Transport;

namespace Transport.ModScanSim.Tests
{
    /// <summary>
    ///     Receive-side scripted transport: each <see cref="EnqueueResponse" />/<see cref="EnqueueTimeout" />
    ///     is one <see cref="ITransport.ReceiveAsync" /> outcome, served in FIFO order. When the
    ///     script is drained the transport either falls back to <see cref="Responder"/> or reports
    ///     an empty read (0 bytes). Used to drive the User Msg "collect until timeout" loop.
    /// </summary>
    internal sealed class ScriptedTransport : ITransport
    {
        private readonly Queue<object> _receiveScript = new();

        public List<byte[]> Sent { get; } = [];

        public Func<byte[], byte[]>? Responder { get; set; }

        public string ConnectionToken => "scripted";

        public bool IsConnected { get; private set; }

        public int ReceiveCapacity => 512;

        public void EnqueueResponse(params byte[][] chunks)
        {
            foreach (byte[] chunk in chunks)
                _receiveScript.Enqueue(chunk);
        }

        public void EnqueueTimeout() => _receiveScript.Enqueue(new TimeoutException("read window elapsed"));

        public Task ConnectAsync(CancellationToken ct = default)
        {
            IsConnected = true;
            return Task.CompletedTask;
        }

        public Task DisconnectAsync(CancellationToken ct = default)
        {
            IsConnected = false;
            return Task.CompletedTask;
        }

        public Task SendAsync(byte[] data, CancellationToken ct = default)
        {
            Sent.Add(data);
            return Task.CompletedTask;
        }

        public ValueTask<int> ReceiveAsync(Memory<byte> buffer, CancellationToken ct = default)
        {
            if (_receiveScript.Count > 0)
            {
                object item = _receiveScript.Dequeue();
                if (item is Exception exception) throw exception;

                byte[] chunk = (byte[])item;
                int n = Math.Min(chunk.Length, buffer.Length);
                chunk.AsMemory(0, n).CopyTo(buffer);
                return ValueTask.FromResult(n);
            }

            if (Responder is not null)
            {
                byte[] response = Responder(Sent.Count > 0 ? Sent[^1] : []);
                int n = Math.Min(response.Length, buffer.Length);
                response.AsMemory(0, n).CopyTo(buffer);
                return ValueTask.FromResult(n);
            }

            return ValueTask.FromResult(0);
        }

        public ValueTask DisposeAsync()
        {
            IsConnected = false;
            return ValueTask.CompletedTask;
        }
    }

    /// <summary>
    ///     Minimal Modbus/TCP slave double for VM-level tests: answers every MBAP request with a
    ///     well-formed response (read responses filled with zeros, write responses echoing
    ///     function code + address + quantity/value, FC22 echoing the full PDU). A non-MBAP frame
    ///     (the raw User Msg command) is answered once with <see cref="RawResponse" />.
    /// </summary>
    internal sealed class ModbusEchoTransport : ITransport
    {
        private bool _rawServed;

        public List<byte[]> Sent { get; } = [];

        public byte[]? LastSent => Sent.Count > 0 ? Sent[^1] : null;

        /// <summary>Reply served once for a non-MBAP (raw User Msg) command.</summary>
        public byte[]? RawResponse { get; set; }

        public string ConnectionToken => "echo";

        public bool IsConnected { get; private set; }

        public int ReceiveCapacity => 512;

        public Task ConnectAsync(CancellationToken ct = default)
        {
            IsConnected = true;
            return Task.CompletedTask;
        }

        public Task DisconnectAsync(CancellationToken ct = default)
        {
            IsConnected = false;
            return Task.CompletedTask;
        }

        public Task SendAsync(byte[] data, CancellationToken ct = default)
        {
            Sent.Add(data);
            return Task.CompletedTask;
        }

        public ValueTask<int> ReceiveAsync(Memory<byte> buffer, CancellationToken ct = default)
        {
            byte[] request = LastSent ?? [];
            byte[] response;
            if (IsMbap(request))
            {
                response = BuildMbapResponse(request);
            }
            else if (!_rawServed && RawResponse is not null)
            {
                _rawServed = true;
                response = RawResponse;
            }
            else
            {
                return ValueTask.FromResult(0);
            }

            int n = Math.Min(response.Length, buffer.Length);
            response.AsMemory(0, n).CopyTo(buffer);
            return ValueTask.FromResult(n);
        }

        public ValueTask DisposeAsync()
        {
            IsConnected = false;
            return ValueTask.CompletedTask;
        }

        private static bool IsMbap(byte[] frame) =>
            frame.Length >= 7
            && frame[2] == 0x00
            && frame[3] == 0x00
            && (((frame[4] << 8) | frame[5]) + 6) == frame.Length;

        private static byte[] BuildMbapResponse(byte[] request)
        {
            byte fc = request[7];
            int quantity = request.Length >= 12 ? (request[10] << 8) | request[11] : 0;

            byte[] pdu = fc switch
            {
                0x01 or 0x02 => BuildReadBitsResponse(fc, quantity),
                0x03 or 0x04 => BuildReadRegistersResponse(fc, quantity),
                0x16 => request[7..14],  // FC22 应答 = 请求 PDU 原样回显（ref + AND + OR）
                _ => request[7..12],     // FC05/06/15/16 应答 = FC + 4 字节回显
            };

            byte[] frame = new byte[7 + pdu.Length];
            frame[0] = request[0];
            frame[1] = request[1];
            frame[2] = 0x00;
            frame[3] = 0x00;
            int length = pdu.Length + 1;
            frame[4] = (byte)(length >> 8);
            frame[5] = (byte)length;
            frame[6] = request[6];
            pdu.CopyTo(frame.AsSpan(7));
            return frame;
        }

        private static byte[] BuildReadBitsResponse(byte fc, int quantity)
        {
            int byteCount = (quantity + 7) / 8;
            byte[] pdu = new byte[2 + byteCount];
            pdu[0] = fc;
            pdu[1] = (byte)byteCount;
            return pdu;
        }

        private static byte[] BuildReadRegistersResponse(byte fc, int quantity)
        {
            int byteCount = quantity * 2;
            byte[] pdu = new byte[2 + byteCount];
            pdu[0] = fc;
            pdu[1] = (byte)byteCount;
            return pdu;
        }
    }
}
