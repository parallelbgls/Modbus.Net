using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Transport.Modbus.Server;

namespace CrossLamp
{

    /// <summary>
    /// CrossLamp 服务器后台服务
    /// 启动 ModbusServer 并运行交通灯模拟
    /// </summary>
    public class CrossLampServerHostedService : BackgroundService
    {
        private readonly IModbusServer _server;
        private readonly CrossLampSimulationService _simulationService;
        private readonly ILogger<CrossLampServerHostedService> _logger;
        private int _scanCycle;

        public CrossLampServerHostedService(
            IModbusServer server,
            CrossLampSimulationService simulationService,
            ILogger<CrossLampServerHostedService> logger)
        {
            _server = server;
            _simulationService = simulationService;
            _logger = logger;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            _logger.LogInformation("CrossLamp Modbus TCP Server is starting...");

            await _server.StartAsync(stoppingToken);
            _logger.LogInformation("CrossLamp Modbus TCP Server started on port 502");

            _ = Task.Run(async () =>
            {
                while (!stoppingToken.IsCancellationRequested)
                {
                    try
                    {
                        _scanCycle++;
                        _simulationService.ExecuteScanCycle(_scanCycle);
                    }
                    catch (Exception ex)
                    {
                        _logger.LogError(ex, "Error in CrossLamp simulation cycle");
                    }
                    await Task.Delay(100, stoppingToken);
                }
            }, stoppingToken);

            await Task.Delay(Timeout.Infinite, stoppingToken);
        }

        public override async Task StopAsync(CancellationToken cancellationToken)
        {
            _logger.LogInformation("CrossLamp Modbus TCP Server is stopping...");
            await _server.StopAsync(cancellationToken);
            await base.StopAsync(cancellationToken);
        }
    }
}
