using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ModbusTcpToRtu;

IHost host = Host.CreateDefaultBuilder(args)
    .UseWindowsService()
    .ConfigureServices((hostContext, services) =>
    {
        services.AddLogging(builder =>
        {
            builder.AddConsole();
            builder.AddConfiguration(hostContext.Configuration.GetSection("Logging"));
        });

        services.Configure<ModbusTcpToRtuOptions>(hostContext.Configuration.GetSection("ModbusTcpToRtu"));
        services.AddHostedService<Worker>();
    })
    .Build();

await host.RunAsync();
