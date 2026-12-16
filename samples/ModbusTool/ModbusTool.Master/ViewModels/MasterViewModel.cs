using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using ModbusTool.Shared.Models;
using ModbusTool.Shared.Services;

namespace ModbusTool.Master.ViewModels
{

    public partial class MasterViewModel : ObservableObject
    {
        private readonly IModbusMaster _master;
        private readonly ILogger<MasterViewModel> _logger;
        private CancellationTokenSource? _pollCts;
        private readonly ushort[] _dataBuffer = new ushort[65600];
        private readonly bool[] _coilBuffer = new bool[65600];

        public MasterViewModel(IModbusMaster master, ILogger<MasterViewModel> logger)
        {
            _master = master;
            _logger = logger;

            _master.MessageSent += OnMessageSent;
            _master.MessageReceived += OnMessageReceived;

            DataTabViewModel initialTab = new()
            {
                TabName = "40001",
                StartAddress = 0,
                Size = 100,
                PointType = PointType.HoldingRegister
            };
            SubscribeToTabEvents(initialTab);
            DataTabs.Add(initialTab);
            SelectedTab = initialTab;
            SelectedTab.InitializeDataItems();
        }

        private void SubscribeToTabEvents(DataTabViewModel tab)
        {
            tab.RegisterValueChanged = (address, value) =>
            {
                if (address >= 0 && address < _dataBuffer.Length)
                {
                    _dataBuffer[address] = value;
                }
            };
            tab.CoilValueChanged = (address, value) =>
            {
                if (address >= 0 && address < _coilBuffer.Length)
                {
                    _coilBuffer[address] = value;
                }
            };
            tab.LastReadTypeChanged = _ =>
            {
                if (tab == SelectedTab)
                {
                    UpdateWriteButtonStates();
                }
            };
        }

        [ObservableProperty]
        private bool _isConnected;

        [ObservableProperty]
        private int _selectedModeIndex;

        [ObservableProperty]
        private string _host = "127.0.0.1";

        [ObservableProperty]
        private int _port = 502;

        [ObservableProperty]
        private string _comPort = "COM1";

        [ObservableProperty]
        private int _comPortIndex;

        [ObservableProperty]
        private int _baudRateIndex = 3;

        [ObservableProperty]
        private int _dataBitsIndex = 3;

        [ObservableProperty]
        private int _stopBitsIndex;

        [ObservableProperty]
        private int _parityIndex;

        [ObservableProperty]
        private int _selectedDisplayFormatIndex;

        [ObservableProperty]
        private byte _slaveId = 1;

        [ObservableProperty]
        private int _slaveDelay = 1;

        [ObservableProperty]
        private bool _isPolling;

        [ObservableProperty]
        private int _pollDelay = 2000;

        [ObservableProperty]
        private DataTabViewModel? _selectedTab;

        [ObservableProperty]
        private bool _isLogPaused;

        [ObservableProperty]
        private bool _canWriteCoil;

        [ObservableProperty]
        private bool _canWriteRegister;

        public ObservableCollection<DataTabViewModel> DataTabs { get; } = [];
        public ObservableCollection<LogEntry> CommunicationLog { get; } = [];

        public List<string> BaudRates { get; } = ["110", "300", "600", "1200", "2400", "4800", "9600", "19200", "38400", "57600", "115200"];
        public List<string> DataBitsOptions { get; } = ["5", "6", "7", "8"];
        public List<string> StopBitsOptions { get; } = ["1", "2"];
        public List<string> ParityOptions { get; } = ["None", "Odd", "Even", "Mark", "Space"];
        public List<string> ComPorts { get; } = GetAvailableComPorts();

        public bool IsTcpMode => SelectedModeIndex == 0;
        public bool IsAsciiMode => SelectedModeIndex == 1;
        public bool IsRtuMode => SelectedModeIndex == 2;
        public bool IsSerialMode => SelectedModeIndex is 1 or 2;

        partial void OnComPortIndexChanged(int value)
        {
            if (value >= 0 && value < ComPorts.Count)
            {
                ComPort = ComPorts[value];
            }
        }

        partial void OnIsPollingChanged(bool value)
        {
            if (value)
            {
                StartPollingInternal();
            }
            else
            {
                StopPollingInternal();
            }
        }

        partial void OnSelectedModeIndexChanged(int value)
        {
            OnPropertyChanged(nameof(IsTcpMode));
            OnPropertyChanged(nameof(IsAsciiMode));
            OnPropertyChanged(nameof(IsRtuMode));
            OnPropertyChanged(nameof(IsSerialMode));
        }

        partial void OnSelectedTabChanged(DataTabViewModel? value)
        {
            UpdateWriteButtonStates();
        }

        partial void OnIsConnectedChanged(bool value)
        {
            UpdateWriteButtonStates();
        }

        private void UpdateWriteButtonStates()
        {
            if (!IsConnected || SelectedTab is null)
            {
                CanWriteCoil = false;
                CanWriteRegister = false;
                return;
            }

            PointType? lastReadType = SelectedTab.LastReadType;
            CanWriteCoil = lastReadType == PointType.CoilStatus;
            CanWriteRegister = lastReadType == PointType.HoldingRegister;
        }

        partial void OnSelectedDisplayFormatIndexChanged(int value)
        {
            DisplayFormat format = (DisplayFormat)value;
            if (SelectedTab is not null)
            {
                SelectedTab.DisplayFormat = format;
                SelectedTab.RefreshDisplay();
            }
        }

        [RelayCommand]
        private async Task ConnectAsync()
        {
            if (IsConnected) return;

            try
            {
                ConnectionConfig config = BuildConfig();
                await _master.ConnectAsync(config);
                IsConnected = true;
                AddLogEntry($"Connected using {config.Mode} to {GetConnectionDescription()}");
            }
            catch (Exception ex)
            {
                AddLogEntry($"Connection failed: {ex.Message}");
                _logger.LogError(ex, "Connection failed");
            }
        }

        [RelayCommand]
        private async Task DisconnectAsync()
        {
            StopPolling();

            try
            {
                await _master.DisconnectAsync();
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Error during disconnect");
            }

            IsConnected = false;
            AddLogEntry("Disconnected");
        }

        [RelayCommand]
        private async Task ReadCoilsAsync()
        {
            if (!IsConnected || SelectedTab is null) return;

            try
            {
                if (SelectedTab.StartAddress + SelectedTab.Size > _coilBuffer.Length)
                {
                    AddLogEntry($"Read Coils error: Address range {SelectedTab.StartAddress}-{SelectedTab.StartAddress + SelectedTab.Size - 1} exceeds buffer size");
                    return;
                }

                bool[] values = await _master.ReadCoilsAsync(SlaveId, SelectedTab.StartAddress, SelectedTab.Size);
                for (int i = 0; i < values.Length; i++)
                {
                    _coilBuffer[SelectedTab.StartAddress + i] = values[i];
                }

                SelectedTab.UpdateBooleanData(values, _coilBuffer, SelectedTab.StartAddress, PointType.CoilStatus);
            }
            catch (Exception ex)
            {
                AddLogEntry($"Read Coils error: {ex.Message}");
            }
        }

        [RelayCommand]
        private async Task ReadDiscreteInputsAsync()
        {
            if (!IsConnected || SelectedTab is null) return;

            try
            {
                if (SelectedTab.StartAddress + SelectedTab.Size > _coilBuffer.Length)
                {
                    AddLogEntry($"Read Discrete Inputs error: Address range {SelectedTab.StartAddress}-{SelectedTab.StartAddress + SelectedTab.Size - 1} exceeds buffer size");
                    return;
                }

                bool[] values = await _master.ReadDiscreteInputsAsync(SlaveId, SelectedTab.StartAddress, SelectedTab.Size);
                for (int i = 0; i < values.Length; i++)
                {
                    _coilBuffer[SelectedTab.StartAddress + i] = values[i];
                }

                SelectedTab.UpdateBooleanData(values, _coilBuffer, SelectedTab.StartAddress, PointType.InputStatus);
            }
            catch (Exception ex)
            {
                AddLogEntry($"Read Discrete Inputs error: {ex.Message}");
            }
        }

        [RelayCommand]
        private async Task ReadHoldingRegistersAsync()
        {
            if (!IsConnected || SelectedTab is null) return;

            try
            {
                if (SelectedTab.StartAddress + SelectedTab.Size > _dataBuffer.Length)
                {
                    AddLogEntry($"Read Holding Registers error: Address range {SelectedTab.StartAddress}-{SelectedTab.StartAddress + SelectedTab.Size - 1} exceeds buffer size");
                    return;
                }

                ushort[] values = await _master.ReadHoldingRegistersAsync(SlaveId, SelectedTab.StartAddress, SelectedTab.Size);
                for (int i = 0; i < values.Length; i++)
                {
                    _dataBuffer[SelectedTab.StartAddress + i] = values[i];
                }

                SelectedTab.UpdateRegisterData(values, _dataBuffer, SelectedTab.StartAddress, PointType.HoldingRegister);
            }
            catch (Exception ex)
            {
                AddLogEntry($"Read Holding Registers error: {ex.Message}");
            }
        }

        [RelayCommand]
        private async Task ReadInputRegistersAsync()
        {
            if (!IsConnected || SelectedTab is null) return;

            try
            {
                if (SelectedTab.StartAddress + SelectedTab.Size > _dataBuffer.Length)
                {
                    AddLogEntry($"Read Input Registers error: Address range {SelectedTab.StartAddress}-{SelectedTab.StartAddress + SelectedTab.Size - 1} exceeds buffer size");
                    return;
                }

                ushort[] values = await _master.ReadInputRegistersAsync(SlaveId, SelectedTab.StartAddress, SelectedTab.Size);
                for (int i = 0; i < values.Length; i++)
                {
                    _dataBuffer[SelectedTab.StartAddress + i] = values[i];
                }

                SelectedTab.UpdateRegisterData(values, _dataBuffer, SelectedTab.StartAddress, PointType.InputRegister);
            }
            catch (Exception ex)
            {
                AddLogEntry($"Read Input Registers error: {ex.Message}");
            }
        }

        [RelayCommand]
        private async Task WriteSingleCoilAsync()
        {
            if (!IsConnected || SelectedTab is null || SelectedTab.DataItems.Count == 0) return;

            DataGridItem item = SelectedTab.DataItems[0];

            try
            {
                bool newValue = !item.BoolValue;
                await _master.WriteSingleCoilAsync(SlaveId, item.Address, newValue);

                item.BoolValue = newValue;
                item.FormattedValue = newValue ? "ON" : "OFF";

                if (item.Address >= 0 && item.Address < _coilBuffer.Length)
                {
                    _coilBuffer[item.Address] = newValue;
                }

                AddLogEntry($"Write Single Coil OK: address {item.Address} = {(newValue ? "ON" : "OFF")}");
            }
            catch (Exception ex)
            {
                AddLogEntry($"Write Single Coil error: {ex.Message}");
            }
        }

        [RelayCommand]
        private async Task WriteSingleRegisterAsync()
        {
            if (!IsConnected || SelectedTab is null || SelectedTab.DataItems.Count == 0) return;

            DataGridItem item = SelectedTab.DataItems[0];

            try
            {
                if (!DataTabViewModel.TryParseFormattedValue(item.FormattedValue, SelectedTab.DisplayFormat, out ushort newValue))
                {
                    AddLogEntry($"Write Single Register error: cannot parse '{item.FormattedValue}' as {SelectedTab.DisplayFormat}");
                    return;
                }

                await _master.WriteSingleRegisterAsync(SlaveId, item.Address, newValue);

                item.RawValue = newValue;
                item.FormattedValue = DataTabViewModel.FormatValueStatic(newValue, SelectedTab.DisplayFormat);

                if (item.Address >= 0 && item.Address < _dataBuffer.Length)
                {
                    _dataBuffer[item.Address] = newValue;
                }

                AddLogEntry($"Write Single Register OK: address {item.Address} = {newValue}");
            }
            catch (Exception ex)
            {
                AddLogEntry($"Write Single Register error: {ex.Message}");
            }
        }

        [RelayCommand]
        private async Task WriteMultipleCoilsAsync()
        {
            if (!IsConnected || SelectedTab is null) return;

            try
            {
                if (SelectedTab.StartAddress + SelectedTab.Size > _coilBuffer.Length)
                {
                    AddLogEntry($"Write Multiple Coils error: Address range {SelectedTab.StartAddress}-{SelectedTab.StartAddress + SelectedTab.Size - 1} exceeds buffer size");
                    return;
                }

                bool[] values = new bool[SelectedTab.Size];
                for (int i = 0; i < values.Length; i++)
                {
                    values[i] = _coilBuffer[SelectedTab.StartAddress + i];
                }

                await _master.WriteMultipleCoilsAsync(SlaveId, SelectedTab.StartAddress, values);
            }
            catch (Exception ex)
            {
                AddLogEntry($"Write Multiple Coils error: {ex.Message}");
            }
        }

        [RelayCommand]
        private async Task WriteMultipleRegistersAsync()
        {
            if (!IsConnected || SelectedTab is null) return;

            try
            {
                if (SelectedTab.StartAddress + SelectedTab.Size > _dataBuffer.Length)
                {
                    AddLogEntry($"Write Multiple Registers error: Address range {SelectedTab.StartAddress}-{SelectedTab.StartAddress + SelectedTab.Size - 1} exceeds buffer size");
                    return;
                }

                ushort[] values = new ushort[SelectedTab.Size];
                for (int i = 0; i < values.Length; i++)
                {
                    values[i] = _dataBuffer[SelectedTab.StartAddress + i];
                }

                await _master.WriteMultipleRegistersAsync(SlaveId, SelectedTab.StartAddress, values);
            }
            catch (Exception ex)
            {
                AddLogEntry($"Write Multiple Registers error: {ex.Message}");
            }
        }

        [RelayCommand]
        private void StartPolling()
        {
            IsPolling = true;
        }

        [RelayCommand]
        private void StopPolling()
        {
            IsPolling = false;
        }

        private void StartPollingInternal()
        {
            if (!IsConnected || _pollCts is not null) return;

            _pollCts = new CancellationTokenSource();
            _ = PollLoopAsync(_pollCts.Token);
        }

        private void StopPollingInternal()
        {
            _pollCts?.Cancel();
            _pollCts?.Dispose();
            _pollCts = null;
        }

        [RelayCommand]
        private void AddTab()
        {
            if (DataTabs.Count >= 20) return;

            DataTabViewModel newTab = new()
            {
                TabName = $"Address{DataTabs.Count + 1}",
                StartAddress = 0,
                Size = 100,
                PointType = PointType.HoldingRegister,
                DisplayFormat = (DisplayFormat)SelectedDisplayFormatIndex
            };

            SubscribeToTabEvents(newTab);
            DataTabs.Add(newTab);
            SelectedTab = newTab;
            newTab.InitializeDataItems();
        }

        [RelayCommand]
        private void CloseTab(DataTabViewModel? tab)
        {
            if (tab is null || DataTabs.Count <= 1) return;

            int index = DataTabs.IndexOf(tab);
            DataTabs.Remove(tab);

            if (SelectedTab == tab)
            {
                SelectedTab = DataTabs[Math.Min(index, DataTabs.Count - 1)];
            }
        }

        [RelayCommand]
        private void ToggleLogPause()
        {
            IsLogPaused = !IsLogPaused;
        }

        [RelayCommand]
        private void ClearLog()
        {
            CommunicationLog.Clear();
        }

        [RelayCommand]
        private void ImportData()
        {
        }

        [RelayCommand]
        private void ExportData()
        {
        }

        [RelayCommand]
        private void ApplyGridSettings()
        {
            SelectedTab?.InitializeDataItems();
        }

        [RelayCommand]
        private void ClearGrid()
        {
            SelectedTab?.DataItems.Clear();
        }

        private ConnectionConfig BuildConfig()
        {
            CommunicationMode mode = SelectedModeIndex switch
            {
                0 => CommunicationMode.Tcp,
                1 => CommunicationMode.Ascii,
                2 => CommunicationMode.Rtu,
                _ => CommunicationMode.Tcp
            };

            int[] baudValues = [110, 300, 600, 1200, 2400, 4800, 9600, 19200, 38400, 57600, 115200];
            int[] dataBitsValues = [5, 6, 7, 8];
            int[] stopBitsValues = [1, 2];
            string[] parityValues = ["None", "Odd", "Even", "Mark", "Space"];

            return new ConnectionConfig
            {
                Mode = mode,
                Host = Host,
                Port = Port,
                ComPort = ComPort,
                BaudRate = BaudRateIndex < baudValues.Length ? baudValues[BaudRateIndex] : 9600,
                DataBits = DataBitsIndex < dataBitsValues.Length ? dataBitsValues[DataBitsIndex] : 8,
                StopBits = StopBitsIndex < stopBitsValues.Length ? stopBitsValues[StopBitsIndex] : 1,
                Parity = ParityIndex < parityValues.Length ? parityValues[ParityIndex] : "None",
                SlaveId = SlaveId,
                SlaveDelay = SlaveDelay,
                PollIntervalMs = PollDelay
            };
        }

        private string GetConnectionDescription()
        {
            return SelectedModeIndex switch
            {
                0 => $"{Host}:{Port}",
                1 => $"{ComPort} @ {BaudRates[BaudRateIndex]} (ASCII)",
                2 => $"{ComPort} @ {BaudRates[BaudRateIndex]} (RTU)",
                _ => $"{Host}:{Port}"
            };
        }

        private async Task PollLoopAsync(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested && IsConnected)
            {
                try
                {
                    await PollOnceAsync(ct);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (Exception ex)
                {
                    AddLogEntry($"Poll error: {ex.Message}");
                    _logger.LogWarning(ex, "Poll error");
                }

                try
                {
                    await Task.Delay(PollDelay, ct);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }

            Dispatcher.UIThread.Post(() => IsPolling = false);
        }

        private async Task PollOnceAsync(CancellationToken ct)
        {
            if (!IsConnected || SelectedTab is null) return;

            bool isBoolean = SelectedTab.PointType is PointType.CoilStatus or PointType.InputStatus;

            if (isBoolean)
            {
                if (SelectedTab.StartAddress + SelectedTab.Size > _coilBuffer.Length)
                {
                    return;
                }

                bool[] values;
                if (SelectedTab.PointType == PointType.CoilStatus)
                {
                    values = await _master.ReadCoilsAsync(SlaveId, SelectedTab.StartAddress, SelectedTab.Size, ct);
                }
                else
                {
                    values = await _master.ReadDiscreteInputsAsync(SlaveId, SelectedTab.StartAddress, SelectedTab.Size, ct);
                }

                for (int i = 0; i < values.Length; i++)
                {
                    _coilBuffer[SelectedTab.StartAddress + i] = values[i];
                }

                SelectedTab.UpdateBooleanData(values, _coilBuffer, SelectedTab.StartAddress, SelectedTab.PointType);
            }
            else
            {
                if (SelectedTab.StartAddress + SelectedTab.Size > _dataBuffer.Length)
                {
                    return;
                }

                ushort[] values;
                if (SelectedTab.PointType == PointType.HoldingRegister)
                {
                    values = await _master.ReadHoldingRegistersAsync(SlaveId, SelectedTab.StartAddress, SelectedTab.Size, ct);
                }
                else
                {
                    values = await _master.ReadInputRegistersAsync(SlaveId, SelectedTab.StartAddress, SelectedTab.Size, ct);
                }

                for (int i = 0; i < values.Length; i++)
                {
                    _dataBuffer[SelectedTab.StartAddress + i] = values[i];
                }

                SelectedTab.UpdateRegisterData(values, _dataBuffer, SelectedTab.StartAddress, SelectedTab.PointType);
            }
        }

        private void OnMessageSent(object? sender, MessageEventArgs e)
        {
            string hex = BitConverter.ToString(e.RawBytes).Replace("-", " ");
            AddLogEntry($"{e.Timestamp:HH:mm:ss} TX: {hex}");
        }

        private void OnMessageReceived(object? sender, MessageEventArgs e)
        {
            string hex = BitConverter.ToString(e.RawBytes).Replace("-", " ");
            AddLogEntry($"{e.Timestamp:HH:mm:ss} RX: {hex}");
        }

        private void AddLogEntry(string message)
        {
            Dispatcher.UIThread.Post(() =>
            {
                if (IsLogPaused) return;

                CommunicationLog.Add(new LogEntry { Message = message });
                if (CommunicationLog.Count > 1000)
                {
                    CommunicationLog.RemoveAt(0);
                }
            });
        }

        private static List<string> GetAvailableComPorts()
        {
            try
            {
                string[] ports = System.IO.Ports.SerialPort.GetPortNames();
                return ports.Length > 0 ? [.. ports] : ["COM1", "COM2", "COM3", "COM4"];
            }
            catch
            {
                return ["COM1", "COM2", "COM3", "COM4"];
            }
        }
    }

    public partial class DataTabViewModel : ObservableObject
    {
        [ObservableProperty]
        private string _tabName = "Address";

        [ObservableProperty]
        private int _startAddress;

        [ObservableProperty]
        private int _size = 100;

        [ObservableProperty]
        private PointType _pointType = PointType.HoldingRegister;

        [ObservableProperty]
        private DisplayFormat _displayFormat = DisplayFormat.Integer;

        [ObservableProperty]
        private bool _addressExtending;

        private PointType? _lastReadType;
        private ushort[]? _lastRegisterValues;

        public PointType? LastReadType => _lastReadType;

        public Action<PointType?>? LastReadTypeChanged { get; set; }

        public ObservableCollection<DataGridItem> DataItems { get; } = [];

        public string DisplayStartAddress
        {
            get => FormatAddress(StartAddress, PointType, AddressExtending);
            set
            {
                if (TryParseDisplayAddress(value, PointType, out int address))
                {
                    StartAddress = address;
                }
            }
        }

        partial void OnStartAddressChanged(int value)
        {
            OnPropertyChanged(nameof(DisplayStartAddress));
        }

        partial void OnPointTypeChanged(PointType value)
        {
            OnPropertyChanged(nameof(DisplayStartAddress));
        }

        partial void OnAddressExtendingChanged(bool value)
        {
            ReformatAddresses();
            OnPropertyChanged(nameof(DisplayStartAddress));
        }

        private static string FormatAddress(int address, PointType pointType, bool addressExtending)
        {
            string prefix = pointType switch
            {
                PointType.HoldingRegister => "4",
                PointType.InputRegister => "3",
                PointType.CoilStatus => "0",
                PointType.InputStatus => "1",
                _ => ""
            };

            int digits = pointType switch
            {
                PointType.HoldingRegister or PointType.InputRegister => addressExtending ? 5 : 4,
                PointType.CoilStatus or PointType.InputStatus => addressExtending ? 5 : 4,
                _ => 0
            };

            return prefix + (address + 1).ToString("D" + digits);
        }

        private static bool TryParseDisplayAddress(string displayAddress, PointType pointType, out int address)
        {
            address = 0;
            if (string.IsNullOrWhiteSpace(displayAddress))
            {
                return false;
            }

            string expectedPrefix = pointType switch
            {
                PointType.HoldingRegister => "4",
                PointType.InputRegister => "3",
                PointType.CoilStatus => "0",
                PointType.InputStatus => "1",
                _ => ""
            };

            string numberPart = displayAddress.Trim();
            if (!string.IsNullOrEmpty(expectedPrefix) && numberPart.StartsWith(expectedPrefix))
            {
                numberPart = numberPart[expectedPrefix.Length..];
            }

            if (int.TryParse(numberPart, out int modbusAddress))
            {
                address = modbusAddress - 1;
                return address >= 0;
            }

            return false;
        }

        private void ReformatAddresses()
        {
            Dispatcher.UIThread.Post(() =>
            {
                foreach (DataGridItem item in DataItems)
                {
                    item.DisplayAddress = _lastReadType.HasValue
                        ? FormatAddress(item.Address, _lastReadType.Value, AddressExtending)
                        : item.Address.ToString();
                }

                if (DataItems.Count > 0)
                {
                    TabName = DataItems[0].DisplayAddress;
                }
            });
        }

        public Action<int, ushort>? RegisterValueChanged { get; set; }
        public Action<int, bool>? CoilValueChanged { get; set; }

        public void InitializeDataItems()
        {
            Dispatcher.UIThread.Post(() =>
            {
                DataItems.Clear();
                bool isLed = DisplayFormat == DisplayFormat.LED;
                bool isFloatReverse = DisplayFormat == DisplayFormat.FloatReverse;

                for (int i = 0; i < Size; i++)
                {
                    int address = StartAddress + i;
                    string displayAddress = _lastReadType.HasValue
                        ? FormatAddress(address, _lastReadType.Value, AddressExtending)
                        : address.ToString();

                    DataGridItem item = new()
                    {
                        Address = address,
                        DisplayAddress = displayAddress,
                        RawValue = 0,
                        FormattedValue = FormatValueStatic(0, DisplayFormat),
                        IsBoolean = false,
                        IsLedMode = isLed,
                        IsVisible = true,
                        IsContentVisible = !isFloatReverse || (i % 2 == 0)
                    };
                    item.FormattedValueChanged = OnItemFormattedValueChanged;
                    DataItems.Add(item);
                }

                if (DataItems.Count > 0)
                {
                    TabName = DataItems[0].DisplayAddress;
                }
            });
        }

        private void OnItemFormattedValueChanged(DataGridItem item)
        {
            if (item.IsBoolean)
            {
                bool newValue = item.FormattedValue.Equals("ON", StringComparison.OrdinalIgnoreCase)
                    || item.FormattedValue == "1"
                    || item.FormattedValue.Equals("true", StringComparison.OrdinalIgnoreCase);
                item.BoolValue = newValue;
                CoilValueChanged?.Invoke(item.Address, newValue);
            }
            else if (DisplayFormat == DisplayFormat.FloatReverse)
            {
                // FloatReverse: parse float and update two registers
                if (float.TryParse(item.FormattedValue, out float floatValue))
                {
                    byte[] bytes = BitConverter.GetBytes(floatValue);
                    // Reverse of FormatFloatReverse:
                    // bytes[0], bytes[1] -> word2 (odd address)
                    // bytes[2], bytes[3] -> word1 (even address)
                    ushort word1 = (ushort)((bytes[3] << 8) | bytes[2]); // Even address (current item)
                    ushort word2 = (ushort)((bytes[1] << 8) | bytes[0]); // Odd address (next item)

                    item.RawValue = word1;
                    RegisterValueChanged?.Invoke(item.Address, word1);

                    // Update the next item (odd address) if it exists
                    int index = DataItems.IndexOf(item);
                    if (index >= 0 && index + 1 < DataItems.Count)
                    {
                        DataGridItem nextItem = DataItems[index + 1];
                        nextItem.RawValue = word2;
                        RegisterValueChanged?.Invoke(nextItem.Address, word2);
                    }
                }
            }
            else
            {
                if (TryParseFormattedValue(item.FormattedValue, DisplayFormat, out ushort parsedValue))
                {
                    item.RawValue = parsedValue;
                    RegisterValueChanged?.Invoke(item.Address, parsedValue);
                }
            }
        }

        public void UpdateRegisterData(ushort[] values, ushort[] buffer, int baseAddress, PointType readType)
        {
            Dispatcher.UIThread.Post(() =>
            {
                _lastReadType = readType;
                _lastRegisterValues = values;
                LastReadTypeChanged?.Invoke(readType);
                DataItems.Clear();
                bool isLed = DisplayFormat == DisplayFormat.LED;
                bool isFloatReverse = DisplayFormat == DisplayFormat.FloatReverse;

                for (int i = 0; i < values.Length; i++)
                {
                    int address = baseAddress + i;
                    string displayAddress = FormatAddress(address, readType, AddressExtending);
                    string formattedValue = isFloatReverse
                        ? (i % 2 == 0 && i + 1 < values.Length
                            ? FormatFloatReverse(values[i], values[i + 1])
                            : "0.000")
                        : FormatValueStatic(values[i], DisplayFormat);

                    DataGridItem item = new()
                    {
                        Address = address,
                        DisplayAddress = displayAddress,
                        RawValue = values[i],
                        FormattedValue = formattedValue,
                        IsBoolean = false,
                        IsLedMode = isLed,
                        IsVisible = true,
                        IsContentVisible = !isFloatReverse || (i % 2 == 0)
                    };
                    item.FormattedValueChanged = OnItemFormattedValueChanged;
                    DataItems.Add(item);
                }

                if (DataItems.Count > 0)
                {
                    TabName = DataItems[0].DisplayAddress;
                }
            });
        }

        public void UpdateBooleanData(bool[] values, bool[] buffer, int baseAddress, PointType readType)
        {
            Dispatcher.UIThread.Post(() =>
            {
                _lastReadType = readType;
                LastReadTypeChanged?.Invoke(readType);
                DataItems.Clear();

                for (int i = 0; i < values.Length; i++)
                {
                    int address = baseAddress + i;
                    string displayAddress = FormatAddress(address, readType, AddressExtending);

                    DataGridItem item = new()
                    {
                        Address = address,
                        DisplayAddress = displayAddress,
                        BoolValue = values[i],
                        FormattedValue = values[i] ? "ON" : "OFF",
                        IsBoolean = true
                    };
                    item.FormattedValueChanged = OnItemFormattedValueChanged;
                    DataItems.Add(item);
                }

                if (DataItems.Count > 0)
                {
                    TabName = DataItems[0].DisplayAddress;
                }
            });
        }

        public void RefreshDisplay()
        {
            List<DataGridItem> items = new(DataItems);
            DataItems.Clear();
            bool isLed = DisplayFormat == DisplayFormat.LED;
            bool isFloatReverse = DisplayFormat == DisplayFormat.FloatReverse;

            if (isFloatReverse && _lastRegisterValues != null)
            {
                // Rebuild from raw register data
                int baseAddress = items.Count > 0 ? items[0].Address : StartAddress;
                for (int i = 0; i < _lastRegisterValues.Length; i++)
                {
                    int address = baseAddress + i;
                    string displayAddress = _lastReadType.HasValue
                        ? FormatAddress(address, _lastReadType.Value, AddressExtending)
                        : address.ToString();

                    ushort word1 = _lastRegisterValues[i];
                    ushort word2 = (i + 1 < _lastRegisterValues.Length) ? _lastRegisterValues[i + 1] : (ushort)0;
                    string formattedValue = (i % 2 == 0) ? FormatFloatReverse(word1, word2) : "";

                    DataGridItem item = new()
                    {
                        Address = address,
                        DisplayAddress = displayAddress,
                        RawValue = word1,
                        FormattedValue = formattedValue,
                        IsBoolean = false,
                        IsLedMode = isLed,
                        IsVisible = true,
                        IsContentVisible = (i % 2 == 0)
                    };
                    item.FormattedValueChanged = OnItemFormattedValueChanged;
                    DataItems.Add(item);
                }
            }
            else if (isFloatReverse && _lastRegisterValues == null)
            {
                // No data yet, initialize with IsContentVisible
                for (int i = 0; i < Size; i++)
                {
                    int address = StartAddress + i;
                    string displayAddress = _lastReadType.HasValue
                        ? FormatAddress(address, _lastReadType.Value, AddressExtending)
                        : address.ToString();

                    DataGridItem item = new()
                    {
                        Address = address,
                        DisplayAddress = displayAddress,
                        RawValue = 0,
                        FormattedValue = (i % 2 == 0) ? FormatFloatReverse(0, 0) : "",
                        IsBoolean = false,
                        IsLedMode = isLed,
                        IsVisible = true,
                        IsContentVisible = (i % 2 == 0)
                    };
                    item.FormattedValueChanged = OnItemFormattedValueChanged;
                    DataItems.Add(item);
                }
            }
            else
            {
                // Non-FloatReverse mode: all items visible
                for (int i = 0; i < items.Count; i++)
                {
                    DataGridItem item = items[i];
                    item.IsLedMode = isLed;
                    item.IsVisible = true;
                    item.IsContentVisible = true;

                    if (!item.IsBoolean)
                    {
                        item.FormattedValue = FormatValueStatic(item.RawValue, DisplayFormat);
                    }

                    DataItems.Add(item);
                }
            }
        }

        public static string FormatValueStatic(ushort value, DisplayFormat format)
        {
            return format switch
            {
                DisplayFormat.Integer => ((short)value).ToString(),
                DisplayFormat.Hex => $"0x{value:X4}",
                DisplayFormat.Binary => Convert.ToString(value, 2).PadLeft(16, '0'),
                DisplayFormat.LED => ((short)value).ToString(),
                DisplayFormat.FloatReverse => ((short)value).ToString(),
                _ => ((short)value).ToString()
            };
        }

        public static string FormatValueStatic(ushort[] values, int index, DisplayFormat format)
        {
            if (format == DisplayFormat.FloatReverse && index + 1 < values.Length)
            {
                return FormatFloatReverse(values[index], values[index + 1]);
            }
            return FormatValueStatic(values[index], format);
        }

        private static string FormatFloatReverse(ushort word1, ushort word2)
        {
            // FloatReverse: combine two 16-bit registers into 32-bit float
            // Word order: word1 is high word, word2 is low word (reversed from normal)
            byte[] bytes = new byte[4];
            bytes[0] = (byte)(word2 & 0xFF);        // Low byte of word2
            bytes[1] = (byte)((word2 >> 8) & 0xFF); // High byte of word2
            bytes[2] = (byte)(word1 & 0xFF);        // Low byte of word1
            bytes[3] = (byte)((word1 >> 8) & 0xFF); // High byte of word1

            float value = BitConverter.ToSingle(bytes, 0);
            return value.ToString("F3");  // 3 decimal places
        }

        public static bool TryParseFormattedValue(string text, DisplayFormat format, out ushort result)
        {
            result = 0;
            if (string.IsNullOrWhiteSpace(text))
            {
                return false;
            }

            try
            {
                switch (format)
                {
                    case DisplayFormat.Hex:
                        string hex = text.Trim();
                        if (hex.StartsWith("0x", StringComparison.OrdinalIgnoreCase) || hex.StartsWith("0X"))
                        {
                            hex = hex[2..];
                        }

                        return ushort.TryParse(hex, System.Globalization.NumberStyles.HexNumber, null, out result);

                    case DisplayFormat.Binary:
                        string bin = text.Trim();
                        if (bin.Length > 16)
                        {
                            return false;
                        }

                        int binValue = Convert.ToInt32(bin, 2);
                        if (binValue < 0 || binValue > ushort.MaxValue)
                        {
                            return false;
                        }

                        result = (ushort)binValue;
                        return true;

                    case DisplayFormat.Integer:
                    case DisplayFormat.LED:
                    case DisplayFormat.FloatReverse:
                    default:
                        if (short.TryParse(text, out short signedValue))
                        {
                            result = (ushort)signedValue;
                            return true;
                        }

                        return ushort.TryParse(text, out result);
                }
            }
            catch
            {
                return false;
            }
        }
    }

    public class DataGridItem : ObservableObject
    {
        public int Address { get; set; }

        private string _displayAddress = string.Empty;
        public string DisplayAddress
        {
            get => _displayAddress;
            set => SetProperty(ref _displayAddress, value);
        }

        private ushort _rawValue;
        public ushort RawValue
        {
            get => _rawValue;
            set
            {
                if (SetProperty(ref _rawValue, value))
                {
                    ValueChanged?.Invoke(this);
                }
            }
        }

        private bool _boolValue;
        public bool BoolValue
        {
            get => _boolValue;
            set
            {
                if (SetProperty(ref _boolValue, value))
                {
                    ValueChanged?.Invoke(this);
                }
            }
        }

        public bool IsBoolean { get; set; }

        private bool _isLedMode;
        public bool IsLedMode
        {
            get => _isLedMode;
            set => SetProperty(ref _isLedMode, value);
        }

        private bool _isVisible = true;
        public bool IsVisible
        {
            get => _isVisible;
            set => SetProperty(ref _isVisible, value);
        }

        private bool _isContentVisible = true;
        public bool IsContentVisible
        {
            get => _isContentVisible;
            set => SetProperty(ref _isContentVisible, value);
        }

        private string _formattedValue = string.Empty;
        public string FormattedValue
        {
            get => _formattedValue;
            set
            {
                if (SetProperty(ref _formattedValue, value))
                {
                    FormattedValueChanged?.Invoke(this);
                }
            }
        }

        public Action<DataGridItem>? ValueChanged { get; set; }
        public Action<DataGridItem>? FormattedValueChanged { get; set; }
    }

    public class LogEntry
    {
        public string Message { get; set; } = string.Empty;
    }
}
