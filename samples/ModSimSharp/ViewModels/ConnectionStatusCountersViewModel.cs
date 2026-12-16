using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ModCommon.Services;

namespace ModSimSharp.ViewModels
{
    /// <summary>One row of the `Connection Status Counters` dialog (a channel + its two counters).</summary>
    public partial class ConnectionStatusRowViewModel : ObservableObject
    {
        private readonly ModSimEngine _engine;
        private readonly int _channel;

        public ConnectionStatusRowViewModel(ModSimEngine engine, int channel, string label)
        {
            _engine = engine;
            _channel = channel;
            Label = label;
            Refresh();
        }

        public string Label { get; }

        [ObservableProperty]
        private long _validMessages;

        [ObservableProperty]
        private long _invalidCrcs;

        /// <summary>Re-read the two engine counters for this row.</summary>
        public void Refresh()
        {
            ValidMessages = _engine.GetValidMessages(_channel);
            InvalidCrcs = _engine.GetInvalidCrcs(_channel);
        }
    }

    /// <summary>
    ///     ModSim Connection ▸ Status → `Connection Status Counters` (实测):
    ///     rows `modbus/TCP:` and `COMM 1:` … `COMM 9:`, columns `Valid Messages` / `Invalid CRCs`,
    ///     plus `Reset` / `Cancel`. Pure counter dialog — no connection wording.
    /// </summary>
    public partial class ConnectionStatusCountersViewModel : ObservableObject, IDisposable
    {
        private readonly ModSimEngine _engine;

        public ConnectionStatusCountersViewModel(ModSimEngine engine)
        {
            _engine = engine ?? throw new ArgumentNullException(nameof(engine));
            Channels = [new ConnectionStatusRowViewModel(engine, ModSimEngine.TcpStatusChannel, MenuConstants.ConnectionStatusTcpChannel)];
            for (int number = 1; number <= 9; number++)
            {
                Channels.Add(new ConnectionStatusRowViewModel(
                    engine, number, MenuConstants.ConnectionStatusSerialChannel(number)));
            }

            engine.CountersChanged += OnEngineCountersChanged;
        }

        public ObservableCollection<ConnectionStatusRowViewModel> Channels { get; }

        [RelayCommand]
        private void ResetCounters() => _engine.ResetCounters();

        /// <summary>Pull the latest engine counters into every row.</summary>
        public void Refresh()
        {
            foreach (ConnectionStatusRowViewModel channel in Channels) channel.Refresh();
        }

        public void Dispose() => _engine.CountersChanged -= OnEngineCountersChanged;

        private void OnEngineCountersChanged(object? sender, EventArgs e) => Refresh();
    }
}
