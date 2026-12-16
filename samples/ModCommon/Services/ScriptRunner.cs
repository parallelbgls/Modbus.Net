using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using Transport.Modbus;

namespace ModCommon.Services
{
    /// <summary>一条脚本用例的执行结果。</summary>
    public sealed record ScriptCaseResult(ScriptCase Case, bool Passed, string Message)
    {
        /// <summary>结果日志行（时间源由调用方注入，格式为推断）。</summary>
        public string ToLogLine(DateTimeOffset timestamp) =>
            $"{timestamp.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)} " +
            $"{(Passed ? "PASS" : "FAIL")} {Case.Name}: {Message}";
    }

    /// <summary>
    ///     Run Script 的执行引擎（parity §5）：把 <see cref="ScriptCase" /> 编成原始 Modbus PDU，
    ///     经 <see cref="IModbusRawFrameCodec" /> 成帧（MBAP / RTU CRC / ASCII LRC），通过注入的
    ///     <c>transceive</c> 发收，再按控制码判定。
    ///     <list type="bullet">
    ///         <item><c>T</c> 校验响应数据；<c>D</c> 只校验数量；</item>
    ///         <item><c>C</c> 故意把帧尾字节改坏（RTU=CRC；MBAP 无校验字段 → 改 PDU 末字节，**推断**）；</item>
    ///         <item><c>1..9</c> 期望对应异常码；<c>R</c> 期望无应答；</item>
    ///         <item><c>%N</c>（参考件注释）对 FC03/04 的 16 位寄存器按 ±N% 容差比较。</item>
    ///     </list>
    ///     支持单步（<see cref="RunNextAsync" />）、循环（<see cref="RunLoopAsync" />）与注入的时间源/日志行回调。
    /// </summary>
    public sealed class ScriptRunner
    {
        private readonly IReadOnlyList<ScriptCase> _cases;
        private readonly IModbusRawFrameCodec _frameCodec;
        private readonly Func<byte[], CancellationToken, Task<byte[]?>> _transceive;
        private readonly Func<DateTimeOffset> _clock;
        private readonly Action<string>? _logWriter;
        private readonly List<ScriptCaseResult> _results = [];

        public ScriptRunner(
            IReadOnlyList<ScriptCase> cases,
            IModbusRawFrameCodec frameCodec,
            Func<byte[], CancellationToken, Task<byte[]?>> transceive,
            Func<DateTimeOffset>? clock = null,
            Action<string>? logWriter = null)
        {
            _cases = cases ?? throw new ArgumentNullException(nameof(cases));
            _frameCodec = frameCodec ?? throw new ArgumentNullException(nameof(frameCodec));
            _transceive = transceive ?? throw new ArgumentNullException(nameof(transceive));
            _clock = clock ?? (() => DateTimeOffset.Now);
            _logWriter = logWriter;
        }

        /// <summary>已执行完的用例累计结果。</summary>
        public IReadOnlyList<ScriptCaseResult> Results => _results;

        /// <summary>单步游标（下一条要执行的用例下标；等于 <see cref="ScriptCaseCount" /> 即跑完）。</summary>
        public int NextIndex { get; private set; }

        public int ScriptCaseCount => _cases.Count;

        public bool IsComplete => NextIndex >= _cases.Count;

        /// <summary>单步：执行下一条用例并写日志；已跑完返回 <c>null</c>。</summary>
        public async Task<ScriptCaseResult?> RunNextAsync(CancellationToken ct = default)
        {
            if (IsComplete) return null;

            ScriptCase scriptCase = _cases[NextIndex];
            NextIndex++;
            return await ExecuteAndRecordAsync(scriptCase, ct);
        }

        /// <summary>从当前游标跑完剩余全部用例。</summary>
        public async Task<IReadOnlyList<ScriptCaseResult>> RunAllAsync(CancellationToken ct = default)
        {
            List<ScriptCaseResult> produced = [];
            while (!IsComplete)
            {
                ScriptCaseResult? result = await RunNextAsync(ct);
                if (result is not null) produced.Add(result);
            }

            return produced;
        }

        /// <summary>循环执行整份脚本 <paramref name="iterations" /> 次，每轮之间等待 <paramref name="delayMs" /> 毫秒。</summary>
        public async Task<IReadOnlyList<ScriptCaseResult>> RunLoopAsync(
            int iterations, int delayMs = 0, CancellationToken ct = default)
        {
            if (iterations < 1) throw new ArgumentOutOfRangeException(nameof(iterations));
            if (delayMs < 0) throw new ArgumentOutOfRangeException(nameof(delayMs));

            List<ScriptCaseResult> produced = [];
            for (int iteration = 0; iteration < iterations; iteration++)
            {
                foreach (ScriptCase scriptCase in _cases)
                {
                    ct.ThrowIfCancellationRequested();
                    produced.Add(await ExecuteAndRecordAsync(scriptCase, ct));
                }

                if (iteration < iterations - 1 && delayMs > 0)
                    await Task.Delay(delayMs, ct);
            }

            NextIndex = _cases.Count;
            return produced;
        }

        private async Task<ScriptCaseResult> ExecuteAndRecordAsync(ScriptCase scriptCase, CancellationToken ct)
        {
            ScriptCaseResult result = await ExecuteAsync(scriptCase, ct);
            _results.Add(result);
            _logWriter?.Invoke(result.ToLogLine(_clock()));
            return result;
        }

        private async Task<ScriptCaseResult> ExecuteAsync(ScriptCase scriptCase, CancellationToken ct)
        {
            byte[] requestPdu;
            byte[] requestFrame;
            try
            {
                requestPdu = BuildRequestPdu(scriptCase);
                requestFrame = _frameCodec.WrapPdu(requestPdu, scriptCase.Node);
                if (IsBadChecksum(scriptCase.ControlCode))
                    CorruptFrame(requestFrame);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return new ScriptCaseResult(scriptCase, false, "Cannot build request: " + ex.Message);
            }

            byte[]? responseFrame = await _transceive(requestFrame, ct);

            if (responseFrame is null || responseFrame.Length == 0)
            {
                if (IsExpectNoResponse(scriptCase.ControlCode))
                    return new ScriptCaseResult(scriptCase, true, "No response as expected");
                if (IsBadChecksum(scriptCase.ControlCode))
                    return new ScriptCaseResult(scriptCase, true, "Malformed request rejected (no response)");
                return new ScriptCaseResult(scriptCase, false, "No response");
            }

            ModbusRawResponse response;
            try
            {
                response = _frameCodec.UnwrapPdu(requestFrame, responseFrame);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                if (IsBadChecksum(scriptCase.ControlCode))
                    return new ScriptCaseResult(scriptCase, true, "Malformed request rejected (invalid frame)");
                return new ScriptCaseResult(scriptCase, false, "Invalid response: " + ex.Message);
            }

            if (response.IsException)
            {
                byte code = response.ExceptionCode;
                if (IsBadChecksum(scriptCase.ControlCode))
                    return new ScriptCaseResult(scriptCase, true, $"Malformed request rejected (exception {code:D2})");

                if (TryGetExpectedExceptionCode(scriptCase.ControlCode, out byte expected))
                {
                    return code == expected
                        ? new ScriptCaseResult(scriptCase, true, $"Exception {code:D2} received")
                        : new ScriptCaseResult(scriptCase, false, $"Exception {code:D2}, expected {expected:D2}");
                }

                return new ScriptCaseResult(scriptCase, false, $"Unexpected exception {code:D2}");
            }

            if (IsBadChecksum(scriptCase.ControlCode))
                return new ScriptCaseResult(scriptCase, false, "Slave accepted the malformed request");
            if (IsExpectNoResponse(scriptCase.ControlCode))
                return new ScriptCaseResult(scriptCase, false, "Unexpected response");

            return EvaluateNormalResponse(scriptCase, requestPdu, response.Pdu);
        }

        private static ScriptCaseResult EvaluateNormalResponse(ScriptCase scriptCase, byte[] requestPdu, byte[] responsePdu)
        {
            if (responsePdu.Length == 0 || responsePdu[0] != scriptCase.FunctionCode)
                return new ScriptCaseResult(scriptCase, false, "Response function code mismatch");

            switch (scriptCase.FunctionCode)
            {
                case 0x01:
                case 0x02:
                {
                    if (!TryEvaluateRead(scriptCase, responsePdu, bits: true, out string message))
                        return new ScriptCaseResult(scriptCase, false, message);
                    return new ScriptCaseResult(scriptCase, true, message);
                }
                case 0x03:
                case 0x04:
                {
                    if (!TryEvaluateRead(scriptCase, responsePdu, bits: false, out string message))
                        return new ScriptCaseResult(scriptCase, false, message);
                    return new ScriptCaseResult(scriptCase, true, message);
                }
                case 0x05:
                case 0x06:
                case 0x0F:
                case 0x10:
                {
                    bool ok = responsePdu.Length >= 5 && requestPdu.Length >= 5
                              && responsePdu.AsSpan(0, 5).SequenceEqual(requestPdu.AsSpan(0, 5));
                    return ok
                        ? new ScriptCaseResult(scriptCase, true, "Write acknowledged")
                        : new ScriptCaseResult(scriptCase, false, "Write response mismatch");
                }
                default:
                    return new ScriptCaseResult(scriptCase, false,
                        $"Unsupported function code {scriptCase.FunctionCode}");
            }
        }

        private static bool TryEvaluateRead(ScriptCase scriptCase, byte[] responsePdu, bool bits, out string message)
        {
            message = string.Empty;
            if (responsePdu.Length < 2)
            {
                message = "Truncated response";
                return false;
            }

            int byteCount = responsePdu[1];
            int expectedByteCount = bits ? (scriptCase.Length + 7) / 8 : scriptCase.Length * 2;
            byte[] actual = responsePdu.Length >= 2 + byteCount
                ? responsePdu.AsSpan(2, byteCount).ToArray()
                : responsePdu.AsSpan(2).ToArray();

            if (scriptCase.ControlCode == "D")
            {
                if (byteCount != expectedByteCount || actual.Length != expectedByteCount)
                {
                    message = $"Quantity mismatch: response {byteCount}, expected {expectedByteCount}";
                    return false;
                }

                message = "Quantity verified";
                return true;
            }

            if (byteCount != expectedByteCount || actual.Length < expectedByteCount)
            {
                message = $"Quantity mismatch: response {byteCount}, expected {expectedByteCount}";
                return false;
            }

            if (bits)
            {
                if (!TryGetBitPattern(scriptCase, out ulong pattern))
                {
                    message = "Invalid bit DATA field";
                    return false;
                }

                byte[] expectedBits = new byte[expectedByteCount];
                for (int i = 0; i < scriptCase.Length; i++)
                {
                    if (((pattern >> i) & 1) != 0) expectedBits[i / 8] |= (byte)(1 << (i % 8));
                }

                bool equal = actual.AsSpan(0, expectedByteCount).SequenceEqual(expectedBits);
                message = equal ? "Data verified" : "Data mismatch";
                return equal;
            }

            if (scriptCase.ControlCode.StartsWith('%') && int.TryParse(scriptCase.ControlCode[1..],
                    NumberStyles.Integer, CultureInfo.InvariantCulture, out int percent))
            {
                if (!TryParseRegisters(scriptCase.DataFields, out ushort[] toleranceExpected)
                    || toleranceExpected.Length != scriptCase.Length)
                {
                    message = "Invalid DATA field";
                    return false;
                }

                for (int i = 0; i < toleranceExpected.Length; i++)
                {
                    ushort actualReg = (ushort)((actual[i * 2] << 8) | actual[i * 2 + 1]);
                    double delta = Math.Abs(actualReg - (double)toleranceExpected[i]);
                    double allowed = Math.Abs(toleranceExpected[i]) * percent / 100.0;
                    if (delta > allowed + 1e-9)
                    {
                        message = "Data mismatch";
                        return false;
                    }
                }

                message = "Data verified";
                return true;
            }

            if (!TryParseRegisters(scriptCase.DataFields, out ushort[] expectedRegs))
            {
                message = "Invalid DATA field";
                return false;
            }

            if (expectedRegs.Length != scriptCase.Length)
            {
                message = $"DATA fields give {expectedRegs.Length} registers, LENGTH is {scriptCase.Length}";
                return false;
            }

            for (int i = 0; i < expectedRegs.Length; i++)
            {
                ushort actualReg = (ushort)((actual[i * 2] << 8) | actual[i * 2 + 1]);
                if (actualReg != expectedRegs[i])
                {
                    message = "Data mismatch";
                    return false;
                }
            }

            message = "Data verified";
            return true;
        }

        private static byte[] BuildRequestPdu(ScriptCase scriptCase)
        {
            byte fc = scriptCase.FunctionCode;
            int address = scriptCase.Address;
            int length = scriptCase.Length;
            byte addrHi = (byte)(address >> 8);
            byte addrLo = (byte)address;

            switch (fc)
            {
                case 0x01:
                case 0x02:
                case 0x03:
                case 0x04:
                    return
                    [
                        fc, addrHi, addrLo,
                        (byte)(length >> 8), (byte)length,
                    ];
                case 0x05:
                {
                    if (!TryGetFirstInteger(scriptCase, out ulong raw))
                        throw new InvalidOperationException("FC05 requires a DATA value");
                    ushort value = raw != 0 ? (ushort)0xFF00 : (ushort)0x0000;
                    return [fc, addrHi, addrLo, (byte)(value >> 8), (byte)value];
                }
                case 0x06:
                {
                    if (!TryParseRegisters(scriptCase.DataFields, out ushort[] regs) || regs.Length < 1)
                        throw new InvalidOperationException("FC06 requires one register value");
                    return [fc, addrHi, addrLo, (byte)(regs[0] >> 8), (byte)regs[0]];
                }
                case 0x0F:
                {
                    if (!TryGetBitPattern(scriptCase, out ulong pattern))
                        throw new InvalidOperationException("FC15 requires a numeric DATA bit pattern");
                    bool[] bits = new bool[length];
                    for (int i = 0; i < length; i++) bits[i] = ((pattern >> i) & 1) != 0;
                    byte[] bitmap = ForceCoilsController.PackBits(bits);
                    byte[] pdu = new byte[6 + bitmap.Length];
                    pdu[0] = fc;
                    pdu[1] = addrHi;
                    pdu[2] = addrLo;
                    pdu[3] = (byte)(length >> 8);
                    pdu[4] = (byte)length;
                    pdu[5] = (byte)bitmap.Length;
                    bitmap.CopyTo(pdu, 6);
                    return pdu;
                }
                case 0x10:
                {
                    if (!TryParseRegisters(scriptCase.DataFields, out ushort[] regs))
                        throw new InvalidOperationException("Invalid DATA fields");
                    if (regs.Length != length)
                        throw new InvalidOperationException($"DATA fields give {regs.Length} registers, LENGTH is {length}");
                    byte[] payload = PresetRegsController.PackRegisters(regs);
                    byte[] pdu = new byte[6 + payload.Length];
                    pdu[0] = fc;
                    pdu[1] = addrHi;
                    pdu[2] = addrLo;
                    pdu[3] = (byte)(length >> 8);
                    pdu[4] = (byte)length;
                    pdu[5] = (byte)payload.Length;
                    payload.CopyTo(pdu, 6);
                    return pdu;
                }
                default:
                    throw new InvalidOperationException($"Unsupported function code {fc}");
            }
        }

        /// <summary>DATA 字段 → 16 位寄存器序列：浮点占两个寄存器（高字在前），0x 十六进制/十进制按 16/32 位。</summary>
        private static bool TryParseRegisters(IReadOnlyList<string> dataFields, out ushort[] registers)
        {
            List<ushort> regs = [];
            Span<byte> bytes = stackalloc byte[4];
            foreach (string token in dataFields)
            {
                if (token.Length == 0) continue;
                if (IsFloatingToken(token))
                {
                    if (!float.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out float f))
                    {
                        registers = [];
                        return false;
                    }

                    BinaryPrimitives.WriteSingleBigEndian(bytes, f);
                    regs.Add(BinaryPrimitives.ReadUInt16BigEndian(bytes));
                    regs.Add(BinaryPrimitives.ReadUInt16BigEndian(bytes[2..]));
                    continue;
                }

                if (!TryParseIntegerToken(token, out ulong value)) { registers = []; return false; }
                if (value > 0xFFFF)
                {
                    if (value > 0xFFFFFFFF) { registers = []; return false; }
                    regs.Add((ushort)(value >> 16));
                    regs.Add((ushort)(value & 0xFFFF));
                }
                else
                {
                    regs.Add((ushort)value);
                }
            }

            registers = regs.ToArray();
            return registers.Length > 0 || dataFields.Count == 0;
        }

        private static bool TryGetBitPattern(ScriptCase scriptCase, out ulong pattern)
        {
            pattern = 0;
            string? token = scriptCase.DataFields.FirstOrDefault(t => t.Length > 0);
            return token is not null && TryParseIntegerToken(token, out pattern);
        }

        private static bool TryGetFirstInteger(ScriptCase scriptCase, out ulong value)
        {
            value = 0;
            string? token = scriptCase.DataFields.FirstOrDefault(t => t.Length > 0);
            return token is not null && TryParseIntegerToken(token, out value);
        }

        private static bool IsFloatingToken(string token) =>
            token.Contains('.') || token.Contains('e', StringComparison.OrdinalIgnoreCase);

        private static bool TryParseIntegerToken(string token, out ulong value)
        {
            if (token.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                return ulong.TryParse(token[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out value);
            return ulong.TryParse(token, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
        }

        private static bool IsBadChecksum(string controlCode) => controlCode == "C";

        private static bool IsExpectNoResponse(string controlCode) => controlCode == "R";

        private static bool TryGetExpectedExceptionCode(string controlCode, out byte code)
        {
            code = 0;
            if (controlCode.Length == 1 && controlCode[0] is >= '1' and <= '9')
            {
                code = (byte)(controlCode[0] - '0');
                return true;
            }

            return false;
        }

        /// <summary>
        ///     `C` 控制码：把帧尾改坏。RTU = CRC 高字节（最后 1 字节）、ASCII = LRC 的十六进制字符；
        ///     MBAP（parity §5 的 CRC 概念在 TCP 上不存在）改 PDU 最后一字节 —— **推断**。
        /// </summary>
        private static void CorruptFrame(byte[] frame)
        {
            if (frame.Length == 0) return;

            if (frame.Length >= 2 && frame[^2] == 0x0D && frame[^1] == 0x0A)
            {
                // ASCII 帧：`:` + hex … + LRC(2 hex) + CRLF。翻转 LRC 的第一个十六进制字符。
                int index = frame.Length - 3;
                if (index >= 0) frame[index] = frame[index] == (byte)'0' ? (byte)'1' : (byte)'0';
                return;
            }

            frame[^1] ^= 0x01;
        }
    }
}
