namespace ModCommon.Models
{
    /// <summary>
    ///     Child-window arrangement of the MDI host — the classic
    ///     Window ▸ Cascade / Tile / Arrange Icons commands (docs/modscansim-parity.md §1).
    /// </summary>
    public enum DocumentLayout
    {
        /// <summary>Window ▸ Cascade: each child steps down and right.</summary>
        Cascade,

        /// <summary>Window ▸ Tile: children fill the host in a grid.</summary>
        Tile,

        /// <summary>Window ▸ Arrange Icons: minimized children line up along the bottom.</summary>
        ArrangeIcons,

        /// <summary>
        ///     User-defined geometry: every child keeps the rectangle the user dragged it to
        ///     (A15). Not a Window menu command — the reference has no such entry; the shell
        ///     enters this mode when a child is moved/resized or when Auto-Start restores the
        ///     saved screen coordinates.
        /// </summary>
        Custom,
    }
}
