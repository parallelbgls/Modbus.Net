using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Transport.Configuration
{

    /// <summary>
    ///     配置系统服务集合扩展方法
    /// </summary>
    public static class ConfigurationServiceCollectionExtensions
    {
        /// <summary>
        ///     添加 Transport 配置系统
        /// </summary>
        public static IServiceCollection AddTransportConfiguration(
            this IServiceCollection services,
            IConfiguration configuration)
        {
            // 绑定配置
            IConfigurationSection section = configuration.GetSection("Transport");
            services.Configure<TransportConfiguration>(opts => section.Bind(opts));

            services.TryAddSingleton<IConfigurationValidator, ConfigurationValidator>();

            services.TryAddSingleton<ITransportFactory, TransportFactory>();

            services.TryAddSingleton<DeviceFactory>();
            services.TryAddSingleton<IDeviceFactory>(sp => sp.GetRequiredService<DeviceFactory>());
            // 同一单例的第二个门面：配置驱动加载按协议类型做节绑定（见 IDeviceParameterBinder）
            services.TryAddSingleton<IDeviceParameterBinder>(sp => sp.GetRequiredService<DeviceFactory>());

            services.TryAddSingleton<IConfigurationReloader, ConfigurationReloader>();

            return services;
        }

        /// <summary>
        ///     从配置文件加载设备
        /// </summary>
        public static async Task LoadDevicesFromConfigurationAsync(
            this IServiceProvider serviceProvider,
            CancellationToken ct = default)
        {
            IConfiguration configuration = serviceProvider.GetRequiredService<IConfiguration>();
            IDeviceFactory deviceFactory = serviceProvider.GetRequiredService<IDeviceFactory>();
            IDeviceRegistry deviceRegistry = serviceProvider.GetRequiredService<IDeviceRegistry>();
            IConfigurationValidator validator = serviceProvider.GetRequiredService<IConfigurationValidator>();

            IEnumerable<IDeviceProtocolRegistrar> registrars = serviceProvider.GetServices<IDeviceProtocolRegistrar>();
            foreach (IDeviceProtocolRegistrar registrar in registrars)
            {
                registrar.Register(deviceFactory);
            }

            TransportConfiguration? transportConfig = configuration.GetSection("Transport").Get<TransportConfiguration>();
            if (transportConfig == null)
            {
                return;
            }

            ValidationResult validationResult = validator.Validate(transportConfig);
            if (!validationResult.IsValid)
            {
                throw new InvalidOperationException(
                    $"Configuration validation failed: {string.Join(", ", validationResult.Errors)}");
            }

            foreach ((string? deviceId, DeviceConfigurationEntry? entry) in transportConfig.Devices)
            {
                try
                {
                    IDeviceParameters parameters = deviceFactory.ResolveParameters(entry);
                    IDevice device = await deviceFactory.CreateDeviceAsync(parameters, ct);

                    if (entry.Addresses.Count > 0)
                    {
                        deviceRegistry.RegisterAddresses(deviceId, entry.Addresses);
                    }

                    deviceRegistry.Register(deviceId, device);
                }
                catch (Exception ex)
                {
                    throw new InvalidOperationException(
                        $"Failed to create device '{deviceId}': {ex.Message}", ex);
                }
            }
        }
    }
}
