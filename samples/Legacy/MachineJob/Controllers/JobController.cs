using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Transport;
using Transport.Configuration;
using Transport.Modbus;
using Transport.Modbus.Codec;

namespace MachineJob.Controllers
{

    [ApiController]
    [Route("api/[controller]")]
    public class JobController : ControllerBase
    {
        private readonly ILoggerFactory _loggerFactory;
        private readonly ILogger<JobController> _logger;

        private static IDevice? _device;
        private static readonly SemaphoreSlim _semaphore = new(1, 1);

        public JobController(ILoggerFactory loggerFactory, ILogger<JobController> logger)
        {
            _loggerFactory = loggerFactory;
            _logger = logger;
        }

        private async Task EnsureConnectedAsync()
        {
            await _semaphore.WaitAsync();
            try
            {
                if (_device is null || !_device.IsConnected)
                {
                    if (_device is not null)
                    {
                        await _device.DisposeAsync();
                        _device = null;
                    }

                    for (int attempt = 1; attempt <= 10; attempt++)
                    {
                        try
                        {
                            TcpTransportOptions tcpOptions = new TcpTransportOptions
                            {
                                Host = "127.0.0.1",
                                Port = 502
                            };
                            TcpTransport transport = new TcpTransport(tcpOptions, _loggerFactory.CreateLogger<TcpTransport>());
                            ModbusTcpMSpecCodec codec = new ModbusTcpMSpecCodec();
                            ModbusDevice device = new ModbusDevice(
                                deviceId: "1",
                                name: "ModbusDevice",
                                transport: transport,
                                codec: codec,
                                logger: _loggerFactory.CreateLogger<ModbusDevice>(),
                                slaveAddress: 1,
                                endian: Endian.BigEndianLsb
                            );
                            await device.ConnectAsync();
                            _device = device;
                            break;
                        }
                        catch (Exception ex)
                        {
                            _logger.LogWarning("Modbus connection attempt {Attempt} failed: {Message}", attempt, ex.Message);
                            _device = null;
                            if (attempt == 10)
                            {
                                throw;
                            }
                            await Task.Delay(1000);
                        }
                    }
                }
            }
            finally
            {
                _semaphore.Release();
            }
        }

        [HttpGet]
        public async Task<ActionResult<JobStatusDto>> Get()
        {
            try
            {
                await EnsureConnectedAsync();
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to connect to Modbus device");
                return StatusCode(503, new { message = "Device not available" });
            }

            if (_device is null)
            {
                return StatusCode(503, new { message = "Device not available" });
            }

            AddressDescriptor[] addresses = Enumerable.Range(0, 10).Select(i =>
                new AddressDescriptor { Id = $"Sensor{i + 1}", Address = i, Area = "4X", DataType = DataType.Int16 }
            ).ToArray();

            ReadResult result = await _device.ReadAsync(addresses);

            JobStatusDto dto = new JobStatusDto();
            if (result.IsSuccess && result.Values != null)
            {
                dto.Sensors = new List<SensorDto>();
                for (int i = 0; i < 10; i++)
                {
                    string id = $"Sensor{i + 1}";
                    if (result.Values.TryGetValue(id, out DataValue? value))
                    {
                        dto.Sensors.Add(new SensorDto
                        {
                            Id = id,
                            Name = $"Sensor {i + 1}",
                            Value = Convert.ToInt16(value.RawValue)
                        });
                    }
                }
                dto.Timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            }

            return Ok(dto);
        }
    }

    public class JobStatusDto
    {
        public List<SensorDto> Sensors { get; set; } = new();
        public long Timestamp { get; set; }
    }

    public class SensorDto
    {
        public string Id { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public short Value { get; set; }
    }
}
