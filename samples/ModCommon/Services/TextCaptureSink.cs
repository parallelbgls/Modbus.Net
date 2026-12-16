using System.Globalization;
using System.Text;
using ModCommon.Models;

namespace ModCommon.Services
{
    /// <summary>
    ///     Setup ▸ Text Capture 的落盘端（parity §6）：每次查询追加一行 ASCII 文本，
    ///     **无回卷**（只追加，文件持续增长），`Capture Off` 后由调用方丢弃该 sink。
    /// </summary>
    /// <remarks>
    ///     行格式参考件未取证（§A A7）→ **推断**：成功查询按当前显示格式把各点值以单空格分隔；
    ///     位区每点 `0`/`1`；寄存器区多字长格式只写跨度首值；失败事务写错误信息本身。LF 结尾，UTF-8 无 BOM。
    /// </remarks>
    public sealed class TextCaptureSink
    {
        private readonly object _gate = new();

        public TextCaptureSink(string path)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(path);
            FilePath = path;

            string? directory = Path.GetDirectoryName(Path.GetFullPath(path));
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
            // 捕获开始即建空文件（文件选择器给的是一个待写文件）。
            using (File.Open(path, FileMode.Append, FileAccess.Write)) { }
        }

        /// <summary>捕获文件路径。</summary>
        public string FilePath { get; }

        /// <summary>追写一行（末尾带 LF）；无回卷。</summary>
        public void Append(string line)
        {
            lock (_gate)
            {
                File.AppendAllText(FilePath, (line ?? string.Empty) + "\n", new UTF8Encoding(false));
            }
        }

        /// <summary>把一次查询结果渲染成捕获行（成功 = 数据，失败 = 错误信息）。</summary>
        public static string FormatPollLine(PollResultEventArgs result, DisplayFormat format, ByteOrder order)
        {
            ArgumentNullException.ThrowIfNull(result);

            if (!result.IsSuccess || result.Data is null)
                return result.Error ?? string.Empty;

            byte[] data = result.Data;
            PollDefinition poll = result.Poll;

            if (poll.PointType.IsBitArea())
            {
                List<string> bits = new(poll.Length);
                for (int i = 0; i < poll.Length; i++)
                {
                    int byteIndex = i / 8;
                    int bitIndex = i % 8;
                    bool on = byteIndex < data.Length && (data[byteIndex] & (1 << bitIndex)) != 0;
                    bits.Add(ValueFormatter.FormatBit(on));
                }

                return string.Join(' ', bits);
            }

            int regCount = Math.Min(data.Length / 2, poll.Length);
            ushort[] registers = new ushort[regCount];
            for (int i = 0; i < regCount; i++)
                registers[i] = (ushort)((data[i * 2] << 8) | data[i * 2 + 1]);

            string[] rendered = ValueFormatter.FormatRegisterRun(registers, format, order);
            return string.Join(' ', rendered.Where(v => v.Length > 0));
        }
    }
}
