// Interchange Architect. Original work by TevBenji, 2026-11 (from Stepped Streets). GPL-3.0.
namespace InterchangeArchitect.Tool
{
    /// <summary>
    /// Closed: the tool is not active. Drawing: corners are being placed, or the area has no buildable plan. Planning: the worker
    /// is planning the closed area. Planned: a plan is shown and can be built. Failed: something broke; the log says what.
    /// </summary>
    public enum ToolStage { Closed, Drawing, Planning, Planned, Failed }

    /// <summary>What the panel shows; the tool bumps <see cref="Version"/> whenever any of it changes.</summary>
    public sealed class ToolState
    {
        public ToolStage Stage;
        public int Corners;
        public bool AreaClosed;
        public float AreaSquareMetres;
        public string Summary = "";
        public string[] Messages = new string[0];

        /// <summary>Open road ends the last snapshot of the area found.</summary>
        public int OpenEnds;

        public int Version;
    }
}
