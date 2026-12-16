using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Transport.Modbus.Server;

namespace AnyType
{

    /// <summary>
    /// AnyType 服务器后台服务
    /// 启动 Modbus TCP Server 并运行数据模拟
    /// </summary>
    public class AnyTypeServerHostedService : BackgroundService
    {
        private readonly IModbusServer _server;
        private readonly AnyTypeSimulationService _simulationService;
        private readonly ILogger<AnyTypeServerHostedService> _logger;

        public AnyTypeServerHostedService(
            IModbusServer server,
            AnyTypeSimulationService simulationService,
            ILogger<AnyTypeServerHostedService> logger)
        {
            _server = server;
            _simulationService = simulationService;
            _logger = logger;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            _logger.LogInformation("AnyType Modbus TCP Server is starting...");

            await _server.StartAsync(stoppingToken);
            _logger.LogInformation("AnyType Modbus TCP Server started on port 502");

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
                        _logger.LogError(ex, "Error in AnyType simulation cycle");
                    }
                    await Task.Delay(1000, stoppingToken);
                }
            }, stoppingToken);

            await Task.Delay(Timeout.Infinite, stoppingToken);
        }

        public override async Task StopAsync(CancellationToken cancellationToken)
        {
            _logger.LogInformation("AnyType Modbus TCP Server is stopping...");
            await _server.StopAsync(cancellationToken);
            await base.StopAsync(cancellationToken);
        }
    }
}
