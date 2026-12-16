using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Transport.Configuration
{

    /// <summary>
    ///     传输层工厂实现
    /// </summary>
    public class TransportFactory : ITransportFactory
    {
        private readonly IServiceProvider _serviceProvider;

        /// <summary>
        ///     初始化传输层工厂
        /// </summary>
        public TransportFactory(IServiceProvider serviceProvider)
        {
            _serviceProvider = serviceProvider;
        }

        /// <inheritdoc />
        public ITransport Create(string connectionKey)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(connectionKey);

            // 解析连接标识，格式为 "protocol://host:port" 或 "com://portname"
            if (connectionKey.StartsWith("tcp://", StringComparison.OrdinalIgnoreCase))
            {
                (string? host, int port) = ParseHostPort(connectionKey[6..], 502);
                return CreateTcpTransport(new TcpTransportOptions { Host = host, Port = port });
            }

            if (connectionKey.StartsWith("udp://", StringComparison.OrdinalIgnoreCase))
            {
                (string? host, int port) = ParseHostPort(connectionKey[6..], 502);
                return CreateUdpTransport(new UdpTransportOptions { Host = host, Port = port });
            }

            if (connectionKey.StartsWith("com://", StringComparison.OrdinalIgnoreCase))
            {
                string portName = connectionKey[6..];
                if (string.IsNullOrWhiteSpace(portName))
                {
                    throw new TransportException(ErrorCode.InvalidParameter,
                        $"COM port name is empty in connection key: {connectionKey}");
                }
                return CreateComTransport(new ComTransportOptions { PortName = portName });
            }

            // 默认作为 TCP 处理，格式为 "host:port"
            if (connectionKey.Contains("://"))
            {
                throw new TransportException(ErrorCode.InvalidParameter,
                    $"Unsupported protocol scheme in connection key: {connectionKey}");
            }

            (string? defaultHost, int defaultPort) = ParseHostPort(connectionKey, 502);
            return CreateTcpTransport(new TcpTransportOptions { Host = defaultHost, Port = defaultPort });
        }

        /// <inheritdoc />
        public ITransport CreateTcpTransport(TcpTransportOptions options)
        {
            ILogger<TcpTransport> logger = _serviceProvider.GetRequiredService<ILogger<TcpTransport>>();
            return new TcpTransport(options, logger);
        }

        /// <inheritdoc />
        public ITransport CreateUdpTransport(UdpTransportOptions options)
        {
            ILogger<UdpTransport> logger = _serviceProvider.GetRequiredService<ILogger<UdpTransport>>();
            return new UdpTransport(options, logger);
        }

        /// <inheritdoc />
        public ITransport CreateComTransport(ComTransportOptions options)
        {
            ILogger<ComTransport> logger = _serviceProvider.GetRequiredService<ILogger<ComTransport>>();
            return new ComTransport(options, logger);
        }

        private static (string host, int port) ParseHostPort(string hostPort, int defaultPort)
        {
            string host;
            int port = defaultPort;

            if (hostPort.StartsWith("["))
            {
                int closeBracket = hostPort.IndexOf(']');
                if (closeBracket < 0)
                {
                    throw new TransportException(ErrorCode.InvalidParameter,
                        $"Invalid IPv6 address format (missing ']'): {hostPort}");
                }

                host = hostPort[1..closeBracket];
                if (closeBracket + 1 < hostPort.Length && hostPort[closeBracket + 1] == ':')
                {
                    string portStr = hostPort[(closeBracket + 2)..];
                    if (!int.TryParse(portStr, out port) || port < 1 || port > 65535)
                    {
                        throw new TransportException(ErrorCode.InvalidParameter,
                            $"Invalid port number in connection string: {hostPort}");
                    }
                }
            }
            else
            {
                string[] parts = hostPort.Split(':');
                host = parts[0];

                if (parts.Length > 1)
                {
                    if (!int.TryParse(parts[1], out port) || port < 1 || port > 65535)
                    {
                        throw new TransportException(ErrorCode.InvalidParameter,
                            $"Invalid port number in connection string: {hostPort}");
                    }
                }
            }

            if (string.IsNullOrWhiteSpace(host))
            {
                throw new TransportException(ErrorCode.InvalidParameter,
                    $"Host is empty in connection string: {hostPort}");
            }

            return (host, port);
        }
    }
}
