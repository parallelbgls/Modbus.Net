using System.IO.Ports;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Transport;
using Transport.Configuration;
using Transport.Modbus;
using Transport.Modbus.Codec;

namespace ModbusTcpToRtu
{
    public class Worker : BackgroundService
    {
        private readonly ILogger<Worker> _logger;
        private readonly ModbusTcpToRtuOptions _options;

        public Worker(ILogger<Worker> logger, IOptions<ModbusTcpToRtuOptions> options)
        {
            _logger = logger;
            _options = options.Value;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            TcpTransportOptions tcpOptions = ParseTcpAddress(_options.Read.Address);
            ComTransportOptions comOptions = ParseComAddress(_options.Write.Address);

            using ILoggerFactory loggerFactory = LoggerFactory.Create(builder => builder.AddConsole());
            ILogger<TcpTransport> tcpLogger = loggerFactory.CreateLogger<TcpTransport>();
            ILogger<ComTransport> comLogger = loggerFactory.CreateLogger<ComTransport>();
            ILogger<ModbusDevice> readDeviceLogger = loggerFactory.CreateLogger<ModbusDevice>();
            ILogger<ModbusDevice> writeDeviceLogger = loggerFactory.CreateLogger<ModbusDevice>();

            TcpTransport tcpTransport = new(tcpOptions, tcpLogger);
            ModbusTcpMSpecCodec tcpCodec = new();
            await using ModbusDevice readDevice = new(
                "tcp-reader",
                "Modbus TCP Reader",
                tcpTransport,
                tcpCodec,
                readDeviceLogger,
                null,
                _options.Read.SlaveAddress);

            ComTransport comTransport = new(comOptions, comLogger);
            ModbusRtuMSpecCodec rtuCodec = new();
            await using ModbusDevice writeDevice = new(
                "rtu-writer",
                "Modbus RTU Writer",
                comTransport,
                rtuCodec,
                writeDeviceLogger,
                null,
                _options.Write.SlaveAddress);

            _logger.LogInformation("Connecting to TCP device at {Host}:{Port}...", tcpOptions.Host, tcpOptions.Port);
            await readDevice.ConnectAsync(stoppingToken);

            _logger.LogInformation("Connecting to RTU device at {Port}...", comOptions.PortName);
            await writeDevice.ConnectAsync(stoppingToken);

            int intervalMs = _options.Interval * 1000;
            if (intervalMs <= 0)
            {
                intervalMs = 10000;
            }

            using PeriodicTimer timer = new(TimeSpan.FromMilliseconds(intervalMs));

            _logger.LogInformation("Starting periodic transfer with interval {Interval}s", _options.Interval);

            try
            {
                do
                {
                    await TransferAsync(readDevice, writeDevice, stoppingToken);

                    if (_options.Count >= 0)
                    {
                        _options.Count--;
                        if (_options.Count <= 0)
                        {
                            _logger.LogInformation("Reached configured execution count. Stopping.");
                            break;
                        }
                    }
                } while (await timer.WaitForNextTickAsync(stoppingToken));
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                _logger.LogInformation("Transfer cancelled. Shutting down.");
            }
            finally
            {
                await readDevice.DisposeAsync();
                await writeDevice.DisposeAsync();
            }
        }

        private async Task TransferAsync(ModbusDevice readDevice, ModbusDevice writeDevice, CancellationToken ct)
        {
            foreach (ReadWriteGroup group in _options.ReadWriteGroups)
            {
                try
                {
                    int readArea = group.ReadStart / 10000;
                    int readAddress = group.ReadStart % 10000 - 1;
                    string area = readArea + "X";

                    AddressDescriptor readDescriptor = new()
                    {
                        Id = $"read-{group.ReadStart}",
                        Name = $"Read {group.ReadStart}",
                        Area = area,
                        Address = readAddress,
                        DataType = DataType.UInt16,
                        Count = group.ReadCount
                    };

                    ReadResult readResult = await readDevice.ReadAsync([readDescriptor], ct);
                    if (!readResult.IsSuccess)
                    {
                        _logger.LogWarning("Read failed for group ReadStart={ReadStart}: {Error}",
                            group.ReadStart, readResult.Error?.Message);
                        Console.WriteLine("failed");
                        continue;
                    }

                    DataValue dataValue = readResult.Values[readDescriptor.Id];
                    ushort[] registerValues;

                    if (dataValue.RawValue is ushort[] arr)
                    {
                        registerValues = arr;
                    }
                    else if (dataValue.RawValue is Array array)
                    {
                        registerValues = new ushort[array.Length];
                        for (int i = 0; i < array.Length; i++)
                        {
                            registerValues[i] = Convert.ToUInt16(array.GetValue(i));
                        }
                    }
                    else
                    {
                        registerValues = [Convert.ToUInt16(dataValue.RawValue)];
                    }

                    int writeArea = group.WriteStart / 10000;
                    int writeAddress = group.WriteStart % 10000 - 1;
                    string writeAreaStr = writeArea + "X";

                    AddressDescriptor writeDescriptor = new()
                    {
                        Id = $"write-{group.WriteStart}",
                        Name = $"Write {group.WriteStart}",
                        Area = writeAreaStr,
                        Address = writeAddress,
                        DataType = DataType.UInt16,
                        Count = group.ReadCount
                    };

                    WriteRequest writeRequest = new(writeDescriptor, registerValues);
                    WriteResult writeResult = await writeDevice.WriteAsync([writeRequest], ct);

                    if (writeResult.IsSuccess)
                    {
                        _logger.LogInformation(
                            "Transferred {Count} registers from {ReadStart} to {WriteStart}",
                            group.ReadCount, group.ReadStart, group.WriteStart);
                        Console.WriteLine("success");
                    }
                    else
                    {
                        _logger.LogWarning("Write failed for group WriteStart={WriteStart}: {Error}",
                            group.WriteStart, writeResult.Error?.Message);
                        Console.WriteLine("failed");
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error transferring group ReadStart={ReadStart}", group.ReadStart);
                    Console.WriteLine("failed");
                }
            }
        }

        private static TcpTransportOptions ParseTcpAddress(string address)
        {
            string[] parts = address.Split(':');
            string host = parts[0];
            int port = parts.Length > 1 ? int.Parse(parts[1]) : 502;

            return new TcpTransportOptions
            {
                Host = host,
                Port = port,
                ConnectTimeoutMs = 5000,
                ReadTimeoutMs = 3000
            };
        }

        private static ComTransportOptions ParseComAddress(string address)
        {
            return new ComTransportOptions
            {
                PortName = address,
                BaudRate = 9600,
                DataBits = 8,
                StopBits = StopBits.One,
                Parity = Parity.None,
                ReadTimeoutMs = 3000,
                WriteTimeoutMs = 3000
            };
        }
    }

    public class ModbusTcpToRtuOptions
    {
        public int Interval { get; set; } = 10;
        public int Count { get; set; } = -1;
        public EndpointOptions Read { get; set; } = new();
        public EndpointOptions Write { get; set; } = new();
        public List<ReadWriteGroup> ReadWriteGroups { get; set; } = [];
    }

    public class EndpointOptions
    {
        public string Type { get; set; } = "Tcp";
        public string Address { get; set; } = "127.0.0.1:502";
        public byte SlaveAddress { get; set; } = 1;
        public byte MasterAddress { get; set; } = 1;
    }

    public class ReadWriteGroup
    {
        public int ReadStart { get; set; }
        public int ReadCount { get; set; }
        public int WriteStart { get; set; }
    }
}
