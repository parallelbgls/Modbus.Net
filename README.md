# Transport

**English** | [简体中文](README.zh-CN.md)

> **Open-source edition**: the open-source version of the Transport industrial communication platform, built on the MSpec protocol-spec engine.
> Current scope: the core framework (transport / protocol codec / device / connection pool) plus the full Modbus stack
> (TCP/RTU/ASCII master codecs + slave server).
> The directory layout mirrors the full repository (`src/protocols/<Family>/`); more protocol families will be added here over time.

Transport is the next-generation rewrite of Modbus.Net: a highly extensible hardware communication platform with a zero-generic API, fully asynchronous, supporting Modbus TCP/RTU/ASCII as both master and slave (server).

> 📖 **User documentation**: <https://parallelbgls.github.io/transport/> ·
> [Quick start](docs/quickstart/library.md) ·
> [Learn](docs/learn/index.md) · [Reference](docs/reference/index.md)
> (build the site: `uvx --from "mkdocs-material>=9,<10" mkdocs serve`; docs gates: `python tools/docs/check_docs.py all`)

## Quick example

```bash
dotnet add package Transport.Modbus
```

```csharp
using Microsoft.Extensions.DependencyInjection;
using Transport;
using Transport.Configuration;
using Transport.Modbus;
using Transport.Modbus.Configuration;

ServiceCollection services = new();
services.AddLogging();
services.AddModbusTcp();

await using ServiceProvider provider = services.BuildServiceProvider();
IDeviceFactory factory = provider.GetRequiredService<IDeviceFactory>();

await using IDevice device = await factory.CreateDeviceAsync(new ModbusDeviceParameters
{
    DeviceId = "line-1",
    Name = "Line 1",
    ConnectionType = ModbusConnectionType.Tcp,
    SlaveAddress = 1,
    TcpOptions = new TcpTransportOptions { Host = "127.0.0.1", Port = 502 },
});

await device.ConnectAsync();

ReadResult read = await device.ReadAsync(new[]
{
    new AddressDescriptor
    {
        Id = "temp",
        Area = "4X",
        Address = 0,
        DataType = DataType.UInt16,
        Scale = 0.1,
        DecimalPlaces = 1,
    },
});

Console.WriteLine(read.IsSuccess
    ? $"temp = {read.Values["temp"].ScaledValue}"
    : $"read failed: {read.Error?.Code} {read.Error?.Message}");

await device.DisconnectAsync();
```

The snippet connects to a Modbus TCP slave at `127.0.0.1:502` and reads one holding register (`4X`, address 0, `UInt16`).
Without hardware, start the bundled CLI slave simulator in `samples/ModbusUtils`, or try the configuration-driven and
CLI quick starts in the [user documentation](https://parallelbgls.github.io/transport/).

## Repository structure

```
Transport/
├── Transport.slnx                     # Solution (27 projects)
├── .github/workflows/ci.yml           # CI: build + test on ubuntu/windows, NuGet pack
├── .github/workflows/pages.yml        # GitHub Pages: mkdocs build + deploy docs site
├── src/                               # 5 projects (4 packable NuGet libraries + 1 source generator)
│   ├── Transport.Core/                # Core framework (transports, codecs, devices, connection pool, scheduling)
│   ├── Transport.MSpec/               # MSpec protocol-spec engine (Protocols/plc4x/modbus.mspec, v1.0)
│   ├── Transport.MSpec.CodeGen/       # MSpec Roslyn source generator (netstandard2.0, not packed)
│   └── protocols/
│       └── Modbus/                    # Protocol family layer (same path as in the full repository)
│           ├── Transport.Modbus/          # Modbus TCP/RTU/ASCII master codecs + ModbusDevice
│           └── Transport.Modbus.Server/   # Modbus TCP/RTU/ASCII slave server + DataStore
├── tests/                             # 9 projects (2183 tests, 8 runnable suites)
│   ├── Transport.Core.Tests/          # 330 tests (Span send/receive contract, FrameReader framing, serial read timeout, serial flow control & input buffer discard, scheduler, virtual serial port, configuration)
│   ├── Transport.Integration.Tests/   # 7 tests (config-driven end to end: sample config loading, per-field binding, enum in both spellings, JsonElement fallback)
│   ├── Transport.MSpec.Tests/         # 318 tests (parser, compiled facade, frame-length locks, known vectors, corpus gate)
│   ├── Transport.Modbus.Tests/        # 525 tests
│   ├── Transport.Modbus.Server.Tests/ # 259 tests
│   ├── Transport.ModScanSim.Tests/    # 634 tests (ModScan/ModSim remake locks + polling/timing semantics + serial MODEM line options)
│   ├── Transport.ModScanSim.UiTests/  # 86 tests (Avalonia.Headless UI: window smoke, Connection Details, range window, pixel assertions)
│   ├── Transport.ModbusTool.Tests/    # 24 tests (slave service / config persistence / data simulator)
│   └── Transport.MSpec.TestHelpers/   # Shared test helpers (MSpec TDD vector generator)
└── samples/                           # 13 projects
    ├── BasicRead/                     # Modbus config-driven read sample
    ├── ModbusTcpToRtu/                # Modbus TCP→RTU bridge service
    ├── ModbusUtils/                   # Modbus utilities (mbClient/mbServer remake, see its README)
    ├── ModbusTool/                    # Modbus Master/Slave Avalonia desktop tool
    │   ├── ModbusTool.Master/         # Master (read/write, polling)
    │   ├── ModbusTool.Slave/          # Slave (TCP/RTU/ASCII server)
    │   └── ModbusTool.Shared/         # Shared models and services
    ├── ModCommon/                     # Shared library for the ModScan/ModSim remakes (engine / models / menu constants)
    ├── ModScanSharp/                  # ModScan-style master Avalonia GUI
    ├── ModSimSharp/                   # ModSim-style slave Avalonia GUI
    └── Legacy/                        # Legacy samples from the Modbus.Net era (AnyType, CrossLamp, MachineJob, TripleAdd)
```

## Build and test

```bash
dotnet build Transport.slnx -p:RestoreOnBuild=false
dotnet test Transport.slnx -p:RestoreOnBuild=false -m:1
```

Always pass `-m:1` (project-level serialization) for a full test run: `Transport.ModScanSim.Tests` and
`Transport.ModScanSim.UiTests` both open the local `COM5` ↔ `COM6` pair (com0com virtual serial ports); running
projects in parallel races for the port (`Access to the path 'COM6' is denied`) and adds timing flakiness.

Requirements: [.NET 10.0 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) + Java (JRE or JDK) — at build
time `Transport.MSpec` generates its C# parser from the `Generated/*.g4` grammar via Antlr4BuildTasks
(generated files are not committed).
Libraries target `net8.0;net10.0`; samples and tests target `net10.0`.

CI (`.github/workflows/ci.yml`): builds and tests on ubuntu + windows, and packs the four NuGet libraries in
Release (`Transport.Core` / `Transport.MSpec` / `Transport.Modbus` / `Transport.Modbus.Server`; version in
`Directory.Build.props`).

The bootstrap@5.3.0 frontend library for the Legacy samples (AnyType/CrossLamp/MachineJob/TripleAdd) is tracked
under `wwwroot/lib/bootstrap/`; no restore is needed at build time (the libman build step was removed).

## License

Apache-2.0 (see [LICENSE](LICENSE))

## Related links

- [plc4x](https://github.com/apache/plc4x) (repository)
- [plc4x-mspec](https://plc4x.apache.org/plc4x/latest/developers/code-gen/protocol/mspec.html) (documentation)
