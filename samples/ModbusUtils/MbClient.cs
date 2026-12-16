using Microsoft.Extensions.Logging;
using Transport;
using Transport.Configuration;
using Transport.Modbus;
using Transport.Modbus.Codec;

namespace ModbusUtils
{
    /// <summary>
    ///     Modbus 主站客户端 (复刻 modbus_client)
    ///     输出格式与 C 原始项目完全一致
    /// </summary>
    public class MbClient
    {
        private const byte FC_READ_COILS = 0x01;
        private const byte FC_READ_DISCRETE_INPUTS = 0x02;
        private const byte FC_READ_HOLDING_REGISTERS = 0x03;
        private const byte FC_READ_INPUT_REGISTERS = 0x04;
        private const byte FC_WRITE_SINGLE_COIL = 0x05;
        private const byte FC_WRITE_SINGLE_REGISTER = 0x06;
        private const byte FC_WRITE_MULTIPLE_COILS = 0x0F;
        private const byte FC_WRITE_MULTIPLE_REGISTERS = 0x10;

        public static async Task<int> RunAsync(string[] args)
        {
            CliParser parser = new();
            parser.Parse(args);

            if (parser.HasFlag("help") || parser.HasFlag("h"))
            {
                PrintUsage();
                return 0;
            }

            bool debug = parser.HasFlag("debug");

            // -m is REQUIRED (matches C: "No connection type was specified!")
            if (!parser.HasFlag("m"))
            {
                Console.Error.WriteLine("No connection type was specified!");
                PrintUsage();
                return 1;
            }
            string mode = (parser.GetString("m") ?? "").ToLower();
            if (mode != "tcp" && mode != "rtu" && mode != "ascii")
            {
                Console.Error.WriteLine("Unrecognized connection type {0}", mode);
                PrintUsage();
                return 1;
            }

            // -t is REQUIRED (matches C: "No correct function type chosen")
            if (!parser.HasFlag("t"))
            {
                Console.Error.WriteLine("No correct function type chosen");
                PrintUsage();
                return 1;
            }
            byte funcType = (byte)parser.GetHexOrDec("t", 0);

            // Common options with C-matching defaults
            byte slaveAddress = (byte)parser.GetInt("a", 1);
            int startAddress = parser.GetHexOrDec("r", 100);
            int count = parser.GetInt("c", 1);
            int timeout = parser.GetInt("o", 1000);
            bool zeroBased = parser.HasFlag("0");

            // C prints "Timeout set to %d\r\n" when -o is specified
            if (parser.HasFlag("o"))
            {
                Console.WriteLine("Timeout set to {0}", timeout);
            }

            // C: if (1 == startReferenceAt0) { startAddr--; } — unconditional
            if (zeroBased)
            {
                startAddress--;
            }

            // Mode-specific option interpretation
            // In C, -p means port (TCP) or parity (RTU) depending on backend type
            int port = 502;
            string parity = "even"; // C default for RTU: 'E'
            int baudRate = parser.GetInt("b", 9600);
            int dataBits = parser.GetInt("d", 8); // C uses -d for data bits
            int stopBits = parser.GetInt("s", 1);

            if (mode == "tcp")
            {
                port = parser.GetInt("p", 502);
            }
            else // rtu or ascii
            {
                // -p in RTU/ASCII mode means parity (C: rtuParams->parity)
                string? pValue = parser.GetString("p");
                if (pValue != null)
                {
                    parity = pValue.ToLower();
                }
                // else parity stays at default "even" (matching C)
            }

            // Positional args: first is host (TCP) or device (RTU/ASCII), rest are write data
            IReadOnlyList<string> positionalArgs = parser.PositionalArgs;
            string hostOrDevice = positionalArgs.Count > 0 ? positionalArgs[0] : (mode == "tcp" ? "127.0.0.1" : "");
            string[] writeDataArgs = positionalArgs.Count > 1 ? positionalArgs.Skip(1).ToArray() : [];

            // Set up logging (for Transport library internal debug output)
            using ILoggerFactory loggerFactory = LoggerFactory.Create(builder =>
            {
                builder.AddConsole();
                builder.SetMinimumLevel(debug ? LogLevel.Debug : LogLevel.Warning);
            });

            ILogger<MbClient> logger = loggerFactory.CreateLogger<MbClient>();

            // C debug output: "Data to write: 0xNNNN ..." before connection
            bool isWriteFunction = funcType == FC_WRITE_SINGLE_COIL || funcType == FC_WRITE_SINGLE_REGISTER ||
                                   funcType == FC_WRITE_MULTIPLE_COILS || funcType == FC_WRITE_MULTIPLE_REGISTERS;
            if (debug && isWriteFunction && writeDataArgs.Length > 0)
            {
                Console.Write("Data to write: ");
                if (funcType == FC_WRITE_MULTIPLE_COILS || funcType == FC_WRITE_SINGLE_COIL)
                {
                    // Data8Array format: "0x%02x "
                    foreach (string arg in writeDataArgs)
                    {
                        Console.Write("0x{0:x2} ", HexParser.Parse(arg) & 0xFF);
                    }
                }
                else if (funcType == FC_WRITE_MULTIPLE_REGISTERS)
                {
                    // Data16Array format: "0x%04x "
                    foreach (string arg in writeDataArgs)
                    {
                        Console.Write("0x{0:x4} ", HexParser.Parse(arg) & 0xFFFF);
                    }
                }
                else
                {
                    // DataInt format: "0x%x" (single value, no leading zeros)
                    Console.Write("0x{0:x}", HexParser.Parse(writeDataArgs[0]));
                }
                Console.WriteLine();
            }

            try
            {
                if (mode == "tcp")
                {
                    return await RunTcpAsync(hostOrDevice, port, slaveAddress, funcType, startAddress, count,
                        writeDataArgs, timeout, debug, loggerFactory, logger);
                }
                else if (mode == "rtu")
                {
                    return await RunSerialAsync(hostOrDevice, baudRate, dataBits, stopBits, parity,
                        slaveAddress, funcType, startAddress, count, writeDataArgs, timeout, debug, loggerFactory, logger,
                        new ModbusRtuMSpecCodec(), "RTU");
                }
                else if (mode == "ascii")
                {
                    return await RunSerialAsync(hostOrDevice, baudRate, dataBits, stopBits, parity,
                        slaveAddress, funcType, startAddress, count, writeDataArgs, timeout, debug, loggerFactory, logger,
                        new ModbusAsciiMSpecCodec(), "ASCII");
                }
                else
                {
                    Console.Error.WriteLine("Unrecognized connection type {0}", mode);
                    return 1;
                }
            }
            catch (Exception ex)
            {
                // C: fprintf(stderr, "Connection failed: %s\n", modbus_strerror(errno));
                Console.Error.WriteLine("Connection failed: {0}", ex.Message);
                return -1;
            }
        }

        private static async Task<int> RunTcpAsync(string host, int port, byte slaveAddress, byte funcType,
            int startAddress, int count, string[] writeDataArgs, int timeout, bool debug,
            ILoggerFactory loggerFactory, ILogger logger)
        {
            if (!System.Net.IPAddress.TryParse(host, out System.Net.IPAddress? ipAddress))
            {
                try
                {
                    System.Net.IPAddress[] addresses = await System.Net.Dns.GetHostAddressesAsync(host);
                    if (addresses.Length == 0)
                    {
                        Console.Error.WriteLine("ERROR occured!");
                        return 1;
                    }
                    ipAddress = addresses[0];
                    host = ipAddress.ToString();
                }
                catch
                {
                    Console.Error.WriteLine("ERROR occured!");
                    return 1;
                }
            }

            TcpTransportOptions transportOptions = new()
            {
                Host = host,
                Port = port,
                ConnectTimeoutMs = timeout,
                ReadTimeoutMs = timeout,
                WriteTimeoutMs = timeout
            };
            TcpTransport transport = new(transportOptions, loggerFactory.CreateLogger<TcpTransport>());

            IProtocolCodec codec = new ModbusTcpMSpecCodec();

            ModbusDevice device = new(
                "client", "ModbusClient", transport, codec,
                loggerFactory.CreateLogger<ModbusDevice>(),
                null,
                slaveAddress);

            await device.ConnectAsync();

            try
            {
                return await ExecuteFunctionAsync(device, funcType, startAddress, count, writeDataArgs, debug, logger);
            }
            finally
            {
                await device.DisconnectAsync();
                await device.DisposeAsync();
            }
        }

        private static async Task<int> RunSerialAsync(string portName, int baudRate, int dataBits, int stopBits,
            string parity, byte slaveAddress, byte funcType, int startAddress, int count,
            string[] writeDataArgs, int timeout, bool debug,
            ILoggerFactory loggerFactory, ILogger logger, IProtocolCodec codec, string protocolLabel)
        {
            ComTransportOptions transportOptions = new()
            {
                PortName = portName,
                BaudRate = baudRate,
                DataBits = dataBits,
                StopBits = stopBits == 1 ? System.IO.Ports.StopBits.One : System.IO.Ports.StopBits.Two,
                Parity = parity switch
                {
                    "even" => System.IO.Ports.Parity.Even,
                    "odd" => System.IO.Ports.Parity.Odd,
                    _ => System.IO.Ports.Parity.None
                },
                ReadTimeoutMs = timeout,
                WriteTimeoutMs = timeout
            };
            ComTransport transport = new(transportOptions);

            ModbusDevice device = new(
                "client", "ModbusClient", transport, codec,
                loggerFactory.CreateLogger<ModbusDevice>(),
                null,
                slaveAddress);

            await device.ConnectAsync();

            try
            {
                return await ExecuteFunctionAsync(device, funcType, startAddress, count, writeDataArgs, debug, logger);
            }
            finally
            {
                await device.DisconnectAsync();
                await device.DisposeAsync();
            }
        }

        private static async Task<int> ExecuteFunctionAsync(ModbusDevice device, byte funcType, int startAddress,
            int count, string[] writeDataArgs, bool debug, ILogger logger)
        {
            switch (funcType)
            {
                case FC_READ_COILS:
                    return await ReadBitsAsync(device, 0x01, startAddress, count, debug);

                case FC_READ_DISCRETE_INPUTS:
                    return await ReadBitsAsync(device, 0x02, startAddress, count, debug);

                case FC_READ_HOLDING_REGISTERS:
                    return await ReadRegistersAsync(device, 0x03, startAddress, count, debug);

                case FC_READ_INPUT_REGISTERS:
                    return await ReadRegistersAsync(device, 0x04, startAddress, count, debug);

                case FC_WRITE_SINGLE_COIL:
                    return await WriteSingleCoilAsync(device, startAddress, writeDataArgs, debug);

                case FC_WRITE_SINGLE_REGISTER:
                    return await WriteSingleRegisterAsync(device, startAddress, writeDataArgs, debug);

                case FC_WRITE_MULTIPLE_COILS:
                    return await WriteMultipleCoilsAsync(device, startAddress, writeDataArgs, debug);

                case FC_WRITE_MULTIPLE_REGISTERS:
                    return await WriteMultipleRegistersAsync(device, startAddress, writeDataArgs, debug);

                default:
                    // C: printf("No correct function type chosen");
                    Console.Error.WriteLine("ERROR occured!");
                    return 1;
            }
        }

        private static async Task<int> ReadBitsAsync(ModbusDevice device, byte functionCode, int startAddress, int count, bool debug)
        {
            string area = functionCode == FC_READ_COILS ? "0X" : "1X";
            AddressDescriptor address = new()
            {
                Id = "bits",
                Name = area,
                Area = area,
                Address = startAddress,
                Count = count,
                DataType = DataType.Bool
            };

            ReadResult result = await device.ReadAsync([address]);

            if (!result.IsSuccess)
            {
                // C: printf("ERROR occured!\n");
                Console.Error.WriteLine("ERROR occured!");
                return 1;
            }

            if (result.Values.TryGetValue("bits", out DataValue? dataValue))
            {
                object? rawValue = dataValue.RawValue;
                if (rawValue is bool boolVal)
                {
                    // C: printf("SUCCESS: read %d of elements:\n\tData: ", 1);
                    // C: printf("0x%02x \n", data.data8[0]);
                    Console.WriteLine("SUCCESS: read {0} of elements:", 1);
                    Console.Write("\tData: ");
                    Console.WriteLine("0x{0:x2} ", boolVal ? 1 : 0);
                }
                else if (rawValue is bool[] boolArray)
                {
                    // C: printf("SUCCESS: read %d of elements:\n\tData: ", readWriteNo);
                    // C: printf("0x%02x ", data.data8[i]);
                    Console.WriteLine("SUCCESS: read {0} of elements:", boolArray.Length);
                    Console.Write("\tData: ");
                    for (int i = 0; i < boolArray.Length; i++)
                    {
                        Console.Write("0x{0:x2} ", boolArray[i] ? 1 : 0);
                    }
                    Console.WriteLine();
                }
            }

            return 0;
        }

        private static async Task<int> ReadRegistersAsync(ModbusDevice device, byte functionCode, int startAddress, int count, bool debug)
        {
            string area = functionCode == FC_READ_HOLDING_REGISTERS ? "4X" : "3X";
            AddressDescriptor address = new()
            {
                Id = "regs",
                Name = area,
                Area = area,
                Address = startAddress,
                Count = count,
                DataType = DataType.UInt16
            };

            ReadResult result = await device.ReadAsync([address]);

            if (!result.IsSuccess)
            {
                Console.Error.WriteLine("ERROR occured!");
                return 1;
            }

            if (result.Values.TryGetValue("regs", out DataValue? dataValue))
            {
                object? rawValue = dataValue.RawValue;
                if (rawValue is ushort ushortVal)
                {
                    // C: printf("SUCCESS: read %d of elements:\n\tData: ", 1);
                    // C: printf("0x%04x\n", data.dataInt);
                    Console.WriteLine("SUCCESS: read {0} of elements:", 1);
                    Console.Write("\tData: ");
                    Console.WriteLine("0x{0:x4}", ushortVal);
                }
                else if (rawValue is ushort[] ushortArray)
                {
                    // C: printf("SUCCESS: read %d of elements:\n\tData: ", readWriteNo);
                    // C: printf("0x%04x ", data.data16[i]);
                    Console.WriteLine("SUCCESS: read {0} of elements:", ushortArray.Length);
                    Console.Write("\tData: ");
                    for (int i = 0; i < ushortArray.Length; i++)
                    {
                        Console.Write("0x{0:x4} ", ushortArray[i]);
                    }
                    Console.WriteLine();
                }
            }

            return 0;
        }

        private static async Task<int> WriteSingleCoilAsync(ModbusDevice device, int startAddress, string[] writeDataArgs, bool debug)
        {
            if (writeDataArgs.Length < 1)
            {
                Console.Error.WriteLine("ERROR occured!");
                return 1;
            }

            int value = HexParser.Parse(writeDataArgs[0]);
            bool boolValue = value != 0;

            AddressDescriptor address = new()
            {
                Id = "coil",
                Name = "Coil",
                Area = "0X",
                Address = startAddress,
                Count = 1,
                DataType = DataType.Bool
            };

            WriteRequest writeRequest = new(address, boolValue);
            WriteResult result = await device.WriteAsync([writeRequest]);

            if (!result.IsSuccess)
            {
                Console.Error.WriteLine("ERROR occured!");
                return 1;
            }

            // C: printf("SUCCESS: written %d elements!\n", readWriteNo);
            Console.WriteLine("SUCCESS: written {0} elements!", 1);
            return 0;
        }

        private static async Task<int> WriteSingleRegisterAsync(ModbusDevice device, int startAddress, string[] writeDataArgs, bool debug)
        {
            if (writeDataArgs.Length < 1)
            {
                Console.Error.WriteLine("ERROR occured!");
                return 1;
            }

            ushort value = (ushort)HexParser.Parse(writeDataArgs[0]);

            AddressDescriptor address = new()
            {
                Id = "reg",
                Name = "Register",
                Area = "4X",
                Address = startAddress,
                Count = 1,
                DataType = DataType.UInt16
            };

            WriteRequest writeRequest = new(address, value);
            WriteResult result = await device.WriteAsync([writeRequest]);

            if (!result.IsSuccess)
            {
                Console.Error.WriteLine("ERROR occured!");
                return 1;
            }

            Console.WriteLine("SUCCESS: written {0} elements!", 1);
            return 0;
        }

        private static async Task<int> WriteMultipleCoilsAsync(ModbusDevice device, int startAddress, string[] writeDataArgs, bool debug)
        {
            if (writeDataArgs.Length < 1)
            {
                Console.Error.WriteLine("ERROR occured!");
                return 1;
            }

            int[] values = HexParser.ParseMultiple(writeDataArgs);
            bool[] boolValues = values.Select(v => v != 0).ToArray();

            AddressDescriptor address = new()
            {
                Id = "coils",
                Name = "Coils",
                Area = "0X",
                Address = startAddress,
                Count = boolValues.Length,
                DataType = DataType.Bool
            };

            WriteRequest writeRequest = new(address, boolValues);
            WriteResult result = await device.WriteAsync([writeRequest]);

            if (!result.IsSuccess)
            {
                Console.Error.WriteLine("ERROR occured!");
                return 1;
            }

            Console.WriteLine("SUCCESS: written {0} elements!", boolValues.Length);
            return 0;
        }

        private static async Task<int> WriteMultipleRegistersAsync(ModbusDevice device, int startAddress, string[] writeDataArgs, bool debug)
        {
            if (writeDataArgs.Length < 1)
            {
                Console.Error.WriteLine("ERROR occured!");
                return 1;
            }

            int[] values = HexParser.ParseMultiple(writeDataArgs);
            ushort[] ushortValues = values.Select(v => (ushort)v).ToArray();

            AddressDescriptor address = new()
            {
                Id = "regs",
                Name = "Registers",
                Area = "4X",
                Address = startAddress,
                Count = ushortValues.Length,
                DataType = DataType.UInt16
            };

            WriteRequest writeRequest = new(address, ushortValues);
            WriteResult result = await device.WriteAsync([writeRequest]);

            if (!result.IsSuccess)
            {
                Console.Error.WriteLine("ERROR occured!");
                return 1;
            }

            Console.WriteLine("SUCCESS: written {0} elements!", ushortValues.Length);
            return 0;
        }

        /// <summary>
        ///     打印使用说明 (匹配 C 原始项目的 printUsage 格式)
        /// </summary>
        private static void PrintUsage()
        {
            Console.WriteLine("ModbusUtils client [--debug] [-m {rtu|tcp}] [-a<slave-addr=1>] [-c<read-no>=1]");
            Console.WriteLine("\t[-r<start-addr>=100] [-t<f-type>] [-o<timeout-ms>=1000] [{rtu-params|tcp-params}] serialport|host [<write-data>]");
            Console.WriteLine("NOTE: if first reference address starts at 0, set -0");
            Console.WriteLine("f-type:");
            Console.WriteLine("\t(0x01) Read Coils, (0x02) Read Discrete Inputs, (0x05) Write Single Coil");
            Console.WriteLine("\t(0x03) Read Holding Registers, (0x04) Read Input Registers, (0x06) WriteSingle Register");
            Console.WriteLine("\t(0x0F) WriteMultipleCoils, (0x10) Write Multiple register");
            Console.WriteLine("rtu-params:");
            Console.WriteLine("\tb<baud-rate>=9600");
            Console.WriteLine("\td{7|8}<data-bits>=8");
            Console.WriteLine("\ts{1|2}<stop-bits>=1");
            Console.WriteLine("\tp{none|even|odd}=even");
            Console.WriteLine("tcp-params:");
            Console.WriteLine("\tp<port>=502");
            Console.WriteLine("Examples (run with default mbServer at port 1502): ");
            Console.WriteLine("\tWrite data: \tModbusUtils client --debug -mtcp -t0x10 -r0 -p1502 127.0.0.1 0x01 0x02 0x03");
            Console.WriteLine("\tRead that data:\tModbusUtils client --debug -mtcp -t0x03 -r0 -p1502 127.0.0.1 -c3");
        }
    }
}
