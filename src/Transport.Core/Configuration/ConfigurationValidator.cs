namespace Transport.Configuration
{

    /// <summary>
    ///     配置验证器实现
    /// </summary>
    public class ConfigurationValidator : IConfigurationValidator
    {
        private readonly IDeviceFactory _deviceFactory;

        /// <summary>
        ///     初始化配置验证器
        /// </summary>
        /// <param name="deviceFactory">
        ///     设备工厂——协议白名单来自其运行时注册状态（<see cref="IDeviceFactory.RegisteredProtocols"/>），
        ///     不再硬编码协议名，避免校验通过但创建设备时抛 NotSupportedException 的假承诺。
        /// </param>
        public ConfigurationValidator(IDeviceFactory deviceFactory)
        {
            _deviceFactory = deviceFactory;
        }

        /// <inheritdoc />
        public ValidationResult Validate(TransportConfiguration configuration)
        {
            List<string> errors = new List<string>();

            // 协议白名单 = DeviceFactory 当前已注册创建器的协议集合。
            // LoadDevicesFromConfigurationAsync 先执行 IDeviceProtocolRegistrar 注册再校验，
            // 因此正常装配流程下白名单非空。若为空（例如未经 DI 直接调用 Validate、
            // 尚未注册任何协议），跳过协议白名单检查，由后续 ParseParameters/CreateDeviceAsync
            // 报出精确的 NotSupportedException。
            IReadOnlyCollection<string> supportedProtocols = _deviceFactory.RegisteredProtocols;

            if (configuration.Global.DefaultMaxErrorCount < 1)
            {
                errors.Add("Global.DefaultMaxErrorCount must be at least 1");
            }

            if (configuration.ConnectionPool.MaxConnectionsPerKey < 1)
            {
                errors.Add("ConnectionPool.MaxConnectionsPerKey must be at least 1");
            }

            foreach ((string? deviceId, DeviceConfigurationEntry? entry) in configuration.Devices)
            {
                if (string.IsNullOrWhiteSpace(deviceId))
                {
                    errors.Add("Device ID cannot be empty");
                    continue;
                }

                if (string.IsNullOrWhiteSpace(entry.Protocol))
                {
                    errors.Add($"Device '{deviceId}': Protocol is required");
                    continue;
                }

                if (supportedProtocols.Count > 0
                    && !supportedProtocols.Any(p => string.Equals(p, entry.Protocol, StringComparison.OrdinalIgnoreCase)))
                {
                    errors.Add($"Device '{deviceId}': Unsupported protocol '{entry.Protocol}'. Registered: {string.Join(", ", supportedProtocols)}");
                }

                if (!entry.HasParameters)
                {
                    errors.Add($"Device '{deviceId}': Parameters are required");
                }

                HashSet<string> addressIds = new HashSet<string>();
                for (int i = 0; i < entry.Addresses.Count; i++)
                {
                    AddressDescriptor addr = entry.Addresses[i];

                    if (string.IsNullOrWhiteSpace(addr.Id))
                    {
                        errors.Add($"Device '{deviceId}': Address[{i}] Id is required");
                    }
                    else if (!addressIds.Add(addr.Id))
                    {
                        errors.Add($"Device '{deviceId}': Duplicate address Id '{addr.Id}'");
                    }

                    if (string.IsNullOrWhiteSpace(addr.Area))
                    {
                        errors.Add($"Device '{deviceId}': Address '{addr.Id}' Area is required");
                    }

                    if (addr.Count < 1)
                    {
                        errors.Add($"Device '{deviceId}': Address '{addr.Id}' Count must be at least 1");
                    }
                }
            }

            return errors.Count == 0
                ? ValidationResult.Success()
                : ValidationResult.Failure(errors.ToArray());
        }

        /// <inheritdoc />
        public ValidationResult ValidateDeviceParameters(IDeviceParameters parameters)
        {
            List<string> errors = new List<string>();

            if (string.IsNullOrWhiteSpace(parameters.DeviceId))
            {
                errors.Add("DeviceId is required");
            }

            if (string.IsNullOrWhiteSpace(parameters.Name))
            {
                errors.Add("Name is required");
            }

            if (parameters.MaxErrorCount < 1)
            {
                errors.Add("MaxErrorCount must be at least 1");
            }

            return errors.Count == 0
                ? ValidationResult.Success()
                : ValidationResult.Failure(errors.ToArray());
        }
    }
}
