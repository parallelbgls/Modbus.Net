namespace ModbusUtils
{

    /// <summary>
    ///     ModbusUtils 入口点
    ///     复刻 modbus-utils: mbClient (Modbus 主站) + mbServer (Modbus 从站)
    /// </summary>
    public class Program
    {
        public static async Task<int> Main(string[] args)
        {
            if (args.Length == 0 || args[0] == "--help" || args[0] == "-h")
            {
                PrintHelp();
                return 0;
            }

            string command = args[0].ToLower();
            string[] subArgs = args.Skip(1).ToArray();

            return command switch
            {
                "client" => await MbClient.RunAsync(subArgs),
                "server" => await MbServer.RunAsync(subArgs),
                _ => HandleUnknownCommand(command)
            };
        }

        private static int HandleUnknownCommand(string command)
        {
            Console.Error.WriteLine("Unknown command '{0}'", command);
            Console.Error.WriteLine("Available commands: client, server");
            Console.Error.WriteLine("Use --help for usage information");
            return 1;
        }

        private static void PrintHelp()
        {
            Console.WriteLine(@"ModbusUtils - Modbus master/slave tool (port of modbus-utils)

Usage:
  ModbusUtils <command> [options]

Commands:
  client    Modbus master client (read/write slave device)
  server    Modbus slave server (simulate slave device)

Options:
  --help, -h    Show this help message

Use 'ModbusUtils <command> --help' for detailed command help.

Examples:
  # Read holding registers
  ModbusUtils client --debug -m tcp -t 0x03 -r 0 -c 3 -p 1502 127.0.0.1

  # Start slave server
  ModbusUtils server --debug -m tcp -p 1502 -a 1

  # Write multiple registers
  ModbusUtils client -m tcp -t 0x10 -r 0 -p 1502 127.0.0.1 0x01 0x02 0x03");
        }

    }
}
