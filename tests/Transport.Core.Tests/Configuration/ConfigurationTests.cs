using System.Text.Json;
using Transport.Configuration;

namespace Transport.Core.Tests.Configuration
{

    public class ConfigurationTests
    {
        // NOTE (modbus-sync): the ConfigurationValidator_* tests from the
        // private repo were intentionally NOT ported — this repo's validator takes
        // an IDeviceFactory (live whitelist) and its semantics differ
        // (empty whitelist skips the protocol check). They are covered here by
        // ConfigurationValidatorTests.cs instead.

        [Fact]
        public void GlobalOptions_ShouldHaveCorrectDefaults()
        {
            GlobalOptions options = new GlobalOptions();

            Assert.Equal(3, options.DefaultMaxErrorCount);
            Assert.True(options.DefaultKeepConnect);
            Assert.Equal(Endian.BigEndianLsb, options.DefaultEndian);
        }

        [Fact]
        public void TransportConfiguration_ShouldHaveCorrectDefaults()
        {
            TransportConfiguration config = new TransportConfiguration();

            Assert.NotNull(config.Global);
            Assert.NotNull(config.ConnectionPool);
            Assert.NotNull(config.Devices);
            Assert.Empty(config.Devices);
        }

        [Fact]
        public void DeviceConfigurationEntry_ShouldSerializeAndDeserialize()
        {
            DeviceConfigurationEntry entry = new DeviceConfigurationEntry
            {
                Protocol = "Modbus",
                Parameters = JsonDocument.Parse("{\"DeviceId\":\"test-01\",\"Name\":\"Test Device\"}").RootElement
            };

            string json = JsonSerializer.Serialize(entry);
            DeviceConfigurationEntry? deserialized = JsonSerializer.Deserialize<DeviceConfigurationEntry>(json);

            Assert.NotNull(deserialized);
            Assert.Equal("Modbus", deserialized!.Protocol);
            Assert.Equal(JsonValueKind.Object, deserialized.Parameters.ValueKind);
        }

        [Fact]
        public void ValidationResult_Success_ShouldBeValid()
        {
            ValidationResult result = ValidationResult.Success();

            Assert.True(result.IsValid);
            Assert.Empty(result.Errors);
        }

        [Fact]
        public void ValidationResult_Failure_ShouldBeInvalid()
        {
            ValidationResult result = ValidationResult.Failure("Error 1", "Error 2");

            Assert.False(result.IsValid);
            Assert.Equal(2, result.Errors.Count);
            Assert.Contains("Error 1", result.Errors);
            Assert.Contains("Error 2", result.Errors);
        }

        [Fact]
        public void DeviceConfigurationEntry_WithAddresses_ShouldSerializeAndDeserialize()
        {
            DeviceConfigurationEntry entry = new DeviceConfigurationEntry
            {
                Protocol = "Modbus",
                Parameters = JsonDocument.Parse("{\"DeviceId\":\"test-01\"}").RootElement,
                Addresses = new List<AddressDescriptor>
                {
                    new() { Id = "addr-1", Area = "4X", Address = 0, DataType = DataType.UInt16 },
                    new() { Id = "addr-2", Area = "4X", Address = 1, DataType = DataType.Int16, Scale = 0.1 }
                }
            };

            string json = JsonSerializer.Serialize(entry);
            DeviceConfigurationEntry? deserialized = JsonSerializer.Deserialize<DeviceConfigurationEntry>(json);

            Assert.NotNull(deserialized);
            Assert.Equal(2, deserialized!.Addresses.Count);
            Assert.Equal("addr-1", deserialized.Addresses[0].Id);
            Assert.Equal("4X", deserialized.Addresses[0].Area);
            Assert.Equal(DataType.UInt16, deserialized.Addresses[0].DataType);
            Assert.Equal(0.1, deserialized.Addresses[1].Scale);
        }

    }
}
