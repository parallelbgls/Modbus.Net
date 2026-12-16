using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using ModCommon.Services;

namespace ModScanSharp.ViewModels
{
    /// <summary>
    ///     `Display Definition` 对话框（Setup ▸ Data Definition，ID 32792；parity §4.2）的 ViewModel。
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         控件与初值照 docs/modscansim-parity.md §4.2：`Slave Address:` / `Point Type:`
    ///         （四个条目**不带冒号**）/ `Point Address:`（裸十进制，例 `1`）/ `Length:` /
    ///         `Scan Rate:`（默认 `1000`）+ `Milliseconds` / `Seconds` 单选 / `Modbus Data` 分组框。
    ///     </para>
    ///     <para>
    ///         `Point Address:` 即使在主窗打开 Hex Addresses 时也显示裸十进制（实测 `0600` ↔ 对话框
    ///         显示 `1536`）。OK 时把五项写回文档 VM（Cancel 什么都不写，故编辑期间的临时值不会漏进文档）；
    ///         非法输入按「解析失败保留原值」处理，与 Protocol Selections 的处置一致。
    ///     </para>
    /// </remarks>
    public partial class DisplayDefinitionDialogViewModel : ObservableObject
    {
        private readonly ModScanViewModel? _document;

        /// <summary>Point-type 条目（对话框内不带冒号，与主窗 ComboBox 不同）。</summary>
        public ObservableCollection<string> PointTypes { get; } = new(MenuConstants.DialogPointTypes);

        /// <summary>参数化构造：绑定一个文档 VM，初值取自它的定义行。</summary>
        public DisplayDefinitionDialogViewModel(ModScanViewModel document)
        {
            ArgumentNullException.ThrowIfNull(document);

            _document = document;
            SlaveAddressText = document.DeviceIdText;
            PointTypeIndex = document.SelectedPointTypeIndex;
            PointAddressText = DisplayAddressText(document);
            LengthText = document.LengthText;
            ScanRateText = document.PollIntervalText;
            MillisecondsSelected = true;
            SecondsSelected = false;
        }

        /// <summary>脱离文档的构造（XAML 运行时加载 / 预览器用）。</summary>
        public DisplayDefinitionDialogViewModel()
        {
            SlaveAddressText = "1";
            PointTypeIndex = 2; // 03 HOLDING REGISTER
            PointAddressText = "1";
            LengthText = "100";
            ScanRateText = "1000";
            MillisecondsSelected = true;
            SecondsSelected = false;
        }

        /// <summary>绑定的文档 VM；脱离文档时为 null。</summary>
        public ModScanViewModel? Document => _document;

        /// <summary>`Slave Address:`（Edit 1023）。</summary>
        [ObservableProperty]
        private string _slaveAddressText = "1";

        /// <summary>`Point Type:` 选中项下标（ComboBox 1024，0..3）。</summary>
        [ObservableProperty]
        private int _pointTypeIndex = 2;

        /// <summary>`Point Address:`（Edit 1025）—— 裸十进制（one-based）。</summary>
        [ObservableProperty]
        private string _pointAddressText = "1";

        /// <summary>`Length:`（Edit 1026）。</summary>
        [ObservableProperty]
        private string _lengthText = "100";

        /// <summary>`Scan Rate:`（Edit 1027，默认 1000）。</summary>
        [ObservableProperty]
        private string _scanRateText = "1000";

        [ObservableProperty]
        private bool _millisecondsSelected = true;

        [ObservableProperty]
        private bool _secondsSelected;

        partial void OnMillisecondsSelectedChanged(bool value)
        {
            if (value && SecondsSelected) SecondsSelected = false;
        }

        partial void OnSecondsSelectedChanged(bool value)
        {
            if (value && MillisecondsSelected) MillisecondsSelected = false;
        }

        /// <summary>当前 Scan Rate 折算成毫秒（`Seconds` 选中时 ×1000）。</summary>
        public int? ResolveScanRateMs()
        {
            if (!int.TryParse(ScanRateText.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int rate) || rate < 0)
                return null;

            long ms = SecondsSelected ? (long)rate * 1000 : rate;
            return ms > 0 && ms <= int.MaxValue ? (int)ms : null;
        }

        /// <summary>OK：把五项写回绑定的文档 VM（解析失败的字段保留原值）。</summary>
        public void Commit()
        {
            if (_document is null) return;

            if (int.TryParse(SlaveAddressText.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int id) && id >= 0)
                _document.DeviceIdText = id.ToString(CultureInfo.InvariantCulture);

            if (PointTypeIndex >= 0 && PointTypeIndex < PointTypes.Count)
                _document.SelectedPointTypeIndex = PointTypeIndex;

            if (int.TryParse(PointAddressText.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int entered) && entered >= 0)
            {
                _document.AddressText = _document.HexAddresses
                    ? entered.ToString("X4", CultureInfo.InvariantCulture)
                    : entered.ToString("D4", CultureInfo.InvariantCulture);
            }

            if (int.TryParse(LengthText.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int length) && length > 0)
                _document.LengthText = length.ToString(CultureInfo.InvariantCulture);

            int? scanRateMs = ResolveScanRateMs();
            if (scanRateMs is not null)
                _document.PollIntervalText = scanRateMs.Value.ToString(CultureInfo.InvariantCulture);
        }

        private static string DisplayAddressText(ModScanViewModel document)
        {
            if (!AddressConverter.TryParse(document.AddressText, document.AddressBase, document.HexAddresses, out int protocol))
                return "1";

            int entered = AddressConverter.ToDisplayAddress(protocol, document.AddressBase);
            return entered.ToString(CultureInfo.InvariantCulture);
        }
    }
}
