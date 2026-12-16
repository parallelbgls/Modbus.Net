using Transport.Modbus.Server;

namespace ModbusTool.Shared.Services
{

    public enum SimulationMode
    {
        Fixed,
        Increment,
        Sine,
        Random
    }

    public class SimulationConfig
    {
        public int StartAddress { get; set; }
        public int Count { get; set; } = 1;
        public SimulationMode Mode { get; set; } = SimulationMode.Fixed;
        public double Value { get; set; }
        public double Step { get; set; } = 1;
        public double Amplitude { get; set; } = 100;
        public double PeriodMs { get; set; } = 5000;
        public double Min { get; set; }
        public double Max { get; set; } = 65535;
        public int IntervalMs { get; set; } = 1000;
    }

    public class DataSimulator : IDisposable
    {
        private readonly DataStore _dataStore;
        private readonly List<SimulationEntry> _entries = [];
        private readonly object _entriesLock = new();
        private Timer? _timer;
        private readonly Random _random = new();
        private bool _disposed;

        public DataSimulator(DataStore dataStore)
        {
            _dataStore = dataStore;
        }

        public void AddSimulation(SimulationConfig config)
        {
            SimulationEntry entry = new()
            {
                Config = config,
                CurrentValue = config.Value,
                Phase = 0,
                LastTickMs = Environment.TickCount64
            };

            lock (_entriesLock)
            {
                int currentMinInterval = _entries.Count > 0
                    ? _entries.Min(e => e.Config.IntervalMs)
                    : int.MaxValue;

                _entries.Add(entry);

                if (_timer is null)
                {
                    EnsureTimer();
                }
                else if (config.IntervalMs < currentMinInterval)
                {
                    RecreateTimer();
                }
            }
        }

        public void RemoveSimulation(int startAddress)
        {
            lock (_entriesLock)
            {
                _entries.RemoveAll(e => e.Config.StartAddress == startAddress);

                if (_entries.Count == 0)
                {
                    _timer?.Dispose();
                    _timer = null;
                }
                else
                {
                    RecreateTimer();
                }
            }
        }

        public void ClearAll()
        {
            lock (_entriesLock)
            {
                _entries.Clear();
                _timer?.Dispose();
                _timer = null;
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;

            _timer?.Dispose();
        }

        private void EnsureTimer()
        {
            if (_timer is not null) return;

            int minInterval = _entries.Count > 0
                ? _entries.Min(e => e.Config.IntervalMs)
                : 1000;

            _timer = new Timer(OnTimerTick, null, minInterval, minInterval);
        }

        private void RecreateTimer()
        {
            _timer?.Dispose();

            int minInterval = _entries.Min(e => e.Config.IntervalMs);
            _timer = new Timer(OnTimerTick, null, minInterval, minInterval);
        }

        private void OnTimerTick(object? state)
        {
            long nowMs = Environment.TickCount64;
            List<SimulationEntry> snapshot;

            lock (_entriesLock)
            {
                snapshot = new List<SimulationEntry>(_entries);
            }

            foreach (SimulationEntry entry in snapshot)
            {
                SimulationConfig config = entry.Config;
                long elapsed = nowMs - entry.LastTickMs;

                if (elapsed < config.IntervalMs)
                {
                    continue;
                }

                entry.LastTickMs = nowMs;
                ushort newValue = 0;

                switch (config.Mode)
                {
                    case SimulationMode.Fixed:
                        newValue = (ushort)config.Value;
                        break;

                    case SimulationMode.Increment:
                        entry.CurrentValue += config.Step;
                        if (entry.CurrentValue > ushort.MaxValue)
                        {
                            entry.CurrentValue = config.Min;
                        }

                        newValue = (ushort)entry.CurrentValue;
                        break;

                    case SimulationMode.Sine:
                        entry.Phase += (2 * Math.PI * config.IntervalMs) / config.PeriodMs;
                        if (entry.Phase > 2 * Math.PI)
                        {
                            entry.Phase -= 2 * Math.PI;
                        }

                        double sineValue = config.Amplitude * Math.Sin(entry.Phase) + config.Amplitude;
                        newValue = (ushort)Math.Clamp(sineValue, 0, ushort.MaxValue);
                        break;

                    case SimulationMode.Random:
                        int min = (int)Math.Max(config.Min, 0);
                        int max = (int)Math.Min(config.Max, ushort.MaxValue);
                        if (min > max)
                        {
                            min = max;
                        }

                        newValue = (ushort)_random.Next(min, max + 1);
                        break;
                }

                for (int i = 0; i < config.Count; i++)
                {
                    _dataStore.WriteHoldingRegister(config.StartAddress + i, (ushort)(newValue + i));
                }
            }
        }

        private class SimulationEntry
        {
            public SimulationConfig Config { get; set; } = null!;
            public double CurrentValue { get; set; }
            public double Phase { get; set; }
            public long LastTickMs { get; set; }
        }
    }
}
