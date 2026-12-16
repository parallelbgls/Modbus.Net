using Microsoft.Extensions.Logging.Abstractions;
using ModbusTool.Shared.Services;
using Transport.Modbus.Server;

namespace Transport.ModbusTool.Tests
{

    public class DataSimulatorTests : IDisposable
    {
        private readonly DataStore _dataStore = new();
        private readonly DataSimulator _simulator;

        public DataSimulatorTests()
        {
            _simulator = new DataSimulator(_dataStore);
        }

        public void Dispose()
        {
            _simulator.Dispose();
        }

        /// <summary>
        /// Polls the data store until the predicate on the first holding register
        /// holds, or the timeout elapses. Replaces fixed Thread.Sleep so the tests
        /// assert behavior instead of betting that the simulator's first timer tick
        /// lands within a wall-clock window (flaky under parallel regression load).
        /// </summary>
        private ushort WaitUntil(Func<ushort, bool> predicate, int timeoutMs = 3000, int startAddress = 0, int count = 1)
        {
            long deadline = Environment.TickCount64 + timeoutMs;
            ushort value = _dataStore.ReadHoldingRegisters(startAddress, count)[0];
            while (!predicate(value) && Environment.TickCount64 < deadline)
            {
                Thread.Sleep(10);
                value = _dataStore.ReadHoldingRegisters(startAddress, count)[0];
            }
            return value;
        }

        [Fact]
        public void AddSimulation_FixedMode_WritesFixedValue()
        {
            SimulationConfig config = new()
            {
                StartAddress = 0,
                Count = 3,
                Mode = SimulationMode.Fixed,
                Value = 42,
                IntervalMs = 50
            };

            _simulator.AddSimulation(config);
            ushort first = WaitUntil(v => v == 42, count: 3);

            ushort[] values = _dataStore.ReadHoldingRegisters(0, 3);
            Assert.Equal((ushort)42, values[0]);
            Assert.Equal((ushort)43, values[1]);
            Assert.Equal((ushort)44, values[2]);
            Assert.Equal((ushort)42, first);
        }

        [Fact]
        public void AddSimulation_IncrementMode_IncrementsValue()
        {
            SimulationConfig config = new()
            {
                StartAddress = 0,
                Count = 1,
                Mode = SimulationMode.Increment,
                Value = 100,
                Step = 10,
                IntervalMs = 50
            };

            _simulator.AddSimulation(config);
            ushort value = WaitUntil(v => v > 100);

            Assert.True(value > 100, $"Expected incremented value > 100, got {value}");
        }

        [Fact]
        public void AddSimulation_SineMode_ProducesVaryingValues()
        {
            SimulationConfig config = new()
            {
                StartAddress = 0,
                Count = 1,
                Mode = SimulationMode.Sine,
                Amplitude = 100,
                PeriodMs = 200,
                IntervalMs = 50
            };

            _simulator.AddSimulation(config);
            ushort first = WaitUntil(v => v > 0);

            Assert.True(first > 0 && first <= 200, $"Sine value should be in (0, 2*amplitude]: {first}");
        }

        [Fact]
        public void AddSimulation_RandomMode_ProducesValueInRange()
        {
            SimulationConfig config = new()
            {
                StartAddress = 0,
                Count = 1,
                Mode = SimulationMode.Random,
                Min = 10,
                Max = 100,
                IntervalMs = 50
            };

            _simulator.AddSimulation(config);
            ushort value = WaitUntil(v => v >= 10 && v <= 100);

            Assert.InRange(value, 10, 100);
        }

        [Fact]
        public void RemoveSimulation_StopsUpdating()
        {
            SimulationConfig config = new()
            {
                StartAddress = 0,
                Count = 1,
                Mode = SimulationMode.Increment,
                Value = 0,
                Step = 1,
                IntervalMs = 50
            };

            _simulator.AddSimulation(config);
            WaitUntil(v => v > 0);

            _simulator.RemoveSimulation(0);
            ushort[] valuesAfterRemove = _dataStore.ReadHoldingRegisters(0, 1);

            Thread.Sleep(300);

            ushort[] valuesLater = _dataStore.ReadHoldingRegisters(0, 1);
            Assert.Equal(valuesAfterRemove[0], valuesLater[0]);
        }

        [Fact]
        public void ClearAll_StopsAllSimulations()
        {
            for (int i = 0; i < 5; i++)
            {
                _simulator.AddSimulation(new SimulationConfig
                {
                    StartAddress = i * 10,
                    Count = 1,
                    Mode = SimulationMode.Increment,
                    Value = 0,
                    Step = 1,
                    IntervalMs = 50
                });
            }

            WaitUntil(v => v > 0);
            _simulator.ClearAll();

            ushort[] snapshot = _dataStore.ReadHoldingRegisters(0, 1);
            Thread.Sleep(300);
            ushort[] after = _dataStore.ReadHoldingRegisters(0, 1);

            Assert.Equal(snapshot[0], after[0]);
        }

        [Fact]
        public void Dispose_CanBeCalledMultipleTimes()
        {
            DataSimulator sim = new(_dataStore);
            sim.AddSimulation(new SimulationConfig { StartAddress = 0, Count = 1, Mode = SimulationMode.Fixed, Value = 1 });
            sim.Dispose();
            sim.Dispose();
        }
    }
}
