using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using ModCommon.Models;
using ModCommon.Services;

namespace ModScanSharp.ViewModels
{
    /// <summary>
    ///     Force Coils 二级对话框的一行：一个线圈 + ON/OFF 单选（parity §4.5：第 2 级逐线圈 ON/OFF 单选）。
    ///     两个单选的 <c>GroupName</c> 按线圈区分（<see cref="GroupName" />），同组互斥。
    /// </summary>
    public partial class CoilPointViewModel : ObservableObject
    {
        public CoilPointViewModel(string label, string groupName, bool isOn = false)
        {
            Label = label;
            GroupName = groupName;
            _isOn = isOn;
        }

        /// <summary>经典线圈地址文字（0xxxx 五位数，例 "00001"）。</summary>
        public string Label { get; }

        /// <summary>该行两个 ON/OFF 单选共用的分组名（按线圈地址唯一）。</summary>
        public string GroupName { get; }

        [ObservableProperty]
        private bool _isOn;

        /// <summary>OFF 单选的绑定面：ON 的取反。</summary>
        public bool IsOff
        {
            get => !IsOn;
            set
            {
                if (value) IsOn = false;
            }
        }

        partial void OnIsOnChanged(bool value) => OnPropertyChanged(nameof(IsOff));
    }

    /// <summary>
    ///     Setup ▸ Extended ▸ Force Coils（FC15）两级对话框的 ViewModel：
    ///     一级字段绑定 + 二级逐线圈列表 + 提交到文档 VM 的写路径。
    /// </summary>
    public partial class ForceCoilsDialogViewModel : ObservableObject
    {
        private readonly ModScanViewModel? _document;

        /// <summary>参数化构造：绑定一个文档 VM（默认 slave 地址/起始地址取自定义行）。</summary>
        public ForceCoilsDialogViewModel(ModScanViewModel document)
        {
            ArgumentNullException.ThrowIfNull(document);

            _document = document;
            _nodeText = document.DefaultNode.ToString(CultureInfo.InvariantCulture);
            _addressText = document.DefaultAddress.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>Parameterless ctor for the Avalonia XAML runtime loader.</summary>
        public ForceCoilsDialogViewModel()
        {
            _nodeText = "1";
            _addressText = "0";
        }

        /// <summary>绑定的文档 VM；脱离文档时为 null（预览器）。</summary>
        public ModScanViewModel? Document => _document;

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

        /// <summary>二级对话框的逐线圈列表（一级 OK 后由 <see cref="BuildPoints" /> 填充）。</summary>
        public ObservableCollection<CoilPointViewModel> Points { get; } = [];

        /// <summary>一级字段校验。</summary>
        public bool TryBuildRequest(out ForceCoilsRequest request)
        {
            bool ok = ForceCoilsController.TryBuildRequest(NodeText, AddressText, CountText, out request);
            if (!ok) ErrorText = "Invalid Force Coils fields";
            return ok;
        }

        /// <summary>按一级的起始地址/点数生成二级的逐线圈行（默认全部 OFF）。</summary>
        public void BuildPoints()
        {
            if (!TryBuildRequest(out ForceCoilsRequest request)) return;

            Points.Clear();
            for (int i = 0; i < request.Count; i++)
            {
                int address = request.Address + i;
                Points.Add(new CoilPointViewModel(
                    ValueFormatter.FormatClassicAddress(address, PointType.CoilStatus),
                    "Coil" + address.ToString(CultureInfo.InvariantCulture)));
            }
        }

        /// <summary>二级各线圈当前 ON/OFF → 提交给引擎的位序列。</summary>
        public bool[] CurrentValues()
        {
            bool[] values = new bool[Points.Count];
            for (int i = 0; i < Points.Count; i++)
                values[i] = Points[i].IsOn;
            return values;
        }

        /// <summary>二级 OK：把位序列经文档 VM 的 FC15 写路径发上线；失败时写 <see cref="ErrorText" />。</summary>
        public async Task<bool> ApplyAsync()
        {
            if (_document is null) { ErrorText = "Not connected"; return false; }
            if (!TryBuildRequest(out ForceCoilsRequest request)) return false;

            ErrorText = string.Empty;
            bool ok = await _document.ApplyForceCoilsAsync(request, CurrentValues());
            if (!ok) ErrorText = _document.LastError;
            return ok;
        }
    }
}
