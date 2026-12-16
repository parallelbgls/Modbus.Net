using System.Text;

namespace ModCommon.Services
{
    /// <summary>
    ///     Output endpoint for File ▸ Print... / Print Preview（P6a）.
    ///     打印渲染产物是一份文本快照；真实打印机 / PrintDialog 在 headless 下不可用，
    ///     所以这里只抽象「把渲染好的快照写到哪」，默认实现落到文件，测试注入内存 sink。
    /// </summary>
    public interface IPrintSink
    {
        /// <summary>Write one fully rendered print snapshot.</summary>
        void Write(string documentText);
    }

    /// <summary>
    ///     Default <see cref="IPrintSink" />: write the snapshot to a UTF-8 (no BOM) text file.
    /// </summary>
    public sealed class TextSnapshotPrintSink : IPrintSink
    {
        public TextSnapshotPrintSink(string path)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(path);
            FilePath = path;
        }

        public string FilePath { get; }

        public void Write(string documentText)
        {
            string? directory = Path.GetDirectoryName(Path.GetFullPath(FilePath));
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
            File.WriteAllText(FilePath, documentText ?? string.Empty, new UTF8Encoding(false));
        }
    }

    /// <summary>Headless / test sink: keep the last rendered snapshot in memory.</summary>
    public sealed class MemoryPrintSink : IPrintSink
    {
        public string? Text { get; private set; }

        public int WriteCount { get; private set; }

        public void Write(string documentText)
        {
            Text = documentText ?? string.Empty;
            WriteCount++;
        }
    }
}
