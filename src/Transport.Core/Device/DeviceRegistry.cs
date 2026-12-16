using System.Collections.Concurrent;

namespace Transport
{

    /// <summary>
    ///     设备注册表
    /// </summary>
    public interface IDeviceRegistry
    {
        /// <summary>
        ///     获取或创建设备
        /// </summary>
        Task<IDevice> GetOrCreateAsync(string deviceId, Func<string, Task<IDevice>> factory, CancellationToken ct = default);

        /// <summary>
        ///     获取设备（如果不存在则抛出异常）
        /// </summary>
        IDevice Get(string deviceId);

        /// <summary>
        ///     尝试获取设备
        /// </summary>
        bool TryGet(string deviceId, out IDevice? device);

        /// <summary>
        ///     注册设备
        /// </summary>
        bool Register(string deviceId, IDevice device);

        /// <summary>
        ///     移除设备并释放
        /// </summary>
        Task<bool> RemoveAsync(string deviceId);

        /// <summary>
        ///     获取所有设备 ID
        /// </summary>
        IEnumerable<string> GetAllDeviceIds();

        /// <summary>
        ///     注册设备地址描述符
        /// </summary>
        void RegisterAddresses(string deviceId, IEnumerable<AddressDescriptor> addresses)
        {
            throw new NotSupportedException();
        }

        /// <summary>
        ///     获取设备地址描述符
        /// </summary>
        IReadOnlyList<AddressDescriptor> GetAddresses(string deviceId)
        {
            return Array.Empty<AddressDescriptor>();
        }

        /// <summary>
        ///     尝试获取设备地址描述符
        /// </summary>
        bool TryGetAddresses(string deviceId, out IReadOnlyList<AddressDescriptor>? addresses)
        {
            addresses = null;
            return false;
        }
    }

    /// <summary>
    ///     设备注册表实现
    /// </summary>
    public class DeviceRegistry : IDeviceRegistry
    {
        private readonly ConcurrentDictionary<string, IDevice> _devices = new();
        private readonly ConcurrentDictionary<string, SemaphoreSlim> _locks = new();
        private readonly ConcurrentDictionary<string, List<AddressDescriptor>> _addresses = new();

        /// <inheritdoc />
        public async Task<IDevice> GetOrCreateAsync(string deviceId, Func<string, Task<IDevice>> factory, CancellationToken ct = default)
        {
            if (_devices.TryGetValue(deviceId, out IDevice? existing))
            {
                return existing;
            }

            // 使用 per-key 锁避免竞争
            SemaphoreSlim keyLock = _locks.GetOrAdd(deviceId, _ => new SemaphoreSlim(1, 1));
            await keyLock.WaitAsync(ct);
            try
            {
                // 双重检查
                if (_devices.TryGetValue(deviceId, out existing))
                {
                    return existing;
                }

                IDevice device = await factory(deviceId);
                if (!_devices.TryAdd(deviceId, device))
                {
                    // 另一个线程先添加了，释放新创建的设备
                    await device.DisposeAsync();
                    return _devices[deviceId];
                }
                return device;
            }
            finally
            {
                keyLock.Release();
            }
        }

        /// <inheritdoc />
        public IDevice Get(string deviceId)
        {
            if (_devices.TryGetValue(deviceId, out IDevice? device))
            {
                return device;
            }

            throw new TransportException(ErrorCode.DeviceNotReady, $"Device {deviceId} not found");
        }

        /// <inheritdoc />
        public bool TryGet(string deviceId, out IDevice? device)
        {
            bool found = _devices.TryGetValue(deviceId, out IDevice? d);
            device = d;
            return found;
        }

        /// <inheritdoc />
        public bool Register(string deviceId, IDevice device)
        {
            return _devices.TryAdd(deviceId, device);
        }

        /// <inheritdoc />
        public async Task<bool> RemoveAsync(string deviceId)
        {
            if (_devices.TryRemove(deviceId, out IDevice? device))
            {
                _locks.TryRemove(deviceId, out _);
                _addresses.TryRemove(deviceId, out _);
                await device.DisposeAsync();
                return true;
            }
            return false;
        }

        /// <inheritdoc />
        public IEnumerable<string> GetAllDeviceIds()
        {
            return _devices.Keys;
        }

        /// <inheritdoc />
        public void RegisterAddresses(string deviceId, IEnumerable<AddressDescriptor> addresses)
        {
            _addresses[deviceId] = new List<AddressDescriptor>(addresses);
        }

        /// <inheritdoc />
        public IReadOnlyList<AddressDescriptor> GetAddresses(string deviceId)
        {
            if (_addresses.TryGetValue(deviceId, out List<AddressDescriptor>? addresses))
            {
                return addresses.AsReadOnly();
            }

            throw new TransportException(ErrorCode.DeviceNotReady, $"Addresses for device {deviceId} not found");
        }

        /// <inheritdoc />
        public bool TryGetAddresses(string deviceId, out IReadOnlyList<AddressDescriptor>? addresses)
        {
            if (_addresses.TryGetValue(deviceId, out List<AddressDescriptor>? list))
            {
                addresses = list.AsReadOnly();
                return true;
            }

            addresses = null;
            return false;
        }
    }

}
