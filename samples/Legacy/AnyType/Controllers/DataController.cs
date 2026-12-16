using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Transport;
using Transport.Configuration;
using Transport.Modbus;
using Transport.Modbus.Codec;

namespace AnyType.Controllers
{

    [ApiController]
    [Route("api/[controller]")]
    public class DataController : ControllerBase
    {
        private readonly ILoggerFactory _loggerFactory;
        private readonly ILogger<DataController> _logger;

        private static IDevice? _device;
        private static readonly SemaphoreSlim _semaphore = new(1, 1);

        public DataController(ILoggerFactory loggerFactory, ILogger<DataController> logger)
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
        public async Task<ActionResult<IEnumerable<DataItemDto>>> Get()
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
                new AddressDescriptor { Id = "UInt16_1", Address = 1, Area = "4X", DataType = DataType.UInt16 },
                new AddressDescriptor { Id = "UInt16_2", Address = 2, Area = "4X", DataType = DataType.UInt16 },
                new AddressDescriptor { Id = "Int16_1", Address = 3, Area = "4X", DataType = DataType.Int16 },
                new AddressDescriptor { Id = "Int16_2", Address = 4, Area = "4X", DataType = DataType.Int16 },
                new AddressDescriptor { Id = "UInt32_1", Address = 5, Area = "4X", DataType = DataType.UInt32 },
                new AddressDescriptor { Id = "Int32_1", Address = 7, Area = "4X", DataType = DataType.Int32 },
                new AddressDescriptor { Id = "Float32_1", Address = 9, Area = "4X", DataType = DataType.Float32 },
                new AddressDescriptor { Id = "Bool_1", Address = 1, Area = "0X", DataType = DataType.Bool },
                new AddressDescriptor { Id = "Bool_2", Address = 2, Area = "0X", DataType = DataType.Bool },
                new AddressDescriptor { Id = "Byte_1", Address = 11, Area = "4X", DataType = DataType.UInt8 },
                new AddressDescriptor { Id = "Byte_2", Address = 12, Area = "4X", DataType = DataType.UInt8 },
            };

            ReadResult result = await _device.ReadAsync(addresses);
            List<DataItemDto> items = new List<DataItemDto>();

            if (result.IsSuccess && result.Values != null)
            {
                foreach (AddressDescriptor? addr in addresses)
                {
                    if (result.Values.TryGetValue(addr.Id, out DataValue? value))
                    {
                        items.Add(new DataItemDto
                        {
                            Id = addr.Id,
                            Name = $"{addr.DataType} at {addr.Area}{addr.Address}",
                            Address = $"{addr.Area}{addr.Address}",
                            Value = value.RawValue?.ToString() ?? "N/A",
                            DataType = addr.DataType.ToString()
                        });
                    }
                }
            }

            return Ok(items);
        }
    }

    public class DataItemDto
    {
        public string Id { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string Address { get; set; } = string.Empty;
        public string Value { get; set; } = string.Empty;
        public string DataType { get; set; } = string.Empty;
    }
}
