using System.Text.Json;

namespace Transport.Configuration
{

    /// <summary>
    ///     设备工厂接口
    /// </summary>
    public interface IDeviceFactory
    {
        /// <summary>
        ///     根据参数创建设备实例
        /// </summary>
        Task<IDevice> CreateDeviceAsync(IDeviceParameters parameters, CancellationToken ct = default);

        /// <summary>
        ///     注册设备创建器
        /// </summary>
        void RegisterCreator(string protocolName, Func<IDeviceParameters, CancellationToken, Task<IDevice>> creator);

        /// <summary>
        ///     注册参数解析器
        /// </summary>
        void RegisterParameterParser(string protocolName, Func<JsonElement, IDeviceParameters> parser);

        /// <summary>
        ///     解析参数
        /// </summary>
        IDeviceParameters ParseParameters(string protocolName, JsonElement parameters);

        /// <summary>
        ///     已注册设备创建器的协议名快照（配置校验的协议白名单来源，
        ///     与 <see cref="RegisterCreator"/> 注册状态实时一致）
        /// </summary>
        IReadOnlyCollection<string> RegisteredProtocols { get; }
    }
}
