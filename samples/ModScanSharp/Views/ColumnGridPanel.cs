using Avalonia;
using Avalonia.Controls;

namespace ModScanSharp.Views
{
    /// <summary>
    ///     Data-area cell layout of the classic ModScan32 grid: cells fill a column top-to-bottom
    ///     in 12-row columns before the next column starts (docs/modscansim-parity.md §7.1:
    ///     "Length 超过一列容量时按列排布，每列 12 行" — measured 0258H → next column 0264H,
    ///     0x0C = 12).
    /// </summary>
    public class ColumnGridPanel : Panel
    {
        /// <summary>Rows per column (measured, §7.1).</summary>
        public const int RowsPerColumn = 12;

        /// <summary>Cell pitch from §4 (128 px entry pitch / 13 px line pitch).</summary>
        public const double CellWidth = 128;

        /// <summary>Line pitch (§4).</summary>
        public const double CellHeight = 13;

        protected override Size MeasureOverride(Size availableSize)
        {
            for (int i = 0; i < Children.Count; i++)
                Children[i].Measure(new Size(CellWidth, CellHeight));

            int columns = (Children.Count + RowsPerColumn - 1) / RowsPerColumn;
            int rows = Math.Min(Children.Count, RowsPerColumn);
            return new Size(columns * CellWidth, rows * CellHeight);
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            for (int i = 0; i < Children.Count; i++)
            {
                int column = i / RowsPerColumn;
                int row = i % RowsPerColumn;
                Children[i].Arrange(new Rect(column * CellWidth, row * CellHeight, CellWidth, CellHeight));
            }

            return finalSize;
        }
    }
}
