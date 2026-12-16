using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using ModbusTool.Shared.Models;
using ModbusTool.Shared.Services;
using Transport.Modbus.Server;

namespace ModbusTool.Slave.ViewModels
{

    public partial class SlaveViewModel : ObservableObject
    {
        private readonly IModbusSlave _slave;
        private readonly ILogger<SlaveViewModel> _logger;

        public SlaveViewModel(IModbusSlave slave, ILogger<SlaveViewModel> logger)
        {
            _slave = slave;
            _logger = logger;

            _slave.RequestReceived += OnRequestReceived;
            _slave.ResponseSent += OnResponseSent;
            _slave.ClientConnected += OnClientConnected;
            _slave.ClientDisconnected += OnClientDisconnected;

            SlaveDataTabViewModel initialTab = new()
            {
                TabName = "0",
                StartAddress = 0,
                Size = 100,
                PointType = PointType.HoldingRegister
            };
            SubscribeToTabEvents(initialTab);
            DataTabs.Add(initialTab);
            SelectedTab = initialTab;
            SelectedTab.InitializeDataItemsRaw();
        }

        private void SubscribeToTabEvents(SlaveDataTabViewModel tab)
        {
            tab.RegisterValueChanged = (address, value) =>
            {
                _slave.DataStore.WriteHoldingRegister(address, value);
            };
            tab.CoilValueChanged = (address, value) =>
            {
                _slave.DataStore.WriteCoil(address, value);
            };
        }

        [ObservableProperty]
        private bool _isRunning;

        [ObservableProperty]
        private int _selectedModeIndex;

        [ObservableProperty]
        private int _port = 502;

        [ObservableProperty]
        private string _comPort = "COM1";

        [ObservableProperty]
        private int _comPortIndex;

        [ObservableProperty]
        private int _baudRateIndex = 6;

        [ObservableProperty]
        private int _dataBitsIndex = 3;

        [ObservableProperty]
        private int _stopBitsIndex;

        [ObservableProperty]
        private int _parityIndex;

        [ObservableProperty]
        private byte _unitId = 1;

        [ObservableProperty]
        private int _slaveDelay = 1;

        [ObservableProperty]
        private int _selectedDisplayFormatIndex;

        [ObservableProperty]
        private SlaveDataTabViewModel? _selectedTab;

        [ObservableProperty]
        private bool _isLogPaused;

        [ObservableProperty]
        private int _connectedClients;

        [ObservableProperty]
        private int _totalRequests;

        [ObservableProperty]
        private int _totalErrors;

        public ObservableCollection<SlaveDataTabViewModel> DataTabs { get; } = [];
        public ObservableCollection<SlaveLogEntry> CommunicationLog { get; } = [];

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

        partial void OnSelectedModeIndexChanged(int value)
        {
            OnPropertyChanged(nameof(IsTcpMode));
            OnPropertyChanged(nameof(IsAsciiMode));
            OnPropertyChanged(nameof(IsRtuMode));
            OnPropertyChanged(nameof(IsSerialMode));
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
        private async Task ListenAsync()
        {
            if (IsRunning) return;

            try
            {
                switch (SelectedModeIndex)
                {
                    case 0:
                        await _slave.StartTcpAsync(Port);
                        break;
                    case 1:
                        int baudAscii = GetBaudRate();
                        await _slave.StartAsciiAsync(ComPort, baudAscii, UnitId);
                        break;
                    case 2:
                        int baudRtu = GetBaudRate();
                        await _slave.StartRtuAsync(ComPort, baudRtu, UnitId);
                        break;
                }

                IsRunning = true;
                AddLogEntry($"Listening on {GetConnectionDescription()}");
            }
            catch (Exception ex)
            {
                AddLogEntry($"Failed to start: {ex.Message}");
                _logger.LogError(ex, "Failed to start server");
            }
        }

        [RelayCommand]
        private async Task DisconnectAsync()
        {
            try
            {
                await _slave.StopAsync();
                IsRunning = false;
                ConnectedClients = 0;
                AddLogEntry("Disconnected");
            }
            catch (Exception ex)
            {
                AddLogEntry($"Failed to stop: {ex.Message}");
                _logger.LogError(ex, "Failed to stop server");
            }
        }

        [RelayCommand]
        private void AddTab()
        {
            if (DataTabs.Count >= 20) return;

            SlaveDataTabViewModel newTab = new()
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
            newTab.InitializeDataItemsRaw();
        }

        [RelayCommand]
        private void CloseTab(SlaveDataTabViewModel? tab)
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
            SelectedTab?.ReinitializeDataItems();
        }

        [RelayCommand]
        private void ClearGrid()
        {
            SelectedTab?.DataItems.Clear();
        }

        [RelayCommand]
        private void ShowCoil()
        {
            if (SelectedTab is null) return;
            SelectedTab.PointType = PointType.CoilStatus;
            SelectedTab.InitializeDataItems();
        }

        [RelayCommand]
        private void ShowDiscrete()
        {
            if (SelectedTab is null) return;
            SelectedTab.PointType = PointType.InputStatus;
            SelectedTab.InitializeDataItems();
        }

        [RelayCommand]
        private void ShowHoldingRegister()
        {
            if (SelectedTab is null) return;
            SelectedTab.PointType = PointType.HoldingRegister;
            SelectedTab.InitializeDataItems();
        }

        [RelayCommand]
        private void ShowInputRegister()
        {
            if (SelectedTab is null) return;
            SelectedTab.PointType = PointType.InputRegister;
            SelectedTab.InitializeDataItems();
        }

        private int GetBaudRate()
        {
            int[] baudValues = [110, 300, 600, 1200, 2400, 4800, 9600, 19200, 38400, 57600, 115200];
            return BaudRateIndex < baudValues.Length ? baudValues[BaudRateIndex] : 9600;
        }

        private string GetConnectionDescription()
        {
            return SelectedModeIndex switch
            {
                0 => $"TCP port {Port}",
                1 => $"{ComPort} @ {BaudRates[BaudRateIndex]} (ASCII)",
                2 => $"{ComPort} @ {BaudRates[BaudRateIndex]} (RTU)",
                _ => $"TCP port {Port}"
            };
        }

        private void OnRequestReceived(object? sender, ModbusRequestEventArgs e)
        {
            Dispatcher.UIThread.Post(() =>
            {
                TotalRequests = _slave.TotalRequests;
                string hex = BitConverter.ToString(e.RawBytes).Replace("-", " ");
                AddLogEntry($"{e.Timestamp:HH:mm:ss} RX: {hex}");
            });
        }

        private void OnResponseSent(object? sender, ModbusResponseEventArgs e)
        {
            Dispatcher.UIThread.Post(() =>
            {
                TotalErrors = _slave.TotalErrors;
                string hex = BitConverter.ToString(e.RawBytes).Replace("-", " ");
                string prefix = e.IsError ? "ERR" : "TX";
                AddLogEntry($"{e.Timestamp:HH:mm:ss} {prefix}: {hex}");
            });
        }

        private void OnClientConnected(object? sender, ClientConnectionEventArgs e)
        {
            Dispatcher.UIThread.Post(() =>
            {
                ConnectedClients = _slave.ConnectedClients;
                AddLogEntry($"Client connected: {e.ClientId}");
            });
        }

        private void OnClientDisconnected(object? sender, ClientConnectionEventArgs e)
        {
            Dispatcher.UIThread.Post(() =>
            {
                ConnectedClients = _slave.ConnectedClients;
                AddLogEntry($"Client disconnected: {e.ClientId}");
            });
        }

        private void AddLogEntry(string message)
        {
            Dispatcher.UIThread.Post(() =>
            {
                if (IsLogPaused) return;

                CommunicationLog.Add(new SlaveLogEntry { Message = message });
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

    public partial class SlaveDataTabViewModel : ObservableObject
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

        public ObservableCollection<SlaveDataGridItem> DataItems { get; } = [];

        public Action<int, ushort>? RegisterValueChanged { get; set; }
        public Action<int, bool>? CoilValueChanged { get; set; }

        partial void OnAddressExtendingChanged(bool value)
        {
            ReformatAddresses();
        }

        private void OnItemFormattedValueChanged(SlaveDataGridItem item)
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
                        SlaveDataGridItem nextItem = DataItems[index + 1];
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

        private static bool TryParseFormattedValue(string text, DisplayFormat format, out ushort result)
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

        private string FormatAddress(int address)
        {
            if (_lastReadType is null)
            {
                return address.ToString();
            }

            string prefix = _lastReadType switch
            {
                PointType.HoldingRegister => "4",
                PointType.InputRegister => "3",
                PointType.CoilStatus => "0",
                PointType.InputStatus => "1",
                _ => ""
            };

            int digits = _lastReadType switch
            {
                PointType.HoldingRegister or PointType.InputRegister => AddressExtending ? 5 : 4,
                PointType.CoilStatus or PointType.InputStatus => AddressExtending ? 5 : 4,
                _ => 0
            };

            return prefix + (address + 1).ToString("D" + digits);
        }

        private void ReformatAddresses()
        {
            Dispatcher.UIThread.Post(() =>
            {
                foreach (SlaveDataGridItem item in DataItems)
                {
                    item.DisplayAddress = FormatAddress(item.Address);
                }

                if (DataItems.Count > 0)
                {
                    TabName = DataItems[0].DisplayAddress;
                }
            });
        }

        public void RefreshDisplay()
        {
            List<SlaveDataGridItem> items = new(DataItems);
            DataItems.Clear();
            bool isLed = DisplayFormat == DisplayFormat.LED;
            bool isFloatReverse = DisplayFormat == DisplayFormat.FloatReverse;

            if (isFloatReverse)
            {
                // FloatReverse: show all addresses, but hide odd ones via IsContentVisible
                for (int i = 0; i < items.Count; i++)
                {
                    SlaveDataGridItem item = items[i];
                    item.IsLedMode = isLed;
                    item.IsVisible = true;
                    item.IsContentVisible = (i % 2 == 0);

                    if (!item.IsBoolean)
                    {
                        if (i % 2 == 0 && i + 1 < items.Count)
                        {
                            item.FormattedValue = FormatFloatReverse(item.RawValue, items[i + 1].RawValue);
                        }
                        else
                        {
                            item.FormattedValue = "";
                        }
                    }

                    DataItems.Add(item);
                }
            }
            else
            {
                // Non-FloatReverse: show all addresses with content
                for (int i = 0; i < items.Count; i++)
                {
                    SlaveDataGridItem item = items[i];
                    item.IsLedMode = isLed;
                    item.IsVisible = true;
                    item.IsContentVisible = true;

                    if (!item.IsBoolean)
                    {
                        item.FormattedValue = FormatValue(item.RawValue, DisplayFormat);
                    }

                    DataItems.Add(item);
                }
            }
        }

        public void InitializeData(ushort[] buffer, int baseAddress, int count, PointType readType)
        {
            Dispatcher.UIThread.Post(() =>
            {
                _lastReadType = readType;
                DataItems.Clear();
                bool isLed = DisplayFormat == DisplayFormat.LED;
                bool isFloatReverse = DisplayFormat == DisplayFormat.FloatReverse;

                for (int i = 0; i < count; i++)
                {
                    int address = baseAddress + i;
                    string displayAddress = FormatAddress(address);
                    ushort value = address < buffer.Length ? buffer[address] : (ushort)0;

                    string formattedValue;
                    if (isFloatReverse)
                    {
                        if (i % 2 == 0 && i + 1 < count)
                        {
                            ushort word2 = (baseAddress + i + 1 < buffer.Length) ? buffer[baseAddress + i + 1] : (ushort)0;
                            formattedValue = FormatFloatReverse(value, word2);
                        }
                        else
                        {
                            formattedValue = "";
                        }
                    }
                    else
                    {
                        formattedValue = FormatValue(value, DisplayFormat);
                    }

                    SlaveDataGridItem item = new()
                    {
                        Address = address,
                        DisplayAddress = displayAddress,
                        RawValue = value,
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

        public void InitializeDataItems()
        {
            Dispatcher.UIThread.Post(() =>
            {
                _lastReadType = PointType;
                DataItems.Clear();
                bool isLed = DisplayFormat == DisplayFormat.LED;
                bool isFloatReverse = DisplayFormat == DisplayFormat.FloatReverse;

                bool isBoolean = PointType is PointType.CoilStatus or PointType.InputStatus;

                for (int i = 0; i < Size; i++)
                {
                    int address = StartAddress + i;
                    string displayAddress = FormatAddress(address);

                    SlaveDataGridItem item;
                    if (isBoolean)
                    {
                        item = new SlaveDataGridItem
                        {
                            Address = address,
                            DisplayAddress = displayAddress,
                            BoolValue = false,
                            FormattedValue = "OFF",
                            IsBoolean = true,
                            IsLedMode = isLed,
                            IsVisible = true,
                            IsContentVisible = !isFloatReverse || (i % 2 == 0)
                        };
                    }
                    else
                    {
                        string formattedValue = isFloatReverse
                            ? ((i % 2 == 0) ? FormatFloatReverse(0, 0) : "")
                            : FormatValue(0, DisplayFormat);

                        item = new SlaveDataGridItem
                        {
                            Address = address,
                            DisplayAddress = displayAddress,
                            RawValue = 0,
                            FormattedValue = formattedValue,
                            IsBoolean = false,
                            IsLedMode = isLed,
                            IsVisible = true,
                            IsContentVisible = !isFloatReverse || (i % 2 == 0)
                        };
                    }
                    item.FormattedValueChanged = OnItemFormattedValueChanged;
                    DataItems.Add(item);
                }

                TabName = DataItems.Count > 0 ? DataItems[0].DisplayAddress : StartAddress.ToString();
            });
        }

        public void InitializeDataItemsRaw()
        {
            Dispatcher.UIThread.Post(() =>
            {
                _lastReadType = null;
                DataItems.Clear();
                bool isLed = DisplayFormat == DisplayFormat.LED;
                bool isFloatReverse = DisplayFormat == DisplayFormat.FloatReverse;

                for (int i = 0; i < Size; i++)
                {
                    int address = StartAddress + i;

                    string formattedValue = isFloatReverse
                        ? ((i % 2 == 0) ? FormatFloatReverse(0, 0) : "")
                        : FormatValue(0, DisplayFormat);

                    SlaveDataGridItem item = new()
                    {
                        Address = address,
                        DisplayAddress = address.ToString(),
                        RawValue = 0,
                        FormattedValue = formattedValue,
                        IsBoolean = false,
                        IsLedMode = isLed,
                        IsVisible = true,
                        IsContentVisible = !isFloatReverse || (i % 2 == 0)
                    };
                    item.FormattedValueChanged = OnItemFormattedValueChanged;
                    DataItems.Add(item);
                }

                TabName = DataItems.Count > 0 ? DataItems[0].DisplayAddress : StartAddress.ToString();
            });
        }

        public void ReinitializeDataItems()
        {
            if (_lastReadType is null)
            {
                InitializeDataItemsRaw();
            }
            else
            {
                InitializeDataItems();
            }
        }

        private static string FormatValue(ushort value, DisplayFormat format)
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

        private static string FormatValue(ushort[] values, int index, DisplayFormat format)
        {
            if (format == DisplayFormat.FloatReverse && index + 1 < values.Length)
            {
                return FormatFloatReverse(values[index], values[index + 1]);
            }
            return FormatValue(values[index], format);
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
    }

    public class SlaveDataGridItem : ObservableObject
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

        public Action<SlaveDataGridItem>? ValueChanged { get; set; }
        public Action<SlaveDataGridItem>? FormattedValueChanged { get; set; }
    }

    public class SlaveLogEntry
    {
        public string Message { get; set; } = string.Empty;
    }
}
