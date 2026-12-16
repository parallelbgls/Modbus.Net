using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using ModCommon.Models;
using ModCommon.Services;

namespace ModScanSharp.ViewModels
{
    /// <summary>Preset Regs 二级对话框的一行：一个寄存器地址 + 一个输入框（进制随显示格式）。</summary>
    public partial class RegisterRowViewModel : ObservableObject
    {
        public RegisterRowViewModel(string label, string text)
        {
            Label = label;
            _text = text;
        }

        /// <summary>经典保持寄存器地址文字（4xxxx 五位数，例 "40100"）。</summary>
        public string Label { get; }

        [ObservableProperty]
        private string _text;
    }

    /// <summary>
    ///     Setup ▸ Extended ▸ Preset Regs（FC16）两级对话框的 ViewModel：
    ///     一级字段 + 二级逐寄存器输入（进制随当前显示格式）+ `To File` / `From File`。
    /// </summary>
    public partial class PresetRegsDialogViewModel : ObservableObject
    {
        private readonly ModScanViewModel? _document;

        /// <summary>参数化构造：绑定一个文档 VM（默认值取自定义行，进制取文档当前显示格式）。</summary>
        public PresetRegsDialogViewModel(ModScanViewModel document)
        {
            ArgumentNullException.ThrowIfNull(document);

            _document = document;
            Format = document.DisplayFormat;
            _nodeText = document.DefaultNode.ToString(CultureInfo.InvariantCulture);
            _addressText = document.DefaultAddress.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>Parameterless ctor for the Avalonia XAML runtime loader.</summary>
        public PresetRegsDialogViewModel()
        {
            Format = DisplayFormat.Decimal;
            _nodeText = "1";
            _addressText = "0";
        }

        /// <summary>绑定的文档 VM；脱离文档时为 null（预览器）。</summary>
        public ModScanViewModel? Document => _document;

        /// <summary>二级输入框的进制 —— 取自打开对话框时的文档显示格式（parity §4.5）。</summary>
        public DisplayFormat Format { get; }

        [ObservableProperty]
        private string _nodeText = string.Empty;

        [ObservableProperty]
        private string _addressText = string.Empty;

        [ObservableProperty]
        private string _countText = "1";

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(HasError))]
        private string _errorText = string.Empty;

        /// <summary>是否有错误提示要显示（空串 = 无错误）。</summary>
        public bool HasError => ErrorText.Length > 0;

        /// <summary>二级对话框的逐寄存器行（一级 OK 后由 <see cref="BuildRegisters" /> 填充）。</summary>
        public ObservableCollection<RegisterRowViewModel> Registers { get; } = [];

        /// <summary>一级字段校验。</summary>
        public bool TryBuildRequest(out PresetRegsRequest request)
        {
            bool ok = PresetRegsController.TryBuildRequest(NodeText, AddressText, CountText, out request);
            if (!ok) ErrorText = "Invalid Preset Regs fields";
            return ok;
        }

        /// <summary>按一级的起始地址/点数生成二级的逐寄存器行（初值 0，按当前显示格式渲染）。</summary>
        public void BuildRegisters()
        {
            if (!TryBuildRequest(out PresetRegsRequest request)) return;

            string zero = PresetRegsController.FormatValues([0], Format)[0];
            Registers.Clear();
            for (int i = 0; i < request.Count; i++)
            {
                Registers.Add(new RegisterRowViewModel(
                    ValueFormatter.FormatClassicAddress(request.Address + i, PointType.HoldingRegister), zero));
            }
        }

        /// <summary>二级各输入框 → 寄存器值（进制随 <see cref="Format" />）。</summary>
        public bool TryCollectValues(out ushort[] values, out int failedIndex)
        {
            string[] texts = new string[Registers.Count];
            for (int i = 0; i < Registers.Count; i++)
                texts[i] = Registers[i].Text;

            return PresetRegsController.TryParseValues(texts, Format, out values, out failedIndex);
        }

        /// <summary>二级 OK：解析全部输入框并经文档 VM 的 FC16 写路径发上线。</summary>
        public async Task<bool> ApplyAsync()
        {
            if (_document is null) { ErrorText = "Not connected"; return false; }
            if (!TryBuildRequest(out PresetRegsRequest request)) return false;
            if (!TryCollectValues(out ushort[] values, out int failedIndex))
            {
                ErrorText = failedIndex >= 0 ? $"Invalid value at row {failedIndex + 1}" : "Invalid value";
                return false;
            }

            ErrorText = string.Empty;
            bool ok = await _document.ApplyPresetRegsAsync(request, values);
            if (!ok) ErrorText = _document.LastError;
            return ok;
        }

        /// <summary>`To File`：把当前输入框的寄存器值存盘（文件格式见 <see cref="PresetRegsController" />）。</summary>
        public bool SaveToFile(string path)
        {
            if (!TryCollectValues(out ushort[] values, out int failedIndex))
            {
                ErrorText = failedIndex >= 0 ? $"Invalid value at row {failedIndex + 1}" : "Invalid value";
                return false;
            }

            try
            {
                PresetRegsController.SaveValues(path, values);
                ErrorText = string.Empty;
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                ErrorText = ex.Message;
                return false;
            }
        }

        /// <summary>`From File`：读回寄存器值填进输入框；文件行数与当前点数不同时按文件长度重建行。</summary>
        public bool LoadFromFile(string path)
        {
            if (!PresetRegsController.TryLoadValues(path, out ushort[] values))
            {
                ErrorText = "Cannot read file";
                return false;
            }

            if (values.Length != Registers.Count)
            {
                // 文件里的寄存器个数与一级点数不同：以文件为准，并按当前显示格式重排地址标签。
                if (!int.TryParse(AddressText, NumberStyles.Integer, CultureInfo.InvariantCulture, out int start))
                    start = 0;

                Registers.Clear();
                for (int i = 0; i < values.Length; i++)
                {
                    Registers.Add(new RegisterRowViewModel(
                        ValueFormatter.FormatClassicAddress(start + i, PointType.HoldingRegister), string.Empty));
                }

                CountText = values.Length.ToString(CultureInfo.InvariantCulture);
            }

            string[] texts = PresetRegsController.FormatValues(values, Format);
            for (int i = 0; i < values.Length; i++)
                Registers[i].Text = texts[i];

            ErrorText = string.Empty;
            return true;
        }
    }
}
