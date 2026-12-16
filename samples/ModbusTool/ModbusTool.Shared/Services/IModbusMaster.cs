using ModbusTool.Shared.Models;

namespace ModbusTool.Shared.Services
{

    public interface IModbusMaster : IAsyncDisposable
    {
        bool IsConnected { get; }

        Task ConnectAsync(ConnectionConfig config, CancellationToken ct = default);
        Task DisconnectAsync(CancellationToken ct = default);

        Task<ushort[]> ReadHoldingRegistersAsync(byte slaveId, int startAddress, int count, CancellationToken ct = default);
        Task<ushort[]> ReadInputRegistersAsync(byte slaveId, int startAddress, int count, CancellationToken ct = default);
        Task<bool[]> ReadCoilsAsync(byte slaveId, int startAddress, int count, CancellationToken ct = default);
        Task<bool[]> ReadDiscreteInputsAsync(byte slaveId, int startAddress, int count, CancellationToken ct = default);

        Task WriteSingleRegisterAsync(byte slaveId, int address, ushort value, CancellationToken ct = default);
        Task WriteSingleCoilAsync(byte slaveId, int address, bool value, CancellationToken ct = default);
        Task WriteMultipleRegistersAsync(byte slaveId, int startAddress, ushort[] values, CancellationToken ct = default);
        Task WriteMultipleCoilsAsync(byte slaveId, int startAddress, bool[] values, CancellationToken ct = default);

        event EventHandler<MessageEventArgs>? MessageSent;
        event EventHandler<MessageEventArgs>? MessageReceived;
    }
}
