namespace Transport.Core.Tests
{

    public class DeviceRegistryTests
    {
        private class MockDevice : IDevice
        {
            public string DeviceId { get; set; } = "";
            public string Name { get; set; } = "";
            public string ProtocolName => "Mock";
            public bool IsConnected => false;

            public Task ConnectAsync(CancellationToken ct = default) => Task.CompletedTask;
            public Task DisconnectAsync(CancellationToken ct = default) => Task.CompletedTask;
            public Task<ReadResult> ReadAsync(IEnumerable<AddressDescriptor> addresses, CancellationToken ct = default)
                => Task.FromResult(ReadResult.CreateSuccess(new Dictionary<string, DataValue>()));
            public Task<WriteResult> WriteAsync(IEnumerable<WriteRequest> writes, CancellationToken ct = default)
                => Task.FromResult(WriteResult.CreateSuccess(new Dictionary<string, bool>()));
            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }

        [Fact]
        public void Register_NewDevice_ShouldSucceed()
        {
            DeviceRegistry registry = new DeviceRegistry();
            MockDevice device = new MockDevice { DeviceId = "dev-01", Name = "Test Device" };

            bool result = registry.Register("dev-01", device);

            Assert.True(result);
        }

        [Fact]
        public void Register_DuplicateId_ShouldFail()
        {
            DeviceRegistry registry = new DeviceRegistry();
            MockDevice device1 = new MockDevice { DeviceId = "dev-01" };
            MockDevice device2 = new MockDevice { DeviceId = "dev-01" };

            registry.Register("dev-01", device1);
            bool result = registry.Register("dev-01", device2);

            Assert.False(result);
        }

        [Fact]
        public void Get_ExistingDevice_ShouldReturn()
        {
            DeviceRegistry registry = new DeviceRegistry();
            MockDevice device = new MockDevice { DeviceId = "dev-01", Name = "Test" };
            registry.Register("dev-01", device);

            IDevice retrieved = registry.Get("dev-01");

            Assert.Same(device, retrieved);
        }

        [Fact]
        public void Get_NonExistentDevice_ShouldThrow()
        {
            DeviceRegistry registry = new DeviceRegistry();

            TransportException ex = Assert.Throws<TransportException>(() => registry.Get("nonexistent"));
            Assert.Equal(ErrorCode.DeviceNotReady, ex.ErrorCode);
        }

        [Fact]
        public void TryGet_ExistingDevice_ShouldReturnTrue()
        {
            DeviceRegistry registry = new DeviceRegistry();
            MockDevice device = new MockDevice { DeviceId = "dev-01" };
            registry.Register("dev-01", device);

            bool found = registry.TryGet("dev-01", out IDevice? retrieved);

            Assert.True(found);
            Assert.Same(device, retrieved);
        }

        [Fact]
        public void TryGet_NonExistentDevice_ShouldReturnFalse()
        {
            DeviceRegistry registry = new DeviceRegistry();

            bool found = registry.TryGet("nonexistent", out IDevice? device);

            Assert.False(found);
            Assert.Null(device);
        }

        [Fact]
        public async Task RemoveAsync_ExistingDevice_ShouldRemoveAndDispose()
        {
            DeviceRegistry registry = new DeviceRegistry();
            MockDevice device = new MockDevice { DeviceId = "dev-01" };
            registry.Register("dev-01", device);

            bool removed = await registry.RemoveAsync("dev-01");

            Assert.True(removed);
            Assert.Throws<TransportException>(() => registry.Get("dev-01"));
        }

        [Fact]
        public async Task RemoveAsync_NonExistentDevice_ShouldReturnFalse()
        {
            DeviceRegistry registry = new DeviceRegistry();

            bool removed = await registry.RemoveAsync("nonexistent");

            Assert.False(removed);
        }

        [Fact]
        public void GetAllDeviceIds_ShouldReturnAllIds()
        {
            DeviceRegistry registry = new DeviceRegistry();
            registry.Register("dev-01", new MockDevice());
            registry.Register("dev-02", new MockDevice());
            registry.Register("dev-03", new MockDevice());

            List<string> ids = registry.GetAllDeviceIds().ToList();

            Assert.Equal(3, ids.Count);
            Assert.Contains("dev-01", ids);
            Assert.Contains("dev-02", ids);
            Assert.Contains("dev-03", ids);
        }

        [Fact]
        public async Task GetOrCreateAsync_NewDevice_ShouldCreate()
        {
            DeviceRegistry registry = new DeviceRegistry();
            MockDevice device = new MockDevice { DeviceId = "dev-01" };

            IDevice created = await registry.GetOrCreateAsync("dev-01", _ => Task.FromResult<IDevice>(device));

            Assert.Same(device, created);
        }

        [Fact]
        public async Task GetOrCreateAsync_ExistingDevice_ShouldReturnExisting()
        {
            DeviceRegistry registry = new DeviceRegistry();
            MockDevice device1 = new MockDevice { DeviceId = "dev-01" };
            MockDevice device2 = new MockDevice { DeviceId = "dev-01" };
            registry.Register("dev-01", device1);

            IDevice result = await registry.GetOrCreateAsync("dev-01", _ => Task.FromResult<IDevice>(device2));

            Assert.Same(device1, result);
        }

        [Fact]
        public async Task GetOrCreateAsync_ConcurrentCalls_ShouldCreateOnlyOnce()
        {
            DeviceRegistry registry = new DeviceRegistry();
            int createCount = 0;

            IEnumerable<Task<IDevice>> tasks = Enumerable.Range(0, 10).Select(_ =>
                registry.GetOrCreateAsync("dev-01", _ =>
                {
                    Interlocked.Increment(ref createCount);
                    return Task.FromResult<IDevice>(new MockDevice { DeviceId = "dev-01" });
                }));

            IDevice[] results = await Task.WhenAll(tasks);

            Assert.Equal(1, createCount);
            Assert.All(results, r => Assert.Same(results[0], r));
        }

        [Fact]
        public void RegisterAddresses_ShouldStoreAndRetrieve()
        {
            DeviceRegistry registry = new DeviceRegistry();
            AddressDescriptor[] addresses = new[]
            {
                new AddressDescriptor { Id = "addr-1", Area = "4X", Address = 0 },
                new AddressDescriptor { Id = "addr-2", Area = "4X", Address = 1 }
            };

            registry.RegisterAddresses("dev-01", addresses);
            IReadOnlyList<AddressDescriptor> retrieved = registry.GetAddresses("dev-01");

            Assert.Equal(2, retrieved.Count);
            Assert.Equal("addr-1", retrieved[0].Id);
            Assert.Equal("addr-2", retrieved[1].Id);
        }

        [Fact]
        public void GetAddresses_NonExistent_ShouldThrow()
        {
            DeviceRegistry registry = new DeviceRegistry();

            TransportException ex = Assert.Throws<TransportException>(() => registry.GetAddresses("nonexistent"));
            Assert.Equal(ErrorCode.DeviceNotReady, ex.ErrorCode);
        }

        [Fact]
        public void TryGetAddresses_Existing_ShouldReturnTrue()
        {
            DeviceRegistry registry = new DeviceRegistry();
            AddressDescriptor[] addresses = new[] { new AddressDescriptor { Id = "addr-1" } };
            registry.RegisterAddresses("dev-01", addresses);

            bool found = registry.TryGetAddresses("dev-01", out IReadOnlyList<AddressDescriptor>? retrieved);

            Assert.True(found);
            Assert.NotNull(retrieved);
            Assert.Single(retrieved!);
        }

        [Fact]
        public void TryGetAddresses_NonExistent_ShouldReturnFalse()
        {
            DeviceRegistry registry = new DeviceRegistry();

            bool found = registry.TryGetAddresses("nonexistent", out IReadOnlyList<AddressDescriptor>? addresses);

            Assert.False(found);
            Assert.Null(addresses);
        }

        [Fact]
        public async Task RemoveAsync_ShouldAlsoRemoveAddresses()
        {
            DeviceRegistry registry = new DeviceRegistry();
            MockDevice device = new MockDevice { DeviceId = "dev-01" };
            registry.Register("dev-01", device);
            registry.RegisterAddresses("dev-01", new[] { new AddressDescriptor { Id = "addr-1" } });

            await registry.RemoveAsync("dev-01");

            Assert.False(registry.TryGetAddresses("dev-01", out _));
        }

        [Fact]
        public void RegisterAddresses_Overwrite_ShouldReplace()
        {
            DeviceRegistry registry = new DeviceRegistry();
            registry.RegisterAddresses("dev-01", new[] { new AddressDescriptor { Id = "addr-1" } });
            registry.RegisterAddresses("dev-01", new[]
            {
                new AddressDescriptor { Id = "addr-2" },
                new AddressDescriptor { Id = "addr-3" }
            });

            IReadOnlyList<AddressDescriptor> retrieved = registry.GetAddresses("dev-01");

            Assert.Equal(2, retrieved.Count);
            Assert.Equal("addr-2", retrieved[0].Id);
        }
    }
}
