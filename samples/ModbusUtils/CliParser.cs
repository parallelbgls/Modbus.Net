using System.Globalization;

namespace ModbusUtils
{

    /// <summary>
    ///     命令行参数解析器，复刻 modbus-utils 的 getopt_long 行为
    ///     支持: -mtcp, -t0x03, -r0, -p1502, -c3 等拼接格式
    ///     支持: --debug 长选项 (无参数标志)
    ///     支持: -0 标志 (0-based addressing)
    /// </summary>
    public class CliParser
    {
        private readonly Dictionary<string, string?> _options = new();
        private readonly List<string> _positional = new();

        /// <summary>
        ///     解析命令行参数
        /// </summary>
        public void Parse(string[] args)
        {
            for (int i = 0; i < args.Length; i++)
            {
                string arg = args[i];

                if (arg.StartsWith("--"))
                {
                    string key = arg[2..];
                    if (key.Contains('='))
                    {
                        string[] parts = key.Split('=', 2);
                        _options[parts[0]] = parts[1];
                    }
                    else if (i + 1 < args.Length && !args[i + 1].StartsWith("-"))
                    {
                        _options[key] = args[++i];
                    }
                    else
                    {
                        _options[key] = null;
                    }
                }
                else if (arg.StartsWith("-") && arg.Length > 1)
                {
                    string key = arg[1..];

                    // Handle -0 flag (possibly with trailing chars like -0p1502)
                    if (key[0] == '0')
                    {
                        _options["0"] = null;
                        if (key.Length > 1)
                        {
                            // Re-parse remaining chars as a new option
                            // e.g. -0p1502 → -0 flag + -p1502
                            string remaining = "-" + key[1..];
                            ParseSingleArg(remaining, args, ref i);
                        }
                        continue;
                    }

                    ParseSingleArg(arg, args, ref i);
                }
                else
                {
                    _positional.Add(arg);
                }
            }
        }

        private void ParseSingleArg(string arg, string[] args, ref int i)
        {
            // arg starts with "-" and has at least 2 chars
            string key = arg[1..];

            if (key.Length > 1 && !key.All(c => char.IsDigit(c)))
            {
                // Concatenated form: -mtcp, -t0x03, -r0, -p1502, -c3, etc.
                string optKey = key[..1];
                string optVal = key[1..];
                _options[optKey] = optVal;
            }
            else if (i + 1 < args.Length && !args[i + 1].StartsWith("-"))
            {
                // Separate form: -m tcp, -t 0x03, etc.
                _options[key] = args[++i];
            }
            else
            {
                // Flag only: -0, or option with no following value
                _options[key] = null;
            }
        }

        /// <summary>
        ///     获取字符串选项
        /// </summary>
        public string? GetString(string key, string? defaultValue = null)
        {
            return _options.TryGetValue(key, out string? value) ? value ?? defaultValue : defaultValue;
        }

        /// <summary>
        ///     获取整数选项
        /// </summary>
        public int GetInt(string key, int defaultValue)
        {
            string? value = GetString(key);
            if (value == null) return defaultValue;
            return int.TryParse(value, out int result) ? result : defaultValue;
        }

        /// <summary>
        ///     获取 hex/decimal 值
        /// </summary>
        public int GetHexOrDec(string key, int defaultValue)
        {
            string? value = GetString(key);
            if (value == null) return defaultValue;
            return HexParser.Parse(value, defaultValue);
        }

        /// <summary>
        ///     检查布尔标志是否存在
        /// </summary>
        public bool HasFlag(string key)
        {
            return _options.ContainsKey(key);
        }

        /// <summary>
        ///     获取位置参数
        /// </summary>
        public IReadOnlyList<string> PositionalArgs => _positional;

        /// <summary>
        ///     获取指定位置参数
        /// </summary>
        public string? GetPositional(int index)
        {
            return index < _positional.Count ? _positional[index] : null;
        }
    }

    /// <summary>
    ///     Hex/Decimal 解析工具
    /// </summary>
    public static class HexParser
    {
        /// <summary>
        ///     解析 hex (0xNN) 或 decimal 值
        /// </summary>
        public static int Parse(string value, int defaultValue = 0)
        {
            if (string.IsNullOrWhiteSpace(value)) return defaultValue;

            value = value.Trim();

            if (value.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            {
                if (int.TryParse(value[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int hexResult))
                {
                    return hexResult;
                }
            }
            else if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int decResult))
            {
                return decResult;
            }

            return defaultValue;
        }

        /// <summary>
        ///     解析多个 hex/decimal 值
        /// </summary>
        public static int[] ParseMultiple(string[] values)
        {
            int[] results = new int[values.Length];
            for (int i = 0; i < values.Length; i++)
            {
                results[i] = Parse(values[i]);
            }
            return results;
        }
    }
}
