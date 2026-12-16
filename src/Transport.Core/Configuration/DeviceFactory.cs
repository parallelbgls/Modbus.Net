using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Transport.Configuration
{

    /// <summary>
    ///     设备工厂实现
    /// </summary>
    /// <remarks>
    ///     除 <see cref="IDeviceFactory" /> 外还实现 <see cref="IDeviceParameterBinder" />：
    ///     配置驱动加载需要把设备 <c>Parameters</c> 节按协议类型做 binder 原生绑定
    ///     （<c>JsonElement</c> 通道拿不到真实类型，见 <see cref="IDeviceParameterBinder" />）。
    ///     两个接口解析到同一个单例，容器里登记为
    ///     <c>IDeviceParameterBinder → DeviceFactory</c>。
    /// </remarks>
    public class DeviceFactory : IDeviceFactory, IDeviceParameterBinder
    {
        private readonly IServiceProvider _serviceProvider;
        private readonly ITransportFactory _transportFactory;
        private readonly ILogger<DeviceFactory> _logger;
        private readonly ConcurrentDictionary<string, Func<IDeviceParameters, CancellationToken, Task<IDevice>>> _creators = new();
        private readonly ConcurrentDictionary<string, Func<JsonElement, IDeviceParameters>> _parameterParsers = new();
        private readonly ConcurrentDictionary<string, Type> _parameterTypes = new();

        /// <summary>
        ///     初始化设备工厂
        /// </summary>
        public DeviceFactory(
            IServiceProvider serviceProvider,
            ITransportFactory transportFactory,
            ILogger<DeviceFactory> logger)
        {
            _serviceProvider = serviceProvider;
            _transportFactory = transportFactory;
            _logger = logger;
        }

        /// <inheritdoc />
        public IReadOnlyCollection<string> RegisteredProtocols
        {
            get
            {
                // 快照拷贝：ConcurrentDictionary.Keys 是只读视图，但拷一份可避免
                // 调用方枚举期间被并发 RegisterCreator 影响。
                return _creators.Keys.ToArray();
            }
        }

        /// <summary>
        ///     注册设备创建器
        /// </summary>
        public void RegisterCreator(string protocolName, Func<IDeviceParameters, CancellationToken, Task<IDevice>> creator)
        {
            _creators[protocolName] = creator;
            _logger.LogDebug("Registered device creator for protocol: {Protocol}", protocolName);
        }

        /// <summary>
        ///     注册参数解析器
        /// </summary>
        public void RegisterParameterParser(string protocolName, Func<JsonElement, IDeviceParameters> parser)
        {
            _parameterParsers[protocolName] = parser;
            _logger.LogDebug("Registered parameter parser for protocol: {Protocol}", protocolName);
        }

        /// <summary>
        ///     解析参数
        /// </summary>
        public IDeviceParameters ParseParameters(string protocolName, JsonElement parameters)
        {
            if (!_parameterParsers.TryGetValue(protocolName, out Func<JsonElement, IDeviceParameters>? parser))
            {
                throw new NotSupportedException($"No parameter parser registered for protocol: {protocolName}");
            }

            return parser(parameters);
        }

        /// <inheritdoc />
        public void RegisterParameterType(string protocolName, Type parameterType)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(protocolName);
            ArgumentNullException.ThrowIfNull(parameterType);

            if (!typeof(IDeviceParameters).IsAssignableFrom(parameterType))
            {
                throw new ArgumentException(
                    $"{parameterType.FullName} does not implement {nameof(IDeviceParameters)}",
                    nameof(parameterType));
            }

            _parameterTypes[protocolName] = parameterType;
            _logger.LogDebug("Registered parameter type {ParameterType} for protocol: {Protocol}",
                parameterType.FullName, protocolName);
        }

        /// <inheritdoc />
        public bool CanBind(string protocolName) => _parameterTypes.ContainsKey(protocolName);

        /// <inheritdoc />
        public IDeviceParameters Bind(string protocolName, IConfigurationSection section)
        {
            ArgumentNullException.ThrowIfNull(section);

            if (!_parameterTypes.TryGetValue(protocolName, out Type? parameterType))
            {
                throw new NotSupportedException($"No parameter type registered for protocol: {protocolName}");
            }

            // binder 原生绑定：配置里的数字/布尔/枚举按目标属性类型转换，
            // 数字枚举写法和字符串枚举写法都收（ConfigurationBinder 用 Enum.Parse 忽略大小写）。
            object? bound = section.Get(parameterType);

            return bound as IDeviceParameters
                ?? throw new InvalidOperationException(
                    $"Failed to bind {protocolName} device parameters from configuration section '{section.Path}'");
        }

        /// <inheritdoc />
        public async Task<IDevice> CreateDeviceAsync(IDeviceParameters parameters, CancellationToken ct = default)
        {
            string protocolName = parameters.ProtocolName;

            if (!_creators.TryGetValue(protocolName, out Func<IDeviceParameters, CancellationToken, Task<IDevice>>? creator))
            {
                throw new NotSupportedException($"No device creator registered for protocol: {protocolName}");
            }

            _logger.LogInformation("Creating device '{DeviceId}' with protocol '{Protocol}'",
                parameters.DeviceId, protocolName);

            return await creator(parameters, ct);
        }
    }

}
