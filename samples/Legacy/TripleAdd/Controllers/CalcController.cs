using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Transport;
using Transport.Configuration;
using Transport.Modbus;
using Transport.Modbus.Codec;

namespace TripleAdd.Controllers
{

    [ApiController]
    [Route("api/[controller]")]
    public class CalcController : ControllerBase
    {
        private readonly ILoggerFactory _loggerFactory;
        private readonly ILogger<CalcController> _logger;

        private static IDevice? _device;
        private static readonly SemaphoreSlim _semaphore = new(1, 1);

        public CalcController(ILoggerFactory loggerFactory, ILogger<CalcController> logger)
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
        public async Task<ActionResult<CalcResultDto>> Get()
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

            AddressDescriptor[] addresses = new[]
            {
                new AddressDescriptor { Id = "Add1", Address = 0, Area = "4X", DataType = DataType.UInt16 },
                new AddressDescriptor { Id = "Add2", Address = 1, Area = "4X", DataType = DataType.UInt16 },
                new AddressDescriptor { Id = "Add3", Address = 2, Area = "4X", DataType = DataType.UInt16 },
                new AddressDescriptor { Id = "Ans", Address = 3, Area = "4X", DataType = DataType.UInt16 }
            };

            ReadResult result = await _device.ReadAsync(addresses);

            CalcResultDto dto = new CalcResultDto();
            if (result.IsSuccess && result.Values != null)
            {
                dto.Add1 = Convert.ToUInt16(result.Values["Add1"].RawValue);
                dto.Add2 = Convert.ToUInt16(result.Values["Add2"].RawValue);
                dto.Add3 = Convert.ToUInt16(result.Values["Add3"].RawValue);
                dto.Ans = Convert.ToUInt16(result.Values["Ans"].RawValue);
            }

            return Ok(dto);
        }

        [HttpPost]
        public async Task<IActionResult> Post([FromBody] CalcInputDto input)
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
                new WriteRequest(new AddressDescriptor { Id = "Add1", Address = 0, Area = "4X", DataType = DataType.UInt16 }, input.Add1),
                new WriteRequest(new AddressDescriptor { Id = "Add2", Address = 1, Area = "4X", DataType = DataType.UInt16 }, input.Add2),
                new WriteRequest(new AddressDescriptor { Id = "Add3", Address = 2, Area = "4X", DataType = DataType.UInt16 }, input.Add3)
            };

            WriteResult result = await _device.WriteAsync(writes);

            if (!result.IsSuccess)
            {
                _logger.LogWarning("Failed to write values: {Error}", result.Error?.Message);
                return StatusCode(500, new { message = "Failed to write values" });
            }

            return Ok(new { message = "Values written" });
        }
    }

    public class CalcResultDto
    {
        public ushort Add1 { get; set; }
        public ushort Add2 { get; set; }
        public ushort Add3 { get; set; }
        public ushort Ans { get; set; }
    }

    public class CalcInputDto
    {
        public ushort Add1 { get; set; }
        public ushort Add2 { get; set; }
        public ushort Add3 { get; set; }
    }
}
