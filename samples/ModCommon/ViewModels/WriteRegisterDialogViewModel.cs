using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using ModCommon.Models;
using ModCommon.Services;

namespace ModCommon.ViewModels
{
    /// <summary>
    ///     State of the classic "Write Register" dialog, shared by both windows:
    ///     ModScan shows Node:/Address:/Value: (master write over the wire),
    ///     ModSim shows Address:/Value: only (local DataStore edit). Parsing and
    ///     request building live in <see cref="WriteRegisterController"/> so the
    ///     dialog logic is fully unit-testable without any UI.
    /// </summary>
    public partial class WriteRegisterDialogViewModel : ObservableObject
    {
        public WriteRegisterDialogViewModel(
            int node, int address, string initialValue,
            PointType pointType, DisplayFormat format, bool masterWrite)
        {
            MasterWrite = masterWrite;
            PointType = pointType;
            Format = format;
            _nodeText = node.ToString(CultureInfo.InvariantCulture);
            _addressText = address.ToString(CultureInfo.InvariantCulture);
            _valueText = initialValue;
        }

        /// <summary>true = ModScan master write (Node: field shown, FC05/FC06 over the wire).</summary>
        public bool MasterWrite { get; }

        /// <summary>Point type of the data area the dialog was opened from.</summary>
        public PointType PointType { get; }

        /// <summary>Display format governing how the Value: field is parsed.</summary>
        public DisplayFormat Format { get; }

        /// <summary>Set by the dialog when the user confirms with Update.</summary>
        public bool Updated { get; set; }

        /// <summary>Set by the ModSim dialog when the user clicks Auto Simulation.</summary>
        public bool AutoSimulationRequested { get; set; }

        [ObservableProperty]
        private string _nodeText;

        [ObservableProperty]
        private string _addressText;

        [ObservableProperty]
        private string _valueText;

        /// <summary>
        ///     Validate the fields and build the write request. For the ModSim
        ///     (local) variant the absent Node: field is irrelevant and read-only
        ///     areas may still be edited locally, since the simulator owns the
        ///     DataStore.
        /// </summary>
        public bool TryBuildRequest(out WriteRegisterRequest request) =>
            MasterWrite
                ? WriteRegisterController.TryBuildRequest(NodeText, AddressText, ValueText, PointType, Format, out request)
                : WriteRegisterController.TryBuildLocalWrite(AddressText, ValueText, PointType, Format, out request);
    }
}
