using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Transport.Modbus.Codec;
using Transport.Modbus.Server;
using Transport.MSpec.Server;
using Xunit;

namespace Transport.Modbus.Server.Tests
{
    /// <summary>
    ///     迁移锁：8 条基础命令（FC01/02/03/04/05/06/15/16）从手写 handler
    ///     迁到声明面（<c>transport/modbus-server.mspec</c>）之后，线上字节必须与迁移前**逐字节相同**。
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         期望值不是手推的：迁移前用一次性探针（<c>WireSnapshotProbeTests</c>，已按交付纪律删除）在
    ///         **未改动的实现**上跑出 28 条 TCP / 6 条 RTU / 6 条 ASCII / 13 条 PDU 级读数并落证据目录，
    ///         迁移后同一份输入再跑一遍 —— 两份文本 <c>diff</c> 为空（证据 README 有对照表）。这里把那份读数
    ///         固化成断言，任何人改动语料/处理器都会在这里变红。
    ///     </para>
    ///     <para>
    ///         覆盖：8 条基础命令（含 FC05 的 0xFF00/0x0000 两侧、FC16 写 5 寄存器）+ 11 条复合命令各 1 条
    ///         + 约束边界（quantity=0 / 超上限 / byteCount 不符 / FC05 非法电平）+ 未映射功能码。
    ///     </para>
    /// </remarks>
    public class ModbusBasic8MigrationLockTests
    {
        // ---------------------------------------------------------------- 线格式零漂移（迁移前 = 迁移后）

        [Theory]
        [InlineData("fc01-read-coils", "010100000006010100000008", "0101000000040101012D")]
        [InlineData("fc02-read-discrete-inputs", "010200000006010200000008", "01020000000401020105")]
        [InlineData("fc03-read-holding-10", "01030000000601030000000A", "010300000017010314006400C8012C019001F4025802BC0320038403E8")]
        [InlineData("fc04-read-input-2", "010400000006010400000002", "010400000007010404D4310000")]
        [InlineData("fc05-write-coil-on", "0105000000060105000AFF00", "0105000000060105000AFF00")]
        [InlineData("fc05-write-coil-off", "0106000000060105000A0000", "0106000000060105000A0000")]
        [InlineData("fc06-write-register", "010700000006010600051234", "010700000006010600051234")]
        [InlineData("fc15-write-coils", "010800000008010F000000050115", "010800000006010F00000005")]
        [InlineData("fc16-write-registers", "0109000000110110000300050A00640065006600670068", "010900000006011000030005")]
        [InlineData("fc22-mask-write", "010A0000000801160005FFFF00FF", "010A0000000801160005FFFF00FF")]
        [InlineData("fc23-read-write", "010B0000000F011700000002000400020411112222", "010B00000007011704006400C8")]
        [InlineData("fc07-exception-status", "010C000000020107", "010C00000003010700")]
        [InlineData("fc08-diagnostics", "010D00000006010800001234", "010D00000006010800001234")]
        [InlineData("fc11-comm-event-counter", "010E00000002010B", "010E00000006010B00000000")]
        [InlineData("fc12-comm-event-log", "010F00000002010C", "010F00000009010C06000000000000")]
        [InlineData("fc17-report-slave-id", "0110000000020111", "01100000000501110201FF")]
        [InlineData("fc20-read-file-record", "01110000000A01140706000100000002", "011100000003019402")]
        [InlineData("fc21-write-file-record", "01120000000E01150B0600010001000200AA00BB", "01120000000E01150B0600010001000200AA00BB")]
        [InlineData("fc24-read-fifo", "01130000000401180000", "011300000006011800020000")]
        [InlineData("fc43-device-identification", "011400000005012B0E0100", "011400000008012B0E0101000000")]
        [InlineData("fc03-qty-zero", "011500000006010300000000", "011500000003018303")]
        [InlineData("fc03-qty-126", "01160000000601030000007E", "011600000003018303")]
        [InlineData("fc01-qty-2001", "0117000000060101000007D1", "011700000003018103")]
        [InlineData("fc05-illegal-value", "011800000006010500001234", "011800000003018503")]
        [InlineData("fc16-qty-124", "01190000000901100000007C020000", "011900000003019003")]
        [InlineData("fc16-bytecount-mismatch", "011A0000000A01100000000203000102", "011A00000003019003")]
        [InlineData("fc01-qty-2000-max", "011B000000060101000007D0", "011B000000FD0101FA2D000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000")]
        [InlineData("fc-unmapped-0x7f", "011C00000002017F", "011C0000000301FF01")]
        public void TcpFrame_IsByteIdenticalToThePreMigrationSnapshot(string label, string requestHex, string expectedHex)
        {
            byte[] response = Handle("MODBUS_TCP", requestHex);

            AssertSameBytes(label, expectedHex, response);
        }

        [Theory]
        [InlineData("fc01-read-coils", "0101000000083DCC", "0101012D9195")]
        [InlineData("fc03-read-holding-2", "0103000A0002E409", "010304112233444BC6")]
        [InlineData("fc06-write-register", "01060005123494BC", "01060005123494BC")]
        [InlineData("fc16-write-registers", "0110000300020400640065324E", "011000030002B1C8")]
        [InlineData("fc11-comm-event-counter", "010B41E7", "010B00000000A40B")]
        [InlineData("fc03-qty-zero", "01030000000045CA", "0183030131")]
        public void RtuFrame_IsByteIdenticalToThePreMigrationSnapshot(string label, string requestHex, string expectedHex)
        {
            byte[] response = Handle("MODBUS_RTU", requestHex);

            AssertSameBytes(label, expectedHex, response);
        }

        [Theory]
        [InlineData("fc01-read-coils", "010100000008F6", "0101012DD0")]
        [InlineData("fc03-read-holding-2", "0103000A0002F0", "010304112233444E")]
        [InlineData("fc06-write-register", "010600051234AE", "010600051234AE")]
        [InlineData("fc16-write-registers", "01100003000204006400651D", "011000030002EA")]
        [InlineData("fc11-comm-event-counter", "010BF4", "010B00000000F4")]
        [InlineData("fc03-qty-zero", "010300000000FC", "01830379")]
        public void AsciiFrame_IsByteIdenticalToThePreMigrationSnapshot(string label, string requestHex, string expectedHex)
        {
            byte[] response = Handle("MODBUS_ASCII", requestHex);

            AssertSameBytes(label, expectedHex, response);
        }

        [Theory]
        [InlineData("pdu-fc01", "0100000008", "01012D")]
        [InlineData("pdu-fc02", "0200000008", "020105")]
        [InlineData("pdu-fc03", "030000000A", "0314006400C8012C019001F4025802BC0320038403E8")]
        [InlineData("pdu-fc04", "0400000002", "0404D4310000")]
        [InlineData("pdu-fc05", "05000AFF00", "05000AFF00")]
        [InlineData("pdu-fc06", "0600051234", "0600051234")]
        [InlineData("pdu-fc15", "0F000000050115", "0F00000005")]
        [InlineData("pdu-fc16", "10000300050A00640065006600670068", "1000030005")]
        [InlineData("pdu-fc22", "160005FFFF00FF", "160005FFFF00FF")]
        [InlineData("pdu-fc11", "0B", "0B00000000")]
        [InlineData("pdu-fc-unmapped-0x7f", "7F", "FF01")]
        [InlineData("pdu-fc03-qty-zero", "0300000000", "8303")]
        [InlineData("pdu-fc05-illegal-value", "0500001234", "8503")]
        public void PduEntry_IsByteIdenticalToThePreMigrationSnapshot(string label, string requestHex, string expectedHex)
        {
            ModbusPduHandler handler = new(SeededStore());

            byte[] response = handler.HandlePdu(Convert.FromHexString(requestHex));

            AssertSameBytes(label, expectedHex, response);
        }

        // ---------------------------------------------------------------- 声明面归属（8 条 vs 11 条）

        /// <summary>
        ///     8 条基础命令：声明面**认领**（<c>TryHandle</c> 返回 true）。逐条给出真请求帧并断言归属 ——
        ///     没有这条锁，「语料里删掉一条命令」只会让该命令悄悄回落到手写分支（而分支已删 ⇒ IllegalFunction）。
        /// </summary>
        [Theory]
        [InlineData("1-read-coils", "010100000006010100000008")]
        [InlineData("2-read-discrete-inputs", "010200000006010200000008")]
        [InlineData("3-read-holding-registers", "01030000000601030000000A")]
        [InlineData("4-read-input-registers", "010400000006010400000002")]
        [InlineData("5-write-single-coil", "0105000000060105000AFF00")]
        [InlineData("6-write-single-register", "010600000006010600051234")]
        [InlineData("15-write-multiple-coils", "010800000008010F000000050115")]
        [InlineData("16-write-multiple-registers", "0109000000110110000300050A00640065006600670068")]
        public void Declaration_OwnsEachBasicCommand(string expectedOperation, string requestHex)
        {
            DataStore store = SeededStore();
            ModbusDeclarationGateway gateway = new(store, null);

            byte[] frame = Convert.FromHexString(requestHex);

            bool owned = gateway.TryHandleFrame("MODBUS_TCP", frame, out MSpecServerResponse response);

            Assert.True(owned, "声明面没有认领 " + expectedOperation + "（命令从语料里掉了？）");
            Assert.Equal(expectedOperation.Split('-', 2)[1], response.CommandCode);
            Assert.NotEmpty(response.Frame);
        }

        /// <summary>
        ///     11 条复合命令：声明面**认领**它们（<c>effect='custom'</c> + 登记的宿主扩展点）。
        ///     逐条给真请求帧并断言归属 —— 「语料里删掉一条」会让它变成未声明命令，
        ///     本用例立刻变红（而不是悄悄被别的路径接走）。
        /// </summary>
        [Theory]
        [InlineData("read-exception-status", "010C000000020107")]
        [InlineData("diagnostics", "010D00000006010800001234")]
        [InlineData("get-comm-event-counter", "010E00000002010B")]
        [InlineData("get-comm-event-log", "010F00000002010C")]
        [InlineData("report-server-id", "0110000000020111")]
        [InlineData("read-file-record", "01110000000A01140706000100000002")]
        [InlineData("write-file-record", "01120000000E01150B0600010001000200AA00BB")]
        [InlineData("mask-write-register", "010A0000000801160005FFFF00FF")]
        [InlineData("read-write-multiple-registers", "010B0000000F011700000002000400020411112222")]
        [InlineData("read-fifo-queue", "01130000000401180000")]
        [InlineData("read-device-identification", "011400000005012B0E0100")]
        public void Declaration_OwnsEachCompositeCommand(string expectedOperation, string requestHex)
        {
            DataStore store = SeededStore();
            ModbusDeclarationGateway gateway = new(store, null);

            byte[] frame = Convert.FromHexString(requestHex);

            bool owned = gateway.TryHandleFrame("MODBUS_TCP", frame, out MSpecServerResponse response);

            Assert.True(owned, "声明面没有认领复合命令 " + expectedOperation + "（命令从语料里掉了？）");
            Assert.Equal(expectedOperation, response.CommandCode);
            Assert.NotEmpty(response.Frame);
        }

        /// <summary>
        ///     三份 profile 各自认领同一批命令（RTU/ASCII 与 TCP 的差别只在判别参数与外壳回显）。
        /// </summary>
        [Theory]
        [InlineData("MODBUS_TCP")]
        [InlineData("MODBUS_RTU")]
        [InlineData("MODBUS_ASCII")]
        public void Declaration_OwnsTheBasicCommands_OnEveryDriver(string driverType)
        {
            DataStore store = SeededStore();
            store.WriteHoldingRegisters(10, [0x1122, 0x3344]);
            ModbusDeclarationGateway gateway = new(store, null);

            // 同一批语义请求的三种线上形态：TCP 带 MBAP，RTU 带 CRC，ASCII 带 LRC（后两者都是二进制 ADU）。
            byte[] frame = driverType switch
            {
                "MODBUS_TCP" => Convert.FromHexString("0103000000060103000A0002"),
                "MODBUS_RTU" => Convert.FromHexString("0103000A0002E409"),
                _ => Convert.FromHexString("0103000A0002F0")
            };

            Assert.True(gateway.TryHandleFrame(driverType, frame, out MSpecServerResponse response));
            Assert.Equal("read-holding-registers", response.CommandCode);
            Assert.True(response.IsSuccess, response.RejectionReason);

            // 外壳回显随 driver 变：TCP 回显事务号+站号，RTU/ASCII 只有地址 —— 但应答帧都能编出来。
            Assert.NotEmpty(response.Frame);
        }

        // ---------------------------------------------------------------- S1 判据（分派机制归零）

        /// <summary>
        ///     按 case 名（或命令码）的 C# 分派 = **0**：服务端工程里不再有这种分派。
        /// </summary>
        /// <remarks>
        ///     <para>
        ///         源码扫（先例：<c>ServerPduByteAssemblyLockTests</c> / <c>FramingTerminalStateLockTests</c>）：
        ///         分派是「声明面之外的第二实现」的痕迹 —— 编译通过不代表没回退。
        ///     </para>
        ///     <para>
        ///         🔴 判据分三层，缺一不可：
        ///         <list type="number">
        ///             <item><c>caseName switch</c> / <c>switch (caseName)</c> 归零；</item>
        ///             <item>「case 名 =&gt; 处理」的映射分支（<c>"ModbusPDU…Request" =&gt;</c>）归零；</item>
        ///             <item><c>ModbusPduHandler</c> 里不再有 <c>Dispatch</c> 方法 / <c>DispatchRequest</c> 入口。</item>
        ///         </list>
        ///         不算违规的是**诊断读数**（<c>ExtractRequestInfo</c> 按 case 名推事件面的数量）——
        ///         它不决定「谁来处理」，只影响事件参数字段。
        ///     </para>
        /// </remarks>
        [Fact]
        public void Handler_HasNoCommandDispatchLeft()
        {
            string root = RepoPath("src/protocols/Modbus/Transport.Modbus.Server");
            string[] files = Directory.GetFiles(root, "*.cs", SearchOption.AllDirectories)
                .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                    && !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
                .OrderBy(path => path, StringComparer.Ordinal)
                .ToArray();

            Assert.NotEmpty(files);

            List<string> caseSwitchOffenders = [];
            List<string> branchOffenders = [];
            foreach (string file in files)
            {
                // 只看代码行：注释里写「没有 caseName switch」是文档，不是分派。
                string source = string.Join(
                    "\n",
                    File.ReadAllLines(file).Where(line => !IsCommentLine(line)));

                foreach (Match match in Regex.Matches(source, @"caseName\s+switch|switch\s*\(\s*caseName\s*\)"))
                {
                    caseSwitchOffenders.Add(Path.GetFileName(file) + ": " + match.Value);
                }

                foreach (Match match in Regex.Matches(source, @"\""ModbusPDU[A-Za-z]+(Request|Response)\""\s*=>"))
                {
                    branchOffenders.Add(Path.GetFileName(file) + ": " + match.Value);
                }
            }

            Assert.True(caseSwitchOffenders.Count == 0,
                "S1 判据要求 0 处 caseName switch，实得：" + Environment.NewLine + string.Join(Environment.NewLine, caseSwitchOffenders));
            Assert.True(branchOffenders.Count == 0,
                "S1 判据要求 0 处「case 名 => 处理」分支，实得：" + Environment.NewLine + string.Join(Environment.NewLine, branchOffenders));

            string handlerSource = File.ReadAllText(Path.Combine(root, "ModbusPduHandler.cs"));
            Assert.DoesNotContain("DispatchRequest", handlerSource, StringComparison.Ordinal);
            Assert.DoesNotContain("private Dictionary<string, object>? Dispatch(", handlerSource, StringComparison.Ordinal);

            // 只被 8 条基础命令用到的手写编解码助手同样必须消失（值与字节的转换落在声明面的打包原语上）。
            Assert.DoesNotContain("CoilsToBytes", handlerSource, StringComparison.Ordinal);
            Assert.DoesNotContain("BytesToCoils", handlerSource, StringComparison.Ordinal);
            Assert.DoesNotContain("HandleReadBits", handlerSource, StringComparison.Ordinal);
            Assert.DoesNotContain("HandleReadRegisters", handlerSource, StringComparison.Ordinal);
            Assert.DoesNotContain("HandleWriteSingleCoil", handlerSource, StringComparison.Ordinal);
            Assert.DoesNotContain("HandleWriteSingleRegister", handlerSource, StringComparison.Ordinal);
            Assert.DoesNotContain("HandleWriteMultipleCoils", handlerSource, StringComparison.Ordinal);
            Assert.DoesNotContain("HandleWriteMultipleRegisters", handlerSource, StringComparison.Ordinal);

            // 11 条复合命令的手写分支同样必须消失（它们只剩「登记过的宿主扩展点」这一种形态）。
            foreach (string helper in new[]
            {
                "HandleMaskWriteRegister", "HandleReadWriteMultipleRegisters", "HandleReadExceptionStatus",
                "HandleDiagnostics", "HandleGetCommEventCounter", "HandleGetCommEventLog", "HandleReportSlaveId",
                "HandleReadFifoQueue", "HandleReadFileRecord", "HandleWriteFileRecord", "HandleReadDeviceIdentification"
            })
            {
                Assert.DoesNotContain(helper, handlerSource, StringComparison.Ordinal);
            }
        }

        // ---------------------------------------------------------------- fixtures

        /// <summary>逐字节相等，失败时把标签带进消息（否则 28 条用例只能说「某条字节不符」）。</summary>
        private static void AssertSameBytes(string label, string expectedHex, byte[] actual)
        {
            string actualHex = Convert.ToHexString(actual);
            Assert.True(
                string.Equals(expectedHex, actualHex, StringComparison.OrdinalIgnoreCase),
                label + " 迁移后字节漂移：期望 " + expectedHex + " 实得 " + actualHex);
        }

        private static byte[] Handle(string driverType, string requestHex)
        {
            ModbusPduHandler handler = new(SeededStore());
            ModbusPduHandler.AduProcessingResult result = handler.ProcessRequestAdu(driverType, Convert.FromHexString(requestHex));
            return result.ResponseFrame;
        }

        /// <summary>
        ///     探针同一份种子（读数来自它，所以这里必须逐值一致，否则对照表就不是同一输入）。
        /// </summary>
        private static DataStore SeededStore()
        {
            DataStore store = new();
            store.WriteHoldingRegisters(0, [0x0064, 0x00C8, 0x012C, 0x0190, 0x01F4, 0x0258, 0x02BC, 0x0320, 0x0384, 0x03E8]);
            store.WriteHoldingRegisters(10, [0x1122, 0x3344]);
            store.SetInputRegister(0, 0xD431);
            store.WriteCoils(0, [true, false, true, true, false, true, false, false]);
            store.SetDiscreteInput(0, true);
            store.SetDiscreteInput(2, true);
            return store;
        }

        /// <summary>注释行（<c>//</c> / <c>///</c> / <c>/*</c> / <c>*</c> 起头）不算代码。</summary>
        private static bool IsCommentLine(string line)
        {
            string trimmed = line.TrimStart();
            return trimmed.StartsWith("//", StringComparison.Ordinal)
                || trimmed.StartsWith("*", StringComparison.Ordinal)
                || trimmed.StartsWith("/*", StringComparison.Ordinal);
        }

        private static string RepoPath(string relativePath)
        {
            DirectoryInfo? current = new(AppContext.BaseDirectory);
            while (current is not null)
            {
                if (File.Exists(Path.Combine(current.FullName, "Transport.slnx")))
                {
                    return Path.Combine(current.FullName, relativePath.Replace('/', Path.DirectorySeparatorChar));
                }

                current = current.Parent;
            }

            throw new InvalidOperationException("Transport.slnx not found above " + AppContext.BaseDirectory);
        }
    }
}
