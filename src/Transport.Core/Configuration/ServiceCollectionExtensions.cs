using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Transport.Configuration;

namespace Transport
{

    /// <summary>
    ///     服务集合扩展方法
    /// </summary>
    public static class ServiceCollectionExtensions
    {
        /// <summary>
        ///     添加 Transport 核心服务
        /// </summary>
        public static IServiceCollection AddTransport(this IServiceCollection services, Action<TransportOptions>? configure = null)
        {
            TransportOptions options = new TransportOptions();
            configure?.Invoke(options);

            services.AddLogging();
            services.TryAddSingleton<ITransportFactory, TransportFactory>();
            services.TryAddSingleton<IConnectionPool, ConnectionPool>();
            services.TryAddSingleton<IDeviceRegistry, DeviceRegistry>();

            services.Configure<ConnectionPoolOptions>(opts =>
            {
                opts.MaxConnectionsPerKey = options.MaxConnectionsPerKey;
                opts.IdleTimeout = options.IdleTimeout;
            });

            return services;
        }
    }

    /// <summary>
    ///     Transport 配置选项
    /// </summary>
    public class TransportOptions
    {
        /// <summary>
        ///     每个连接标识的最大连接数
        /// </summary>
        public int MaxConnectionsPerKey { get; set; } = 4;

        /// <summary>
        ///     空闲连接超时时间
        /// </summary>
        public TimeSpan IdleTimeout { get; set; } = TimeSpan.FromMinutes(5);
    }

    /// <summary>
    ///     AddressMerger DI 注册扩展方法（协议无关）。
    /// </summary>
    public static class AddressMergerServiceCollectionExtensions
    {
        /// <summary>
        ///     注册 <see cref="AutoAddressMerger"/>（PLC4X 窗口式自动合并，默认推荐）。
        /// </summary>
        /// <param name="maxAddressSpan">合并窗口大小，默认 125（Modbus 寄存器限制）</param>
        public static IServiceCollection AddAutoAddressMerger(this IServiceCollection services, int maxAddressSpan = 125)
        {
            services.TryAddSingleton<IAddressMerger>(_ => new AutoAddressMerger { MaxAddressSpan = maxAddressSpan });
            return services;
        }

        /// <summary>
        ///     注册 <see cref="ContiguousAddressMerger"/>（gap 式连续合并）。
        /// </summary>
        /// <param name="maxLength">单次读取最大字节数，默认 250</param>
        public static IServiceCollection AddContiguousAddressMerger(this IServiceCollection services, int maxLength = 250)
        {
            services.TryAddSingleton<IAddressMerger>(_ => new ContiguousAddressMerger { MaxLength = maxLength });
            return services;
        }

        /// <summary>
        ///     注册 <see cref="NumericJumpAddressMerger"/>（固定字节跳跃合并）。
        /// </summary>
        /// <param name="jumpBytes">允许跳过的字节数预算</param>
        /// <param name="maxLength">单次读取最大字节数，默认 250</param>
        public static IServiceCollection AddNumericJumpAddressMerger(this IServiceCollection services, int jumpBytes, int maxLength = 250)
        {
            services.TryAddSingleton<IAddressMerger>(_ => new NumericJumpAddressMerger
            {
                JumpBytes = jumpBytes,
                MaxLength = maxLength
            });
            return services;
        }

        /// <summary>
        ///     注册 <see cref="PercentageJumpAddressMerger"/>（百分比跳跃合并）。
        /// </summary>
        /// <param name="percentage">允许跳过的字节百分比（0-100）</param>
        /// <param name="maxLength">单次读取最大字节数，默认 250</param>
        public static IServiceCollection AddPercentageJumpAddressMerger(this IServiceCollection services, double percentage, int maxLength = 250)
        {
            services.TryAddSingleton<IAddressMerger>(_ => new PercentageJumpAddressMerger
            {
                Percentage = percentage,
                MaxLength = maxLength
            });
            return services;
        }

        /// <summary>
        ///     注册 <see cref="FixedRegionMerger"/>（固定区域合并）。
        /// </summary>
        /// <param name="regions">固定读取区域列表</param>
        public static IServiceCollection AddFixedRegionMerger(this IServiceCollection services, params ReadRegion[] regions)
        {
            services.TryAddSingleton<IAddressMerger>(_ => new FixedRegionMerger { Regions = regions });
            return services;
        }
    }
}
