namespace Transport.Configuration
{

    /// <summary>
    ///     设备参数接口，所有设备配置的基类
    /// </summary>
    public interface IDeviceParameters
    {
        /// <summary>
        ///     设备 ID
        /// </summary>
        string DeviceId { get; }

        /// <summary>
        ///     设备名称
        /// </summary>
        string Name { get; }

        /// <summary>
        ///     协议名称
        /// </summary>
        string ProtocolName { get; }

        /// <summary>
        ///     是否保持连接
        /// </summary>
        bool KeepConnect { get; }

        /// <summary>
        ///     最大错误次数（超过后断开）
        /// </summary>
        int MaxErrorCount { get; }
    }
}
