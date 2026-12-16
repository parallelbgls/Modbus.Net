using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Transport;
using Transport.Configuration;
using Transport.Modbus;
using Transport.Modbus.Codec;

namespace CrossLamp.Controllers
{

    [ApiController]
    [Route("api/[controller]")]
    public class LampController : ControllerBase
    {
        private readonly ILoggerFactory _loggerFactory;
        private readonly ILogger<LampController> _logger;

        private static IDevice? _device;
        private static readonly SemaphoreSlim _semaphore = new(1, 1);

        public LampController(ILoggerFactory loggerFactory, ILogger<LampController> logger)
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
        public async Task<ActionResult<LampStateDto>> Get()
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

            List<AddressDescriptor> addresses = new List<AddressDescriptor>();
            for (int i = 0; i < 7; i++)
            {
                addresses.Add(new AddressDescriptor
                {
                    Id = $"Lamp{i + 1}",
                    Address = i,
                    Area = "0X",
                    DataType = DataType.Bool
                });
            }
            addresses.Add(new AddressDescriptor
            {
                Id = "Lamp8",
                Address = 7,
                Area = "4X",
                DataType = DataType.UInt16
            });

            ReadResult result = await _device.ReadAsync(addresses);
            LampStateDto dto = new LampStateDto();

            if (result.IsSuccess && result.Values != null)
            {
                bool mainRed = Convert.ToBoolean(result.Values["Lamp1"].RawValue);
                bool mainYellow = Convert.ToBoolean(result.Values["Lamp2"].RawValue);
                bool mainGreen = Convert.ToBoolean(result.Values["Lamp3"].RawValue);

                if (mainRed) dto.MainLamp = "Red";
                else if (mainYellow) dto.MainLamp = "Yellow";
                else if (mainGreen) dto.MainLamp = "Green";
                else dto.MainLamp = "Off";

                bool subRed = Convert.ToBoolean(result.Values["Lamp4"].RawValue);
                bool subYellow = Convert.ToBoolean(result.Values["Lamp5"].RawValue);
                bool subGreen = Convert.ToBoolean(result.Values["Lamp6"].RawValue);

                if (subRed) dto.SubLamp = "Red";
                else if (subYellow) dto.SubLamp = "Yellow";
                else if (subGreen) dto.SubLamp = "Green";
                else dto.SubLamp = "Off";

                dto.IsStarted = Convert.ToBoolean(result.Values["Lamp7"].RawValue);
                dto.Mode = Convert.ToByte(result.Values["Lamp8"].RawValue);
            }

            return Ok(dto);
        }

        [HttpPost("start")]
        public async Task<IActionResult> Start()
        {
            return await WriteModeAsync(1, true);
        }

        [HttpPost("stop")]
        public async Task<IActionResult> Stop()
        {
            return await WriteModeAsync(0, false);
        }

        [HttpPost("yellow-flash")]
        public async Task<IActionResult> YellowFlash()
        {
            return await WriteModeAsync(2, true);
        }

        [HttpPost("red-flash")]
        public async Task<IActionResult> RedFlash()
        {
            return await WriteModeAsync(3, true);
        }

        private async Task<IActionResult> WriteModeAsync(byte mode, bool start)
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

            WriteRequest[] writes = new[]
            {
                new WriteRequest(
                    new AddressDescriptor { Id = "Mode", Address = 7, Area = "4X", DataType = DataType.UInt16 },
                    (ushort)mode),
                new WriteRequest(
                    new AddressDescriptor { Id = "Start", Address = 6, Area = "0X", DataType = DataType.Bool },
                    start)
            };
            WriteResult result = await _device.WriteAsync(writes);

            if (!result.IsSuccess)
            {
                _logger.LogWarning("Failed to write mode command: {Error}", result.Error?.Message);
                return StatusCode(500, new { message = "Failed to write command" });
            }

            return Ok(new { message = "OK" });
        }
    }

    public class LampStateDto
    {
        public string MainLamp { get; set; } = "Green";
        public string SubLamp { get; set; } = "Green";
        public bool IsStarted { get; set; }
        public byte Mode { get; set; }
    }
}
