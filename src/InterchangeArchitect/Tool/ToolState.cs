// Interchange Architect. Original work by TevBenji, 2026-11 (from Stepped Streets). GPL-3.0.
namespace InterchangeArchitect.Tool
{
    /// <summary>
    /// Closed: the tool is not active. Drawing: corners are being placed, or the area has no buildable plan. Planning: the worker
    /// is planning the closed area. Planned: a plan is shown and can be built. Building: the build (or a removal) is running.
    /// Built: the last build finished; its report is on show. Failed: something broke; the messages say what.
    /// </summary>
    public enum ToolStage { Closed, Drawing, Planning, Planned, Building, Built, Failed }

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

        /// <summary>The ends in words: "4 open ends: two highways crossing at 72°".</summary>
        public string EndsLine = "";

        // The design on show.
        public string Label = "", Reason = "", Description = "";
        public int Design, Designs, Ramps, Bridges, Levels;

        public float Progress;
        public bool CanBuild;
        public bool CanRemove;
        public string RemoveSummary = "";

        /// <summary>The last build's or removal's report, line by line.</summary>
        public string[] Report = new string[0];

        public string Warning = "";

        /// <summary>The design picker's list, pick and advice.</summary>
        public PickerState Picker = new PickerState();

        public int Version;
    }
}
