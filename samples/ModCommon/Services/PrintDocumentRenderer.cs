using System.Globalization;
using System.Text;

namespace ModCommon.Services
{
    /// <summary>
    ///     Print content snapshot of one ModScan document: definition row + counters + every
    ///     data cell currently shown in the data area. Kept UI-independent so the same
    ///     renderer feeds both File ▸ Print... and File ▸ Print Preview.
    /// </summary>
    public sealed class ModScanPrintModel
    {
        public string Title { get; init; } = string.Empty;
        public string DeviceId { get; init; } = string.Empty;
        public string Address { get; init; } = string.Empty;
        public string Length { get; init; } = string.Empty;
        public string PointType { get; init; } = string.Empty;
        public long PollCount { get; init; }
        public long ValidResponses { get; init; }
        public long TxCount { get; init; }
        public long RxCount { get; init; }
        public string StatusText { get; init; } = string.Empty;
        public IReadOnlyList<string> Cells { get; init; } = [];
    }

    /// <summary>
    ///     Single render function for the ModScan print snapshot. Both Print and Print Preview
    ///     call this (through <c>ModScanViewModel.RenderPrintSnapshot</c>) so the preview can
    ///     never drift from what is printed.
    /// </summary>
    public static class PrintDocumentRenderer
    {
        /// <summary>Cells per row in the printed table (matches the 9-column ModScan grid).</summary>
        public const int CellsPerRow = 9;

        public static string Render(ModScanPrintModel model)
        {
            ArgumentNullException.ThrowIfNull(model);

            StringBuilder text = new StringBuilder();
            Line(text, model.Title);

            // 定义行（Device Id / Address / Length / MODBUS Point Type）
            Line(
                text,
                string.Concat(
                    "Device Id: ", model.DeviceId,
                    "    Address: ", model.Address,
                    "    Length: ", model.Length,
                    "    MODBUS Point Type: ", model.PointType));

            // 计数器
            Line(
                text,
                string.Concat(
                    "Number of Polls: ", model.PollCount.ToString(CultureInfo.InvariantCulture),
                    "    Valid Slave Responses: ", model.ValidResponses.ToString(CultureInfo.InvariantCulture),
                    "    Tx: ", model.TxCount.ToString(CultureInfo.InvariantCulture),
                    "    Rx: ", model.RxCount.ToString(CultureInfo.InvariantCulture)));

            if (!string.IsNullOrEmpty(model.StatusText)) Line(text, model.StatusText);

            Line(text, string.Empty);
            for (int i = 0; i < model.Cells.Count; i += CellsPerRow)
            {
                int count = Math.Min(CellsPerRow, model.Cells.Count - i);
                Line(text, string.Join("    ", model.Cells.Skip(i).Take(count)));
            }

            return text.ToString();
        }

        private static void Line(StringBuilder text, string value)
        {
            text.Append(value);
            text.Append('\n');
        }
    }
}
