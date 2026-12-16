using Microsoft.Extensions.Configuration;

namespace Transport.Configuration
{

    /// <summary>
    ///     配置节 → 强类型设备参数的绑定注册表
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         存在的理由：<see cref="DeviceConfigurationEntry.Parameters" /> 是 <see cref="System.Text.Json.JsonElement" />，
    ///         而 Microsoft.Extensions.Configuration 的 binder **不填充** <c>JsonElement</c> 属性 ——
    ///         绑定后它停在 <c>JsonValueKind.Undefined</c>，于是配置驱动的每台设备都被
    ///         <see cref="ConfigurationValidator" /> 报 <c>Parameters are required</c>。
    ///     </para>
    ///     <para>
    ///         换成无类型的中间容器也救不了：binder 绑 <c>Dictionary&lt;string, object?&gt;</c> 时
    ///         所有叶子都退化成字符串、嵌套节（如 <c>TcpOptions</c>）直接丢成空对象，
    ///         再序列化回 JSON 就丢类型（数字/布尔/枚举全部变成字符串）。
    ///         唯一保留真实类型的路径是让 binder **直接绑定原始配置节**到协议自己的参数 CLR 类型 ——
    ///         本接口就是各协议登记那个类型的地方，避免把类型分派散落进 Core。
    ///     </para>
    ///     <para>
    ///         登记失败/缺失时调用方仍可退回 <see cref="IDeviceFactory.ParseParameters" /> 的
    ///         <c>JsonElement</c> 通道（代码内构造配置的场景走的就是那条路）。
    ///     </para>
    /// </remarks>
    public interface IDeviceParameterBinder
    {
        /// <summary>
        ///     登记某协议的参数类型（必须实现 <see cref="IDeviceParameters" />）
        /// </summary>
        /// <param name="protocolName">协议名，与 <see cref="IDeviceFactory.RegisterParameterParser" /> 的键一致</param>
        /// <param name="parameterType">参数 CLR 类型</param>
        void RegisterParameterType(string protocolName, Type parameterType);

        /// <summary>
        ///     该协议是否已登记参数类型
        /// </summary>
        bool CanBind(string protocolName);

        /// <summary>
        ///     从配置节绑定出强类型参数
        /// </summary>
        /// <param name="protocolName">协议名</param>
        /// <param name="section">设备 <c>Parameters</c> 配置节</param>
        /// <exception cref="NotSupportedException">协议未登记参数类型</exception>
        /// <exception cref="InvalidOperationException">节为空或绑定结果不是 <see cref="IDeviceParameters" /></exception>
        IDeviceParameters Bind(string protocolName, IConfigurationSection section);
    }
}
