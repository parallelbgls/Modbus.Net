using Transport.Modbus.Server;
using TripleAdd;

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();

builder.Services.AddSingleton<TripleAddDataStore>();
builder.Services.AddSingleton<IModbusDataStore>(sp => sp.GetRequiredService<TripleAddDataStore>());
builder.Services.AddSingleton<TripleAddSimulationService>();
builder.Services.AddSingleton<IModbusServer, ModbusTcpServer>();
builder.Services.AddHostedService<TripleAddServerHostedService>();

WebApplication app = builder.Build();

app.UseStaticFiles();
app.UseRouting();
app.MapControllers();
app.MapFallbackToFile("index.html");

app.Run();
