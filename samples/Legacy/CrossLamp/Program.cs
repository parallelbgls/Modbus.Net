using CrossLamp;
using Transport.Modbus.Server;

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();

builder.Services.AddSingleton<CrossLampDataStore>();
builder.Services.AddSingleton<IModbusDataStore>(sp => sp.GetRequiredService<CrossLampDataStore>());
builder.Services.AddSingleton<CrossLampSimulationService>();
builder.Services.AddSingleton<IModbusServer, ModbusTcpServer>();
builder.Services.AddHostedService<CrossLampServerHostedService>();

WebApplication app = builder.Build();

app.UseStaticFiles();
app.UseRouting();
app.MapControllers();
app.MapFallbackToFile("index.html");

app.Run();
