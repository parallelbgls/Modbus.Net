using Microsoft.Extensions.Logging.Abstractions;
using Transport;
using Transport.Configuration;

namespace Transport.Core.Tests
{
    /// <summary>
    ///     <see cref="ITransport.DiscardInputBufferAsync" /> 的层级锁：
    ///     <list type="number">
    ///         <item>DIM 默认无操作 —— 没覆写的传输（TCP/UDP/测试替身）零改动且不抛。</item>
    ///         <item><see cref="ComTransport" /> 原生覆写 → 恰好一次 <see cref="ISerialPortContext.DiscardInBuffer" />。</item>
    ///         <item>端口未打开时不清、不抛（没有缓冲可清）。</item>
    ///     </list>
    /// </summary>
    public class ComTransportDiscardInputBufferTests
    {
        [Fact]
        public async Task DiscardInputBuffer_OnOpenPort_CallsThePortOnce()
        {
            FakeSerialPortContext port = new();
            await using ComTransport transport = new(port, new ComTransportOptions(), NullLogger<ComTransport>.Instance);
            await transport.ConnectAsync();

            await transport.DiscardInputBufferAsync();

            Assert.Equal(1, port.DiscardCount);
        }

        [Fact]
        public async Task DiscardInputBuffer_OnClosedPort_IsANoOp()
        {
            FakeSerialPortContext port = new();
            await using ComTransport transport = new(port, new ComTransportOptions(), NullLogger<ComTransport>.Instance);

            await transport.DiscardInputBufferAsync();

            Assert.Equal(0, port.DiscardCount);
        }

        [Fact]
        public async Task DiscardInputBuffer_DefaultImplementation_IsANoOp()
        {
            // 只能经接口调用：DIM 成员在类类型引用上不可见（C# 规则）。
            ITransport transport = new BareTransport();

            // DIM 默认实现：不是抽象成员，也不会抛 —— 未覆写的传输（含全部测试替身）保持原样可编译。
            await transport.DiscardInputBufferAsync();

            Assert.True(transport.IsConnected is false);
        }

        private sealed class BareTransport : ITransport
        {
            public string ConnectionToken => "bare";

            public bool IsConnected => false;

            public Task ConnectAsync(CancellationToken ct = default) => Task.CompletedTask;

            public Task DisconnectAsync(CancellationToken ct = default) => Task.CompletedTask;

            public Task SendAsync(byte[] data, CancellationToken ct = default) => Task.CompletedTask;

            public ValueTask<int> ReceiveAsync(Memory<byte> buffer, CancellationToken ct = default) => new(0);

            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }

        /// <summary>只记 <see cref="DiscardInBuffer" /> 计数的串口上下文（不参与读写）。</summary>
        private sealed class FakeSerialPortContext : ISerialPortContext
        {
            private readonly MemoryStream _stream = new();

            public int DiscardCount { get; private set; }

            public string PortName => "COM_TEST";

            public bool IsOpen { get; private set; }

            public int BytesToRead => 0;

            public int ReadTimeout { get; set; } = 1000;

            public int WriteTimeout { get; set; } = 1000;

            public Stream BaseStream => _stream;

            public void Open() => IsOpen = true;

            public void Close() => IsOpen = false;

            public void DiscardInBuffer() => DiscardCount++;

            public void Dispose() => _stream.Dispose();
        }
    }
}
