using System.Diagnostics;
using System.IO.Ports;
using Microsoft.Extensions.Logging.Abstractions;
using Transport;
using Transport.Configuration;

namespace Transport.Core.Tests
{

    /// <summary>
    ///     DTR / RTS / Handshake 三个 modem 线选项的落地行为。
    ///     用注入的串口上下文记录「改线」与「写字节」的先后顺序与时刻——真串口对无法观测 modem 线，
    ///     虚拟串口也不传递 RTS/CTS，所以时序只能在这一层立证。
    /// </summary>
    public class ComTransportFlowControlTests
    {
        [Fact]
        public async Task Manual_Rts_IsRaisedBeforeTheWrite_AndReleasedAfterBothDelays()
        {
            RecordingSerialPortContext port = new();
            ComTransportOptions options = new()
            {
                RtsControl = SerialRtsControl.Manual,
                RtsDelayBeforeSendMs = 40,
                RtsDelayAfterSendMs = 60,
            };

            await using ComTransport transport = new(port, options, NullLogger<ComTransport>.Instance);
            await transport.ConnectAsync();
            await transport.SendAsync(new byte[] { 0x01, 0x03 });

            int writeIndex = port.Events.FindIndex(e => e.Name == "WRITE");
            Assert.True(writeIndex > 0, "expected a write event");

            EventRecord raised = port.Events[writeIndex - 1];
            EventRecord released = port.Events[writeIndex + 1];
            Assert.Equal("RTS=1", raised.Name);
            Assert.Equal("RTS=0", released.Name);

            EventRecord write = port.Events[writeIndex];
            Assert.True(write.ElapsedMs - raised.ElapsedMs >= 30,
                $"before-delay too short: {write.ElapsedMs - raised.ElapsedMs}ms");
            Assert.True(released.ElapsedMs - write.ElapsedMs >= 45,
                $"after-delay too short: {released.ElapsedMs - write.ElapsedMs}ms");
        }

        [Fact]
        public async Task Manual_Rts_AlsoWrapsTheSpanSendPath()
        {
            RecordingSerialPortContext port = new();
            ComTransportOptions options = new()
            {
                RtsControl = SerialRtsControl.Manual,
                RtsDelayBeforeSendMs = 10,
                RtsDelayAfterSendMs = 10,
            };

            await using ComTransport transport = new(port, options, NullLogger<ComTransport>.Instance);
            await transport.ConnectAsync();
            await transport.SendAsync(new byte[] { 0xAA });

            Assert.Contains(port.Events, e => e.Name == "WRITE");
            Assert.Equal("RTS=0", port.Events[^1].Name);
        }

        [Fact]
        public async Task Handshake_RtsControl_SelectsRequestToSend()
        {
            RecordingSerialPortContext port = new();
            ComTransportOptions options = new() { RtsControl = SerialRtsControl.Handshake };

            await using ComTransport transport = new(port, options, NullLogger<ComTransport>.Instance);
            await transport.ConnectAsync();

            Assert.Equal(Handshake.RequestToSend, port.HandshakeValue);
            Assert.True(port.RtsValue);
        }

        [Fact]
        public async Task Toggle_RtsControl_AlsoSelectsRequestToSend()
        {
            RecordingSerialPortContext port = new();
            ComTransportOptions options = new() { RtsControl = SerialRtsControl.Toggle };

            await using ComTransport transport = new(port, options, NullLogger<ComTransport>.Instance);
            await transport.ConnectAsync();

            Assert.Equal(Handshake.RequestToSend, port.HandshakeValue);
        }

        [Fact]
        public async Task Disable_TurnsBothLinesOff()
        {
            RecordingSerialPortContext port = new();
            ComTransportOptions options = new()
            {
                DtrControl = SerialDtrControl.Disable,
                RtsControl = SerialRtsControl.Disable,
            };

            await using ComTransport transport = new(port, options, NullLogger<ComTransport>.Instance);
            await transport.ConnectAsync();

            Assert.False(port.DtrValue);
            Assert.False(port.RtsValue);
            Assert.Equal(Handshake.None, port.HandshakeValue);
        }

        [Fact]
        public async Task Enable_TurnsBothLinesOn()
        {
            RecordingSerialPortContext port = new();
            ComTransportOptions options = new()
            {
                DtrControl = SerialDtrControl.Enable,
                RtsControl = SerialRtsControl.Enable,
            };

            await using ComTransport transport = new(port, options, NullLogger<ComTransport>.Instance);
            await transport.ConnectAsync();

            Assert.True(port.DtrValue);
            Assert.True(port.RtsValue);
            Assert.Equal(Handshake.None, port.HandshakeValue);
        }

        [Fact]
        public async Task Unspecified_LeavesTheModemLinesUntouched()
        {
            RecordingSerialPortContext port = new();

            await using ComTransport transport = new(port, new ComTransportOptions(), NullLogger<ComTransport>.Instance);
            await transport.ConnectAsync();
            await transport.SendAsync(new byte[] { 0x01 });

            Assert.DoesNotContain(port.Events, e => e.Name.StartsWith("RTS", StringComparison.Ordinal));
            Assert.DoesNotContain(port.Events, e => e.Name.StartsWith("DTR", StringComparison.Ordinal));
            Assert.DoesNotContain(port.Events, e => e.Name.StartsWith("HS=", StringComparison.Ordinal));
        }

        private sealed record EventRecord(string Name, long ElapsedMs);

        private sealed class RecordingSerialPortContext : ISerialPortContext, ISerialFlowControl
        {
            private readonly Stopwatch _clock = Stopwatch.StartNew();
            private readonly RecordingStream _stream;
            private bool _dtr;
            private bool _rts;
            private Handshake _handshake;

            public RecordingSerialPortContext()
            {
                _stream = new RecordingStream(this);
            }

            public List<EventRecord> Events { get; } = [];

            public string PortName => "COM_TEST";

            public bool IsOpen { get; private set; }

            public int BytesToRead => 0;

            public int ReadTimeout { get; set; } = 1000;

            public int WriteTimeout { get; set; } = 1000;

            public Stream BaseStream => _stream;

            public bool DtrValue => _dtr;

            public bool RtsValue => _rts;

            public Handshake HandshakeValue => _handshake;

            public bool DtrEnable
            {
                get => _dtr;
                set { _dtr = value; Record("DTR=" + (value ? "1" : "0")); }
            }

            public bool RtsEnable
            {
                get => _rts;
                set { _rts = value; Record("RTS=" + (value ? "1" : "0")); }
            }

            public Handshake Handshake
            {
                get => _handshake;
                set { _handshake = value; Record("HS=" + value); }
            }

            public void Open() => IsOpen = true;

            public void Close() => IsOpen = false;

            public void DiscardInBuffer()
            {
            }

            public void Dispose() => _stream.Dispose();

            internal void Record(string name) => Events.Add(new EventRecord(name, _clock.ElapsedMilliseconds));

            private sealed class RecordingStream(RecordingSerialPortContext owner) : Stream
            {
                private readonly MemoryStream _inner = new();

                public override bool CanRead => _inner.CanRead;

                public override bool CanSeek => _inner.CanSeek;

                public override bool CanWrite => _inner.CanWrite;

                public override long Length => _inner.Length;

                public override long Position
                {
                    get => _inner.Position;
                    set => _inner.Position = value;
                }

                public override void Flush() => _inner.Flush();

                public override Task FlushAsync(CancellationToken cancellationToken) => Task.CompletedTask;

                public override int Read(byte[] buffer, int offset, int count) => _inner.Read(buffer, offset, count);

                public override long Seek(long offset, SeekOrigin origin) => _inner.Seek(offset, origin);

                public override void SetLength(long value) => _inner.SetLength(value);

                public override void Write(byte[] buffer, int offset, int count)
                {
                    owner.Record("WRITE");
                    _inner.Write(buffer, offset, count);
                }

                public override void Write(ReadOnlySpan<byte> buffer)
                {
                    owner.Record("WRITE");
                    _inner.Write(buffer);
                }

                public override void WriteByte(byte value)
                {
                    owner.Record("WRITE");
                    _inner.WriteByte(value);
                }

                public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
                {
                    owner.Record("WRITE");
                    _inner.Write(buffer, offset, count);
                    return Task.CompletedTask;
                }

                public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
                {
                    owner.Record("WRITE");
                    _inner.Write(buffer.Span);
                    return ValueTask.CompletedTask;
                }

                protected override void Dispose(bool disposing)
                {
                    if (disposing)
                    {
                        _inner.Dispose();
                    }

                    base.Dispose(disposing);
                }
            }
        }
    }
}
