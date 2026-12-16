using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Transport.Modbus.Server;

namespace TripleAdd
{

    /// <summary>
    /// TripleAdd 服务器后台服务
    /// 启动 ModbusServer 并运行三数相加模拟
    /// </summary>
    public class TripleAddServerHostedService : BackgroundService
    {
        private readonly IModbusServer _server;
        private readonly TripleAddSimulationService _simulationService;
        private readonly ILogger<TripleAddServerHostedService> _logger;

        public TripleAddServerHostedService(
            IModbusServer server,
            TripleAddSimulationService simulationService,
            ILogger<TripleAddServerHostedService> logger)
        {
            _server = server;
            _simulationService = simulationService;
            _logger = logger;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            _logger.LogInformation("TripleAdd Modbus TCP Server is starting...");

            await _server.StartAsync(stoppingToken);
            _logger.LogInformation("TripleAdd Modbus TCP Server started on port 502");

            _ = Task.Run(async () =>
            {
                while (!stoppingToken.IsCancellationRequested)
                {
                    try
                    {
                        _simulationService.ExecuteScanCycle();
                    }
                    catch (Exception ex)
                    {
                        _logger.LogError(ex, "Error in TripleAdd simulation cycle");
                    }
                    await Task.Delay(100, stoppingToken);
                }
            }, stoppingToken);

            await Task.Delay(Timeout.Infinite, stoppingToken);
        }

        public override async Task StopAsync(CancellationToken cancellationToken)
        {
            _logger.LogInformation("TripleAdd Modbus TCP Server is stopping...");
            await _server.StopAsync(cancellationToken);
            await base.StopAsync(cancellationToken);
        }
    }
}
