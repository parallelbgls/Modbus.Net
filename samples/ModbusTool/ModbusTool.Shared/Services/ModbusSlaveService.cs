using Microsoft.Extensions.Logging;
using Transport.Modbus.Server;

namespace ModbusTool.Shared.Services
{

    public class ModbusSlaveService : IModbusSlave
    {
        private IModbusServer? _server;
        private readonly DataStore _dataStore = new();
        private readonly ILoggerFactory _loggerFactory;
        private readonly ILogger<ModbusSlaveService> _logger;
        private int _connectedClients;
        private int _totalRequests;
        private int _totalErrors;
        private bool _disposed;

        public ModbusSlaveService(ILoggerFactory loggerFactory, ILogger<ModbusSlaveService> logger)
        {
            _loggerFactory = loggerFactory;
            _logger = logger;
        }

        public bool IsRunning => _server?.IsRunning ?? false;
        public DataStore DataStore => _dataStore;
        public int ConnectedClients => _connectedClients;
        public int TotalRequests => _totalRequests;
        public int TotalErrors => _totalErrors;

        public event EventHandler<ModbusRequestEventArgs>? RequestReceived;
        public event EventHandler<ModbusResponseEventArgs>? ResponseSent;
        public event EventHandler<ClientConnectionEventArgs>? ClientConnected;
        public event EventHandler<ClientConnectionEventArgs>? ClientDisconnected;

        public async Task StartTcpAsync(int port, CancellationToken ct = default)
        {
            await StopAsync(ct);

            ModbusTcpServerOptions options = new()
            {
                Port = port,
                MaxConnections = 32
            };

            _server = new ModbusTcpServer(_dataStore, options, _loggerFactory.CreateLogger<ModbusTcpServer>());
            AttachEvents();
            await _server.StartAsync(ct);

            _logger.LogInformation("Modbus TCP slave started on port {Port}", port);
        }

        public async Task StartRtuAsync(string portName, int baudRate, byte unitId, CancellationToken ct = default)
        {
            await StopAsync(ct);

            ModbusRtuServerOptions options = new()
            {
                PortName = portName,
                BaudRate = baudRate,
                UnitId = unitId
            };

            _server = new ModbusRtuServer(_dataStore, options, _loggerFactory.CreateLogger<ModbusRtuServer>());
            AttachEvents();
            await _server.StartAsync(ct);

            _logger.LogInformation("Modbus RTU slave started on {Port} @ {BaudRate}", portName, baudRate);
        }

        public async Task StartAsciiAsync(string portName, int baudRate, byte unitId, CancellationToken ct = default)
        {
            await StopAsync(ct);

            ModbusAsciiServerOptions options = new()
            {
                PortName = portName,
                BaudRate = baudRate,
                UnitId = unitId
            };

            _server = new ModbusAsciiServer(_dataStore, options, _loggerFactory.CreateLogger<ModbusAsciiServer>());
            AttachEvents();
            await _server.StartAsync(ct);

            _logger.LogInformation("Modbus ASCII slave started on {Port} @ {BaudRate}", portName, baudRate);
        }

        public async Task StopAsync(CancellationToken ct = default)
        {
            if (_server is not null)
            {
                DetachEvents();
                await _server.StopAsync(ct);
                await _server.DisposeAsync();
                _server = null;
                _connectedClients = 0;
                _logger.LogInformation("Modbus slave stopped");
            }
        }

        public async ValueTask DisposeAsync()
        {
            if (_disposed) return;
            _disposed = true;

            await StopAsync();
        }

        private void AttachEvents()
        {
            if (_server is null) return;

            _server.RequestReceived += OnRequestReceived;
            _server.ResponseSent += OnResponseSent;
            _server.ClientConnected += OnClientConnected;
            _server.ClientDisconnected += OnClientDisconnected;
        }

        private void DetachEvents()
        {
            if (_server is null) return;

            _server.RequestReceived -= OnRequestReceived;
            _server.ResponseSent -= OnResponseSent;
            _server.ClientConnected -= OnClientConnected;
            _server.ClientDisconnected -= OnClientDisconnected;
        }

        private void OnRequestReceived(object? sender, ModbusRequestEventArgs e)
        {
            Interlocked.Increment(ref _totalRequests);
            RequestReceived?.Invoke(this, e);
        }

        private void OnResponseSent(object? sender, ModbusResponseEventArgs e)
        {
            if (e.IsError)
            {
                Interlocked.Increment(ref _totalErrors);
            }

            ResponseSent?.Invoke(this, e);
        }

        private void OnClientConnected(object? sender, ClientConnectionEventArgs e)
        {
            Interlocked.Increment(ref _connectedClients);
            ClientConnected?.Invoke(this, e);
        }

        private void OnClientDisconnected(object? sender, ClientConnectionEventArgs e)
        {
            Interlocked.Decrement(ref _connectedClients);
            ClientDisconnected?.Invoke(this, e);
        }
    }
}
