using System.Globalization;

namespace ModCommon.Services
{
    /// <summary>User Msg 的一次发送结果：成功时的应答文本（十六进制字节串）或失败原因。</summary>
    public sealed record UserMsgResult(bool Success, string ResponseText, string? Error);

    /// <summary>
    ///     Setup ▸ Extended ▸ User Msg 的命令串解析/结果格式化（parity §4.5：发自定义命令字符串，
    ///     收满整个连接超时时间，结果显示在对话框编辑框，不计入消息计数器）。
    /// </summary>
    public static class UserMsgController
    {
        /// <summary>
        ///     命令串 → 字节。参考件帮助只规定「发自定义命令字符串」，**输入语法未取证**；
        ///     复刻取十六进制字节串：空格 / 逗号 / 换行分隔、可选 `0x` 前缀，也接受连续偶数位
        ///     十六进制（如 <c>0103</c>）。空串、奇数位或非十六进制字符一律拒绝。
        /// </summary>
        public static bool TryParseCommand(string? text, out byte[] command)
        {
            command = [];
            if (string.IsNullOrWhiteSpace(text)) return false;

            string[] tokens = text.Split([' ', '\t', '\r', '\n', ','], StringSplitOptions.RemoveEmptyEntries);
            List<byte> bytes = [];
            foreach (string token in tokens)
            {
                string t = token.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? token[2..] : token;
                if (t.Length == 0 || t.Length % 2 != 0) return false;

                for (int i = 0; i < t.Length; i += 2)
                {
                    if (!byte.TryParse(t.AsSpan(i, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte b))
                        return false;
                    bytes.Add(b);
                }
            }

            if (bytes.Count == 0) return false;
            command = bytes.ToArray();
            return true;
        }

        /// <summary>应答字节 → 对话框编辑框文本：「01 03 02 00 0A」；空应答为空串。</summary>
        public static string FormatResponse(byte[]? response) =>
            response is null || response.Length == 0
                ? string.Empty
                : string.Join(' ', response.Select(b => b.ToString("X2", CultureInfo.InvariantCulture)));
    }
}
