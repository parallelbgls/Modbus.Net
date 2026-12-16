using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using ModCommon.Services;

namespace ModScanSharp.ViewModels
{
    /// <summary>
    ///     Mask Write 对话框的一个位：16 位寄存器的一位（`Bit` = 位号，0 是最低位）。
    ///     <see cref="WeightLabel" /> 是该位所在半字节的位权文字（8 / 4 / 2 / 1）——
    ///     参考件的位按钮是 owner-draw 无 caption（maskwrite.tree.txt），复刻按位权标注。
    /// </summary>
    public partial class MaskBitViewModel : ObservableObject
    {
        private readonly Action _changed;

        public MaskBitViewModel(int bit, string weightLabel, Action changed)
        {
            Bit = bit;
            WeightLabel = weightLabel;
            _changed = changed;
        }

        /// <summary>位号：0 = 最低位（LSB），15 = 最高位。</summary>
        public int Bit { get; }

        /// <summary>半字节内的位权文字："8" / "4" / "2" / "1"。</summary>
        public string WeightLabel { get; }

        /// <summary>悬停提示："bit 15" … "bit 0"。</summary>
        public string BitLabel => "bit " + Bit.ToString(CultureInfo.InvariantCulture);

        [ObservableProperty]
        private bool _isOn;

        partial void OnIsOnChanged(bool value) => _changed();
    }

    /// <summary>
    ///     Setup ▸ Extended ▸ Mask Write（FC22）对话框的 ViewModel：`Node:` / `Address:` +
    ///     `AND Mask` / `OR Mask` 各 16 个位（4-4-4-4 分组）+ 实时十六进制读数。
    /// </summary>
    public partial class MaskWriteDialogViewModel : ObservableObject
    {
        private readonly ModScanViewModel? _document;

        /// <summary>参数化构造：绑定文档 VM；两个掩码初值取参考件的中性值（AND=0xFFFF / OR=0x0000）。</summary>
        public MaskWriteDialogViewModel(ModScanViewModel document, ushort andMask = 0xFFFF, ushort orMask = 0x0000)
        {
            ArgumentNullException.ThrowIfNull(document);

            _document = document;
            _nodeText = document.DefaultNode.ToString(CultureInfo.InvariantCulture);
            _addressText = document.DefaultAddress.ToString(CultureInfo.InvariantCulture);
            BuildBits(andMask, orMask);
        }

        /// <summary>Parameterless ctor for the Avalonia XAML runtime loader.</summary>
        public MaskWriteDialogViewModel()
        {
            _nodeText = "1";
            _addressText = "0";
            BuildBits(0xFFFF, 0x0000);
        }

        /// <summary>绑定的文档 VM；脱离文档时为 null（预览器）。</summary>
        public ModScanViewModel? Document => _document;

        [ObservableProperty]
        private string _nodeText = string.Empty;

        [ObservableProperty]
        private string _addressText = string.Empty;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(HasError))]
        private string _errorText = string.Empty;

        /// <summary>是否有错误提示要显示（空串 = 无错误）。</summary>
        public bool HasError => ErrorText.Length > 0;

        /// <summary>AND Mask 的 16 个位（显示顺序 bit15 → bit0）。</summary>
        public ObservableCollection<MaskBitViewModel> AndBits { get; } = [];

        /// <summary>OR Mask 的 16 个位（显示顺序 bit15 → bit0）。</summary>
        public ObservableCollection<MaskBitViewModel> OrBits { get; } = [];

        /// <summary>AND Mask 按 4-4-4-4 分组的位（对应参考件 16 个位按钮的四组几何）。</summary>
        public ObservableCollection<ObservableCollection<MaskBitViewModel>> AndNibbles { get; } = [];

        /// <summary>OR Mask 按 4-4-4-4 分组的位。</summary>
        public ObservableCollection<ObservableCollection<MaskBitViewModel>> OrNibbles { get; } = [];

        private ushort _andMask;
        private ushort _orMask;

        public ushort AndMask
        {
            get => _andMask;
            private set
            {
                if (_andMask == value) return;
                _andMask = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(AndMaskHex));
            }
        }

        public ushort OrMask
        {
            get => _orMask;
            private set
            {
                if (_orMask == value) return;
                _orMask = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(OrMaskHex));
            }
        }

        /// <summary>AND Mask 的十六进制读数（"0x00F2"）。</summary>
        public string AndMaskHex => "0x" + AndMask.ToString("X4", CultureInfo.InvariantCulture);

        /// <summary>OR Mask 的十六进制读数（"0x0025"）。</summary>
        public string OrMaskHex => "0x" + OrMask.ToString("X4", CultureInfo.InvariantCulture);

        /// <summary>对话框全部字段校验。</summary>
        public bool TryBuildRequest(out MaskWriteRequest request)
        {
            bool ok = MaskWriteController.TryBuildRequest(NodeText, AddressText, AndMask, OrMask, out request);
            if (!ok) ErrorText = "Invalid Mask Write fields";
            return ok;
        }

        /// <summary>Update：把 FC22 请求经文档 VM 的写路径发上线；失败时写 <see cref="ErrorText" />。</summary>
        public async Task<bool> ApplyAsync()
        {
            if (_document is null) { ErrorText = "Not connected"; return false; }
            if (!TryBuildRequest(out MaskWriteRequest request)) return false;

            ErrorText = string.Empty;
            bool ok = await _document.ApplyMaskWriteAsync(request);
            if (!ok) ErrorText = _document.LastError;
            return ok;
        }

        private void BuildBits(ushort andMask, ushort orMask)
        {
            bool[] andValues = MaskWriteController.MaskToBits(andMask);
            bool[] orValues = MaskWriteController.MaskToBits(orMask);

            for (int nibble = 0; nibble < 4; nibble++)
            {
                ObservableCollection<MaskBitViewModel> andGroup = [];
                ObservableCollection<MaskBitViewModel> orGroup = [];

                // 显示顺序 bit15 → bit0（高半字节在左），半字节内位权 8/4/2/1。
                for (int bit = 15 - nibble * 4; bit >= 12 - nibble * 4; bit--)
                {
                    string weight = MenuConstants.MaskBitWeights[3 - (bit % 4)];
                    MaskBitViewModel andBit = new(bit, weight, RecomputeMasks) { IsOn = andValues[bit] };
                    MaskBitViewModel orBit = new(bit, weight, RecomputeMasks) { IsOn = orValues[bit] };
                    AndBits.Add(andBit);
                    OrBits.Add(orBit);
                    andGroup.Add(andBit);
                    orGroup.Add(orBit);
                }

                AndNibbles.Add(andGroup);
                OrNibbles.Add(orGroup);
            }

            _andMask = andMask;
            _orMask = orMask;
        }

        private void RecomputeMasks()
        {
            bool[] andFlat = new bool[MaskWriteController.BitCount];
            foreach (MaskBitViewModel bit in AndBits) andFlat[bit.Bit] = bit.IsOn;
            AndMask = MaskWriteController.BitsToMask(andFlat);

            bool[] orFlat = new bool[MaskWriteController.BitCount];
            foreach (MaskBitViewModel bit in OrBits) orFlat[bit.Bit] = bit.IsOn;
            OrMask = MaskWriteController.BitsToMask(orFlat);
        }
    }
}
