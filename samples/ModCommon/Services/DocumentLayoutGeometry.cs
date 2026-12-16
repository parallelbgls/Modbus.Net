using ModCommon.Models;

namespace ModCommon.Services
{
    /// <summary>
    ///     Pure geometry for the MDI client area: where a child window sits for a given
    ///     arrangement. Shared by the ModScan and ModSim shells so both windows behave the
    ///     same and the maths can be unit-tested without any UI.
    /// </summary>
    public static class DocumentLayoutGeometry
    {
        /// <summary>Offset applied per child in the cascade (classic MDI steps).</summary>
        public const double CascadeStepX = 24;

        /// <summary>Offset applied per child in the cascade.</summary>
        public const double CascadeStepY = 18;

        /// <summary>Minimized-icon cell used by Arrange Icons.</summary>
        public const double IconWidth = 120;

        /// <summary>Minimized-icon height used by Arrange Icons.</summary>
        public const double IconHeight = 24;

        /// <summary>Child-window title-bar height (the 22px strip the user drags by).</summary>
        public const double TitleBarHeight = 22;

        /// <summary>Smallest interactively resizable child window (A15 drag/resize).</summary>
        public const double MinWindowWidth = 200;

        /// <summary>Smallest interactively resizable child window (A15 drag/resize).</summary>
        public const double MinWindowHeight = 120;

        /// <summary>
        ///     How much of a child window must stay inside the host, so a dragged window can
        ///     always be grabbed again (classic MDI keeps the frame reachable).
        /// </summary>
        public const double MinVisibleWidth = 48;

        /// <summary>
        ///     Canvas rectangle of the child window at <paramref name="index"/>.
        /// </summary>
        public static (double X, double Y, double Width, double Height) Compute(
            DocumentLayout layout, int index, int count, double hostWidth, double hostHeight)
        {
            if (index < 0) index = 0;
            if (count < 1) count = 1;

            switch (layout)
            {
                case DocumentLayout.Tile:
                {
                        int columns = Math.Max(1, (int)Math.Ceiling(Math.Sqrt(count)));
                        int rows = Math.Max(1, (int)Math.Ceiling(count / (double)columns));
                        double width = Math.Max(200, hostWidth / columns);
                        double height = Math.Max(150, hostHeight / rows);
                    return ((index % columns) * width, (index / columns) * height, width, height);
                }

                case DocumentLayout.ArrangeIcons:
                {
                        double x = count <= 1 ? 0 : index * (IconWidth + 8);
                    return (x, Math.Max(0, hostHeight - IconHeight), IconWidth, IconHeight);
                }

                default:
                    // Classic cascade: the offset grows per child but EVERY child keeps the same
                    // size (the last one still has to fit), so each title bar remains visible.
                    // Sizing by the child's own index instead would hide all but the top window.
                    // 🔴 Custom 也落到这里：自定义布局下只有“新开一条文档”需要起始位，
                    //    级联位保证它不会正正压在已摆放的窗口上（见 shell 的 NewDocumentCore）。
                    int lastIndex = Math.Max(0, count - 1);
                    double cascadeWidth = Math.Max(200, hostWidth - (lastIndex * CascadeStepX));
                    double cascadeHeight = Math.Max(150, hostHeight - (lastIndex * CascadeStepY));
                    return (index * CascadeStepX, index * CascadeStepY, cascadeWidth, cascadeHeight);
            }
        }

        /// <summary>
        ///     Clamp an interactively dragged / resized child rectangle (A15). The size never
        ///     drops below <see cref="MinWindowWidth"/> × <see cref="MinWindowHeight"/>, the
        ///     title bar never slides above the host's top edge, and a strip of at least
        ///     <see cref="MinVisibleWidth"/> stays inside the host horizontally so the window
        ///     can be grabbed again. A host that is not laid out yet (0 × 0) only constrains
        ///     the size.
        /// </summary>
        public static (double X, double Y, double Width, double Height) ClampCustom(
            double x, double y, double width, double height, double hostWidth, double hostHeight)
        {
            width = Math.Max(MinWindowWidth, width);
            height = Math.Max(MinWindowHeight, height);

            if (!double.IsFinite(x)) x = 0;
            if (!double.IsFinite(y)) y = 0;

            if (hostWidth > 0)
            {
                x = Math.Clamp(x, Math.Min(0, hostWidth - width), Math.Max(0, hostWidth - MinVisibleWidth));
            }

            if (hostHeight > 0)
            {
                y = Math.Clamp(y, 0, Math.Max(0, hostHeight - TitleBarHeight));
            }

            return (x, y, width, height);
        }
    }
}
