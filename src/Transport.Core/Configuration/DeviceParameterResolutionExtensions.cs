using Microsoft.Extensions.Configuration;

namespace Transport.Configuration
{

    /// <summary>
    ///     设备参数解析的统一入口
    /// </summary>
    public static class DeviceParameterResolutionExtensions
    {
        /// <summary>
        ///     解析设备参数：优先走配置节绑定，代码内构造的条目退回 <c>JsonElement</c> 通道
        /// </summary>
        /// <remarks>
        ///     <para>
        ///         优先级的理由：配置驱动加载时 <see cref="DeviceConfigurationEntry.Parameters" /> 恒为
        ///         <c>JsonValueKind.Undefined</c>（binder 不填 <c>JsonElement</c>），只有
        ///         <see cref="DeviceConfigurationEntry.ParametersSection" /> 带着真实类型；
        ///         用它做 binder 绑定才能拿到正确的数字/布尔/枚举。
        ///     </para>
        ///     <para>
        ///         退回条件有三个（任一成立即走 <see cref="IDeviceFactory.ParseParameters" />）：
        ///         条目没有配置节（代码内构造 / STJ 反序列化）、工厂不是
        ///         <see cref="IDeviceParameterBinder" />（自定义实现）、该协议没登记参数类型
        ///         （第三方协议只注册了 <c>JsonElement</c> 解析器）。
        ///     </para>
        /// </remarks>
        /// <param name="factory">设备工厂</param>
        /// <param name="entry">设备配置条目</param>
        public static IDeviceParameters ResolveParameters(this IDeviceFactory factory, DeviceConfigurationEntry entry)
        {
            ArgumentNullException.ThrowIfNull(factory);
            ArgumentNullException.ThrowIfNull(entry);

            if (entry.ParametersSection is { } section
                && section.Exists()
                && factory is IDeviceParameterBinder binder
                && binder.CanBind(entry.Protocol))
            {
                return binder.Bind(entry.Protocol, section);
            }

            return factory.ParseParameters(entry.Protocol, entry.Parameters);
        }
    }
}
