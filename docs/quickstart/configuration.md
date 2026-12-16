# Quick start · 配置驱动 {#quick-start-配置驱动}

在这条路径结束时，你会有一个从 `appsettings.json` 装配出整批设备、按设备 ID 取用的进程。
设备清单改了不用改代码。

## 1. 写设备清单 {#1-写设备清单}

配置住在 `Transport` 节下：全局选项、连接池、设备字典。每台设备声明协议、参数与点位：

```json
{
  "Transport": {
    "Global": {
      "DefaultMaxErrorCount": 3,
      "DefaultKeepConnect": true,
      "DefaultEndian": "BigEndianLsb"
    },
    "ConnectionPool": {
      "MaxConnectionsPerKey": 4,
      "IdleTimeout": "00:05:00"
    },
    "Devices": {
      "plc-01": {
        "Protocol": "Modbus",
        "Parameters": {
          "DeviceId": "plc-01",
          "Name": "1 号 PLC",
          "SlaveAddress": 1,
          "ConnectionType": "Tcp",
          "TcpOptions": { "Host": "192.168.1.100", "Port": 502 }
        },
        "Addresses": [
          { "Id": "temp", "Name": "炉温", "Area": "4X", "Address": 0, "DataType": "UInt16" },
          { "Id": "pump", "Name": "泵状态", "Area": "0X", "Address": 10, "DataType": "Bool" }
        ]
      }
    }
  }
}
```

点位写 `Addresses` 里，设备创建时一起登记进 [`IDeviceRegistry`](../reference/core.md#ideviceregistry)，
之后按设备 ID 取。

## 2. 装配 {#2-装配}

```csharp
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Transport;
using Transport.Configuration;
using Transport.Modbus;

IConfiguration configuration = new ConfigurationBuilder()
    .AddJsonFile("appsettings.json")
    .Build();

ServiceCollection services = new();
services.AddSingleton(configuration);
services.AddLogging();
services.AddTransport();
services.AddModbusTcp();
services.AddTransportConfiguration(configuration);

await using ServiceProvider provider = services.BuildServiceProvider();
await provider.LoadDevicesFromConfigurationAsync();
```

`LoadDevicesFromConfigurationAsync` 先跑 [`IConfigurationValidator`](../reference/core.md#iconfigurationvalidator)，
再逐台创建设备、登记地址、登记设备。校验失败直接抛 `InvalidOperationException`，不会带着半套设备继续跑。

## 3. 取设备与点位 {#3-取设备与点位}

```csharp
IDeviceRegistry registry = provider.GetRequiredService<IDeviceRegistry>();

IDevice device = registry.Get("plc-01");
IReadOnlyList<AddressDescriptor> addresses = registry.GetAddresses("plc-01");

ReadResult read = await device.ReadAsync(addresses);
Console.WriteLine($"read {read.Values.Count} points, success={read.IsSuccess}");
```

## 4. 改配置不重启 {#4-改配置不重启}

[`IConfigurationReloader`](../reference/core.md#iconfigurationreloader) 对比新旧配置，按设备 ID 增删改：
新增设备创建、删除设备释放、参数变化重建。传输（[`ITransport`](../reference/core.md#itransport)）的创建与释放
由连接池负责。

```csharp
IConfigurationReloader reloader = provider.GetRequiredService<IConfigurationReloader>();
```

## 完整程序 {#完整程序}

```csharp standalone
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Transport;
using Transport.Configuration;
using Transport.Modbus;

IConfiguration configuration = new ConfigurationBuilder()
    .AddJsonFile("appsettings.json")
    .Build();

ServiceCollection services = new();
services.AddSingleton(configuration);
services.AddLogging();
services.AddTransport();
services.AddModbusTcp();
services.AddTransportConfiguration(configuration);

await using ServiceProvider provider = services.BuildServiceProvider();
await provider.LoadDevicesFromConfigurationAsync();

IDeviceRegistry registry = provider.GetRequiredService<IDeviceRegistry>();
IDevice device = registry.Get("plc-01");
IReadOnlyList<AddressDescriptor> addresses = registry.GetAddresses("plc-01");

ReadResult read = await device.ReadAsync(addresses);
Console.WriteLine($"read {read.Values.Count} points, success={read.IsSuccess}");
```

## 下一步 {#下一步}

- 为什么点位不是裸地址，见 [Learn · AddressDescriptor](../learn/index.md#addressdescriptor)。
- `Area` 的 `0X/1X/3X/4X` 词法，见 [Learn · Modbus area](../learn/index.md#modbus-area)。
- 一台设备多种连接（TCP/RTU/ASCII）的取舍，见 [Learn · Transport](../learn/index.md#transport)。
