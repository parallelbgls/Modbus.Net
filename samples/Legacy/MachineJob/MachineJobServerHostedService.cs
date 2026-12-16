using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Transport.Modbus.Server;

namespace MachineJob
{

    /// <summary>
    /// MachineJob 服务器后台服务
    /// 启动 ModbusServer 并运行传感器数据模拟
    /// </summary>
    public class MachineJobServerHostedService : BackgroundService
    {
        private readonly IModbusServer _server;
        private readonly MachineJobSimulationService _simulationService;
        private readonly ILogger<MachineJobServerHostedService> _logger;

        public MachineJobServerHostedService(
            IModbusServer server,
            MachineJobSimulationService simulationService,
            ILogger<MachineJobServerHostedService> logger)
        {
            _server = server;
            _simulationService = simulationService;
            _logger = logger;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            _logger.LogInformation("MachineJob Modbus TCP Server is starting...");

            await _server.StartAsync(stoppingToken);
            _logger.LogInformation("MachineJob Modbus TCP Server started on port 502");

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
                        _logger.LogError(ex, "Error in MachineJob simulation cycle");
                    }
                    await Task.Delay(1000, stoppingToken);
                }
            }, stoppingToken);

            await Task.Delay(Timeout.Infinite, stoppingToken);
        }

        public override async Task StopAsync(CancellationToken cancellationToken)
        {
            _logger.LogInformation("MachineJob Modbus TCP Server is stopping...");
            await _server.StopAsync(cancellationToken);
            await base.StopAsync(cancellationToken);
        }
    }
}
