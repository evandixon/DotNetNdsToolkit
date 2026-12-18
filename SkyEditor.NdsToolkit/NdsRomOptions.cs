namespace SkyEditor.NdsToolkit
{
    /// <summary>
    /// Determines how overlay files are numbered in the virtual file system.
    /// </summary>
    public enum OverlayNumbering
    {
        /// <summary>
        /// Number overlay files using the overlay's <see cref="Subtypes.OverlayTableEntry.OverlayID"/>.
        /// </summary>
        OverlayId,

        /// <summary>
        /// Number overlay files using the overlay's <see cref="Subtypes.OverlayTableEntry.FileID"/>.
        /// </summary>
        FileId
    }

    /// <summary>
    /// Options for loading and interacting with an <see cref="NdsRom"/>.
    /// </summary>
    public class NdsRomOptions
    {
        /// <summary>
        /// Path where the NitroFS files live. Useful when compatibility with external ROM extractors is needed.
        /// Leave this alone if you're using exclusively this library.
        /// </summary>
        public string DataPath { get; set; } = "data";

        /// <summary>
        /// Determines how overlay files are numbered in the virtual file system.
        /// </summary>
        public OverlayNumbering OverlayNumbering { get; set; } = OverlayNumbering.OverlayId;
    }
}
