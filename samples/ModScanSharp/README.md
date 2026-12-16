# ModScanSharp

Avalonia recreation of the classic WinTECH **ModScan32** (Modbus master) —
standalone app — built on the Transport protocol stack. Targeted at engineers
who know ModScan by heart: layout, terminology and workflow are replicated 1:1
(no WinTECH assets are redistributed; all visuals are drawn fresh).

The slave twin lives in `samples/ModSimSharp`; the UI-free core they share is
`samples/ModCommon`.

## Run

```bash
dotnet run --project samples/ModScanSharp
```

One window opens at startup:

- **ModScan32 - ModSca1** — the master diagnostics window (title verbatim from
  the original MDI frame; Avalonia has no MDI, see the note below)

### A note on MDI (A12)

The original WinTECH program is an MDI app — it opens one MDI child
document inside a parent frame (`ModScan32 - ModSca1`). **Avalonia has no
native MDI support**, so the replica uses a single OS window as an equivalent
replacement, behaving like the original child document (poll-definition
panel, data area, counters, dialog flow). No MDI-specific feature (window
tiling, child window menu) is offered or intended — this is a documented,
accepted architectural difference, not a missing feature.

## Typical loopback session

1. Start the slave twin first: `dotnet run --project samples/ModSimSharp` →
   `Connection → Connect → Modbus/TCP Svr` → the classic **Select Service
   Port** dialog opens (`Modbus/TCP Service Port`, default `502` — use e.g.
   `1502` to avoid needing admin rights on Windows) → **OK**. The status bar
   shows `ModSim32 - LISTENING on port …`.
2. **ModScan window**: `Connection → Connect` → the **Connection Details**
   dialog opens → keep `Remote modbus/TCP Server`, set `IP Address` to
   `127.0.0.1` and `Service Port` to the same port, **OK**. Polling starts
   automatically right after connecting (no Start button — matching the
   original; `Connection → QuickConnect` skips the dialog entirely).
3. Edit `Address` (default `0001`), `Length` (default `100`), `Device Id`
   (default `1`), pick the `MODBUS Point Type` (`01: COIL STATUS`,
   `02: INPUT STATUS`, `03: HOLDING REGISTER`, `04: INPUT REGISTER`) — or use
   the second toolbar row's numbered buttons `01`…`08`. Values flow into the
   black data area (`40001: <00000>` style cells).
4. **Double-click** any data cell → the classic **Write Register** dialog
   (`Node:` / `Address:` / `Value:` + `Update` / `Cancel`) writes through
   FC 05/06. Writes land in the ModSim `DataStore` and show up on the next
   poll.
5. Watch the status bar: connection state plus `Polls / Resps` counters;
   `Setup → Reset Ctrs` zeroes them. Closing the ModScan window while the
   session is dirty raises the original **Save changes to ModSca1?**
   confirmation (Yes / No / Cancel).

## Master (ModScan) features

| Feature | Details |
|---|---|
| Menu bar | `File` / `Connection` / `Setup` / `View` / `Window` / `Help` — the original six (View/Window headers present; their cascades were never captured, so they stay empty placeholders) |
| Connection menu | `Connect` (Connection Details dialog) / `Disconnect` / `Auto-Start ▸` (placeholder cascade) / `QuickConnect` (skips the dialog) |
| Connection dialog | `Connect Using:` TCP (`IP Address`, `Service Port`) or `RTU on Serial Port` (`Port Name`, `Baud Rate`, `Parity`; Word Length 8, Stop Bits 1) + `Hardware Flow Control` subgroup (DTR / RTS / Delay) and a `Protocol Selections` section |
| Polling | automatic right after connecting (original behaviour — no poll controls in the UI), internal interval 1 s |
| Toolbar | two rows: file/format shortcuts (icon placeholders) + numbered point-type buttons `01`…`08` |
| Point types | 01 coil, 02 discrete input, 03 holding register, 04 input register |
| Writes | double-click cell → Write Register dialog; single coil (FC 05), single holding register (FC 06) |
| Setup menu | `Data Definition` / `Display Options ▸` / `Extended` / `Text Capture` / `Dbase Capture` / `Capture Off` / `Reset Ctrs` — verbatim original structure |
| Display Options | Show Data / Show Traffic, Binary / Hex / Unsigned Decimal, Integer / Long Integer / Floating Point / Double Float (each with an AB CD / DC BA / BA DC / CD AB byte-order cascade), Hex Addresses |
| Counters | Number of Polls, Valid Slave Responses + Reset Ctrs (status bar also keeps Tx/Rx — a documented replica extra) |
| Exit | dirty session → `Save changes to ModSca1?` Yes / No / Cancel |

## Project layout

```
samples/ModScanSharp/
├── App.axaml / App.axaml.cs / Program.cs   standalone Avalonia entry
├── Converters/       BoolToIntConverter, EqualityConverter
├── ViewModels/       ModScanViewModel
└── Views/            ModScanWindow, ConnectionDetailsWindow,
                      WriteRegisterWindow, SaveChangesWindow
```

Tests live in `tests/Transport.ModScanSim.Tests` (format conversion, address
base math, poll engine with fake transport, slave engine, and an end-to-end
loopback test proving slave edits are visible to master reads).

## Notes

- The master talks the real Transport codecs: `ModbusTcpMSpecCodec` over
  `TcpTransport`, `ModbusRtuMSpecCodec` over `ComTransport`.
- No WinTECH icons or bitmaps are included; the look is recreated with plain
  Avalonia styling.
