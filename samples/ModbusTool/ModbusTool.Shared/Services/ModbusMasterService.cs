using System.Buffers;
using System.Buffers.Binary;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using ModbusTool.Shared.Models;
using Transport;
using Transport.Configuration;

namespace ModbusTool.Shared.Services
{

    public class ModbusMasterService : IModbusMaster
    {
        private ITransport? _transport;
        private IProtocolCodec? _codec;
        private readonly SemaphoreSlim _ioLock = new(1, 1);
        private readonly ILogger<ModbusMasterService> _logger;
        private readonly ILoggerFactory? _loggerFactory;
        private bool _disposed;

        public ModbusMasterService(ILogger<ModbusMasterService> logger, ILoggerFactory? loggerFactory = null)
        {
            _logger = logger;
            _loggerFactory = loggerFactory;
        }

        public bool IsConnected => _transport?.IsConnected ?? false;

        public event EventHandler<MessageEventArgs>? MessageSent;
        public event EventHandler<MessageEventArgs>? MessageReceived;

        public async Task ConnectAsync(ConnectionConfig config, CancellationToken ct = default)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            await DisconnectAsync(ct);

            (ITransport newTransport, IProtocolCodec newCodec) = config.Mode switch
            {
                CommunicationMode.Tcp => CreateTcpTransport(config),
                CommunicationMode.Rtu => CreateRtuTransport(config),
                CommunicationMode.Ascii => CreateAsciiTransport(config),
                _ => throw new NotSupportedException($"Communication mode {config.Mode} not supported")
            };

            await newTransport.ConnectAsync(ct);

            await _ioLock.WaitAsync(ct);
            try
            {
                _transport = newTransport;
                _codec = newCodec;
            }
            finally
            {
                _ioLock.Release();
            }

            _logger.LogInformation("Connected via {Mode}", config.Mode);
        }

        public async Task DisconnectAsync(CancellationToken ct = default)
        {
            await _ioLock.WaitAsync(ct);
            try
            {
                if (_transport is not null)
                {
                    try
                    {
                        await _transport.DisconnectAsync(ct);
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(ex, "Error during disconnect");
                    }

                    await _transport.DisposeAsync();
                    _transport = null;
                    _codec = null;
                }
            }
            finally
            {
                _ioLock.Release();
            }
        }

        public async Task<ushort[]> ReadHoldingRegistersAsync(byte slaveId, int startAddress, int count, CancellationToken ct = default)
        {
            byte[] response = await SendRequestAsync(0x03, slaveId, startAddress, count, null, ct);
            return ParseRegisterResponse(response);
        }

        public async Task<ushort[]> ReadInputRegistersAsync(byte slaveId, int startAddress, int count, CancellationToken ct = default)
        {
            byte[] response = await SendRequestAsync(0x04, slaveId, startAddress, count, null, ct);
            return ParseRegisterResponse(response);
        }

        public async Task<bool[]> ReadCoilsAsync(byte slaveId, int startAddress, int count, CancellationToken ct = default)
        {
            byte[] response = await SendRequestAsync(0x01, slaveId, startAddress, count, null, ct);
            return ParseCoilResponse(response, count);
        }

        public async Task<bool[]> ReadDiscreteInputsAsync(byte slaveId, int startAddress, int count, CancellationToken ct = default)
        {
            byte[] response = await SendRequestAsync(0x02, slaveId, startAddress, count, null, ct);
            return ParseCoilResponse(response, count);
        }

        public async Task WriteSingleRegisterAsync(byte slaveId, int address, ushort value, CancellationToken ct = default)
        {
            byte[] writeData = new byte[2];
            BinaryPrimitives.WriteUInt16BigEndian(writeData, value);
            await SendRequestAsync(0x06, slaveId, address, 1, writeData, ct);
        }

        public async Task WriteSingleCoilAsync(byte slaveId, int address, bool value, CancellationToken ct = default)
        {
            byte[] writeData = value ? [0xFF, 0x00] : [0x00, 0x00];
            await SendRequestAsync(0x05, slaveId, address, 1, writeData, ct);
        }

        public async Task WriteMultipleRegistersAsync(byte slaveId, int startAddress, ushort[] values, CancellationToken ct = default)
        {
            byte[] writeData = new byte[values.Length * 2];
            for (int i = 0; i < values.Length; i++)
            {
                BinaryPrimitives.WriteUInt16BigEndian(writeData.AsSpan(i * 2), values[i]);
            }

            await SendRequestAsync(0x10, slaveId, startAddress, values.Length, writeData, ct);
        }

        public async Task WriteMultipleCoilsAsync(byte slaveId, int startAddress, bool[] values, CancellationToken ct = default)
        {
            int byteCount = (values.Length + 7) / 8;
            byte[] writeData = new byte[byteCount];
            for (int i = 0; i < values.Length; i++)
            {
                if (values[i])
                {
                    writeData[i / 8] |= (byte)(1 << (i % 8));
                }
            }

            await SendRequestAsync(0x0F, slaveId, startAddress, values.Length, writeData, ct);
        }

        public async ValueTask DisposeAsync()
        {
            if (_disposed) return;
            _disposed = true;

            await _ioLock.WaitAsync();
            try
            {
                if (_transport is not null)
                {
                    await _transport.DisposeAsync();
                    _transport = null;
                    _codec = null;
                }
            }
            finally
            {
                _ioLock.Release();
            }

            _ioLock.Dispose();
            _logger.LogInformation("ModbusMasterService disposed");
        }

        private async Task<byte[]> SendRequestAsync(byte functionCode, byte slaveId, int startAddress, int quantity, byte[]? writeData, CancellationToken ct)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            if (_transport is null || _codec is null)
            {
                throw new InvalidOperationException("Not connected. Call ConnectAsync first.");
            }

            await _ioLock.WaitAsync(ct);
            try
            {
                ProtocolRequest request = new()
                {
                    FunctionCode = functionCode,
                    SlaveAddress = slaveId,
                    StartAddress = startAddress,
                    Quantity = quantity,
                    WriteData = writeData
                };

                byte[] encoded = _codec.Encode(request);
                MessageSent?.Invoke(this, new MessageEventArgs(encoded, MessageDirection.Sent, $"FC{functionCode:D2}"));

                byte[] responseBytes;
                try
                {
                    responseBytes = await SendReceivePooledAsync(_transport, encoded, ct);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Transport error on FC{FC:D2}", functionCode);
                    throw;
                }

                MessageReceived?.Invoke(this, new MessageEventArgs(responseBytes, MessageDirection.Received));

                ProtocolResponse decoded = _codec.Decode(responseBytes);
                if (!decoded.IsSuccess)
                {
                    throw new ModbusException(decoded.ErrorCode, $"Modbus exception response: error code {decoded.ErrorCode}");
                }

                // Data 是 Memory<byte>?（可能是切片视图）→ ToArray 物化
                // owned 副本（返回值交调用方长期持有，与 FrameReader 交付纪律同）。
                return decoded.Data?.ToArray() ?? [];
            }
            finally
            {
                _ioLock.Release();
            }
        }

        /// <summary>
        ///     旧 <c>ITransport.SendReceiveAsync(byte[])</c> 已删除 ——
        ///     等价迁移为 <c>SendAsync</c> + <c>ReceiveAsync(Memory)</c> 池化单发单收
        ///     （真实 TCP/COM 传输的 ReceiveAsync(Memory) 仍是 50ms inter-byte 尽力聚合，
        ///     与旧路径同构；ToArray 精确裁剪）。
        /// </summary>
        private static async Task<byte[]> SendReceivePooledAsync(ITransport transport, byte[] encoded, CancellationToken ct)
        {
            await transport.SendAsync(encoded, ct);
            byte[] buffer = ArrayPool<byte>.Shared.Rent(transport.ReceiveCapacity);
            try
            {
                int count = await transport.ReceiveAsync(buffer, ct);
                return buffer.AsSpan(0, count).ToArray();
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }
        }

        private static ushort[] ParseRegisterResponse(byte[] data)
        {
            int count = data.Length / 2;
            ushort[] registers = new ushort[count];
            for (int i = 0; i < count; i++)
            {
                registers[i] = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(i * 2));
            }

            return registers;
        }

        private static bool[] ParseCoilResponse(byte[] data, int quantity)
        {
            bool[] coils = new bool[quantity];
            for (int i = 0; i < quantity; i++)
            {
                int byteIndex = i / 8;
                int bitIndex = i % 8;
                if (byteIndex < data.Length)
                {
                    coils[i] = (data[byteIndex] & (1 << bitIndex)) != 0;
                }
            }

            return coils;
        }

        private (ITransport, IProtocolCodec) CreateTcpTransport(ConnectionConfig config)
        {
            TcpTransportOptions options = new()
            {
                Host = config.Host,
                Port = config.Port,
                ConnectTimeoutMs = config.ConnectTimeoutMs,
                ReadTimeoutMs = config.ReadTimeoutMs
            };

            ILogger<TcpTransport> logger = _loggerFactory?.CreateLogger<TcpTransport>()
                ?? NullLogger<TcpTransport>.Instance;
            TcpTransport transport = new(options, logger);
            Transport.Modbus.Codec.ModbusTcpMSpecCodec codec = new();
            return (transport, codec);
        }

        private (ITransport, IProtocolCodec) CreateRtuTransport(ConnectionConfig config)
        {
            ComTransportOptions options = new()
            {
                PortName = config.ComPort,
                BaudRate = config.BaudRate,
                DataBits = config.DataBits,
                Parity = config.Parity switch
                {
                    "Even" => System.IO.Ports.Parity.Even,
                    "Odd" => System.IO.Ports.Parity.Odd,
                    "Mark" => System.IO.Ports.Parity.Mark,
                    "Space" => System.IO.Ports.Parity.Space,
                    _ => System.IO.Ports.Parity.None
                },
                StopBits = config.StopBits == 2 ? System.IO.Ports.StopBits.Two : System.IO.Ports.StopBits.One,
                ReadTimeoutMs = config.ReadTimeoutMs,
                WriteTimeoutMs = config.WriteTimeoutMs
            };

            ComTransport transport = new(options);
            Transport.Modbus.Codec.ModbusRtuMSpecCodec codec = new();
            return (transport, codec);
        }

        private (ITransport, IProtocolCodec) CreateAsciiTransport(ConnectionConfig config)
        {
            ComTransportOptions options = new()
            {
                PortName = config.ComPort,
                BaudRate = config.BaudRate,
                DataBits = config.DataBits,
                Parity = config.Parity switch
                {
                    "Even" => System.IO.Ports.Parity.Even,
                    "Odd" => System.IO.Ports.Parity.Odd,
                    _ => System.IO.Ports.Parity.None
                },
                StopBits = config.StopBits == 2 ? System.IO.Ports.StopBits.Two : System.IO.Ports.StopBits.One,
                ReadTimeoutMs = config.ReadTimeoutMs,
                WriteTimeoutMs = config.WriteTimeoutMs
            };

            ComTransport transport = new(options);
            Transport.Modbus.Codec.ModbusAsciiMSpecCodec codec = new();
            return (transport, codec);
        }
    }
}
