namespace Transport.Tests
{

    /// <summary>
    ///     Mock 传输层，用于测试协议编解码器
    /// </summary>
    public class MockTransport : ITransport
    {
        private readonly Queue<byte[]> _responses = new();
        private readonly List<byte[]> _sentData = new();
        private bool _connected;

        public string ConnectionToken => "mock://test";
        public bool IsConnected => _connected;

        public Task ConnectAsync(CancellationToken ct = default)
        {
            _connected = true;
            return Task.CompletedTask;
        }

        public Task DisconnectAsync(CancellationToken ct = default)
        {
            _connected = false;
            return Task.CompletedTask;
        }

        public Task SendAsync(byte[] data, CancellationToken ct = default)
        {
            _sentData.Add(data);
            return Task.CompletedTask;
        }

        private Task<byte[]> ReceiveAllAsync(CancellationToken ct = default)
        {
            if (_responses.Count > 0)
            {
                return Task.FromResult(_responses.Dequeue());
            }
            return Task.FromResult(Array.Empty<byte>());
        }

        /// <summary>机械平移：旧 <c>ReceiveAsync(ct)</c> 的响应注入语义在 <c>ReceiveAllAsync</c> 原样保留，本包装 = 旧接口 DIM 桥（copy + min 截断）。</summary>
        public async ValueTask<int> ReceiveAsync(Memory<byte> buffer, CancellationToken ct = default)
        {
            byte[] response = await ReceiveAllAsync(ct);
            int count = Math.Min(response.Length, buffer.Length);
            response.AsMemory(0, count).CopyTo(buffer);
            return count;
        }

        public ValueTask DisposeAsync()
        {
            _connected = false;
            return ValueTask.CompletedTask;
        }

        // 测试辅助方法
        public void EnqueueResponse(byte[] response) => _responses.Enqueue(response);
        public IReadOnlyList<byte[]> GetSentData() => _sentData.AsReadOnly();
        public void ClearSentData() => _sentData.Clear();
    }
}
