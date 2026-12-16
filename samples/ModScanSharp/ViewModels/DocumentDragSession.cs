using Avalonia;

namespace ModScanSharp.ViewModels
{
    /// <summary>
    ///     One interactive drag of an MDI child window (A15): press, move, release. The view
    ///     only forwards pointer deltas; the whole geometry decision stays here so it can be
    ///     driven headlessly (the reference's child windows are draggable by their title bar
    ///     and resizable from the bottom-right corner).
    /// </summary>
    /// <remarks>
    ///     Every step is measured from <see cref="StartBounds"/> — the rectangle at the moment
    ///     of the press — not from the previous step, so accumulated rounding in the pointer
    ///     deltas can never drift the window away from the cursor.
    /// </remarks>
    public sealed class DocumentDragSession
    {
        private readonly ModScanShellViewModel _shell;

        internal DocumentDragSession(ModScanShellViewModel shell, ModScanViewModel document, bool isResize)
        {
            _shell = shell;
            Document = document;
            IsResize = isResize;
            StartBounds = shell.BoundsOf(document);
        }

        /// <summary>The child window being moved / resized.</summary>
        public ModScanViewModel Document { get; }

        /// <summary>Geometry at the moment of the press (the drag reference frame).</summary>
        public Rect StartBounds { get; }

        /// <summary>True = the bottom-right corner was grabbed (resize), false = title bar (move).</summary>
        public bool IsResize { get; }

        /// <summary>
        ///     Apply a pointer offset (host coordinates) from the press point. Moving shifts the
        ///     rectangle; resizing grows/shrinks it from the top-left corner, like the reference.
        /// </summary>
        public void Track(double deltaX, double deltaY)
        {
            Rect bounds = IsResize
                ? new Rect(
                    StartBounds.X,
                    StartBounds.Y,
                    StartBounds.Width + deltaX,
                    StartBounds.Height + deltaY)
                : new Rect(
                    StartBounds.X + deltaX,
                    StartBounds.Y + deltaY,
                    StartBounds.Width,
                    StartBounds.Height);

            _shell.ApplyCustomBounds(Document, bounds);
        }
    }
}
