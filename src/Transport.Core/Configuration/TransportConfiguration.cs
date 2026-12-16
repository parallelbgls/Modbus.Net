using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Configuration;

namespace Transport.Configuration
{

    /// <summary>
    ///     Transport 根配置
    /// </summary>
    public class TransportConfiguration
    {
        /// <summary>
        ///     全局选项
        /// </summary>
        public GlobalOptions Global { get; set; } = new();

        /// <summary>
        ///     连接池配置
        /// </summary>
        public ConnectionPoolOptions ConnectionPool { get; set; } = new();

        /// <summary>
        ///     设备配置字典（键为 DeviceId）
        /// </summary>
        public Dictionary<string, DeviceConfigurationEntry> Devices { get; set; } = new();
    }

    /// <summary>
    ///     设备配置条目（JSON 反序列化用）
    /// </summary>
    public class DeviceConfigurationEntry
    {
        /// <summary>
        ///     协议类型（须与运行时向 IDeviceFactory 注册的协议名一致；本开源仓为 "Modbus"）
        /// </summary>
        public string Protocol { get; set; } = string.Empty;

        /// <summary>
        ///     设备参数（JSON 对象）
        /// </summary>
        /// <remarks>
        ///     这是**代码内构造配置**与 STJ 反序列化通道用的形状，由
        ///     <see cref="IDeviceFactory.ParseParameters" /> 消费。
        ///     配置驱动的加载**不能**依赖它：Microsoft.Extensions.Configuration 的 binder
        ///     不填充 <see cref="JsonElement" /> 属性，绑定后它停在 <c>JsonValueKind.Undefined</c>
        ///     （配置节走 <see cref="ParametersSection" />）。
        /// </remarks>
        public JsonElement Parameters { get; set; }

        /// <summary>
        ///     设备参数的配置节（配置驱动加载用；binder 原生就能填 <see cref="IConfigurationSection" />）
        /// </summary>
        /// <remarks>
        ///     <para>
        ///         与 <see cref="Parameters" /> 绑同一个配置键 <c>Parameters</c>：binder 会**跳过**
        ///         <c>JsonElement</c> 属性、把原始节绑到这里，于是配置里的数字/布尔/枚举类型一个都不丢
        ///         （<see cref="IDeviceParameterBinder" /> 用它做真正绑定）。
        ///     </para>
        ///     <para>
        ///         只在「从 <see cref="IConfiguration" /> 绑定」时有值；代码内 <c>new</c> 的条目为
        ///         <c>null</c>，消费者退回 <see cref="Parameters" /> 通道。
        ///     </para>
        ///     <para>
        ///         <see cref="JsonIgnoreAttribute" />：STJ 序列化条目时不能把整个配置树牵进来。
        ///     </para>
        /// </remarks>
        [ConfigurationKeyName("Parameters")]
        [JsonIgnore]
        public IConfigurationSection? ParametersSection { get; set; }

        /// <summary>
        ///     绑定时刻的参数快照（<see cref="ParametersSection" /> 的扁平键值，按序数排序后拼接）
        /// </summary>
        /// <remarks>
        ///     热更新差异比较必须用快照：<see cref="IConfigurationSection" /> 是对配置根的**活引用**，
        ///     文件重载后旧条目的节会就地变成新值，拿两个节直接比较永远相等。
        ///     由 <see cref="CaptureParametersSnapshot" /> 在每次绑定后立刻填充。
        /// </remarks>
        [JsonIgnore]
        public string? ParametersSnapshot { get; private set; }

        /// <summary>
        ///     设备地址描述符列表（可选）
        /// </summary>
        public List<AddressDescriptor> Addresses { get; set; } = new();

        /// <summary>
        ///     设备是否给了参数（配置节或有内容的 <see cref="Parameters" />）
        /// </summary>
        /// <remarks>
        ///     <see cref="ParametersSection" /> 由 binder 填充，但**配置里没有 <c>Parameters</c> 键时它也可能非空**
        ///     （binder 传一个不存在的节），所以判存在必须以 <see cref="IConfigurationSection.Exists" /> 为准。
        /// </remarks>
        [JsonIgnore]
        public bool HasParameters =>
            Parameters.ValueKind != JsonValueKind.Undefined
            || (ParametersSection is { } section && section.Exists());

        /// <summary>
        ///     按当前 <see cref="ParametersSection" /> 记录参数快照（供热更新比较用）
        /// </summary>
        public void CaptureParametersSnapshot()
        {
            if (ParametersSection is not { } section || !section.Exists())
            {
                ParametersSnapshot = null;
                return;
            }

            List<string> pairs = new();
            Flatten(section, prefix: null, pairs);
            pairs.Sort(StringComparer.Ordinal);
            ParametersSnapshot = string.Join("\n", pairs);
        }

        private static void Flatten(IConfigurationSection section, string? prefix, List<string> pairs)
        {
            if (section.Value is not null)
            {
                pairs.Add($"{prefix}={section.Value}");
            }

            foreach (IConfigurationSection child in section.GetChildren())
            {
                Flatten(child, prefix is null ? child.Key : $"{prefix}:{child.Key}", pairs);
            }
        }
    }
}
