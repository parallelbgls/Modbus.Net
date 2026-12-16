using MachineJob;
using Transport.Modbus.Server;

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();

builder.Services.AddSingleton<MachineJobDataStore>();
builder.Services.AddSingleton<IModbusDataStore>(sp => sp.GetRequiredService<MachineJobDataStore>());
builder.Services.AddSingleton<MachineJobSimulationService>();
builder.Services.AddSingleton<IModbusServer, ModbusTcpServer>();
builder.Services.AddHostedService<MachineJobServerHostedService>();

WebApplication app = builder.Build();

app.UseStaticFiles();
app.UseRouting();
app.MapControllers();
app.MapFallbackToFile("index.html");

app.Run();
