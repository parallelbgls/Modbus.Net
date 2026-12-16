using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Transport.Configuration;
using Transport.Modbus.Codec;
using Transport.Modbus.Configuration;

namespace Transport.Modbus
{

    /// <summary>
    ///     Modbus 服务集合扩展方法
    /// </summary>
    /// <remarks>
    ///     注册语义（本族约定）：
    ///     <list type="bullet">
    ///         <item>
    ///             <see cref="AddModbus" /> = 设备管线 + **默认** TCP/MBAP codec；默认注册用 <c>TryAdd</c>，
    ///             绝不覆盖调用方已显式选择的 codec。
    ///         </item>
    ///         <item>
    ///             <see cref="AddModbusTcp" /> / <see cref="AddModbusRtu" /> / <see cref="AddModbusAscii" /> =
    ///             设备管线 + **显式** codec；显式选择用 <c>RemoveAll + Add</c> 落地「后调用的显式变体赢」，
    ///             且每个变体单独调用即可用（不依赖先调 <see cref="AddModbus" />）。
    ///         </item>
    ///     </list>
    ///     codec 形态与设备 <c>ConnectionType</c> 的一致性由设备创建入口 fail-fast 校验，
    ///     见 <c>ModbusDeviceProtocolRegistrar.CreateDeviceAsync</c> 的 <c>EnsureCodecMatchesConnectionType</c>。
    /// </remarks>
    public static partial class ModbusServiceCollectionExtensions
    {
        /// <summary>
        ///     添加 Modbus TCP 协议支持 (默认)：设备管线 + 默认 TCP/MBAP codec。
        /// </summary>
        public static IServiceCollection AddModbus(this IServiceCollection services)
        {
            services.AddModbusPipeline();
            services.TryAddSingleton<IProtocolCodec, ModbusTcpMSpecCodec>();
            return services;
        }

        /// <summary>
        ///     添加 Modbus TCP codec（显式选择，覆盖容器内已注册的 codec）
        /// </summary>
        public static IServiceCollection AddModbusTcp(this IServiceCollection services)
        {
            services.AddModbusPipeline();
            services.UseModbusCodec<ModbusTcpMSpecCodec>();
            return services;
        }

        /// <summary>
        ///     添加 Modbus RTU codec（显式选择，覆盖容器内已注册的 codec）
        /// </summary>
        public static IServiceCollection AddModbusRtu(this IServiceCollection services)
        {
            services.AddModbusPipeline();
            services.UseModbusCodec<ModbusRtuMSpecCodec>();
            return services;
        }

        /// <summary>
        ///     添加 Modbus ASCII codec（显式选择，覆盖容器内已注册的 codec）
        /// </summary>
        public static IServiceCollection AddModbusAscii(this IServiceCollection services)
        {
            services.AddModbusPipeline();
            services.UseModbusCodec<ModbusAsciiMSpecCodec>();
            return services;
        }

        /// <summary>
        ///     Modbus 设备管线（与帧型无关的公共部分）：地址合并器 + 设备类型 + 协议注册器。
        ///     全部幂等注册，因此任一 <c>AddModbus*</c> 变体都可单独调用，重复调用也只留一份。
        /// </summary>
        private static void AddModbusPipeline(this IServiceCollection services)
        {
            services.AddAutoAddressMerger();
            services.TryAddTransient<ModbusDevice>();
            services.TryAddEnumerable(ServiceDescriptor.Singleton<IDeviceProtocolRegistrar, ModbusDeviceProtocolRegistrar>());
        }

        /// <summary>
        ///     显式选择 codec：先清掉容器内既有的 <see cref="IProtocolCodec" /> 再注册本变体。
        /// </summary>
        /// <remarks>
        ///     取代原 <c>TryAddSingleton</c>（先到先得）——那使 <c>AddModbus()</c> 之后的
        ///     <c>AddModbusRtu()</c> 被静默吞掉，设备仍以 MBAP 帧型出站。清空的代价是：
        ///     同一容器内混装多种协议本就只有一个
        ///     <see cref="IProtocolCodec" /> 槽位，显式变体调用即使其变成「最后一次调用者」。
        /// </remarks>
        private static void UseModbusCodec<TCodec>(this IServiceCollection services)
            where TCodec : class, IProtocolCodec
        {
            services.RemoveAll<IProtocolCodec>();
            services.AddSingleton<IProtocolCodec, TCodec>();
        }
    }

    /// <summary>
    ///     Modbus 协议设备注册器
    /// </summary>
    internal class ModbusDeviceProtocolRegistrar : IDeviceProtocolRegistrar
    {
        private readonly IServiceProvider _serviceProvider;

        public ModbusDeviceProtocolRegistrar(IServiceProvider serviceProvider)
        {
            _serviceProvider = serviceProvider;
        }

        public void Register(IDeviceFactory factory)
        {
            factory.RegisterParameterParser("Modbus", ParseParameters);
            factory.RegisterCreator("Modbus", CreateDeviceAsync);

            // 配置驱动加载走节绑定（Parameters 是 JsonElement，binder 不填它；见 IDeviceParameterBinder）。
            // 容器未装配 Transport 配置系统时解析不到该服务，退回上面的 JsonElement 通道。
            _serviceProvider.GetService<IDeviceParameterBinder>()?
                .RegisterParameterType("Modbus", typeof(ModbusDeviceParameters));
        }

        private static IDeviceParameters ParseParameters(JsonElement json)
        {
            return json.Deserialize<ModbusDeviceParameters>(DeviceParameterJson.Options)
                ?? throw new InvalidOperationException("Failed to deserialize Modbus device parameters");
        }

        private Task<IDevice> CreateDeviceAsync(IDeviceParameters parameters, CancellationToken ct)
        {
            ModbusDeviceParameters modbusParams = (ModbusDeviceParameters)parameters;
            ITransportFactory transportFactory = _serviceProvider.GetRequiredService<ITransportFactory>();
            IProtocolCodec codec = _serviceProvider.GetRequiredService<IProtocolCodec>();
            IAddressMerger? addressMerger = _serviceProvider.GetService<IAddressMerger>();
            ILogger<ModbusDevice> logger = _serviceProvider.GetRequiredService<ILogger<ModbusDevice>>();

            // fail-fast 在选传输之前：配错的设备一律不得打开端口、更不得发出错帧型的报文。
            EnsureCodecMatchesConnectionType(codec, modbusParams);

            ITransport transport = modbusParams.ConnectionType switch
            {
                ModbusConnectionType.Tcp => transportFactory.CreateTcpTransport(
                    modbusParams.TcpOptions ?? new TcpTransportOptions()),
                ModbusConnectionType.Udp => transportFactory.CreateUdpTransport(
                    modbusParams.UdpOptions ?? new UdpTransportOptions()),
                ModbusConnectionType.Rtu or ModbusConnectionType.Ascii => transportFactory.CreateComTransport(
                    modbusParams.ComOptions ?? throw new InvalidOperationException(
                        $"COM options are required for {modbusParams.ConnectionType} connection type")),
                _ => throw new NotSupportedException($"Unsupported connection type: {modbusParams.ConnectionType}")
            };

            IDevice device = new ModbusDevice(
                modbusParams.DeviceId,
                modbusParams.Name,
                transport,
                codec,
                logger,
                addressMerger,
                modbusParams.SlaveAddress,
                modbusParams.Endian,
                modbusParams.SplitOversizedReads,
                modbusParams.RegisterReadBatchLength,
                modbusParams.DataFormat,
                modbusParams.AddressStartWithZero);

            return Task.FromResult(device);
        }

        /// <summary>
        ///     「codec 形态 ↔ ConnectionType」一致性校验（fail-fast）。
        /// </summary>
        /// <remarks>
        ///     <para>
        ///         取舍：判定放在**设备创建入口**，不用 <c>ValidateOnBuild</c> / <c>ValidateOnStart</c>。
        ///         理由是 <see cref="ModbusDeviceParameters.ConnectionType" /> 来自每台设备的 JSON 配置，
        ///         由 <see cref="DeviceFactory.ParseParameters" /> 在运行时解析 —— 容器构建期根本拿不到它，
        ///         构建期校验最多只能断言「有一个 IProtocolCodec」，无法做「形态 ↔ 连接类型」配对；
        ///         且同一容器可承载多台设备、各自连接类型不同。唯一的正确时机就是这里。
        ///     </para>
        ///     <para>
        ///         非 Modbus 家族的 <see cref="IProtocolCodec" /> 不参与本校验：其形态由实现方定义，
        ///         本扩展无从判断，也不应对自定义 codec 施加 Modbus 语义。
        ///     </para>
        /// </remarks>
        /// <param name="codec">容器内注册的 codec</param>
        /// <param name="parameters">设备参数（含 ConnectionType）</param>
        /// <exception cref="InvalidOperationException">codec 形态不能承载该连接类型</exception>
        private static void EnsureCodecMatchesConnectionType(IProtocolCodec codec, ModbusDeviceParameters parameters)
        {
            if (codec is not ModbusRtuMSpecCodec modbusCodec
                || modbusCodec.SupportsConnectionType(parameters.ConnectionType))
            {
                return;
            }

            throw new InvalidOperationException(
                $"Modbus codec '{codec.GetType().Name}' cannot serve ConnectionType={parameters.ConnectionType}; " +
                $"it supports {DescribeSupportedConnectionTypes(modbusCodec)}. " +
                "Register the matching codec — AddModbusRtu() for Rtu, AddModbusAscii() for Ascii, " +
                "AddModbusTcp() for Tcp/Udp. An explicit variant registration replaces the default from AddModbus().");
        }

        /// <summary>列举 codec 可承载的连接类型（供错误信息使用），如 <c>Tcp/Udp</c>。</summary>
        private static string DescribeSupportedConnectionTypes(ModbusRtuMSpecCodec codec)
        {
            List<string> supported = new();
            foreach (ModbusConnectionType connectionType in Enum.GetValues<ModbusConnectionType>())
            {
                if (codec.SupportsConnectionType(connectionType))
                {
                    supported.Add(connectionType.ToString());
                }
            }

            return supported.Count == 0 ? "none" : string.Join("/", supported);
        }
    }
}
