using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Transport;
using Transport.Configuration;
using Transport.Modbus;

ConfigurationBuilder configBuilder = new();
configBuilder.SetBasePath(AppContext.BaseDirectory);
configBuilder.AddJsonFile("appsettings.json", optional: false, reloadOnChange: true);
IConfiguration configuration = configBuilder.Build();

using ILoggerFactory loggerFactory = LoggerFactory.Create(builder =>
{
    builder.AddConsole();
    builder.SetMinimumLevel(LogLevel.Information);
});

ServiceCollection services = new();
services.AddSingleton<IConfiguration>(configuration);
services.AddSingleton(loggerFactory);
services.AddLogging();
services.AddTransport();
services.AddTransportConfiguration(configuration);
services.AddModbus();

ServiceProvider serviceProvider = services.BuildServiceProvider();
await serviceProvider.LoadDevicesFromConfigurationAsync();

IDeviceRegistry registry = serviceProvider.GetRequiredService<IDeviceRegistry>();
IConfigurationReloader reloader = serviceProvider.GetRequiredService<IConfigurationReloader>();
reloader.ConfigurationChanged += (_, args) =>
{
    Console.WriteLine();
    Console.WriteLine($"[配置热更新] 变更设备: {string.Join(", ", args.ChangedDeviceIds)}");
};

Console.WriteLine("=== Transport v2.0.0 配置驱动示例 ===");
Console.WriteLine();

IReadOnlyList<string> deviceIds = registry.GetAllDeviceIds().OrderBy(id => id).ToList();

if (deviceIds.Count == 0)
{
    Console.WriteLine("未在 appsettings.json 中找到设备配置。");
    return;
}

Console.WriteLine("已加载设备：");
for (int i = 0; i < deviceIds.Count; i++)
{
    string deviceId = deviceIds[i];
    IDevice device = registry.Get(deviceId);
    bool hasAddresses = registry.TryGetAddresses(deviceId, out IReadOnlyList<AddressDescriptor>? addresses);
    string addrInfo = hasAddresses ? $"{addresses!.Count} 个地址" : "无地址配置";
    Console.WriteLine($"  {i + 1}. {deviceId} ({device.Name}) [{device.ProtocolName}] - {addrInfo}");
}

Console.WriteLine();
Console.Write("请选择设备 (输入序号，或 q 退出): ");
string? input = Console.ReadLine();

if (string.IsNullOrWhiteSpace(input) || input.Equals("q", StringComparison.OrdinalIgnoreCase))
{
    Console.WriteLine("退出程序。");
    return;
}

if (!int.TryParse(input, out int selectedIndex) || selectedIndex < 1 || selectedIndex > deviceIds.Count)
{
    Console.WriteLine("无效选项。");
    return;
}

string selectedDeviceId = deviceIds[selectedIndex - 1];
IDevice selectedDevice = registry.Get(selectedDeviceId);

if (!registry.TryGetAddresses(selectedDeviceId, out IReadOnlyList<AddressDescriptor>? selectedAddresses)
    || selectedAddresses == null || selectedAddresses.Count == 0)
{
    Console.WriteLine($"设备 '{selectedDeviceId}' 未配置地址描述符。请在 appsettings.json 中添加 Addresses。");
    return;
}

Console.WriteLine();
Console.WriteLine($"设备: {selectedDevice.Name} ({selectedDeviceId})");
Console.WriteLine($"地址列表：");
foreach (AddressDescriptor addr in selectedAddresses)
{
    string scaleInfo = Math.Abs(addr.Scale - 1.0) > double.Epsilon ? $" x{addr.Scale}" : "";
    string unitInfo = !string.IsNullOrEmpty(addr.Unit) ? $" {addr.Unit}" : "";
    Console.WriteLine($"  [{addr.Id}] {addr.Name} | {addr.Area}:{addr.Address} {addr.DataType}{scaleInfo}{unitInfo}");
}

try
{
    Console.WriteLine();
    Console.WriteLine($"正在连接设备 {selectedDeviceId}...");
    await selectedDevice.ConnectAsync();
    Console.WriteLine("连接成功！");

    Console.WriteLine("正在读取地址数据...");
    ReadResult result = await selectedDevice.ReadAsync(selectedAddresses);

    if (result.IsSuccess)
    {
        Console.WriteLine("读取成功：");
        foreach (KeyValuePair<string, DataValue> kvp in result.Values)
        {
            AddressDescriptor? desc = selectedAddresses.FirstOrDefault(a => a.Id == kvp.Key);
            string displayName = desc != null ? desc.Name : kvp.Key;
            string unit = desc != null && !string.IsNullOrEmpty(desc.Unit) ? $" {desc.Unit}" : "";
            Console.WriteLine($"  {displayName}: {kvp.Value.ScaledValue}{unit} (原始值: {kvp.Value.RawValue})");
        }
    }
    else
    {
        Console.WriteLine($"读取失败: {result.Error?.Message}");
    }
}
catch (Exception ex)
{
    Console.WriteLine($"错误: {ex.Message}");
}
finally
{
    await selectedDevice.DisposeAsync();
}

Console.WriteLine();
Console.WriteLine("按任意键退出...");
Console.ReadKey();
