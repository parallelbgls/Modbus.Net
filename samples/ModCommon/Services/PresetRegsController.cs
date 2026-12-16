using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using ModCommon.Models;

namespace ModCommon.Services
{
    /// <summary>
    ///     Preset Regs（FC16 Preset Multiple Registers）一级对话框的校验结果：
    ///     slave（`Slave Device:`）/ 起始点地址（`Address:`）/ 寄存器个数（`Number of Points:`）。
    /// </summary>
    public readonly record struct PresetRegsRequest(int Node, int Address, int Count);

    /// <summary>
    ///     Setup ▸ Extended ▸ Preset Regs 的对话框逻辑（parity §4.5：帮助正文规定两级 +
    ///     逐寄存器输入进制随显示格式 + 右侧 `To File` / `From File`）。纯函数，无 UI 依赖。
    /// </summary>
    public static class PresetRegsController
    {
        /// <summary>FC16 Preset Multiple Registers。</summary>
        public const byte FcPresetMultipleRegisters = 0x10;

        /// <summary>Modbus FC16 单帧上限：123 个寄存器（0x7B）。</summary>
        public const int MaxRegisters = 123;

        /// <summary>`Slave Device:` 字段 —— slave/device id，0–255。</summary>
        public static bool TryParseSlaveDevice(string text, out int node) =>
            WriteRegisterController.TryParseNode(text, out node);

        /// <summary>`Address:` 字段 —— 协议地址，0–65535。</summary>
        public static bool TryParseAddress(string text, out int address) =>
            WriteRegisterController.TryParseAddress(text, out address);

        /// <summary>`Number of Points:` 字段 —— 寄存器个数，1–123。</summary>
        public static bool TryParseRegisterCount(string text, out int count)
        {
            count = 0;
            return int.TryParse((text ?? string.Empty).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out count)
                   && count is >= 1 and <= MaxRegisters;
        }

        /// <summary>一级对话框的全部字段校验。</summary>
        public static bool TryBuildRequest(string slaveText, string addressText, string countText, out PresetRegsRequest request)
        {
            request = default;
            if (!TryParseSlaveDevice(slaveText, out int node)) return false;
            if (!TryParseAddress(addressText, out int address)) return false;
            if (!TryParseRegisterCount(countText, out int count)) return false;

            request = new PresetRegsRequest(node, address, count);
            return true;
        }

        /// <summary>
        ///     二级单个寄存器输入框 → 16 位值，**进制随当前显示格式**（十进制 / 十六进制 / 二进制）；
        ///     `Integer` 还接受带符号写法（-1 → 0xFFFF），因为 <see cref="ValueFormatter.FormatRegister" />
        ///     在 Integer 下输出有符号十进制。
        /// </summary>
        public static bool TryParseRegisterValue(string text, DisplayFormat format, out ushort value)
        {
            value = 0;
            string trimmed = (text ?? string.Empty).Trim();
            if (trimmed.Length == 0) return false;

            if (format == DisplayFormat.Integer
                && short.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out short signed))
            {
                value = unchecked((ushort)signed);
                return true;
            }

            return ValueFormatter.TryParseRegister(trimmed, format, out value);
        }

        /// <summary>
        ///     把二级对话框的全部输入框文本按当前显示格式解析为寄存器值。
        ///     任一格非法即返回 false，并带出第一格非法的下标。
        /// </summary>
        public static bool TryParseValues(IReadOnlyList<string> texts, DisplayFormat format, out ushort[] values, out int failedIndex)
        {
            ArgumentNullException.ThrowIfNull(texts);

            values = new ushort[texts.Count];
            failedIndex = -1;
            for (int i = 0; i < texts.Count; i++)
            {
                if (!TryParseRegisterValue(texts[i], format, out values[i]))
                {
                    failedIndex = i;
                    values = [];
                    return false;
                }
            }

            return true;
        }

        /// <summary>寄存器值 → 二级输入框文本（按当前显示格式，十进制 / 十六进制 / 二进制 / 有符号）。</summary>
        public static string[] FormatValues(IReadOnlyList<ushort> values, DisplayFormat format)
        {
            ArgumentNullException.ThrowIfNull(values);

            string[] texts = new string[values.Count];
            for (int i = 0; i < values.Count; i++)
                texts[i] = ValueFormatter.FormatRegister(values[i], format);
            return texts;
        }

        /// <summary>FC16 载荷：每个寄存器 2 字节大端，连续排列。</summary>
        public static byte[] PackRegisters(IReadOnlyList<ushort> values)
        {
            ArgumentNullException.ThrowIfNull(values);

            byte[] data = new byte[values.Count * 2];
            for (int i = 0; i < values.Count; i++)
                BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(i * 2), values[i]);
            return data;
        }

        // ── To File / From File ─────────────────────────────────────────
        // 参考件的文件格式未取证（§4.5 只规定两个按钮的职责；取证缺口登记在
        // docs/modscansim-parity.md §A）。复刻自定：每行一个**十进制**寄存器值（0–65535），
        // 与当前显示格式解耦 —— 同一份文件换显示格式仍读得回同样的寄存器值。

        /// <summary>寄存器值 → 文件正文：每行一个十进制值，LF 结尾。</summary>
        public static string FormatFileText(IReadOnlyList<ushort> values)
        {
            ArgumentNullException.ThrowIfNull(values);

            StringBuilder builder = new StringBuilder();
            foreach (ushort value in values)
                builder.Append(value.ToString(CultureInfo.InvariantCulture)).Append('\n');
            return builder.ToString();
        }

        /// <summary>文件正文 → 寄存器值：空白行跳过；非十进制/超 16 位的行判失败。</summary>
        public static bool TryParseFileText(string text, out ushort[] values)
        {
            values = [];
            if (string.IsNullOrWhiteSpace(text)) return false;

            List<ushort> parsed = [];
            foreach (string rawLine in text.Split('\n'))
            {
                string line = rawLine.Trim();
                if (line.Length == 0) continue;
                if (!ushort.TryParse(line, NumberStyles.Integer, CultureInfo.InvariantCulture, out ushort value))
                    return false;
                parsed.Add(value);
            }

            if (parsed.Count == 0) return false;
            values = parsed.ToArray();
            return true;
        }

        /// <summary>`To File`：把当前寄存器值写入 <paramref name="path" />（UTF-8 无 BOM）。</summary>
        public static void SaveValues(string path, IReadOnlyList<ushort> values)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(path);
            ArgumentNullException.ThrowIfNull(values);

            File.WriteAllText(path, FormatFileText(values), new UTF8Encoding(false));
        }

        /// <summary>`From File`：从 <paramref name="path" /> 读回寄存器值；文件不存在或内容非法返回 false。</summary>
        public static bool TryLoadValues(string path, out ushort[] values)
        {
            values = [];
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return false;

            try
            {
                return TryParseFileText(File.ReadAllText(path), out values);
            }
            catch (IOException)
            {
                return false;
            }
        }
    }
}
