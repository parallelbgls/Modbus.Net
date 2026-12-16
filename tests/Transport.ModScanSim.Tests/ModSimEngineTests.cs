using System.Net.Sockets;
using ModCommon.Models;
using ModCommon.Services;

namespace Transport.ModScanSim.Tests
{
    /// <summary>
    ///     ModSim slave engine tests: data editing into the DataStore, TCP server
    ///     start/stop on a configurable port, and — the key acceptance point — that
    ///     value changes are visible to a real master read (end-to-end loopback).
    /// </summary>
    [Collection("modsim-tcp")]
    public class ModSimEngineTests
    {
        private static int FreePort()
        {
            TcpListener listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
            listener.Start();
            int port = ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
            listener.Stop();
            return port;
        }

        [Fact]
        public async Task SetAndGet_AllFourAreas()
        {
            await using ModSimEngine sim = new ModSimEngine();

            sim.SetCoil(3, true);
            sim.SetDiscreteInput(7, true);
            sim.SetInputRegister(10, 1234);
            sim.SetHoldingRegister(20, 0xABCD);

            Assert.True(sim.GetCoil(3));
            Assert.False(sim.GetCoil(4));
            Assert.True(sim.GetDiscreteInput(7));
            Assert.Equal((ushort)1234, sim.GetInputRegister(10));
            Assert.Equal((ushort)0xABCD, sim.GetHoldingRegister(20));
            Assert.Equal((ushort)0, sim.GetHoldingRegister(21));
        }

        [Fact]
        public async Task StartStop_PortConfigurable_IsRunningFlips()
        {
            int port = FreePort();
            ModSimEngine sim = new ModSimEngine();

            Assert.False(sim.IsRunning);
            await sim.StartAsync(port);
            Assert.True(sim.IsRunning);
            Assert.Equal(port, sim.Port);

            await sim.StopAsync();
            Assert.False(sim.IsRunning);
            await sim.DisposeAsync();
        }

        [Fact]
        public async Task EditedValue_IsVisibleToMasterRead_EndToEnd()
        {
            // Arrange: slave on loopback, one holding register preset.
            int port = FreePort();
            ModSimEngine sim = new ModSimEngine();
            // ModSim32 answers only the ranges its documents define (parity §7); publish one
            // covering the register this test uses, otherwise the slave answers 02.
            sim.PublishDocuments([new SlaveRange(PointType.HoldingRegister, 1, 0, 100)]);
            sim.SetHoldingRegister(5, 1111);
            await sim.StartAsync(port);

            ModScanEngine master = new ModScanEngine();
            await master.ConnectAsync(new ModScanConnectionConfig
            {
                UseTcp = true,
                Host = "127.0.0.1",
                Port = port,
            });

            byte[]? captured = null;
            master.PollCompleted += (_, e) => captured = e.Data;

            // Act 1: read the preset value.
            PollDefinition poll = new PollDefinition
            {
                StartAddress = 5,
                Length = 1,
                DeviceId = 1,
                PointType = PointType.HoldingRegister,
                IntervalMs = 100,
            };
            Assert.True(await master.PollOnceAsync(poll));
            Assert.NotNull(captured);
            Assert.Equal(1111, (ushort)((captured![0] << 8) | captured[1]));

            // Act 2: change the value on the slave, read again — must reflect immediately.
            sim.SetHoldingRegister(5, 2222);
            Assert.True(await master.PollOnceAsync(poll));
            Assert.Equal(2222, (ushort)((captured[0] << 8) | captured[1]));

            // Assert: server saw both requests.
            Assert.True(sim.RequestCount >= 2);
            Assert.True(sim.ResponseCount >= 2);

            await master.DisposeAsync();
            await sim.DisposeAsync();
        }

        // ── Auto Simulation (classic ModSim dialog third button) ────────
        [Fact]
        public async Task AutoSimulation_StartStop_FlipsFlag()
        {
            await using ModSimEngine sim = new ModSimEngine();

            Assert.False(sim.IsAutoSimulating);
            sim.StartAutoSimulation(intervalMs: 60);
            Assert.True(sim.IsAutoSimulating);

            // Starting twice is a no-op (still running).
            sim.StartAutoSimulation();
            Assert.True(sim.IsAutoSimulating);

            sim.StopAutoSimulation();
            Assert.False(sim.IsAutoSimulating);

            // Stopping twice is a no-op.
            sim.StopAutoSimulation();
            Assert.False(sim.IsAutoSimulating);
        }

        [Fact]
        public async Task AutoSimulation_Tick_MutatesDataStore()
        {
            await using ModSimEngine sim = new ModSimEngine();
            sim.SetHoldingRegister(0, 100);

            long ticks = 0;
            sim.AutoSimulationTick += (_, _) => Interlocked.Increment(ref ticks);

            sim.StartAutoSimulation(intervalMs: 50);
            DateTime deadline = DateTime.UtcNow.AddSeconds(5);
            while (Interlocked.Read(ref ticks) < 2 && DateTime.UtcNow < deadline)
                await Task.Delay(20);
            sim.StopAutoSimulation();

            Assert.True(Interlocked.Read(ref ticks) >= 2, $"expected >=2 ticks, got {ticks}");
            Assert.True(sim.GetHoldingRegister(0) > 100,
                $"expected register to count up, got {sim.GetHoldingRegister(0)}");
        }
    }
}
