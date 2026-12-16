namespace Transport.Configuration
{

    /// <summary>
    ///     协议设备注册器接口，用于向设备工厂注册设备创建器和参数解析器
    /// </summary>
    public interface IDeviceProtocolRegistrar
    {
        /// <summary>
        ///     向设备工厂注册设备创建器和参数解析器
        /// </summary>
        void Register(IDeviceFactory factory);
    }
}
