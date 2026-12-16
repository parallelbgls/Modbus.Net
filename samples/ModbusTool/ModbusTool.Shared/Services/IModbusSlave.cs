using Transport.Modbus.Server;

namespace ModbusTool.Shared.Services
{

    public interface IModbusSlave : IAsyncDisposable
    {
        bool IsRunning { get; }
        DataStore DataStore { get; }
        int ConnectedClients { get; }
        int TotalRequests { get; }
        int TotalErrors { get; }

        Task StartTcpAsync(int port, CancellationToken ct = default);
        Task StartRtuAsync(string portName, int baudRate, byte unitId, CancellationToken ct = default);
        Task StartAsciiAsync(string portName, int baudRate, byte unitId, CancellationToken ct = default);
        Task StopAsync(CancellationToken ct = default);

        event EventHandler<ModbusRequestEventArgs>? RequestReceived;
        event EventHandler<ModbusResponseEventArgs>? ResponseSent;
        event EventHandler<ClientConnectionEventArgs>? ClientConnected;
        event EventHandler<ClientConnectionEventArgs>? ClientDisconnected;
    }
}
