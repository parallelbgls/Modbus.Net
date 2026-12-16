using ModCommon.Models;
using ModCommon.Services;

namespace Transport.ModScanSim.Tests
{
    /// <summary>
    ///     Setup ▸ Extended ▸ Force Coils（FC15）的对话框逻辑锁（parity §4.5）：
    ///     一级 `Slave Device:` / `Address:` / `Number of Points:`（1–2000 = FC15 单帧上限），
    ///     二级逐线圈 ON/OFF → 位图（每字节 8 个线圈，第一个线圈 = 首字节 bit0）。
    /// </summary>
    public class ForceCoilsControllerTests
    {
        [Theory]
        [InlineData("1", 1)]
        [InlineData(" 247 ", 247)]
        [InlineData("0", 0)]
        [InlineData("255", 255)]
        public void TryParseSlaveDevice_Valid(string text, int expected)
        {
            Assert.True(ForceCoilsController.TryParseSlaveDevice(text, out int node));
            Assert.Equal(expected, node);
        }

        [Theory]
        [InlineData("")]
        [InlineData("abc")]
        [InlineData("256")]
        [InlineData("-1")]
        public void TryParseSlaveDevice_Invalid(string text)
        {
            Assert.False(ForceCoilsController.TryParseSlaveDevice(text, out _));
        }

        [Theory]
        [InlineData("0", 0)]
        [InlineData("65535", 65535)]
        [InlineData(" 00042 ", 42)]
        public void TryParseAddress_Valid(string text, int expected)
        {
            Assert.True(ForceCoilsController.TryParseAddress(text, out int address));
            Assert.Equal(expected, address);
        }

        [Theory]
        [InlineData("")]
        [InlineData("-1")]
        [InlineData("65536")]
        [InlineData("x")]
        public void TryParseAddress_Invalid(string text)
        {
            Assert.False(ForceCoilsController.TryParseAddress(text, out _));
        }

        [Theory]
        [InlineData("1", 1)]
        [InlineData("10", 10)]
        [InlineData("2000", 2000)]
        public void TryParsePointCount_Valid(string text, int expected)
        {
            Assert.True(ForceCoilsController.TryParsePointCount(text, out int count));
            Assert.Equal(expected, count);
        }

        [Theory]
        [InlineData("")]
        [InlineData("0")]
        [InlineData("2001")]
        [InlineData("-3")]
        [InlineData("x")]
        public void TryParsePointCount_Invalid(string text)
        {
            // 2000 = Modbus FC15 单帧上限（0x07B0）——超上限在发帧前就拒绝。
            Assert.False(ForceCoilsController.TryParsePointCount(text, out _));
            Assert.Equal(2000, ForceCoilsController.MaxPoints);
        }

        [Fact]
        public void TryBuildRequest_ValidFields_BuildsHeader()
        {
            Assert.True(ForceCoilsController.TryBuildRequest("1", "19", "10", out ForceCoilsRequest request));

            Assert.Equal(1, request.Node);
            Assert.Equal(19, request.Address);
            Assert.Equal(10, request.Count);
        }

        [Theory]
        [InlineData("", "1", "1")]
        [InlineData("1", "", "1")]
        [InlineData("1", "1", "")]
        [InlineData("1", "1", "0")]
        [InlineData("256", "1", "1")]
        public void TryBuildRequest_InvalidField_Rejected(string slave, string address, string count)
        {
            Assert.False(ForceCoilsController.TryBuildRequest(slave, address, count, out _));
        }

        [Fact]
        public void PackBits_FirstCoilIsBitZeroOfTheFirstByte()
        {
            // 10 个线圈：0=ON 1=OFF 2=ON 3=ON 4..7=OFF → 首字节 0b00001101 = 0x0D；
            // 第 9 个（索引 8）ON → 第二字节 0x01。
            bool[] values = [true, false, true, true, false, false, false, false, true, false];

            Assert.Equal([0x0D, 0x01], ForceCoilsController.PackBits(values));
        }

        [Fact]
        public void PackBits_EightCoils_FillExactlyOneByte()
        {
            Assert.Equal([0x81], ForceCoilsController.PackBits([true, false, false, false, false, false, false, true]));
            Assert.Equal([0xFF], ForceCoilsController.PackBits([true, true, true, true, true, true, true, true]));
        }

        [Fact]
        public void PackBits_Empty_IsEmpty()
        {
            Assert.Empty(ForceCoilsController.PackBits([]));
        }
    }

    /// <summary>
    ///     Setup ▸ Extended ▸ Preset Regs（FC16）的对话框逻辑锁（parity §4.5）：
    ///     一级 `Slave Device:` / `Address:` / `Number of Points:`（1–123 = FC16 上限 0x7B）；
    ///     二级逐寄存器输入**进制随当前显示格式**，右侧 `To File` / `From File` 存盘/读回。
    /// </summary>
    public class PresetRegsControllerTests
    {
        [Theory]
        [InlineData("1", 1)]
        [InlineData("123", 123)]
        public void TryParseRegisterCount_Valid(string text, int expected)
        {
            Assert.True(PresetRegsController.TryParseRegisterCount(text, out int count));
            Assert.Equal(expected, count);
        }

        [Theory]
        [InlineData("")]
        [InlineData("0")]
        [InlineData("124")]
        [InlineData("-1")]
        [InlineData("x")]
        public void TryParseRegisterCount_Invalid(string text)
        {
            Assert.False(PresetRegsController.TryParseRegisterCount(text, out _));
            Assert.Equal(123, PresetRegsController.MaxRegisters);
        }

        [Fact]
        public void TryBuildRequest_ValidFields_BuildsHeader()
        {
            Assert.True(PresetRegsController.TryBuildRequest("2", "100", "3", out PresetRegsRequest request));

            Assert.Equal(2, request.Node);
            Assert.Equal(100, request.Address);
            Assert.Equal(3, request.Count);
        }

        [Theory]
        [InlineData("", "1", "1")]
        [InlineData("1", "", "1")]
        [InlineData("1", "1", "0")]
        [InlineData("1", "65536", "1")]
        public void TryBuildRequest_InvalidField_Rejected(string slave, string address, string count)
        {
            Assert.False(PresetRegsController.TryBuildRequest(slave, address, count, out _));
        }

        [Theory]
        [InlineData("15", DisplayFormat.Decimal, 15)]
        [InlineData("000A", DisplayFormat.Hex, 10)]
        [InlineData("0x10", DisplayFormat.Hex, 16)]
        [InlineData("101", DisplayFormat.Binary, 5)]
        [InlineData("-1", DisplayFormat.Integer, 65535)]
        public void TryParseRegisterValue_HonoursTheDisplayFormat(string text, DisplayFormat format, ushort expected)
        {
            Assert.True(PresetRegsController.TryParseRegisterValue(text, format, out ushort value));
            Assert.Equal(expected, value);
        }

        [Theory]
        [InlineData("", DisplayFormat.Decimal)]
        [InlineData("zz", DisplayFormat.Hex)]
        [InlineData("65536", DisplayFormat.Decimal)]
        public void TryParseRegisterValue_Invalid_Rejected(string text, DisplayFormat format)
        {
            Assert.False(PresetRegsController.TryParseRegisterValue(text, format, out _));
        }

        [Fact]
        public void TryParseValues_Decimal_Hex_Binary()
        {
            Assert.True(PresetRegsController.TryParseValues(["10", "20"], DisplayFormat.Decimal, out ushort[] dec, out int idx));
            Assert.Equal([10, 20], dec);
            Assert.Equal(-1, idx);

            Assert.True(PresetRegsController.TryParseValues(["000A", "00FF"], DisplayFormat.Hex, out ushort[] hex, out _));
            Assert.Equal([10, 255], hex);

            Assert.True(PresetRegsController.TryParseValues(["0000000000001010"], DisplayFormat.Binary, out ushort[] bin, out _));
            Assert.Equal([10], bin);
        }

        [Fact]
        public void TryParseValues_ReportsTheFirstBadRow()
        {
            Assert.False(PresetRegsController.TryParseValues(["10", "oops", "30"], DisplayFormat.Decimal, out _, out int failedIndex));
            Assert.Equal(1, failedIndex);
        }

        [Fact]
        public void FormatValues_FollowsTheDisplayFormat()
        {
            Assert.Equal(["10", "255"], PresetRegsController.FormatValues([10, 255], DisplayFormat.Decimal));
            Assert.Equal(["000A", "00FF"], PresetRegsController.FormatValues([10, 255], DisplayFormat.Hex));
            Assert.Equal(["0000000000001010"], PresetRegsController.FormatValues([10], DisplayFormat.Binary));
        }

        [Fact]
        public void FormatValues_RoundTripsThroughTryParseValues()
        {
            ushort[] values = [0, 1, 0x1234, 0xFFFF];
            foreach (DisplayFormat format in new[] { DisplayFormat.Decimal, DisplayFormat.Hex, DisplayFormat.Binary, DisplayFormat.Integer })
            {
                string[] texts = PresetRegsController.FormatValues(values, format);
                Assert.True(PresetRegsController.TryParseValues(texts, format, out ushort[] parsed, out _), format.ToString());
                Assert.Equal(values, parsed);
            }
        }

        [Fact]
        public void PackRegisters_EachRegisterIsTwoBytesBigEndian()
        {
            Assert.Equal([0x12, 0x34, 0xAB, 0xCD], PresetRegsController.PackRegisters([0x1234, 0xABCD]));
            Assert.Empty(PresetRegsController.PackRegisters([]));
        }

        // ── To File / From File ────────────────────────────────────────

        [Fact]
        public void FileText_IsOneDecimalRegisterPerLine_AndRoundTrips()
        {
            string text = PresetRegsController.FormatFileText([0, 10, 65535]);
            Assert.Equal("0\n10\n65535\n", text);

            Assert.True(PresetRegsController.TryParseFileText(text, out ushort[] values));
            Assert.Equal([0, 10, 65535], values);
        }

        [Theory]
        [InlineData("")]
        [InlineData("10\nnot-a-number\n")]
        [InlineData("65536\n")]
        [InlineData("-1\n")]
        public void FileText_RejectsInvalidContent(string text)
        {
            Assert.False(PresetRegsController.TryParseFileText(text, out _));
        }

        [Fact]
        public void SaveValues_And_TryLoadValues_RoundTripThroughDisk()
        {
            string dir = Path.Combine(Path.GetTempPath(), "modscan-presetregs-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string path = Path.Combine(dir, "regs.txt");
                PresetRegsController.SaveValues(path, [1, 2, 0x1234]);

                Assert.True(PresetRegsController.TryLoadValues(path, out ushort[] loaded));
                Assert.Equal([1, 2, 0x1234], loaded);
            }
            finally
            {
                Directory.Delete(dir, recursive: true);
            }
        }

        [Fact]
        public void TryLoadValues_MissingFile_ReturnsFalse()
        {
            Assert.False(PresetRegsController.TryLoadValues(
                Path.Combine(Path.GetTempPath(), "no-such-" + Guid.NewGuid().ToString("N") + ".txt"), out _));
        }
    }

    /// <summary>
    ///     Setup ▸ Extended ▸ Mask Write（FC22）的对话框逻辑锁（parity §4.5）：
    ///     AND Mask / OR Mask 各 16 个位（4-4-4-4 分组），位 → 16 位掩码。
    /// </summary>
    public class MaskWriteControllerTests
    {
        [Theory]
        [InlineData("1", 1)]
        [InlineData("0", 0)]
        [InlineData("255", 255)]
        public void TryParseNode_Valid(string text, int expected)
        {
            Assert.True(MaskWriteController.TryParseNode(text, out int node));
            Assert.Equal(expected, node);
        }

        [Theory]
        [InlineData("")]
        [InlineData("256")]
        [InlineData("-1")]
        [InlineData("x")]
        public void TryParseNode_Invalid(string text)
        {
            Assert.False(MaskWriteController.TryParseNode(text, out _));
        }

        [Theory]
        [InlineData("4", 4)]
        [InlineData("0", 0)]
        [InlineData("65535", 65535)]
        public void TryParseAddress_Valid(string text, int expected)
        {
            Assert.True(MaskWriteController.TryParseAddress(text, out int address));
            Assert.Equal(expected, address);
        }

        [Theory]
        [InlineData("")]
        [InlineData("65536")]
        [InlineData("-1")]
        public void TryParseAddress_Invalid(string text)
        {
            Assert.False(MaskWriteController.TryParseAddress(text, out _));
        }

        [Fact]
        public void BitsToMask_BitIndexIsTheBitNumber()
        {
            // spec 例子：AND 0x00F2 / OR 0x0025 —— bits[0] 是最低位。
            Assert.Equal((ushort)0x00F2, MaskWriteController.BitsToMask(MaskWriteController.MaskToBits(0x00F2)));
            Assert.Equal((ushort)0x0025, MaskWriteController.BitsToMask(MaskWriteController.MaskToBits(0x0025)));

            bool[] bits = new bool[16];
            bits[0] = true;
            Assert.Equal((ushort)0x0001, MaskWriteController.BitsToMask(bits));

            bits[15] = true;
            bits[4] = true;
            Assert.Equal((ushort)0x8011, MaskWriteController.BitsToMask(bits));
        }

        [Fact]
        public void MaskToBits_And_BitsToMask_AreInverses()
        {
            foreach (ushort mask in new ushort[] { 0x0000, 0xFFFF, 0x1234, 0x8001, 0x00F2 })
            {
                bool[] bits = MaskWriteController.MaskToBits(mask);
                Assert.Equal(16, bits.Length);
                Assert.Equal(mask, MaskWriteController.BitsToMask(bits));
            }
        }

        [Fact]
        public void TryBuildRequest_ValidFields_BuildsRequest()
        {
            Assert.True(MaskWriteController.TryBuildRequest("1", "4", 0x00F2, 0x0025, out MaskWriteRequest request));

            Assert.Equal(1, request.Node);
            Assert.Equal(4, request.Address);
            Assert.Equal(0x00F2, request.AndMask);
            Assert.Equal(0x0025, request.OrMask);
            Assert.Equal(0x16, MaskWriteController.FcMaskWriteRegister);
        }

        [Theory]
        [InlineData("", "4")]
        [InlineData("1", "")]
        [InlineData("256", "4")]
        [InlineData("1", "65536")]
        public void TryBuildRequest_InvalidField_Rejected(string node, string address)
        {
            Assert.False(MaskWriteController.TryBuildRequest(node, address, 0, 0, out _));
        }
    }

    /// <summary>
    ///     Setup ▸ Extended ▸ User Msg 的命令串解析/结果格式化锁（parity §4.5）。
    /// </summary>
    public class UserMsgControllerTests
    {
        [Theory]
        [InlineData("01 03 00 00 00 01", new byte[] { 0x01, 0x03, 0x00, 0x00, 0x00, 0x01 })]
        [InlineData("010300000001", new byte[] { 0x01, 0x03, 0x00, 0x00, 0x00, 0x01 })]
        [InlineData("0x01,0x03", new byte[] { 0x01, 0x03 })]
        [InlineData("  0A \n 0b ", new byte[] { 0x0A, 0x0B })]
        public void TryParseCommand_AcceptsHexBytes(string text, byte[] expected)
        {
            Assert.True(UserMsgController.TryParseCommand(text, out byte[] command));
            Assert.Equal(expected, command);
        }

        [Theory]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData("0")]
        [InlineData("0x")]
        [InlineData("zz")]
        [InlineData("01 0")]
        public void TryParseCommand_RejectsInvalidText(string text)
        {
            Assert.False(UserMsgController.TryParseCommand(text, out _));
        }

        [Fact]
        public void FormatResponse_IsSpacedUppercaseHex()
        {
            Assert.Equal("01 03 02 00 0A", UserMsgController.FormatResponse([0x01, 0x03, 0x02, 0x00, 0x0A]));
            Assert.Equal(string.Empty, UserMsgController.FormatResponse([]));
            Assert.Equal(string.Empty, UserMsgController.FormatResponse(null));
        }
    }
}
