using System.Globalization;

namespace ModCommon.Services
{
    /// <summary>
    ///     一条测试脚本用例（parity §5）：`TEST NAME, NODE, FUNCTION, ADDRESS, LENGTH, DATA, CONTROL CODE`。
    ///     续行 `\` 在解析期已并入 <see cref="DataFields" />；<see cref="ControlCode" /> 已归一化
    ///     （空串 = 默认 <c>T</c>）。
    /// </summary>
    public sealed record ScriptCase(
        string Name,
        byte Node,
        byte FunctionCode,
        int Address,
        int Length,
        IReadOnlyList<string> DataFields,
        string ControlCode);

    /// <summary>
    ///     ModScan 测试脚本的 CSV 解析器（parity §5，帮助 topic「Building Test Scripts」+ example1.csv）。
    ///     <list type="bullet">
    ///         <item>以 <c>//</c> 开头的行是注释；空行忽略；<c>end</c> 行结束（其后内容不读）。</item>
    ///         <item>每行 ≥7 个逗号分隔字段，字段两侧空白被去掉。</item>
    ///         <item>控制码：<c>T</c>（默认）/ <c>D</c> / <c>C</c> / <c>1</c>..<c>9</c> / <c>R</c> /
    ///             <c>%N</c>（参考件注释里的百分比容差）/ <c>\</c>（DATA 续到下一行，续行 NAME 忽略）。</item>
    ///     </list>
    /// </summary>
    public static class ScriptParser
    {
        /// <summary>解析脚本正文；失败时 <paramref name="error" /> 带出行号与原因。</summary>
        public static bool TryParse(string? text, out IReadOnlyList<ScriptCase> cases, out string error)
        {
            List<ScriptCase> parsed = [];
            cases = parsed;
            error = string.Empty;
            if (string.IsNullOrWhiteSpace(text)) return true;

            string[] lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            int lineIndex = 0;
            while (lineIndex < lines.Length)
            {
                int lineNumber = lineIndex + 1;
                string raw = lines[lineIndex];
                lineIndex++;

                string trimmed = raw.Trim();
                if (trimmed.Length == 0 || trimmed.StartsWith("//", StringComparison.Ordinal)) continue;
                if (string.Equals(trimmed, "end", StringComparison.OrdinalIgnoreCase)) break;

                string[] fields = raw.Split(',').Select(f => f.Trim()).ToArray();
                if (fields.Length < 7)
                {
                    error = $"Line {lineNumber}: expected 7 comma-separated fields, got {fields.Length}";
                    cases = [];
                    return false;
                }

                string name = fields[0];
                List<string> dataFields = [];
                for (int i = 5; i < fields.Length - 1; i++)
                {
                    if (fields[i].Length > 0) dataFields.Add(fields[i]);
                }

                string control = fields[^1];

                // 续行 `\`：续行的 NAME 字段忽略，其余字段（除最后一个控制码）都是更多 DATA 值。
                while (control == "\\")
                {
                    if (!NextSignificantLine(lines, ref lineIndex, out string continuationRaw, out int continuationNumber))
                    {
                        error = $"Line {continuationNumber}: dangling continuation '\\' at end of script";
                        cases = [];
                        return false;
                    }

                    string[] contFields = continuationRaw.Split(',').Select(f => f.Trim()).ToArray();
                    if (contFields.Length < 7)
                    {
                        error = $"Line {continuationNumber}: expected 7 comma-separated fields, got {contFields.Length}";
                        cases = [];
                        return false;
                    }

                    for (int i = 1; i < contFields.Length - 1; i++)
                    {
                        if (contFields[i].Length > 0) dataFields.Add(contFields[i]);
                    }

                    control = contFields[^1];
                }

                if (string.Equals(control, "end", StringComparison.OrdinalIgnoreCase)) break;
                if (control.Length == 0) control = "T";
                if (!IsValidControlCode(control))
                {
                    error = $"Line {lineNumber}: unknown control code '{control}'";
                    cases = [];
                    return false;
                }

                if (!byte.TryParse(fields[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out byte node))
                {
                    error = $"Line {lineNumber}: invalid NODE '{fields[1]}'";
                    cases = [];
                    return false;
                }

                if (!byte.TryParse(fields[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out byte function))
                {
                    error = $"Line {lineNumber}: invalid FUNCTION '{fields[2]}'";
                    cases = [];
                    return false;
                }

                if (!int.TryParse(fields[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out int address)
                    || address < 0 || address > 65535)
                {
                    error = $"Line {lineNumber}: invalid ADDRESS '{fields[3]}'";
                    cases = [];
                    return false;
                }

                if (!int.TryParse(fields[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out int length)
                    || length <= 0)
                {
                    error = $"Line {lineNumber}: invalid LENGTH '{fields[4]}'";
                    cases = [];
                    return false;
                }

                parsed.Add(new ScriptCase(name, node, function, address, length, dataFields, control));
            }

            return true;
        }

        /// <summary>解析脚本正文；格式非法时抛 <see cref="FormatException" />。</summary>
        public static IReadOnlyList<ScriptCase> Parse(string? text)
        {
            if (!TryParse(text, out IReadOnlyList<ScriptCase> cases, out string error))
                throw new FormatException(error);
            return cases;
        }

        private static bool NextSignificantLine(string[] lines, ref int lineIndex, out string line, out int lineNumber)
        {
            while (lineIndex < lines.Length)
            {
                lineNumber = lineIndex + 1;
                line = lines[lineIndex];
                lineIndex++;
                string trimmed = line.Trim();
                if (trimmed.Length == 0 || trimmed.StartsWith("//", StringComparison.Ordinal)) continue;
                return true;
            }

            lineNumber = lines.Length;
            line = string.Empty;
            return false;
        }

        private static bool IsValidControlCode(string code)
        {
            if (code is "T" or "D" or "C" or "R") return true;
            if (code.Length == 1 && code[0] is >= '1' and <= '9') return true; // 期望异常码
            if (code.Length >= 2 && code[0] == '%'
                && int.TryParse(code.AsSpan(1), NumberStyles.Integer, CultureInfo.InvariantCulture, out int percent)
                && percent >= 0)
            {
                return true; // 参考件 %N 百分比容差
            }

            return false;
        }
    }
}
