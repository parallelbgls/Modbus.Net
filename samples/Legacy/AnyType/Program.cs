using AnyType;
using Transport.Modbus.Server;

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();

builder.Services.AddSingleton<AnyTypeDataStore>();
builder.Services.AddSingleton<IModbusDataStore>(sp => sp.GetRequiredService<AnyTypeDataStore>());
builder.Services.AddSingleton<AnyTypeSimulationService>();
builder.Services.AddSingleton<IModbusServer, ModbusTcpServer>();
builder.Services.AddHostedService<AnyTypeServerHostedService>();

WebApplication app = builder.Build();

app.UseStaticFiles();
app.UseRouting();
app.MapControllers();
app.MapFallbackToFile("index.html");

app.Run();
