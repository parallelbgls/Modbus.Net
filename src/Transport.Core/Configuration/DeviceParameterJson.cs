using System.Text.Json;
using System.Text.Json.Serialization;

namespace Transport.Configuration
{

    /// <summary>
    ///     设备参数的 JSON 反序列化选项（共享单例）
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         配置文件里的枚举写的是**名字**（<c>"Tcp"</c> / <c>"BigEndianLsb"</c> / <c>"UInt16"</c>），
    ///         而 STJ 默认只认数字 —— 不注册 <see cref="JsonStringEnumConverter" /> 时
    ///         <see cref="IDeviceFactory.ParseParameters" /> 会对每个字符串枚举抛 <c>JsonException</c>
    ///         （实测：<c>Path: $.ConnectionType</c> / <c>Path: $.Endian</c>）。
    ///     </para>
    ///     <para>
    ///         <see cref="JsonStringEnumConverter" /> 构造默认 <c>allowIntegerValues: true</c>，
    ///         所以**数字枚举写法仍然可读**：两种写法都能加载，这一点由配置驱动加载的端到端测试双向锁住。
    ///     </para>
    ///     <para>
    ///         必须是共享单例：<see cref="JsonSerializerOptions" /> 首次使用后即冻结（可安全跨线程复用），
    ///         每个参数解析器各自 <c>new</c> 一份只会白白丢掉元数据缓存。
    ///     </para>
    /// </remarks>
    public static class DeviceParameterJson
    {
        /// <summary>
        ///     设备参数反序列化用的共享只读选项
        /// </summary>
        public static JsonSerializerOptions Options { get; } = CreateOptions();

        private static JsonSerializerOptions CreateOptions()
        {
            JsonSerializerOptions options = new();
            options.Converters.Add(new JsonStringEnumConverter());
            return options;
        }
    }
}
