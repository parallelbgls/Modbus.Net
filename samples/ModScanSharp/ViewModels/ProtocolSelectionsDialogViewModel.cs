using CommunityToolkit.Mvvm.ComponentModel;
using ModCommon.Models;

namespace ModScanSharp.ViewModels
{
    /// <summary>
    ///     `Modbus Protocol Selections`（Connection Details ▸ Protocol Selections... 打开的
    ///     二级对话框，363×335，#32770，parity §4.6b 一手取证）的对话框 ViewModel。
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         对话框绑的就是打开它的那个文档 VM：五项的初值从
    ///         <see cref="ModScanViewModel.Protocol" /> 读出，<see cref="Commit" /> 时整份写回
    ///         （Cancel 什么都不写，故编辑期间的临时值不会漏进文档）。
    ///     </para>
    ///     <para>
    ///         参考件的两个 Edit 都是裸 Win32 控件，非法输入的处置**未取证**：这里按「解析失败
    ///         就保留原值」处理，不发明错误对话框，也不阻止 OK。
    ///     </para>
    /// </remarks>
    public partial class ProtocolSelectionsDialogViewModel : ObservableObject
    {
        private readonly ModScanViewModel? _document;

        private ModbusProtocolDialect _dialect = ModbusProtocolDialect.Standard;
        private ModbusTransmissionMode _mode = ModbusTransmissionMode.Rtu;

        /// <summary>参数化构造：绑定一个文档 VM（值是它的 Protocol 的一份拷贝）。</summary>
        public ProtocolSelectionsDialogViewModel(ModScanViewModel document)
            : this(document.Protocol)
        {
            _document = document;
        }

        /// <summary>脱离文档的构造（XAML 运行时加载 / 预览器用，Commit 只更新自身）。</summary>
        public ProtocolSelectionsDialogViewModel(ProtocolSelections source)
        {
            ArgumentNullException.ThrowIfNull(source);

            _dialect = source.Dialect;
            _mode = source.Mode;
            ResponseTimeoutText = source.ResponseTimeoutMs.ToString(System.Globalization.CultureInfo.InvariantCulture);
            DelayBetweenPollsText = source.DelayBetweenPollsMs.ToString(System.Globalization.CultureInfo.InvariantCulture);
            ForceMultipleWrite = source.ForceMultipleWrite;
        }

        /// <summary>Parameterless ctor for the Avalonia XAML runtime loader.</summary>
        public ProtocolSelectionsDialogViewModel()
            : this(new ProtocolSelections())
        {
        }

        /// <summary>绑定的文档 VM；脱离文档时为 null。</summary>
        public ModScanViewModel? Document => _document;

        /// <summary>`Slave Response Timeout` 输入框（Edit 1022）。</summary>
        [ObservableProperty]
        private string _responseTimeoutText = ProtocolSelections.DefaultResponseTimeoutMs
            .ToString(System.Globalization.CultureInfo.InvariantCulture);

        /// <summary>`Delay Between Polls` 输入框（Edit 1023）。</summary>
        [ObservableProperty]
        private string _delayBetweenPollsText = ProtocolSelections.DefaultDelayBetweenPollsMs
            .ToString(System.Globalization.CultureInfo.InvariantCulture);

        /// <summary>`Force modbus command 15 and 16 for single-point writes.`（复选框 1102）。</summary>
        [ObservableProperty]
        private bool _forceMultipleWrite;

        // ── Transmission Mode：两组各一对单选（组内互斥，跨组也互斥 —— 模型只有一对 Mode/Dialect）──
        /// <summary>STANDARD ▸ ASCII（1035）。</summary>
        public bool StandardAscii
        {
            get => _dialect == ModbusProtocolDialect.Standard && _mode == ModbusTransmissionMode.Ascii;
            set { if (value) Select(ModbusProtocolDialect.Standard, ModbusTransmissionMode.Ascii); }
        }

        /// <summary>STANDARD ▸ RTU（1036，参考件默认选中）。</summary>
        public bool StandardRtu
        {
            get => _dialect == ModbusProtocolDialect.Standard && _mode == ModbusTransmissionMode.Rtu;
            set { if (value) Select(ModbusProtocolDialect.Standard, ModbusTransmissionMode.Rtu); }
        }

        /// <summary>DANIEL/ENRON/OMNI ▸ ASCII（1020）。</summary>
        public bool DanielAscii
        {
            get => _dialect == ModbusProtocolDialect.DanielEnronOmni && _mode == ModbusTransmissionMode.Ascii;
            set { if (value) Select(ModbusProtocolDialect.DanielEnronOmni, ModbusTransmissionMode.Ascii); }
        }

        /// <summary>DANIEL/ENRON/OMNI ▸ RTU（1021）。</summary>
        public bool DanielRtu
        {
            get => _dialect == ModbusProtocolDialect.DanielEnronOmni && _mode == ModbusTransmissionMode.Rtu;
            set { if (value) Select(ModbusProtocolDialect.DanielEnronOmni, ModbusTransmissionMode.Rtu); }
        }

        /// <summary>The selections as currently edited (OK has not necessarily been pressed yet).</summary>
        public ProtocolSelections ToProtocolSelections() => new()
        {
            Dialect = _dialect,
            Mode = _mode,
            ResponseTimeoutMs = ParseMs(ResponseTimeoutText, _document?.Protocol.ResponseTimeoutMs ?? ProtocolSelections.DefaultResponseTimeoutMs),
            DelayBetweenPollsMs = ParseMs(DelayBetweenPollsText, _document?.Protocol.DelayBetweenPollsMs ?? ProtocolSelections.DefaultDelayBetweenPollsMs),
            ForceMultipleWrite = ForceMultipleWrite,
        };

        /// <summary>OK：把这五项写回绑定的文档 VM（没有文档时只更新自身状态）。</summary>
        public void Commit() => _document?.ApplyProtocolSelections(ToProtocolSelections());

        private void Select(ModbusProtocolDialect dialect, ModbusTransmissionMode mode)
        {
            if (_dialect == dialect && _mode == mode) return;

            _dialect = dialect;
            _mode = mode;

            OnPropertyChanged(nameof(StandardAscii));
            OnPropertyChanged(nameof(StandardRtu));
            OnPropertyChanged(nameof(DanielAscii));
            OnPropertyChanged(nameof(DanielRtu));
        }

        /// <summary>
        ///     两个 Edit 都是裸 Win32 控件，非法输入的参考件行为未取证：解析失败保留
        ///     <paramref name="fallback" />（当前生效值），负值按 0 处理。
        /// </summary>
        private static int ParseMs(string? text, int fallback) =>
            int.TryParse(text, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int value)
                ? Math.Max(0, value)
                : fallback;
    }
}
