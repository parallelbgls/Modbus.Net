# ModSimSharp

Avalonia recreation of the classic WinTECH **ModSim32** (Modbus slave) —
standalone app — built on the Transport protocol stack. Targeted at engineers
who know ModSim by heart: layout, terminology and workflow are replicated 1:1
(no WinTECH assets are redistributed; all visuals are drawn fresh).

The master twin lives in `samples/ModScanSharp`; the UI-free core they share
is `samples/ModCommon`.

## Run

```bash
dotnet run --project samples/ModSimSharp
```

One window opens at startup:

- **ModSim32 - ModSim1** — the slave simulator window (title verbatim from the
  original MDI frame; Avalonia has no MDI, see the note below)

### A note on MDI (A12)

The original WinTECH program is an MDI app — it opens one MDI child
document inside a parent frame (`ModSim32 - ModSim1`). **Avalonia has no
native MDI support**, so the replica uses a single OS window as an equivalent
replacement, behaving like the original child document (data area, dialog
flow). No MDI-specific feature (window tiling, child window menu) is offered
or intended — this is a documented, accepted architectural difference, not a
missing feature.

## Typical loopback session

1. **ModSim window**: `Connection → Connect → Modbus/TCP Svr` → the classic
   **Select Service Port** dialog opens (`Modbus/TCP Service Port`, default
   `502` — use e.g. `1502` to avoid needing admin rights on Windows) → **OK**.
   The data list's red `* * * NOT CONNECTED! * * *` line disappears and the
   status bar shows `ModSim32 - LISTENING on port …`.
2. Point the master twin (`dotnet run --project samples/ModScanSharp`) at the
   same `IP Address` / `Service Port` and poll from there.
3. Edit `Device Id:` / `Address:` / `MODBUS Point Type` / `Length:` — they
   drive one classic flowing data list (point type selects the backend area).
4. **Double-click** any data cell → the Write Register dialog (`Address:` /
   `Value:` + `Update` / `Cancel` / **Auto Simulation** — no Node field);
   Auto Simulation varies values on a timer. Writes go straight into the
   Transport `DataStore` (thread-safe), so the next master read sees them
   immediately.

## Slave (ModSim) features

| Feature | Details |
|---|---|
| Menu bar | `File` / `Connection` / `Display` / `Window` / `Help` (Display, not View — verbatim) |
| Connection menu | `Connect ▸` (Port 1…9 serial placeholders + `Modbus/TCP Svr`) / `Disconnect ▸` / `Status` — the original cascade structure |
| TCP server | started via `Connect ▸ Modbus/TCP Svr` → Select Service Port dialog (default 502); stopped via `Disconnect ▸ Modbus/TCP Svr`; `Status` shows LISTENING/STOPPED |
| Config row | `Device Id:` / `Address:` / `MODBUS Point Type` / `Length:` drive one classic flowing data list (point type selects the backend area) |
| Writes | double-click cell → Write Register dialog (`Address:` / `Value:` + `Update` / `Cancel` / `Auto Simulation` — no Node field); Auto Simulation varies values on a timer |
| Live updates | writes go straight into the Transport `DataStore` (thread-safe), so the next master read sees them immediately |

## Project layout

```
samples/ModSimSharp/
├── App.axaml / App.axaml.cs / Program.cs   standalone Avalonia entry
├── ViewModels/       ModSimViewModel
└── Views/            ModSimWindow, SelectServicePortWindow,
                      WriteRegisterWindow
```

Tests live in `tests/Transport.ModScanSim.Tests` (format conversion, address
base math, poll engine with fake transport, slave engine, and an end-to-end
loopback test proving slave edits are visible to master reads).

## Notes

- The slave is `Transport.Modbus.Server.ModbusTcpServer` over the classic
  `DataStore`.
- No WinTECH icons or bitmaps are included; the look is recreated with plain
  Avalonia styling.
