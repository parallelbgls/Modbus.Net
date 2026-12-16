using ModCommon.Models;
using ModCommon.Services;
using ModScanSharp.ViewModels;
using Transport.Modbus.Codec;

namespace Transport.ModScanSim.Tests
{
    /// <summary>
    ///     Run Script 对话框 ViewModel 锁：载入脚本、单步、循环、结果日志文件（时间源可注入）。
    /// </summary>
    public class RunScriptDialogViewModelTests
    {
        private static readonly DateTimeOffset FixedTime = new(2026, 12, 15, 10, 0, 0, TimeSpan.FromHours(8));

        private static async Task<ModScanViewModel> ConnectAsync(CaptureTransport transport)
        {
            ModScanViewModel document = new(_ => (transport, new ModbusTcpMSpecCodec()));
            document.PollIntervalText = "60000";
            await document.ConnectCommand.ExecuteAsync(null);
            Assert.True(document.IsConnected, document.LastError);
            document.StopPollCommand.Execute(null);
            await Task.Delay(80);
            return document;
        }

        [Fact]
        public async Task LoadScriptText_Step_ThenRunAll_WritesResultLog()
        {
            string dir = Path.Combine(Path.GetTempPath(), "modscan-script-vm-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string log = Path.Combine(dir, "results.log");
                CaptureTransport transport = new() { ResponsePdu = [0x03, 0x02, 0x00, 0x0A] };
                ModScanViewModel document = await ConnectAsync(transport);
                try
                {
                    RunScriptDialogViewModel vm = new(document, () => FixedTime) { LogPath = log };
                    const string script = """
                    Read A,1,3,0,1,10,T
                    Read B,1,3,0,1,10,D
                    end
                    """;

                    Assert.True(vm.LoadScriptText(script));
                    Assert.Equal(2, vm.CaseCount);
                    Assert.Equal(2, vm.CaseLines.Count);
                    Assert.Equal(0, vm.NextIndex);

                    ScriptCaseResult? first = await vm.StepAsync();
                    Assert.NotNull(first);
                    Assert.True(first!.Passed, first.Message);
                    Assert.Equal(1, vm.NextIndex);
                    Assert.Single(vm.ResultLines);
                    Assert.Equal(
                        ["2026-12-15 10:00:00 PASS Read A: Data verified"],
                        File.ReadAllLines(log));

                    IReadOnlyList<ScriptCaseResult> rest = await vm.RunAllAsync();
                    ScriptCaseResult second = Assert.Single(rest);
                    Assert.Equal("Read B", second.Case.Name);
                    Assert.True(second.Passed, second.Message);
                    Assert.True(vm.IsComplete);
                    Assert.Equal(2, vm.ResultLines.Count);
                    Assert.Equal(
                        [
                            "2026-12-15 10:00:00 PASS Read A: Data verified",
                            "2026-12-15 10:00:00 PASS Read B: Quantity verified",
                        ],
                        File.ReadAllLines(log));
                }
                finally
                {
                    document.DisconnectCommand.Execute(null);
                }
            }
            finally
            {
                Directory.Delete(dir, recursive: true);
            }
        }

        [Fact]
        public async Task RunLoop_RepeatsCases_AndAppendsTheLog()
        {
            string dir = Path.Combine(Path.GetTempPath(), "modscan-script-loop-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string log = Path.Combine(dir, "results.log");
                CaptureTransport transport = new() { ResponsePdu = [0x03, 0x02, 0x00, 0x0A] };
                ModScanViewModel document = await ConnectAsync(transport);
                try
                {
                    RunScriptDialogViewModel vm = new(document, () => FixedTime) { LogPath = log };
                    Assert.True(vm.LoadScriptText("Read A,1,3,0,1,10,T\rend"));

                    IReadOnlyList<ScriptCaseResult> results = await vm.RunLoopAsync(iterations: 3, delayMs: 0);

                    Assert.Equal(3, results.Count);
                    Assert.All(results, r => Assert.True(r.Passed, r.Message));
                    Assert.Equal(3, vm.ResultLines.Count);
                    Assert.Equal(3, File.ReadAllLines(log).Length);
                    Assert.All(File.ReadAllLines(log), line => Assert.Contains("PASS Read A: Data verified", line));
                }
                finally
                {
                    document.DisconnectCommand.Execute(null);
                }
            }
            finally
            {
                Directory.Delete(dir, recursive: true);
            }
        }

        [Fact]
        public async Task NotConnected_StepReportsAnError_AndRunsNothing()
        {
            ModScanViewModel document = new();
            RunScriptDialogViewModel vm = new(document);

            Assert.True(vm.LoadScriptText("Read A,1,3,0,1,10,T"));

            ScriptCaseResult? result = await vm.StepAsync();
            Assert.Null(result);
            Assert.True(vm.HasError);
            Assert.Equal(0, vm.NextIndex);
        }

        [Fact]
        public void MissingScriptFile_LoadFailsWithAnError()
        {
            RunScriptDialogViewModel vm = new(new ModScanViewModel());

            Assert.False(vm.LoadScript(Path.Combine(Path.GetTempPath(), "no-such-" + Guid.NewGuid().ToString("N") + ".csv")));
            Assert.True(vm.HasError);
            Assert.Equal(0, vm.CaseCount);
        }

        [Fact]
        public void InvalidScriptText_LoadFailsWithAnError()
        {
            RunScriptDialogViewModel vm = new(new ModScanViewModel());

            Assert.False(vm.LoadScriptText("BadControl,1,3,100,1,0,Z"));
            Assert.True(vm.HasError);
            Assert.Equal(0, vm.CaseCount);
        }
    }

    /// <summary>循环特性小对话框的字段校验锁（参考件控件表未取证 —— 字段与措辞均为推断）。</summary>
    public class LoopDialogViewModelTests
    {
        [Fact]
        public void Defaults_AreOneLoop_AndZeroDelay()
        {
            LoopDialogViewModel vm = new();

            Assert.True(vm.TryBuild(out int iterations, out int delayMs));
            Assert.Equal(1, iterations);
            Assert.Equal(0, delayMs);
        }

        [Theory]
        [InlineData("3", "50", 3, 50)]
        [InlineData(" 10 ", " 0 ", 10, 0)]
        public void TryBuild_ValidFields(string count, string delay, int expectedCount, int expectedDelay)
        {
            LoopDialogViewModel vm = new() { LoopCountText = count, DelayText = delay };

            Assert.True(vm.TryBuild(out int iterations, out int delayMs));
            Assert.Equal(expectedCount, iterations);
            Assert.Equal(expectedDelay, delayMs);
        }

        [Theory]
        [InlineData("0", "0")]
        [InlineData("-1", "0")]
        [InlineData("x", "0")]
        [InlineData("1", "-5")]
        [InlineData("1", "y")]
        public void TryBuild_InvalidFields(string count, string delay)
        {
            LoopDialogViewModel vm = new() { LoopCountText = count, DelayText = delay };

            Assert.False(vm.TryBuild(out _, out _));
        }
    }
}
