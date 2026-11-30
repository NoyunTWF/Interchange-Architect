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

        /// <summary>The player starts by clicking the roads to join (the default); false while drawing an area instead.</summary>
        public bool Picking = true;

        /// <summary>Open road ends picked.</summary>
        public int Picked;

        /// <summary>How much further out the area should reach for more turns to fit, metres; 0 while unknown or no step helps.</summary>
        public float RoomMetres;

        /// <summary>That in words: "Every turn fits with the area about 120 m further out."</summary>
        public string RoomLine = "";

        /// <summary>Lanes by hand: the road end on show ("From the west"; empty when none), its lanes in, its ways through ("Left to the north") and the lanes the player gave each (0: the planner's choice).</summary>
        public string LaneEnd = "";
        public int LaneEndLanes;
        public string[] LaneWays = new string[0];
        public int[] WayLanes = new int[0];
        /// <summary>The design picker's list, pick and advice.</summary>
        public PickerState Picker = new PickerState();

        public int Version;
    }
}
