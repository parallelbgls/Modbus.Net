using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Transport.Configuration
{

    /// <summary>
    ///     配置变更事件参数
    /// </summary>
    public class ConfigurationChangedEventArgs : EventArgs
    {
        /// <summary>
        ///     旧配置
        /// </summary>
        public TransportConfiguration OldConfiguration { get; }

        /// <summary>
        ///     新配置
        /// </summary>
        public TransportConfiguration NewConfiguration { get; }

        /// <summary>
        ///     变更的设备 ID 列表
        /// </summary>
        public IReadOnlyList<string> ChangedDeviceIds { get; }

        /// <summary>
        ///     初始化配置变更事件参数
        /// </summary>
        public ConfigurationChangedEventArgs(
            TransportConfiguration oldConfiguration,
            TransportConfiguration newConfiguration,
            IReadOnlyList<string> changedDeviceIds)
        {
            OldConfiguration = oldConfiguration;
            NewConfiguration = newConfiguration;
            ChangedDeviceIds = changedDeviceIds;
        }
    }

    /// <summary>
    ///     配置重载器接口
    /// </summary>
    public interface IConfigurationReloader : IAsyncDisposable
    {
        /// <summary>
        ///     配置变更事件
        /// </summary>
        event EventHandler<ConfigurationChangedEventArgs>? ConfigurationChanged;

        /// <summary>
        ///     重新加载配置
        /// </summary>
        Task ReloadAsync(CancellationToken ct = default);
    }

    /// <summary>
    ///     配置重载器实现
    /// </summary>
    public class ConfigurationReloader : IConfigurationReloader
    {
        private readonly IConfiguration _configuration;
        private readonly IDeviceRegistry _deviceRegistry;
        private readonly IDeviceFactory _deviceFactory;
        private readonly ILogger<ConfigurationReloader> _logger;
        private readonly SemaphoreSlim _reloadLock = new(1, 1);
        private IDisposable? _changeToken;
        private TransportConfiguration? _currentConfiguration;
        private bool _disposed;

        /// <inheritdoc />
        public event EventHandler<ConfigurationChangedEventArgs>? ConfigurationChanged;

        /// <summary>
        ///     初始化配置重载器
        /// </summary>
        public ConfigurationReloader(
            IConfiguration configuration,
            IDeviceRegistry deviceRegistry,
            IDeviceFactory deviceFactory,
            ILogger<ConfigurationReloader> logger)
        {
            _configuration = configuration;
            _deviceRegistry = deviceRegistry;
            _deviceFactory = deviceFactory;
            _logger = logger;

            // 监听配置变更
            _changeToken = _configuration.GetReloadToken()
                .RegisterChangeCallback(OnConfigurationChanged, null);
        }

        private async void OnConfigurationChanged(object? state)
        {
            try
            {
                await _reloadLock.WaitAsync();
                try
                {
                    await ReloadAsync();
                }
                finally
                {
                    _reloadLock.Release();
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to reload configuration");
            }
            finally
            {
                if (!_disposed)
                {
                    _changeToken = _configuration.GetReloadToken()
                        .RegisterChangeCallback(OnConfigurationChanged, null);
                }
            }
        }

        /// <inheritdoc />
        public async Task ReloadAsync(CancellationToken ct = default)
        {
            TransportConfiguration? newConfig = _configuration.GetSection("Transport").Get<TransportConfiguration>();
            if (newConfig == null)
            {
                _logger.LogWarning("Transport configuration section not found");
                return;
            }

            // 快照必须在这里取：配置节是对配置根的活引用，文件重载后旧条目持有的节会就地变成新值，
            // 于是「旧节 vs 新节」的比较永远相等 —— 只有绑定期快照能反映上一轮的实际值。
            foreach (DeviceConfigurationEntry entry in newConfig.Devices.Values)
            {
                entry.CaptureParametersSnapshot();
            }

            List<string> changedDeviceIds = FindChangedDevices(_currentConfiguration, newConfig);

            if (changedDeviceIds.Count > 0)
            {
                _logger.LogInformation("Configuration changed for devices: {DeviceIds}",
                    string.Join(", ", changedDeviceIds));

                foreach (string deviceId in changedDeviceIds)
                {
                    if (newConfig.Devices.TryGetValue(deviceId, out DeviceConfigurationEntry? entry))
                    {
                        try
                        {
                            await UpdateDeviceAsync(deviceId, entry, ct);
                        }
                        catch (Exception ex)
                        {
                            _logger.LogError(ex, "Failed to update device '{DeviceId}'", deviceId);
                        }
                    }
                    else
                    {
                        // 设备被删除，移除并释放
                        try
                        {
                            await _deviceRegistry.RemoveAsync(deviceId);
                            _logger.LogInformation("Device '{DeviceId}' removed and disposed", deviceId);
                        }
                        catch (Exception ex)
                        {
                            _logger.LogError(ex, "Failed to remove/dispose device '{DeviceId}'", deviceId);
                        }
                    }
                }

                ConfigurationChanged?.Invoke(this, new ConfigurationChangedEventArgs(
                    _currentConfiguration ?? newConfig, newConfig, changedDeviceIds));
            }

            _currentConfiguration = newConfig;
        }

        private List<string> FindChangedDevices(
            TransportConfiguration? oldConfig,
            TransportConfiguration newConfig)
        {
            HashSet<string> changed = new HashSet<string>();

            foreach ((string? deviceId, DeviceConfigurationEntry? newEntry) in newConfig.Devices)
            {
                if (oldConfig?.Devices.TryGetValue(deviceId, out DeviceConfigurationEntry? oldEntry) == true)
                {
                    if (!AreParametersEqual(oldEntry, newEntry)
                        || !AreAddressesEqual(oldEntry.Addresses, newEntry.Addresses))
                    {
                        changed.Add(deviceId);
                    }
                }
                else
                {
                    changed.Add(deviceId);
                }
            }

            if (oldConfig != null)
            {
                foreach (string deviceId in oldConfig.Devices.Keys)
                {
                    if (!newConfig.Devices.ContainsKey(deviceId))
                    {
                        changed.Add(deviceId);
                    }
                }
            }

            return changed.ToList();
        }

        private async Task UpdateDeviceAsync(
            string deviceId,
            DeviceConfigurationEntry entry,
            CancellationToken ct)
        {
            IDeviceParameters parameters = _deviceFactory.ResolveParameters(entry);
            IDevice newDevice = await _deviceFactory.CreateDeviceAsync(parameters, ct);

            if (_deviceRegistry.TryGet(deviceId, out IDevice? oldDevice))
            {
                await _deviceRegistry.RemoveAsync(deviceId);
            }

            if (entry.Addresses.Count > 0)
            {
                _deviceRegistry.RegisterAddresses(deviceId, entry.Addresses);
            }

            _deviceRegistry.Register(deviceId, newDevice);

            _logger.LogInformation("Device '{DeviceId}' updated", deviceId);
        }

        /// <summary>
        ///     参数是否变化
        /// </summary>
        /// <remarks>
        ///     配置驱动的条目比绑定期快照（<see cref="DeviceConfigurationEntry.ParametersSnapshot" />）：
        ///     配置节是活引用，直接比节在文件重载后永远相等。没有快照的条目（代码内构造）退回
        ///     <see cref="System.Text.Json.JsonElement" /> 原文比较；两边都 <c>Undefined</c> 时视为相等
        ///     —— <c>GetRawText()</c> 对 <c>Undefined</c> 会抛 <c>InvalidOperationException</c>。
        /// </remarks>
        private static bool AreParametersEqual(DeviceConfigurationEntry oldEntry, DeviceConfigurationEntry newEntry)
        {
            if (oldEntry.ParametersSnapshot is not null || newEntry.ParametersSnapshot is not null)
            {
                return oldEntry.ParametersSnapshot == newEntry.ParametersSnapshot;
            }

            bool oldUndefined = oldEntry.Parameters.ValueKind == JsonValueKind.Undefined;
            bool newUndefined = newEntry.Parameters.ValueKind == JsonValueKind.Undefined;

            if (oldUndefined || newUndefined)
            {
                return oldUndefined == newUndefined;
            }

            return oldEntry.Parameters.GetRawText() == newEntry.Parameters.GetRawText();
        }

        private bool AreAddressesEqual(
            List<AddressDescriptor> oldAddresses,
            List<AddressDescriptor> newAddresses)
        {
            if (oldAddresses.Count != newAddresses.Count)
            {
                return false;
            }

            for (int i = 0; i < oldAddresses.Count; i++)
            {
                AddressDescriptor old = oldAddresses[i];
                AddressDescriptor cur = newAddresses[i];

                if (old.Id != cur.Id
                    || old.Name != cur.Name
                    || old.Area != cur.Area
                    || old.Address != cur.Address
                    || old.BitAddress != cur.BitAddress
                    || old.DataType != cur.DataType
                    || old.Count != cur.Count
                    || Math.Abs(old.Scale - cur.Scale) > double.Epsilon
                    || old.DecimalPlaces != cur.DecimalPlaces
                    || old.Unit != cur.Unit
                    || old.Writable != cur.Writable
                    || old.CommunicationTag != cur.CommunicationTag)
                {
                    return false;
                }
            }

            return true;
        }

        /// <inheritdoc />
        public async ValueTask DisposeAsync()
        {
            if (_disposed) return;
            _disposed = true;

            _changeToken?.Dispose();
            _reloadLock.Dispose();
            await ValueTask.CompletedTask;
        }
    }
}
