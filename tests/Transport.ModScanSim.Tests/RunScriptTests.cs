using System.Net;
using System.Net.Sockets;
using ModCommon.Models;
using ModCommon.Services;
using Transport;
using Transport.Modbus;
using Transport.Modbus.Codec;

namespace Transport.ModScanSim.Tests
{
    /// <summary>
    ///     Setup ▸ Extended ▸ Run Script 的 CSV 解析锁（parity §5）：
    ///     字段 `TEST NAME,NODE,FUNCTION,ADDRESS,LENGTH,DATA,CONTROL CODE`；
    ///     `//` 注释、`end` 结束、续行 `\`（续行 NAME 忽略）、7 类控制码。
    /// </summary>
    public class ScriptParserTests
    {
        private const string SpecSample = """
        Preset Multiple Coils,1,15,100,20,0xAAAAA,T
        Verify Coil Status,1,1,100,20,0xAAAAA,T
        Verify Input Status,1,2,100,100,0,D
        Test Exception 2,1,3,100,1000,0,2
        Invalid Request,1,1,100,1,0,C
        Query Device 73,73,1,1,1,0,R
        Write Floats,1,16,100,6,1.00,\
        ,2.00,3.00,,,,T
        Read Floats,1,3,100,6,1.00,\
        ,2.00,3.00,,,,T
        end
        """;

        [Fact]
        public void Parse_SpecSample_ProducesTheEightCases()
        {
            IReadOnlyList<ScriptCase> cases = ScriptParser.Parse(SpecSample);

            Assert.Equal(8, cases.Count);
            Assert.Equal(
                [
                    "Preset Multiple Coils", "Verify Coil Status", "Verify Input Status",
                    "Test Exception 2", "Invalid Request", "Query Device 73",
                    "Write Floats", "Read Floats",
                ],
                cases.Select(c => c.Name).ToArray());

            Assert.Equal((byte)1, cases[0].Node);
            Assert.Equal((byte)15, cases[0].FunctionCode);
            Assert.Equal(100, cases[0].Address);
            Assert.Equal(20, cases[0].Length);
            Assert.Equal(["0xAAAAA"], cases[0].DataFields);
            Assert.Equal("T", cases[0].ControlCode);

            Assert.Equal("D", cases[2].ControlCode);
            Assert.Equal("2", cases[3].ControlCode);
            Assert.Equal("C", cases[4].ControlCode);
            Assert.Equal("R", cases[5].ControlCode);
            Assert.Equal((byte)73, cases[5].Node);
        }

        [Fact]
        public void Parse_ContinuationLine_AppendsDataFields_AndIgnoresItsName()
        {
            IReadOnlyList<ScriptCase> cases = ScriptParser.Parse(SpecSample);

            ScriptCase write = cases.Single(c => c.Name == "Write Floats");
            Assert.Equal("T", write.ControlCode);
            Assert.Equal(["1.00", "2.00", "3.00"], write.DataFields);
            Assert.Equal((byte)16, write.FunctionCode);
            Assert.Equal(6, write.Length);

            ScriptCase read = cases.Single(c => c.Name == "Read Floats");
            Assert.Equal("T", read.ControlCode);
            Assert.Equal(["1.00", "2.00", "3.00"], read.DataFields);
        }

        [Fact]
        public void Parse_ReferenceExampleFile_HasNineCases_AndStopsAtEnd()
        {
            string text = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "example1.csv"));
            IReadOnlyList<ScriptCase> cases = ScriptParser.Parse(text);

            // 参考件实际有 9 条（比 §5 节选多一条 %5 容差用例）；`end` 之后的任何内容都不读。
            Assert.Equal(9, cases.Count);
            Assert.Equal("Analog Value Test", cases[0].Name);
            Assert.Equal("%5", cases[0].ControlCode);
            Assert.Equal(["1000"], cases[0].DataFields);
            Assert.Equal("Read Floats", cases[^1].Name);
            Assert.Equal(["1.00", "2.00", "3.00"], cases[^1].DataFields);

            IReadOnlyList<ScriptCase> withTrailing = ScriptParser.Parse(text + "\nAfter End,1,1,1,1,0,T\n");
            Assert.Equal(9, withTrailing.Count);
        }

        [Fact]
        public void Parse_CommentsBlankLinesAndWhitespace_AreIgnored()
        {
            const string text = """
            //
            // comment
               // indented comment

            Read One , 1 , 3 , 100 , 1 , 10 , T
            end
            """;

            ScriptCase single = Assert.Single(ScriptParser.Parse(text));
            Assert.Equal("Read One", single.Name);
            Assert.Equal((byte)1, single.Node);
            Assert.Equal(100, single.Address);
            Assert.Equal("T", single.ControlCode);
        }

        [Fact]
        public void Parse_DefaultControlCode_IsT()
        {
            // 控制码为空按默认 T 处理（§5：T 默认）。
            ScriptCase parsed = Assert.Single(ScriptParser.Parse("Default Code,1,3,100,1,10,"));

            Assert.Equal("T", parsed.ControlCode);
        }

        [Theory]
        [InlineData("Only,1,3,100,1")]
        [InlineData("BadNode,x,3,100,1,0,T")]
        [InlineData("BadFunction,1,x,100,1,0,T")]
        [InlineData("BadAddress,1,3,x,1,0,T")]
        [InlineData("BadLength,1,3,100,0,0,T")]
        [InlineData("BadControl,1,3,100,1,0,Z")]
        [InlineData("DanglingContinuation,1,16,100,2,1.00,\\")]
        public void Parse_InvalidLine_FailsWithAnError(string text)
        {
            Assert.False(ScriptParser.TryParse(text, out IReadOnlyList<ScriptCase> cases, out string error));
            Assert.Empty(cases);
            Assert.False(string.IsNullOrWhiteSpace(error));
        }

        [Fact]
        public void Parse_InvalidLine_ThrowsFormatException()
        {
            Assert.Throws<FormatException>(() => ScriptParser.Parse("BadControl,1,3,100,1,0,Z"));
        }
    }

    /// <summary>
    ///     脚本引擎的逐控制码锁（parity §5）：T / D / C / 1 / 2 / 4 / R 与续行 `\`，
    ///     外加参考件 `%N` 容差。用等价假从站（MBAP 帧级响应）驱动 <see cref="ScriptRunner" />。
    /// </summary>
    public class ScriptRunnerTests
    {
        private static readonly DateTimeOffset FixedTime = new(2026, 12, 15, 10, 0, 0, TimeSpan.FromHours(8));

        private static ScriptRunner CreateRunner(string script, ReferenceModbusSlave slave, Action<string>? logWriter = null) =>
            new(
                ScriptParser.Parse(script),
                new ModbusTcpMSpecCodec(),
                slave.TransceiveAsync,
                () => FixedTime,
                logWriter);

        [Fact]
        public async Task ControlT_VerifiesResponseData()
        {
            ReferenceModbusSlave slave = new();
            slave.Holding[100] = 1000;

            ScriptCaseResult result = (await CreateRunner("Analog,1,3,100,1,1000,T", slave).RunAllAsync()).Single();

            Assert.True(result.Passed, result.Message);
            Assert.Equal("T", result.Case.ControlCode);
        }

        [Fact]
        public async Task ControlT_FailsWhenDataDiffers()
        {
            ReferenceModbusSlave slave = new();
            slave.Holding[100] = 999;

            ScriptCaseResult result = (await CreateRunner("Analog,1,3,100,1,1000,T", slave).RunAllAsync()).Single();

            Assert.False(result.Passed);
        }

        [Fact]
        public async Task ControlD_ChecksQuantityOnly_IgnoresData()
        {
            ReferenceModbusSlave slave = new();
            // 输入状态全 0；期望数据字段写 1 也无所谓 —— D 只看响应数量。
            ScriptCaseResult result = (await CreateRunner("Verify Input Status,1,2,100,100,1,D", slave).RunAllAsync()).Single();

            Assert.True(result.Passed, result.Message);
            Assert.Equal("D", result.Case.ControlCode);
        }

        [Fact]
        public async Task ControlD_FailsWhenQuantityDoesNotMatch()
        {
            ReferenceModbusSlave slave = new();
            // 假从站被设成对 FC02 少报 1 字节，数量检查必须失败。
            slave.TruncateReadByteCount = true;

            ScriptCaseResult result = (await CreateRunner("Verify Input Status,1,2,100,100,0,D", slave).RunAllAsync()).Single();

            Assert.False(result.Passed);
        }

        [Fact]
        public async Task ControlC_SendsAMalformedRequest_AndAcceptsRejection()
        {
            ReferenceModbusSlave slave = new();

            ScriptCaseResult result = (await CreateRunner("Invalid Request,1,1,100,1,0,C", slave).RunAllAsync()).Single();

            Assert.True(result.Passed, result.Message);
            Assert.Equal("C", result.Case.ControlCode);
            // 坏请求确实被改了最后字节（FC01 数量 1 → 0），假从站回异常 03。
            Assert.Contains("03", result.Message);
        }

        [Fact]
        public async Task ControlC_FailsWhenSlaveAcceptsTheMalformedRequest()
        {
            ReferenceModbusSlave slave = new() { AcceptMalformed = true };

            ScriptCaseResult result = (await CreateRunner("Invalid Request,1,1,100,1,0,C", slave).RunAllAsync()).Single();

            Assert.False(result.Passed);
        }

        [Theory]
        [InlineData("1")]
        [InlineData("2")]
        [InlineData("4")]
        public async Task ExceptionControls_ExpectTheMatchingExceptionCode(string code)
        {
            ReferenceModbusSlave slave = new() { ExceptionOverride = byte.Parse(code) };

            ScriptCaseResult result = (await CreateRunner($"Test Exception {code},1,3,100,1,0,{code}", slave).RunAllAsync()).Single();

            Assert.True(result.Passed, result.Message);
            Assert.Equal(code, result.Case.ControlCode);
        }

        [Fact]
        public async Task ExceptionControl_FailsWhenCodeDiffers()
        {
            ReferenceModbusSlave slave = new() { ExceptionOverride = 3 };

            ScriptCaseResult result = (await CreateRunner("Test Exception 2,1,3,100,1,0,2", slave).RunAllAsync()).Single();

            Assert.False(result.Passed);
            Assert.Contains("03", result.Message);
            Assert.Contains("02", result.Message);
        }

        [Fact]
        public async Task ControlR_ExpectsNoResponse()
        {
            ReferenceModbusSlave slave = new();

            ScriptCaseResult result = (await CreateRunner("Query Device 73,73,1,1,1,0,R", slave).RunAllAsync()).Single();

            Assert.True(result.Passed, result.Message);
            Assert.Equal("R", result.Case.ControlCode);
        }

        [Fact]
        public async Task ControlR_FailsWhenSlaveAnswers()
        {
            ReferenceModbusSlave slave = new() { AnswerEveryNode = true };

            ScriptCaseResult result = (await CreateRunner("Query Device 73,73,1,1,1,0,R", slave).RunAllAsync()).Single();

            Assert.False(result.Passed);
        }

        [Fact]
        public async Task ContinuationControl_PacksFloatsIntoFC16()
        {
            ReferenceModbusSlave slave = new();
            const string script = """
            Write Floats,1,16,100,6,1.00,\
            ,2.00,3.00,,,,T
            end
            """;

            ScriptCaseResult result = (await CreateRunner(script, slave).RunAllAsync()).Single();

            Assert.True(result.Passed, result.Message);
            // 三个 IEEE-754 大端浮点 = 6 个寄存器（1.00=0x3F80/0x0000, 2.00=0x4000/0x0000, 3.00=0x4040/0x0000）。
            Assert.Equal(0x3F80, slave.Holding[100]);
            Assert.Equal(0x0000, slave.Holding[101]);
            Assert.Equal(0x4000, slave.Holding[102]);
            Assert.Equal(0x0000, slave.Holding[103]);
            Assert.Equal(0x4040, slave.Holding[104]);
            Assert.Equal(0x0000, slave.Holding[105]);
        }

        [Fact]
        public async Task PercentToleranceControl_AcceptsValuesInsideTheBand_AndRejectsOutside()
        {
            ReferenceModbusSlave slave = new();
            slave.Holding[100] = 1040;

            ScriptCaseResult inside = (await CreateRunner("Analog Value Test,1,3,100,1,1000,%5", slave).RunAllAsync()).Single();
            Assert.True(inside.Passed, inside.Message);

            slave.Holding[100] = 1060;
            ScriptCaseResult outside = (await CreateRunner("Analog Value Test,1,3,100,1,1000,%5", slave).RunAllAsync()).Single();
            Assert.False(outside.Passed);
        }

        [Fact]
        public async Task Example1_WithReferenceSlave_AllNineCasesPass()
        {
            string text = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "example1.csv"));
            ReferenceModbusSlave slave = new();
            slave.Holding[100] = 1000;

            IReadOnlyList<ScriptCaseResult> results = await new ScriptRunner(
                ScriptParser.Parse(text),
                new ModbusTcpMSpecCodec(),
                slave.TransceiveAsync).RunAllAsync();

            Assert.Equal(9, results.Count);
            Assert.All(results, r => Assert.True(r.Passed, $"{r.Case.Name}: {r.Message}"));

            // 写线圈确实落到假从站；写浮点写入了 6 个寄存器。
            Assert.False(slave.Coils.GetValueOrDefault(100));
            Assert.True(slave.Coils.GetValueOrDefault(101));
            Assert.Equal(0x3F80, slave.Holding[100]);
            Assert.Equal(0x4040, slave.Holding[104]);
            Assert.Contains((byte)73, slave.RequestedUnits);
        }

        [Fact]
        public async Task LogWriter_ReceivesInjectedTimestampPassFailLines()
        {
            List<string> lines = [];
            ReferenceModbusSlave slave = new();
            slave.Holding[100] = 1000;

            await CreateRunner("""
            Pass Case,1,3,100,1,1000,T
            Fail Case,1,3,100,1,7,T
            """, slave, lines.Add).RunAllAsync();

            Assert.Equal(
                [
                    "2026-12-15 10:00:00 PASS Pass Case: Data verified",
                    "2026-12-15 10:00:00 FAIL Fail Case: Data mismatch",
                ],
                lines);
        }

        [Fact]
        public async Task SingleStep_ExecutesOneCasePerCall()
        {
            ReferenceModbusSlave slave = new();
            slave.Holding[100] = 10;
            ScriptRunner runner = CreateRunner("""
            One,1,3,100,1,10,T
            Two,1,3,100,2,10,0,T
            """, slave);

            Assert.Equal(0, runner.NextIndex);
            ScriptCaseResult? first = await runner.RunNextAsync();
            Assert.NotNull(first);
            Assert.Equal("One", first!.Case.Name);
            Assert.Equal(1, runner.NextIndex);
            Assert.False(runner.IsComplete);

            ScriptCaseResult? second = await runner.RunNextAsync();
            Assert.NotNull(second);
            Assert.Equal("Two", second!.Case.Name);
            Assert.True(runner.IsComplete);
            Assert.Null(await runner.RunNextAsync());
            Assert.Equal(2, runner.Results.Count);
        }

        [Fact]
        public async Task Loop_RepeatsEveryCaseForTheRequestedIterations()
        {
            ReferenceModbusSlave slave = new();
            slave.Holding[100] = 10;
            ScriptRunner runner = CreateRunner("""
            One,1,3,100,1,10,T
            Two,1,3,100,1,10,T
            """, slave);

            IReadOnlyList<ScriptCaseResult> results = await runner.RunLoopAsync(iterations: 3, delayMs: 0);

            Assert.Equal(6, results.Count);
            Assert.All(results, r => Assert.True(r.Passed, r.Message));
            Assert.Equal(["One", "Two", "One", "Two", "One", "Two"], results.Select(r => r.Case.Name).ToArray());
        }
    }

    /// <summary>
    ///     参考件 example1.csv 对**真 ModSim 从站回环**（随机端口 TCP）的验收：
    ///     A18 对齐后，从站按参考件规则应答 ——
    ///     Test Exception 2（超出文档范围的 1000 点读）现在回异常 02，与脚本期望一致；
    ///     只有 `Query Device 73` 例外（本从站按 TCP 实测语义回 83 02，而脚本 R 码期待无响应，
    ///     参考件脚本引擎侧语义未取证），其余 8 条全部通过；并逐字节确认写入落到从站存储。
    /// </summary>
    [Collection("modsim-tcp")]
    public class RunScriptRealModSimTests
    {
        private static int FreePort()
        {
            TcpListener listener = new(IPAddress.Loopback, 0);
            listener.Start();
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            listener.Stop();
            return port;
        }

        [Fact]
        public async Task Example1_ReferenceSlaveCompatibleCases_PassAgainstRealModSimLoopback()
        {
            int port = FreePort();
            await using ModSimEngine sim = new();
            sim.SetHoldingRegister(100, 1000);
            sim.PublishDocuments(
            [
                new SlaveRange(PointType.CoilStatus, 1, 100, 20),
                new SlaveRange(PointType.InputStatus, 1, 100, 100),
                new SlaveRange(PointType.HoldingRegister, 1, 100, 6),
            ]);
            await sim.StartAsync(port);

            await using ModScanEngine master = new();
            await master.ConnectAsync(new ModScanConnectionConfig
            {
                UseTcp = true,
                Host = "127.0.0.1",
                Port = port,
                ResponseTimeoutMs = 5000,
                ReadTimeoutMs = 5000,
            });
            try
            {
                Assert.True(master.IsConnected);
                IModbusRawFrameCodec codec = Assert.IsAssignableFrom<IModbusRawFrameCodec>(master.RawFrameCodec);

                string text = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "example1.csv"));
                IReadOnlyList<ScriptCase> all = ScriptParser.Parse(text);
                IReadOnlyList<ScriptCase> compatible = all
                    .Where(c => c.Name is not "Query Device 73")
                    .ToList();

                ScriptRunner runner = new(compatible, codec, (frame, ct) => master.ExchangeScriptFrameAsync(frame, ct));
                IReadOnlyList<ScriptCaseResult> results = await runner.RunAllAsync();

                Assert.Equal(8, compatible.Count);
                Assert.All(results, r => Assert.True(r.Passed, $"{r.Case.Name}: {r.Message}"));

                // 写方向落到从站存储：线圈 101 为 0xAAAAA 的 bit1；寄存器 100..105 是浮点 1.00/2.00/3.00。
                Assert.False(sim.GetCoil(100));
                Assert.True(sim.GetCoil(101));
                Assert.Equal(0x3F80, sim.GetHoldingRegister(100));
                Assert.Equal(0x4000, sim.GetHoldingRegister(102));
                Assert.Equal(0x4040, sim.GetHoldingRegister(104));
            }
            finally
            {
                await master.DisconnectAsync();
                await sim.StopAsync();
            }
        }

        /// <summary>
        ///     参考件实测：FC03 无 125 上限，
        ///     只检查文档地址范围 —— 100+1000 越出文档 [100,6) 尾界 ⇒ 异常 02，脚本控制码 2 通过。
        /// </summary>
        [Fact]
        public async Task TestException2_OnModSimSlave_ReturnsException02MatchingTheReference()
        {
            int port = FreePort();
            await using ModSimEngine sim = new();
            sim.PublishDocuments([new SlaveRange(PointType.HoldingRegister, 1, 100, 6)]);
            await sim.StartAsync(port);

            await using ModScanEngine master = new();
            await master.ConnectAsync(new ModScanConnectionConfig
            {
                UseTcp = true,
                Host = "127.0.0.1",
                Port = port,
                ResponseTimeoutMs = 5000,
                ReadTimeoutMs = 5000,
            });
            try
            {
                IModbusRawFrameCodec codec = Assert.IsAssignableFrom<IModbusRawFrameCodec>(master.RawFrameCodec);
                ScriptCase ex2 = ScriptParser.Parse("Test Exception 2,1,3,100,1000,0,2").Single();
                ScriptCaseResult result = (await new ScriptRunner([ex2], codec, (frame, ct) => master.ExchangeScriptFrameAsync(frame, ct))
                    .RunAllAsync()).Single();

                Assert.True(result.Passed, result.Message);
            }
            finally
            {
                await master.DisconnectAsync();
                await sim.StopAsync();
            }
        }
    }

    /// <summary>
    ///     等价假从站（MBAP 帧级）：按参考件脚本语义响应 FC01/02/03/04/0F/10；
    ///     节点 != 1 不回包（Query Device 73）；FC03 数量 &gt; 125 回异常 02（参考件示例期望）。
    /// </summary>
    internal sealed class ReferenceModbusSlave
    {
        public Dictionary<int, bool> Coils { get; } = new();
        public ushort[] Holding { get; } = new ushort[200];
        public List<byte> RequestedUnits { get; } = [];
        public byte? ExceptionOverride { get; set; }
        public bool AcceptMalformed { get; set; }
        public bool AnswerEveryNode { get; set; }
        public bool TruncateReadByteCount { get; set; }

        public Task<byte[]?> TransceiveAsync(byte[] request, CancellationToken ct = default)
        {
            byte unit = request[6];
            RequestedUnits.Add(unit);
            if (unit == 73 && !AnswerEveryNode) return Task.FromResult<byte[]?>(null);

            byte fc = request[7];
            byte[] pdu = request[7..];

            if (ExceptionOverride is byte ex)
                return Task.FromResult<byte[]?>(Frame(request, [(byte)(fc | 0x80), ex]));

            byte[] response;
            switch (fc)
            {
                case 0x01:
                case 0x02:
                {
                    int addr = (pdu[1] << 8) | pdu[2];
                    int qty = (pdu[3] << 8) | pdu[4];
                    if (!AcceptMalformed && (qty <= 0 || qty > 2000))
                    {
                        response = [(byte)(fc | 0x80), 0x03];
                        break;
                    }

                    int byteCount = (Math.Max(qty, 1) + 7) / 8;
                    if (TruncateReadByteCount) byteCount = Math.Max(0, byteCount - 1);
                    response = new byte[2 + byteCount];
                    response[0] = fc;
                    response[1] = (byte)byteCount;
                    if (fc == 0x01)
                    {
                        for (int i = 0; i < Math.Max(qty, 1); i++)
                        {
                            if (i / 8 < byteCount && Coils.GetValueOrDefault(addr + i))
                                response[2 + i / 8] |= (byte)(1 << (i % 8));
                        }
                    }

                    break;
                }
                case 0x03:
                case 0x04:
                {
                    int addr = (pdu[1] << 8) | pdu[2];
                    int qty = (pdu[3] << 8) | pdu[4];
                    if (!AcceptMalformed && (qty <= 0 || qty > 125 || addr + qty > Holding.Length))
                    {
                        // 参考件示例 Test Exception 2 期望异常 02（数量 1000 也是 02）。
                        response = [(byte)(fc | 0x80), 0x02];
                        break;
                    }

                    qty = Math.Max(qty, 0);
                    response = new byte[2 + qty * 2];
                    response[0] = fc;
                    response[1] = (byte)(qty * 2);
                    for (int i = 0; i < qty; i++)
                    {
                        ushort value = addr + i < Holding.Length ? Holding[addr + i] : (ushort)0;
                        response[2 + i * 2] = (byte)(value >> 8);
                        response[3 + i * 2] = (byte)value;
                    }

                    break;
                }
                case 0x05:
                case 0x06:
                case 0x0F:
                case 0x10:
                {
                    int addr = (pdu[1] << 8) | pdu[2];
                    int qty = (pdu[3] << 8) | pdu[4];
                    if (fc == 0x0F)
                    {
                        int byteCount = pdu[5];
                        for (int i = 0; i < qty; i++)
                        {
                            int byteIndex = 6 + i / 8;
                            bool on = byteIndex < pdu.Length && (pdu[byteIndex] & (1 << (i % 8))) != 0;
                            Coils[addr + i] = on;
                        }
                    }
                    else if (fc == 0x10)
                    {
                        for (int i = 0; i < qty; i++)
                        {
                            int index = 6 + i * 2;
                            if (index + 1 < pdu.Length && addr + i < Holding.Length)
                                Holding[addr + i] = (ushort)((pdu[index] << 8) | pdu[index + 1]);
                        }
                    }

                    response = pdu[..5];
                    break;
                }
                default:
                    response = [(byte)(fc | 0x80), 0x01];
                    break;
            }

            return Task.FromResult<byte[]?>(Frame(request, response));
        }

        private static byte[] Frame(byte[] request, byte[] pdu)
        {
            byte[] frame = new byte[7 + pdu.Length];
            frame[0] = request[0];
            frame[1] = request[1];
            frame[2] = 0x00;
            frame[3] = 0x00;
            frame[4] = (byte)((pdu.Length + 1) >> 8);
            frame[5] = (byte)(pdu.Length + 1);
            frame[6] = request[6];
            pdu.CopyTo(frame.AsSpan(7));
            return frame;
        }
    }
}
