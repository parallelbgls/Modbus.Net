using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace Transport.Modbus.Server
{

    /// <summary>
    ///     Modbus 从站服务器 DI 扩展
    /// </summary>
    public static class ModbusServerServiceCollectionExtensions
    {
        /// <summary>
        ///     添加 Modbus 从站服务器服务
        /// </summary>
        public static IServiceCollection AddModbusServer(this IServiceCollection services)
        {
            services.TryAddSingleton<DataStore>();
            services.TryAddSingleton<IModbusDataStore>(sp => sp.GetRequiredService<DataStore>());
            return services;
        }

        /// <summary>
        ///     添加 Modbus TCP 从站服务器
        /// </summary>
        public static IServiceCollection AddModbusTcpServer(this IServiceCollection services, Action<ModbusTcpServerOptions>? configure = null)
        {
            services.TryAddSingleton<DataStore>();
            services.TryAddSingleton<IModbusDataStore>(sp => sp.GetRequiredService<DataStore>());

            if (configure is not null)
            {
                services.Configure(configure);
            }

            services.TryAddSingleton<IModbusServer>(sp =>
            {
                IModbusDataStore dataStore = sp.GetRequiredService<IModbusDataStore>();
                ModbusTcpServerOptions? options = sp.GetService<Microsoft.Extensions.Options.IOptions<ModbusTcpServerOptions>>()?.Value;
                ILogger<ModbusTcpServer>? logger = sp.GetService<Microsoft.Extensions.Logging.ILogger<ModbusTcpServer>>();
                return new ModbusTcpServer(dataStore, options, logger);
            });

            return services;
        }

        /// <summary>
        ///     添加 Modbus RTU 从站服务器
        /// </summary>
        public static IServiceCollection AddModbusRtuServer(this IServiceCollection services, Action<ModbusRtuServerOptions>? configure = null)
        {
            services.TryAddSingleton<DataStore>();
            services.TryAddSingleton<IModbusDataStore>(sp => sp.GetRequiredService<DataStore>());

            if (configure is not null)
            {
                services.Configure(configure);
            }

            services.TryAddSingleton<IModbusServer>(sp =>
            {
                IModbusDataStore dataStore = sp.GetRequiredService<IModbusDataStore>();
                ModbusRtuServerOptions? options = sp.GetService<Microsoft.Extensions.Options.IOptions<ModbusRtuServerOptions>>()?.Value;
                ILogger<ModbusRtuServer>? logger = sp.GetService<Microsoft.Extensions.Logging.ILogger<ModbusRtuServer>>();
                return new ModbusRtuServer(dataStore, options, logger);
            });

            return services;
        }

        /// <summary>
        ///     Add Modbus ASCII slave server
        /// </summary>
        public static IServiceCollection AddModbusAsciiServer(this IServiceCollection services, Action<ModbusAsciiServerOptions>? configure = null)
        {
            services.TryAddSingleton<DataStore>();
            services.TryAddSingleton<IModbusDataStore>(sp => sp.GetRequiredService<DataStore>());

            if (configure is not null)
            {
                services.Configure(configure);
            }

            services.TryAddSingleton<IModbusServer>(sp =>
            {
                IModbusDataStore dataStore = sp.GetRequiredService<IModbusDataStore>();
                ModbusAsciiServerOptions? options = sp.GetService<Microsoft.Extensions.Options.IOptions<ModbusAsciiServerOptions>>()?.Value;
                ILogger<ModbusAsciiServer>? logger = sp.GetService<Microsoft.Extensions.Logging.ILogger<ModbusAsciiServer>>();
                return new ModbusAsciiServer(dataStore, options, logger);
            });

            return services;
        }
    }
}
