// Interchange Architect. Original work by TevBenji, 2026-11. GPL-3.0.
using System.Collections.Generic;
using System.Globalization;
using Unity.Mathematics;

namespace InterchangeArchitect.Core.Design
{
    /// <summary>What the game says when it refuses a piece: the names of its own error icons, plus the join it makes silently.</summary>
    internal enum GameError { InvalidShape, NotEnoughClearance, OverlapExisting, SteepSlope, TightCurve, JoinedAtGrade }

    /// <summary>One piece the game would refuse, where, and why in plain words.</summary>
    internal readonly struct GameRefusal
    {
        public readonly GameError Error;
        public readonly float3 Position;
        public readonly int Piece, Other;
        public readonly string Why;

        public GameRefusal(GameError error, float3 position, int piece, int other, string why)
        {
            Error = error;
            Position = position;
            Piece = piece;
            Other = other;
            Why = why;
        }

        private const string Opening = "the game would refuse it (";

        /// <summary>The error's name and why, for the player: messages name places by the road ends only, so no position here.</summary>
        public override string ToString() => Opening + Error + "): " + Why;

        /// <summary>Whether a rule line is one of these.</summary>
        public static bool Said(string line) => line != null && line.StartsWith(Opening, System.StringComparison.Ordinal);
    }

    /// <summary>
    /// Predicts, off-game, what the game would refuse in a planned design, so the search can drop it before it is shown.
    /// The rules and their numbers were measured in game (the dev runner's experiments in docs/GAME-FACTS.md and every refusal
    /// it recorded) and re-implemented here from what the game's net validation and course splitting check; no game code is
    /// used. Only the pieces and joints are read (and the open ends the plan joins), so a test, the search and a design dumped
    /// from a game run are all judged the same way.
    /// - Street ends: a street piece that carries a city street straight on with its own prefab (the game merges the two) and
    ///   is shorter than 40 m folds: InvalidShape (12-24 m pieces were refused on every service site; 40 m is the margin asked).
    /// - Wedges: two roads leaving one node less than 12° apart fold if they run on straight under 11° (10° refused, 12°
    ///   built). Curving away helps only where the other road carries a third straight on, or between highways alone: then they
    ///   build from 1.5° (1° refused). Every road meeting another under 40° also needs room to part from it (their decks clear
    ///   of each other) inside the game's first piece from the node, with the next node's room at its other end, and 0.75 m to
    ///   spare (a 60 m ramp parting at 58.5 m built, at 59.8 m it didn't). A branch of a wedge under 12° whose first piece ends
    ///   1.25 m or more up was refused (1.4 m; 0.9 and 1.1 m built). Two roads merging straight into four lanes or more need 15°
    ///   (3 + 1 -> 4 lanes: 10° and 12° refused, 15-22° built; the line lies between 12° and 15°). A two-way street parting
    ///   into two one-way highways needs 18° (a 'Medium Road' into two 2-lane ones: 13.6° and 16° refused, 18-30° built).
    /// - A highway's end carried straight on with its own prefab merges with the city's last edge into one (GAME-FACTS 9),
    ///   and up a grade over 5 % the game refuses that edge (6-10 % refused, 5 % and level built) unless the two together pass
    ///   200 m, the game's longest edge, when it doesn't merge them (a 120 m edge and a 100 m piece built on 10 %).
    /// - Street junctions: every edge meeting a junction with a street needs half the street's width, 12 m at most, before its
    ///   next node (a ramp's 8 m edge into a 'Medium Road' junction folded on the ground and 8 m up, 12 m built). The game
    ///   makes such an edge itself where a piece leaves a raised junction and comes down onto its fill: it cuts the piece
    ///   where the deck nears the ground, 10 m from the junction on the shaped ground of two refused sites.
    /// - The game's split: it cuts a piece that rises to a bridge (6 m and up; one coming off a 4.3 m split built uncut)
    ///   between ground and bridge, the 2-4 m stretch joining the bridge for up to 8 m. The part beyond shares no node with the
    ///   roads at the joint, so it must part from them first and keep clear of them after. A raised split between highways
    ///   (7 m and more up) whose branch comes down to the ground in one piece was refused every time.
    /// - Height gaps at a merge or split: two highway pieces meeting at a node side by side, one for a raised end (1.25 m and up) and
    ///   one on the ground, more than 1 m apart in height where they still overlap, are judged as crossing: NotEnoughClearance
    ///   (a main line left 1.5-3.6 m over the ground where the fill under it ended, beside a ramp on the ground, up to 2 m
    ///   apart: refused). Roads parting on banks of shaped ground at different heights built every time.
    /// - Clearance where roads share no node: deck to deck 3.6-5.5 m over a highway (5.9 m over a street) is
    ///   NotEnoughClearance; under 3.6 m a crossing is joined at grade without an error, and decks side by side overlap
    ///   (OverlapExisting). From 5.6 m the game lifts the deck and builds; from 7.5 m (8 m over a street) as planned.
    ///   A piece laid on the ground at both ends follows the terrain, so one whose deck would pass 5 m or more over the ground
    ///   where it crosses another road is laid onto that road (OverlapExisting; an isolated 74 m piece 8.4 m over the roads
    ///   below was marked on both road edges).
    /// - Pillars: a raised node's pillar stands half the lower road's width and 1.75 m from its middle (7.5 m refused, 8 m
    ///   clear over a 12 m road); the 16 m cap under a 3-lane deck was refused hanging 8.9 m over a road, while the 8 m caps of
    ///   1-2 lane decks built over roads 8.2-9.2 m below: OverlapExisting.
    /// - SteepSlope over 20 % (30 % for an alley); TightCurve under 35 m radius for a train track (30 m refused, 40 m built);
    ///   a road folds tighter than half its width and half a metre. (The prefabs' elevation range isn't checked: the game
    ///   cuts the height back rather than refusing, and the plan doesn't carry each prefab's own range.)
    /// </summary>
    internal static class GameRules
    {
        public const float StreetEndPiece = 40f;
        public const float StraightWedgeDegrees = 11f, CurvingWedgeDegrees = 1.25f, WedgeDegrees = 12f, PartingDegrees = 40f, StraightOnDegrees = 1.8f;
        public const float PartingMargin = 0.75f;
        public const float MergeIntoFourDegrees = 15f, StreetSplitDegrees = 18f, JunctionRoom = 12f;
        public const float SteepMergeGrade = 0.055f, LongestEdge = 200f, MergeMargin = 5f;
        public const float WedgeRaisedEnd = 1.25f;
        public const float SplitHeight = 2f, BridgeHeight = 4f, CutReach = 6f, CapReach = 9.5f, RaisedJoint = 7f;
        public const float JoinedBelow = 3.6f, TaperGap = 1f, NodeArea = 4f;
        public const float HighwayRefusedBelow = 5.6f, StreetRefusedBelow = 6f;
        private const float GroundSpanGap = 5f;
        private const float Step = 2f;

        private sealed class Track
        {
            public float3[] Points;
            public float[] Stations;
            public float2 Min, Max;
            /// <summary>Where the game cuts the piece (stations, ascending, the piece's ends included).</summary>
            public float[] Cuts;
        }

        public static List<GameRefusal> Check(PlanRequest request, InterchangePlan plan)
        {
            var found = new List<GameRefusal>();
            var pieces = plan.Pieces;
            var joints = plan.Joints;
            var tracks = new Track[pieces.Count];
            for (int i = 0; i < pieces.Count; i++) tracks[i] = Sample(pieces[i]);

            StreetEnds(pieces, found);
            SteepMerges(request, plan, found);
            Wedges(request, plan, tracks, found);
            JunctionEdges(request, plan, tracks, found);
            Clearances(pieces, tracks, found);
            Pillars(pieces, joints, tracks, found);
            Limits(pieces, tracks, found);
            return found;
        }

        // ── the pieces as the game builds them ──

        /// <summary>A piece's centre line every couple of metres, its height a straight line between its ends (GAME-FACTS 3).</summary>
        private static Track Sample(PlannedPiece piece)
        {
            int count = math.max(3, (int)math.ceil(piece.Length / Step) + 1);
            var track = new Track { Points = new float3[count], Stations = new float[count], Min = float.MaxValue, Max = float.MinValue };
            float travelled = 0f;
            for (int k = 0; k < count; k++)
            {
                var point = Rules.Bezier(piece, k / (float)(count - 1));
                if (k > 0) travelled += math.distance(point.xz, track.Points[k - 1].xz);
                track.Points[k] = point;
                track.Stations[k] = travelled;
                track.Min = math.min(track.Min, point.xz);
                track.Max = math.max(track.Max, point.xz);
            }
            for (int k = 0; k < count; k++) track.Points[k].y = math.lerp(piece.Start.y, piece.End.y, travelled > 0f ? track.Stations[k] / travelled : 0f);
            // Where the game cuts it between ground and bridge (the ground taken as a straight line under the piece): it sorts the
            // deck into below 2 m, 2-4 m and 4 m up; the 2-4 m stretch next to the bridge joins the bridge for up to 8 m (half
            // the stretch at most) and the rest the ground, so a piece that never reaches 4 m stays one ground edge. A stretch
            // shorter than the road is wide is dropped, so a cut that close to an end makes none.
            var cuts = new List<float> { 0f };
            float e0 = piece.StartElevation, e1 = piece.EndElevation;
            // Only a piece that rises to a real bridge is counted as cut: one coming off a 4.3 m split built in game
            // (run 20261129-150656) though the bands put a cut 12 m along it; every refusal of this kind reached 6.8 m or more.
            if ((e0 < BridgeHeight) != (e1 < BridgeHeight) && math.max(e0, e1) >= CutReach && math.abs(e1 - e0) > 1e-3f)
            {
                float At(float height) => travelled * math.saturate((height - e0) / (e1 - e0));
                float bridge = At(BridgeHeight), low = At(SplitHeight);
                float cut = bridge + math.sign(low - bridge) * math.min(8f, math.abs(low - bridge) * 0.5f);
                if (cut > piece.Width && cut < travelled - piece.Width) cuts.Add(cut);
            }
            cuts.Add(travelled);
            track.Cuts = cuts.ToArray();
            return track;
        }

        /// <summary>The game node at a station of a piece: its joints at the ends, a node of its own at a cut, none between.</summary>
        private static int NodeAt(PlannedPiece piece, Track track, int part, bool start)
        {
            int index = start ? part : part + 1;
            if (index == 0) return piece.StartJoint;
            if (index == track.Cuts.Length - 1) return piece.EndJoint;
            return -1;
        }

        private static bool Highway(PlannedPiece piece) => piece.Class == LegClass.Highway || (piece.Prefab ?? "").StartsWith("Highway", System.StringComparison.OrdinalIgnoreCase);

        private static float2 Away(PlannedPiece piece, bool start)
        {
            float2 direction = start ? (piece.StartControl - piece.Start).xz : (piece.EndControl - piece.End).xz;
            if (math.lengthsq(direction) < 1e-6f) direction = start ? (piece.End - piece.Start).xz : (piece.Start - piece.End).xz;
            return math.normalizesafe(direction);
        }

        private static float Degrees(float2 a, float2 b) => math.degrees(math.acos(math.clamp(math.dot(a, b), -1f, 1f)));

        // ── street ends ──

        private static void StreetEnds(List<PlannedPiece> pieces, List<GameRefusal> found)
        {
            for (int i = 0; i < pieces.Count; i++)
            {
                var piece = pieces[i];
                if (!piece.MergesWithEnd || Highway(piece) || Modes.FamilyOf(piece.Class) != Family.Motor || piece.Length >= StreetEndPiece) continue;
                found.Add(new GameRefusal(GameError.InvalidShape, Rules.Bezier(piece, 0.5f), i, -1, string.Format(CultureInfo.InvariantCulture,
                    "a {0:0} m street piece carries the city's street on where it ends; the game merges it into the street and folds it (keep it {1:0} m or more)", piece.Length, StreetEndPiece)));
            }
        }

        // ── a highway's end carried on up a slope ──

        /// <summary>
        /// The city's road climbs or falls into its open end more steeply than the game takes a merged edge: a 3-lane highway end
        /// carried straight on by a 40 m piece of its own prefab was refused (InvalidShape on the edge the game merged them into) at
        /// 6, 7, 8, 9 and 10 %, a 2-lane one at 8 and 10 %, and built at 5 % and on the level (runs 20261130-135947 and -143918,
        /// token "slopemerge"; cross-72-slope10's legs up its 10 % slope were refused so in every game run).
        /// </summary>
        internal static bool SteepMerge(OpenEnd end)
        {
            float run = math.length(end.Direction.xz);
            return run > 1e-4f && math.abs(end.Direction.y) / run > SteepMergeGrade;
        }

        /// <summary>
        /// How long a piece carrying such an end on must be for the game not to merge the two: past its longest edge together (a
        /// 120 m edge and a 100 m piece on 10 % were left two edges and built), the whole of it when the end's edge isn't known.
        /// </summary>
        internal static float MergeFreePiece(OpenEnd end) => LongestEdge + MergeMargin - math.max(0f, end.EdgeLength);

        private static void SteepMerges(PlanRequest request, InterchangePlan plan, List<GameRefusal> found)
        {
            var ends = request?.Ends ?? new OpenEnd[0];
            for (int i = 0; i < plan.Pieces.Count; i++)
            {
                var piece = plan.Pieces[i];
                if (!piece.MergesWithEnd || !Highway(piece)) continue;
                int start = plan.Joints[piece.StartJoint].End, end = plan.Joints[piece.EndJoint].End;
                int index = start >= 0 && start < ends.Length ? start : end >= 0 && end < ends.Length ? end : -1;
                if (index < 0 || !SteepMerge(ends[index]) || piece.Length >= MergeFreePiece(ends[index])) continue;
                float run = math.length(ends[index].Direction.xz);
                found.Add(new GameRefusal(GameError.InvalidShape, Rules.Bezier(piece, 0.5f), i, -1, string.Format(CultureInfo.InvariantCulture,
                    "the highway is too steep here for the game to carry it on: up a {0:0} % grade it joins a {1:0} m piece and the city's road into one edge and refuses it over 5 % (the piece needs {2:0} m)",
                    math.abs(ends[index].Direction.y) / run * 100f, piece.Length, MergeFreePiece(ends[index]))));
            }
        }

        // ── narrow wedges ──

        /// <summary>A road at a node: a planned piece leaving it, or the city's road an open end continues.</summary>
        private struct Member
        {
            public int Piece;
            public bool Start;
            public float2 Away;
            public float Width;
            /// <summary>The road's line from the node outward, and how far along it the game's first node is.</summary>
            public List<float3> Line;
            public float FirstEdge;
            public float RaisedEnd;
            public bool Highway;
            /// <summary>One-way traffic comes into the node along it, or leaves the node along it; neither for a two-way road.</summary>
            public bool Arrives, Leaves;
            public int Lanes;
        }

        private static void Wedges(PlanRequest request, InterchangePlan plan, Track[] tracks, List<GameRefusal> found)
        {
            var pieces = plan.Pieces;
            var joints = plan.Joints;
            var at = new List<Member>[joints.Count];
            for (int j = 0; j < joints.Count; j++) at[j] = new List<Member>();
            for (int i = 0; i < pieces.Count; i++)
                for (int side = 0; side < 2; side++)
                {
                    bool start = side == 0;
                    var piece = pieces[i];
                    var track = tracks[i];
                    // The first edge the game makes from this end: up to the piece's far end or its split.
                    float length = track.Stations[track.Stations.Length - 1];
                    float first = start ? track.Cuts[1] : length - track.Cuts[track.Cuts.Length - 2];
                    at[start ? piece.StartJoint : piece.EndJoint].Add(new Member
                    {
                        Piece = i, Start = start, Away = Away(piece, start), Width = Rules.Width(piece), FirstEdge = first,
                        RaisedEnd = start ? piece.EndElevation : piece.StartElevation, Highway = Highway(piece),
                        Arrives = !piece.TwoWay && !start, Leaves = !piece.TwoWay && start, Lanes = piece.Lanes,
                    });
                }
            var ends = request?.Ends ?? new OpenEnd[0];
            for (int j = 0; j < joints.Count; j++)
            {
                int end = joints[j].End;
                if (end < 0 || end >= ends.Length) continue;
                // The city's road runs on outward from its open end, straight for as far as it matters here.
                float2 away = -math.normalizesafe(ends[end].Direction.xz);
                var p = joints[j].Position;
                at[j].Add(new Member
                {
                    Piece = -1, Away = away, Width = ends[end].Width, Line = new List<float3> { p, p + new float3(away.x, 0f, away.y) * 200f }, FirstEdge = float.MaxValue,
                    Highway = ends[end].Highway || (ends[end].Prefab ?? "").StartsWith("Highway", System.StringComparison.OrdinalIgnoreCase),
                    Arrives = ends[end].LanesIn > 0 && ends[end].LanesOut == 0, Leaves = ends[end].LanesOut > 0 && ends[end].LanesIn == 0,
                    Lanes = ends[end].LanesIn + ends[end].LanesOut,
                });
            }

            var cuts = new float[pieces.Count * 2];
            var partners = new (int Piece, float Apart, int Joint)[pieces.Count * 2];
            for (int j = 0; j < joints.Count; j++)
            {
                var members = at[j];
                if (members.Count < 2) continue;
                // A raised split between highways with a branch that comes down to the ground in one piece: refused at every
                // such split of the cloverleaf on 10 % (7.2-11.2 m up, three planner versions); no built design had one, and
                // lower splits weren't seen either way.
                if (members.Count >= 3 && joints[j].Elevation >= RaisedJoint)
                {
                    bool highways = true;
                    foreach (var member in members) highways &= member.Piece >= 0 && member.Highway;
                    foreach (var member in members)
                        if (highways && member.RaisedEnd < SplitHeight)
                        {
                            found.Add(new GameRefusal(GameError.InvalidShape, joints[j].Position + new float3(member.Away.x, 0f, member.Away.y) * 6f, member.Piece, -1, string.Format(CultureInfo.InvariantCulture,
                                "a {0} leaves a split {1:0.0} m up and comes down to the ground in one {2:0} m piece; the game cuts it by the node and folds it there",
                                pieces[member.Piece].Role, joints[j].Elevation, pieces[member.Piece].Length)));
                            break;
                        }
                }
                for (int a = 0; a < members.Count; a++)
                    for (int b = a + 1; b < members.Count; b++)
                    {
                        var x = members[a];
                        var y = members[b];
                        float apart = Degrees(x.Away, y.Away);
                        if (apart >= PartingDegrees) continue;
                        // Only narrow branches need their centre lines followed beyond this piece.
                        var lineX = x.Line ?? Line(pieces, tracks, x.Piece, x.Start);
                        var lineY = y.Line ?? Line(pieces, tracks, y.Piece, y.Start);
                        float clear = (x.Width + y.Width) * 0.5f;
                        float partX = Parting(lineX, lineY, clear), partY = Parting(lineY, lineX, clear);
                        float2 headingX = Heading(lineX, partX), headingY = Heading(lineY, partY);
                        float later = Degrees(headingX, headingY);
                        // Curving away only helps when the other road carries a third one straight on (every built 5° ramp did),
                        // or between highways alone: a two-way highway parting into its halves 10° apart built, a street parting so
                        // into one-way highways was refused though its halves curved apart.
                        bool straightOn = true;
                        foreach (var member in members) straightOn &= member.Highway;
                        for (int c = 0; c < members.Count; c++)
                            if (c != a && c != b && (Degrees(members[c].Away, -x.Away) < StraightOnDegrees || Degrees(members[c].Away, -y.Away) < StraightOnDegrees)) straightOn = true;
                        bool curving = later >= apart + 2f && straightOn;
                        float3 where = joints[j].Position + new float3((x.Away + y.Away).x, 0f, (x.Away + y.Away).y) * 3f;
                        int one = x.Piece >= 0 ? x.Piece : y.Piece, other = x.Piece >= 0 ? y.Piece : -1;
                        // A two-way street parting into two one-way highways: a 'Medium Road' into two 2-lane ones, straight and evenly
                        // either side of its line, was refused at 13.6° and 16° and built at 18°, 20°, 25° and 30° (run 20261130-113408,
                        // token "streetsplit"; service3-medium-flat planned 13.6°). Curving apart didn't save such a split either.
                        bool streetSplit = false;
                        if (x.Highway && y.Highway && (x.Arrives || x.Leaves) && (y.Arrives || y.Leaves))
                            foreach (var member in members)
                                streetSplit |= !member.Highway && !member.Arrives && !member.Leaves && Degrees(member.Away, -x.Away) < PartingDegrees && Degrees(member.Away, -y.Away) < PartingDegrees;
                        // 18° built: a hair under it (the headings' rounding) still passes.
                        if (streetSplit && apart < StreetSplitDegrees - 0.05f)
                        {
                            found.Add(new GameRefusal(GameError.InvalidShape, where, one, other, string.Format(CultureInfo.InvariantCulture,
                                "a two-way street parts into two one-way highways {0:0.0}° apart; such a split needs about {1:0}°", apart, StreetSplitDegrees)));
                            continue;
                        }
                        if (apart < WedgeDegrees && !curving && apart < StraightWedgeDegrees)
                        {
                            found.Add(new GameRefusal(GameError.InvalidShape, where, one, other, string.Format(CultureInfo.InvariantCulture,
                                "two roads leave a node {0:0.0}° apart and run on side by side; straight branches need about 12°", apart)));
                            continue;
                        }
                        // A straight merge into four lanes or more: 3 + 1 -> 4 lanes on the ground was refused at 10° and 12° and built
                        // at 15°, 18°, 20° and 22° (run 20261130-062455, token "merges"); the line lies between 12° and 15°, so 15°.
                        bool intoFour = false;
                        foreach (var member in members) intoFour |= member.Leaves && member.Lanes >= 4;
                        if (apart < MergeIntoFourDegrees && !curving && x.Arrives && y.Arrives && intoFour)
                        {
                            found.Add(new GameRefusal(GameError.InvalidShape, where, one, other, string.Format(CultureInfo.InvariantCulture,
                                "two roads merge into four lanes or more {0:0.0}° apart and run on side by side; such a merge needs about 15°", apart)));
                            continue;
                        }
                        if (apart < WedgeDegrees && curving && apart < CurvingWedgeDegrees)
                        {
                            found.Add(new GameRefusal(GameError.InvalidShape, where, one, other, string.Format(CultureInfo.InvariantCulture,
                                "two roads leave a node only {0:0.0}° apart; even curving away they need 1.5°", apart)));
                            continue;
                        }
                        foreach (var (member, part, partner) in new[] { (x, partX, y.Piece), (y, partY, x.Piece) })
                        {
                            if (member.Piece < 0) continue;
                            // The node takes this much of the road (until the two have parted): the edge must have room for it
                            // and for its other end's node.
                            int key = member.Piece * 2 + (member.Start ? 0 : 1);
                            if (part > cuts[key]) { cuts[key] = part; partners[key] = (partner, apart, j); }
                            if (apart < WedgeDegrees && member.RaisedEnd >= WedgeRaisedEnd)
                            {
                                found.Add(new GameRefusal(GameError.InvalidShape, where, member.Piece, partner, string.Format(CultureInfo.InvariantCulture,
                                    "two roads leave a node {0:0.0}° apart and the first piece of one ends {1:0.0} m up; a branch this narrow must stay on the ground until it has parted", apart, member.RaisedEnd)));
                                break;
                            }
                        }
                    }
            }

            // Each edge the game makes holds the nodes at its ends: a piece cut at its split holds one at each of its two edges.
            for (int i = 0; i < pieces.Count; i++)
            {
                var track = tracks[i];
                float length = track.Stations[track.Stations.Length - 1];
                bool split = track.Cuts.Length > 2;
                float startEdge = split ? track.Cuts[1] : length, endEdge = split ? length - track.Cuts[track.Cuts.Length - 2] : length;
                float startCut = cuts[i * 2], endCut = cuts[i * 2 + 1];
                // Only where a node has to part two roads (a cut of 0 is a plain node, which takes nothing).
                bool tight = split ? (startCut > 0f && startCut + PartingMargin > startEdge) || (endCut > 0f && endCut + PartingMargin > endEdge)
                    : (startCut > 0f || endCut > 0f) && startCut + endCut + PartingMargin > length;
                if (!tight) continue;
                int key = startCut >= endCut ? i * 2 : i * 2 + 1;
                var (partner, apart, joint) = partners[key];
                float2 along = Away(pieces[i], key % 2 == 0);
                found.Add(new GameRefusal(GameError.InvalidShape, joints[joint].Position + new float3(along.x, 0f, along.y) * 6f, i, partner, string.Format(CultureInfo.InvariantCulture,
                    "a {0:0} m {1} leaves a node {2:0.0}° from another road and needs {3:0} m to part from it{4}; the game folds the node",
                    split ? (key % 2 == 0 ? startEdge : endEdge) : length, pieces[i].Role, apart, cuts[key],
                    split ? " before it leaves the ground" : startCut > 0f && endCut > 0f ? string.Format(CultureInfo.InvariantCulture, ", and {0:0} m more at its other end", math.min(startCut, endCut)) : "")));
            }
        }

        // ── street junctions ──

        /// <summary>
        /// Every edge meeting a junction with a street needs half the street's width before its next node, or the junction folds
        /// it: a 1-lane ramp's last edge into a four-way junction with a 24 m 'Medium Road' folded at 8 m on the ground and 8 m
        /// up and built from 12 m (run 20261130-113408, token "stubs"). The edge is the game's: a piece leaving a raised
        /// junction (4 m and up) for the ground is cut where its deck nears the ground under it, and on fill that came 10 m from
        /// the junction (a raised roundabout of player-062234 and a diamond terminal of service4-valley-medium, both folded).
        /// </summary>
        private static void JunctionEdges(PlanRequest request, InterchangePlan plan, Track[] tracks, List<GameRefusal> found)
        {
            var pieces = plan.Pieces;
            var joints = plan.Joints;
            var count = new int[joints.Count];
            // The widest street at each joint, and the piece it is (-1 for a city road's end).
            var street = new (float Width, int Piece)[joints.Count];
            void Count(int joint, float width, int piece, bool isStreet)
            {
                if (joint < 0 || joint >= joints.Count) return;
                count[joint]++;
                if (isStreet && width > street[joint].Width) street[joint] = (width, piece);
            }
            for (int i = 0; i < pieces.Count; i++)
            {
                bool isStreet = Modes.FamilyOf(pieces[i].Class) == Family.Motor && !Highway(pieces[i]);
                Count(pieces[i].StartJoint, pieces[i].Width, i, isStreet);
                Count(pieces[i].EndJoint, pieces[i].Width, i, isStreet);
            }
            var ends = request?.Ends ?? new OpenEnd[0];
            for (int j = 0; j < joints.Count; j++)
            {
                int end = joints[j].End;
                if (end < 0 || end >= ends.Length) continue;
                bool isStreet = !ends[end].Highway && !(ends[end].Prefab ?? "").StartsWith("Highway", System.StringComparison.OrdinalIgnoreCase) && Modes.FamilyOf(Modes.Of(ends[end])) == Family.Motor;
                Count(j, ends[end].Width, -1, isStreet);
            }
            var ground = GroundOf(request, plan);
            for (int i = 0; i < pieces.Count; i++)
            {
                var piece = pieces[i];
                if (Modes.FamilyOf(piece.Class) != Family.Motor) continue;
                foreach (bool start in new[] { true, false })
                {
                    int j = start ? piece.StartJoint : piece.EndJoint;
                    if (j < 0 || j >= joints.Count || count[j] < 3 || street[j].Width <= 0f) continue;
                    // The room is the widest street's other than this piece's own.
                    float room = 0f;
                    if (street[j].Piece != i) room = street[j].Width * 0.5f;
                    else
                    {
                        for (int k = 0; k < pieces.Count; k++)
                            if (k != i && (pieces[k].StartJoint == j || pieces[k].EndJoint == j) && Modes.FamilyOf(pieces[k].Class) == Family.Motor && !Highway(pieces[k]))
                                room = math.max(room, pieces[k].Width * 0.5f);
                        int end = joints[j].End;
                        if (end >= 0 && end < ends.Length && !ends[end].Highway) room = math.max(room, ends[end].Width * 0.5f);
                    }
                    // Measured by a 24 m street: narrower streets need half their width, wider ones aren't known to need more.
                    room = math.min(room, JunctionRoom);
                    if (room <= 0f) continue;
                    float edge = FirstEdge(piece, tracks[i], start, ground, out bool cut);
                    // 12 m built: a hair under it (the samples' rounding) still passes.
                    if (edge >= room - 0.05f) continue;
                    float2 away = Away(piece, start);
                    found.Add(new GameRefusal(GameError.InvalidShape, joints[j].Position + new float3(away.x, 0f, away.y) * 6f, i, street[j].Piece == i ? -1 : street[j].Piece, string.Format(CultureInfo.InvariantCulture,
                        "a {0} meets a street junction with a {1:0} m edge{2}; the junction folds an edge shorter than {3:0} m there",
                        piece.Role, edge, cut ? " where the game cuts it as it comes down onto its fill" : "", room)));
                }
            }
        }

        /// <summary>
        /// How long the game's first edge from this end of a piece is: the whole piece, unless it leaves a raised end (4 m and
        /// up) and comes down to the ground (under 2 m at its other end). Then the game sorts it by its height over the ground
        /// under it, under 2 m, 2-4 m and 4 m up, and cuts it where the 4 m stretch ends, plus half the 2-4 m stretch up to 8 m
        /// (as <see cref="Sample"/>), the ground being the plan's shaped ground where it shapes it, else the site's.
        /// </summary>
        private static float FirstEdge(PlannedPiece piece, Track track, bool start, System.Func<float2, float> ground, out bool cut)
        {
            cut = false;
            int count = track.Points.Length;
            float length = track.Stations[count - 1];
            float raised = start ? piece.StartElevation : piece.EndElevation, far = start ? piece.EndElevation : piece.StartElevation;
            if (raised < BridgeHeight || far >= SplitHeight || length <= 0f) return length;
            float bridge = float.NaN, low = length;
            for (int k = 0; k < count; k++)
            {
                int index = start ? k : count - 1 - k;
                float fromEnd = start ? track.Stations[index] : length - track.Stations[index];
                float under = ground != null ? ground(track.Points[index].xz) : float.NaN;
                float elevation = float.IsNaN(under) ? math.lerp(piece.StartElevation, piece.EndElevation, track.Stations[index] / length) : track.Points[index].y - under;
                if (float.IsNaN(bridge) && elevation < BridgeHeight) bridge = fromEnd;
                if (elevation < SplitHeight) { low = fromEnd; break; }
            }
            if (float.IsNaN(bridge)) return length;
            cut = true;
            return math.min(length, bridge + math.min(8f, (low - bridge) * 0.5f));
        }

        /// <summary>The ground the game will find: the plan's shaped ground where it shapes it, else the site's; null when neither is known.</summary>
        private static System.Func<float2, float> GroundOf(PlanRequest request, InterchangePlan plan)
        {
            var terrain = request?.Terrain;
            bool hasTerrain = terrain != null && terrain.Columns > 1 && terrain.Rows > 1;
            var raster = plan.Ground;
            bool hasRaster = raster != null && raster.Columns > 1 && raster.Rows > 1 && raster.Target.Length >= raster.Columns * raster.Rows;
            if (!hasTerrain && !hasRaster) return null;
            return point =>
            {
                if (hasRaster)
                {
                    float2 cell = (point - raster.Origin) / raster.Cell;
                    if (cell.x >= 0f && cell.y >= 0f && cell.x <= raster.Columns - 1 && cell.y <= raster.Rows - 1)
                    {
                        int column = math.min((int)cell.x, raster.Columns - 2), row = math.min((int)cell.y, raster.Rows - 2);
                        float2 fraction = cell - new float2(column, row);
                        // A node the plan leaves as it is (NaN) has the site's own ground.
                        float Node(int c, int r)
                        {
                            float target = raster.Target[r * raster.Columns + c];
                            return !float.IsNaN(target) ? target : hasTerrain ? terrain.Sample(raster.Origin + new float2(c, r) * raster.Cell) : float.NaN;
                        }
                        float height = math.lerp(math.lerp(Node(column, row), Node(column + 1, row), fraction.x), math.lerp(Node(column, row + 1), Node(column + 1, row + 1), fraction.x), fraction.y);
                        if (!float.IsNaN(height)) return height;
                    }
                }
                return hasTerrain ? terrain.Sample(point) : float.NaN;
            };
        }

        /// <summary>
        /// A road's centre line outward from one end of a piece, carried on through the plain joints of its own strand for as
        /// far as two roads may take to part.
        /// </summary>
        private static List<float3> Line(List<PlannedPiece> pieces, Track[] tracks, int first, bool start)
        {
            var line = new List<float3>();
            int piece = first;
            bool forward = start;
            float travelled = 0f;
            for (int guard = 0; piece >= 0 && guard < 8 && travelled < 160f; guard++)
            {
                var points = tracks[piece].Points;
                for (int k = line.Count == 0 ? 0 : 1; k < points.Length; k++) line.Add(points[forward ? k : points.Length - 1 - k]);
                travelled += tracks[piece].Stations[points.Length - 1];
                int far = forward ? pieces[piece].EndJoint : pieces[piece].StartJoint;
                int next = -1, count = 0;
                for (int i = 0; i < pieces.Count; i++)
                {
                    if (i == piece || (pieces[i].StartJoint != far && pieces[i].EndJoint != far)) continue;
                    count++;
                    if (pieces[i].Strand == pieces[piece].Strand) next = i;
                }
                if (count != 1 || next < 0) break;
                forward = pieces[next].StartJoint == far;
                piece = next;
            }
            return line;
        }

        /// <summary>How far along one road from the node its centre is first <paramref name="clear"/> from the other's (or the whole line).</summary>
        private static float Parting(List<float3> line, List<float3> other, float clear)
        {
            float travelled = 0f, previous = 0f;
            for (int k = 1; k < line.Count; k++)
            {
                float step = math.distance(line[k].xz, line[k - 1].xz);
                travelled += step;
                float nearest = float.MaxValue;
                for (int q = 0; q + 1 < other.Count; q++)
                    nearest = math.min(nearest, Plan.DistanceToSegment(line[k].xz, other[q].xz, other[q + 1].xz, out _));
                // Between samples the roads part about linearly.
                if (nearest >= clear) return travelled - step * math.saturate((nearest - clear) / math.max(1e-3f, nearest - previous));
                previous = nearest;
            }
            return travelled + clear;
        }

        private static float2 Heading(List<float3> line, float station)
        {
            float travelled = 0f;
            for (int k = 1; k < line.Count; k++)
            {
                travelled += math.distance(line[k].xz, line[k - 1].xz);
                if (travelled >= station) return math.normalizesafe(line[k].xz - line[k - 1].xz);
            }
            return math.normalizesafe(line[line.Count - 1].xz - line[line.Count - 2].xz);
        }

        // ── clearance between edges that share no node ──

        private static void Clearances(List<PlannedPiece> pieces, Track[] tracks, List<GameRefusal> found)
        {
            for (int i = 0; i < pieces.Count; i++)
                for (int j = i + 1; j < pieces.Count; j++)
                {
                    var a = pieces[i];
                    var b = pieces[j];
                    // One road's own pieces run end to end (the game's merge of a road with itself isn't planned).
                    if (a.Strand == b.Strand) continue;
                    float pad = (Rules.Width(a) + Rules.Width(b)) * 0.5f;
                    if (math.any(tracks[i].Max + pad < tracks[j].Min) || math.any(tracks[j].Max + pad < tracks[i].Min)) continue;
                    bool shared = a.StartJoint == b.StartJoint || a.StartJoint == b.EndJoint || a.EndJoint == b.StartJoint || a.EndJoint == b.EndJoint;
                    if (!shared && Modes.FamilyOf(a.Class) == Family.Motor && Modes.FamilyOf(b.Class) == Family.Motor)
                    {
                        GroundSpanOverlap(pieces, tracks, i, j, found);
                        GroundSpanOverlap(pieces, tracks, j, i, found);
                    }
                    for (int pa = 0; pa + 1 < tracks[i].Cuts.Length; pa++)
                        for (int pb = 0; pb + 1 < tracks[j].Cuts.Length; pb++)
                        {
                            // Edges that share a node are exempt, as in the game's own overlap check.
                            int a0 = NodeAt(a, tracks[i], pa, true), a1 = NodeAt(a, tracks[i], pa, false);
                            int b0 = NodeAt(b, tracks[j], pb, true), b1 = NodeAt(b, tracks[j], pb, false);
                            int node = a0 >= 0 && (a0 == b0 || a0 == b1) ? a0 : a1 >= 0 && (a1 == b0 || a1 == b1) ? a1 : -1;
                            if (node >= 0)
                            {
                                // Two roads leaving one node side by side keep its exemption only while level with each other.
                                if (Taper(a, tracks[i], pa, b, tracks[j], pb, node, out var taper, i, j)) { found.Add(taper); goto next; }
                                continue;
                            }
                            if (Overlap(a, tracks[i], tracks[i].Cuts[pa], tracks[i].Cuts[pa + 1], b, tracks[j], tracks[j].Cuts[pb], tracks[j].Cuts[pb + 1], shared, out var refusal, i, j))
                            {
                                found.Add(refusal);
                                goto next;
                            }
                        }
                    next:;
                }
        }

        /// <summary>
        /// A piece the game lays on the ground at both ends (under 1 m up) follows the terrain between them (GAME-FACTS 3), so it
        /// can't pass high over another road: where its straight-line deck would cross one 5 m or more above the ground there,
        /// the game drapes it onto that road (OverlapExisting: an isolated 74 m ground piece 8.4 m over the roads below was marked
        /// on both road edges, player-062810). The ground is the lower road's, so a road passing in a tunnel below doesn't count.
        /// </summary>
        private static void GroundSpanOverlap(List<PlannedPiece> pieces, Track[] tracks, int upper, int lower, List<GameRefusal> found)
        {
            var span = pieces[upper];
            var road = pieces[lower];
            if (road.Structure == Structure.Tunnel || math.max(span.StartElevation, span.EndElevation) >= 1f || math.max(span.Start.y, span.End.y) - math.min(road.Start.y, road.End.y) < GroundSpanGap) return;
            var top = tracks[upper];
            var bottom = tracks[lower];
            float roadLength = math.max(1e-3f, bottom.Stations[bottom.Stations.Length - 1]);
            for (int i = 1; i < top.Points.Length; i++)
            {
                var start = top.Points[i - 1];
                var end = top.Points[i];
                if (math.any(math.max(start.xz, end.xz) < bottom.Min) || math.any(math.min(start.xz, end.xz) > bottom.Max)) continue;
                for (int j = 1; j < bottom.Points.Length; j++)
                {
                    var from = bottom.Points[j - 1];
                    var to = bottom.Points[j];
                    if (!Plan.Intersect(start.xz, end.xz, from.xz, to.xz, out float alongSpan, out float alongRoad)) continue;
                    var crossing = math.lerp(start, end, alongSpan);
                    float station = math.lerp(bottom.Stations[j - 1], bottom.Stations[j], alongRoad);
                    float ground = math.lerp(from.y, to.y, alongRoad) - math.lerp(road.StartElevation, road.EndElevation, station / roadLength);
                    float over = crossing.y - ground;
                    if (over < GroundSpanGap) continue;
                    found.Add(new GameRefusal(GameError.OverlapExisting, crossing, upper, lower, string.Format(CultureInfo.InvariantCulture,
                        "a {0} laid on the ground at both ends would cross {1:0.0} m over the ground above a {2}; the game lays it on the terrain and onto that road (make it a bridge)",
                        span.Role, over, road.Role)));
                    return;
                }
            }
        }

        /// <summary>
        /// Whether a piece's deck (its middle and both kerbs, sample by sample, within one of its edges) lies over the other's
        /// edge closer in height than the game keeps. A footprint ends square at its ends, as an edge's geometry does at a node.
        /// </summary>
        /// <param name="shared">The two pieces meet at a joint and overlap only past the game's split: the part next to the split
        /// blends into the ground, so only the refused band counts there.</param>
        private static bool Overlap(PlannedPiece a, Track ta, float fromA, float toA, PlannedPiece b, Track tb, float fromB, float toB, bool shared, out GameRefusal refusal, int i, int j)
        {
            refusal = default;
            float halfA = Rules.Width(a) * 0.5f, halfB = Rules.Width(b) * 0.5f;
            for (int p = 0; p < ta.Points.Length; p++)
            {
                if (ta.Stations[p] < fromA - 0.01f || ta.Stations[p] > toA + 0.01f) continue;
                float2 alongA = math.normalizesafe(ta.Points[math.min(p + 1, ta.Points.Length - 1)].xz - ta.Points[math.max(p - 1, 0)].xz);
                float2 side = Plan.Left(alongA) * (halfA - 0.25f);
                for (int kerb = -1; kerb <= 1; kerb++)
                {
                    float2 point = ta.Points[p].xz + side * kerb;
                    if (math.any(point < tb.Min - halfB) || math.any(point > tb.Max + halfB)) continue;
                    for (int q = 0; q + 1 < tb.Points.Length; q++)
                    {
                        if (tb.Stations[q + 1] < fromB - 0.01f || tb.Stations[q] > toB + 0.01f) continue;
                        float2 segment = tb.Points[q + 1].xz - tb.Points[q].xz;
                        float lengthSquared = math.max(1e-6f, math.lengthsq(segment));
                        float fraction = math.dot(point - tb.Points[q].xz, segment) / lengthSquared;
                        if (fraction < 0f || fraction > 1f) continue;
                        float station = math.lerp(tb.Stations[q], tb.Stations[q + 1], fraction);
                        if (station < fromB - 0.01f || station > toB + 0.01f) continue;
                        if (math.abs(Plan.Cross(segment, point - tb.Points[q].xz)) / math.sqrt(lengthSquared) >= halfB - 0.25f) continue;
                        float other = math.lerp(tb.Points[q].y, tb.Points[q + 1].y, fraction);
                        float gap = math.abs(ta.Points[p].y - other);
                        bool aOver = ta.Points[p].y >= other;
                        var over = aOver ? a : b;
                        var under = aOver ? b : a;
                        if (gap >= Refused(over, under) || (shared && gap < JoinedBelow)) continue;
                        bool crossing = math.abs(Plan.Cross(alongA, math.normalizesafe(segment))) > 0.5f;
                        var place = new float3(point.x, ta.Points[p].y, point.y);
                        if (gap >= JoinedBelow)
                            refusal = new GameRefusal(GameError.NotEnoughClearance, place, i, j, string.Format(CultureInfo.InvariantCulture,
                                "a {0} {1:0.0} m above a {2} it doesn't share a node with (the game keeps {3:0.0} m)", over.Role, gap, under.Role, Kept(over, under)));
                        else if (crossing && Modes.FamilyOf(a.Class) == Family.Motor && Modes.FamilyOf(b.Class) == Family.Motor)
                            refusal = new GameRefusal(GameError.JoinedAtGrade, place, i, j, string.Format(CultureInfo.InvariantCulture,
                                "a {0} crosses a {1} only {2:0.0} m apart in height: the game joins them at grade", a.Role, b.Role, gap));
                        else
                            refusal = new GameRefusal(GameError.OverlapExisting, place, i, j, string.Format(CultureInfo.InvariantCulture,
                                "a {0} runs into a {1} {2:0.0} m apart in height", a.Role, b.Role, gap));
                        return true;
                    }
                }
            }
            return false;
        }

        /// <summary>
        /// Two roads meeting at a node and running on side by side from it (a ramp's taper at a merge or a split) at different
        /// heights: the game judges them as crossing and refuses them, NotEnoughClearance (the main line 1.5-3.6 m over the
        /// ground where the fill under it ended, beside a ramp on the ground: up to 2 m apart, refused, player sites of run
        /// 20261129-154505). Within a few metres of the node is the node's own area.
        /// </summary>
        private static bool Taper(PlannedPiece a, Track ta, int partA, PlannedPiece b, Track tb, int partB, int node, out GameRefusal refusal, int i, int j)
        {
            refusal = default;
            // Seen between highway pieces only; streets meeting at a junction make an intersection of their own.
            if (!Highway(a) || !Highway(b)) return false;
            bool aStart = a.StartJoint == node, bStart = b.StartJoint == node;
            // One leaves the node for a raised end (1.25 m and more up, as the narrow wedge rule) beside the other on the ground:
            // roads on banks of shaped ground parting side by side at different heights built every time, and so did ends 0.9-1.1 m up.
            float farA = aStart ? a.EndElevation : a.StartElevation, farB = bStart ? b.EndElevation : b.StartElevation;
            bool raisedA = farA >= WedgeRaisedEnd, raisedB = farB >= WedgeRaisedEnd;
            if (raisedA == raisedB || math.max(a.StartElevation, a.EndElevation) >= WedgeRaisedEnd && math.max(b.StartElevation, b.EndElevation) >= WedgeRaisedEnd) return false;
            float lengthA = ta.Stations[ta.Stations.Length - 1], lengthB = tb.Stations[tb.Stations.Length - 1];
            float halfA = Rules.Width(a) * 0.5f, halfB = Rules.Width(b) * 0.5f;
            float worst = 0f;
            float3 place = default;
            for (int p = 0; p < ta.Points.Length; p++)
            {
                float fromNode = aStart ? ta.Stations[p] : lengthA - ta.Stations[p];
                if (fromNode < NodeArea || ta.Stations[p] < ta.Cuts[partA] - 0.01f || ta.Stations[p] > ta.Cuts[partA + 1] + 0.01f) continue;
                for (int q = 0; q + 1 < tb.Points.Length; q++)
                {
                    float2 segment = tb.Points[q + 1].xz - tb.Points[q].xz;
                    float lengthSquared = math.max(1e-6f, math.lengthsq(segment));
                    float fraction = math.dot(ta.Points[p].xz - tb.Points[q].xz, segment) / lengthSquared;
                    if (fraction < 0f || fraction > 1f) continue;
                    float station = math.lerp(tb.Stations[q], tb.Stations[q + 1], fraction);
                    if ((bStart ? station : lengthB - station) < NodeArea) continue;
                    if (math.abs(Plan.Cross(segment, ta.Points[p].xz - tb.Points[q].xz)) / math.sqrt(lengthSquared) >= halfA + halfB - 0.5f) continue;
                    float gap = math.abs(ta.Points[p].y - math.lerp(tb.Points[q].y, tb.Points[q + 1].y, fraction));
                    if (gap > worst) { worst = gap; place = ta.Points[p]; }
                }
            }
            if (worst < TaperGap || worst >= Kept(a, b)) return false;
            refusal = new GameRefusal(GameError.NotEnoughClearance, place, i, j, string.Format(CultureInfo.InvariantCulture,
                "a height gap at the merge: a {0} and a {1} meet side by side but up to {2:0.0} m apart in height where they still overlap, so the game judges them as crossing (keep the raised one's ground under it until they have parted, within {3:0.0} m)",
                a.Role, b.Role, worst, TaperGap));
            return true;
        }

        /// <summary>Deck to deck the game keeps exactly as planned (GAME-FACTS 2, 10): 7.5 m over a highway, 8 m over a street.</summary>
        private static float Kept(PlannedPiece over, PlannedPiece under)
        {
            Family top = Modes.FamilyOf(over.Class), bottom = Modes.FamilyOf(under.Class);
            // Ground road over a tunnel: the game's tunnel depth (12.1 m for a track, 6.5 m for a path; GAME-FACTS 10).
            if (under.Structure == Structure.Tunnel && !over.Elevated)
            {
                if (bottom == Family.Rail) return 12.1f;
                if (bottom == Family.Walk) return 6.5f;
            }
            if (bottom == Family.Rail) return top == Family.Motor ? 8.6f : 6.5f;
            if (top == Family.Rail) return 8f;
            if (top == Family.Walk) return bottom == Family.Walk ? 3f : 6.5f;
            if (bottom == Family.Walk) return 5.5f;
            return Highway(under) ? 7.5f : 8f;
        }

        /// <summary>Below this the game refuses or joins (above it, up to the kept gap, it lifts the deck and builds).</summary>
        private static float Refused(PlannedPiece over, PlannedPiece under)
        {
            Family top = Modes.FamilyOf(over.Class), bottom = Modes.FamilyOf(under.Class);
            if (under.Structure == Structure.Tunnel && !over.Elevated)
            {
                if (bottom == Family.Rail) return 12.1f;
                if (bottom == Family.Walk) return 6.5f;
            }
            if (bottom == Family.Rail && top == Family.Motor) return 8.6f;
            if (top == Family.Rail) return 6.1f;
            if (top == Family.Walk) return bottom == Family.Walk ? 3f : JoinedBelow;
            if (bottom == Family.Walk) return 5.5f;
            return Highway(under) ? HighwayRefusedBelow : StreetRefusedBelow;
        }

        // ── pillars ──

        private static void Pillars(List<PlannedPiece> pieces, List<PlanJoint> joints, Track[] tracks, List<GameRefusal> found)
        {
            for (int j = 0; j < joints.Count; j++)
            {
                var joint = joints[j];
                if (joint.Elevation <= 0.75f) continue;
                // The cap across the widest deck over the pillar: 'Horizontal Pillar 8' under 1-2 lanes, a 16 m 'Pillar Top 16' under
                // 3 lanes (refused over a road below in run 20261128-000421), so half the deck's kerb-to-kerb width from 3 lanes on.
                float width = 0f;
                float2 heading = new float2(1f, 0f);
                for (int i = 0; i < pieces.Count; i++)
                {
                    if ((pieces[i].StartJoint != j && pieces[i].EndJoint != j) || pieces[i].Width <= width) continue;
                    width = pieces[i].Width;
                    heading = Away(pieces[i], pieces[i].StartJoint == j);
                }
                float cap = width * 0.5f;
                float2 across = Plan.Left(heading);
                for (int i = 0; i < pieces.Count; i++)
                {
                    var piece = pieces[i];
                    // A pillar over a tunnel stands on the ground above it.
                    if (piece.StartJoint == j || piece.EndJoint == j || piece.Structure == Structure.Tunnel) continue;
                    var track = tracks[i];
                    if (math.any(track.Max + 30f < joint.Position.xz) || math.any(track.Min - 30f > joint.Position.xz)) continue;
                    float half = Rules.Width(piece) * 0.5f;
                    for (int k = 0; k + 1 < track.Points.Length; k++)
                    {
                        float distance = Plan.DistanceToSegment(joint.Position.xz, track.Points[k].xz, track.Points[k + 1].xz, out float fraction);
                        float below = math.lerp(track.Points[k].y, track.Points[k + 1].y, fraction);
                        if (below > joint.Position.y - 2f || distance > half + cap + 2f) continue;
                        // The post: half the road's width and 2 m (8 m clear, 7.5 m refused over a 12 m road). The cap's ends: clear of
                        // the road's deck.
                        string what = null;
                        if (distance < half + 1.75f) what = string.Format(CultureInfo.InvariantCulture, "a pillar stands on a {0} below ({1:0.0} m from its middle)", piece.Role, distance);
                        else
                            // The wide cap of a 3-lane deck and up ('Pillar Top 16', about 3 m thick along the deck), where it hangs low
                            // enough to reach into the road's own height: refused 8.9 m over a road. The 8 m caps under 1-2 lane decks
                            // sit inside the deck and built over roads 8.2-9.2 m below.
                            if (width > 12f && joint.Position.y - below < CapReach)
                            foreach (float side in new[] { -1f, 1f })
                                foreach (float thick in new[] { -1.5f, 1.5f })
                                {
                                    float2 corner = joint.Position.xz + across * cap * side + heading * thick;
                                    if (Plan.DistanceToSegment(corner, track.Points[k].xz, track.Points[k + 1].xz, out _) < half)
                                        what = string.Format(CultureInfo.InvariantCulture, "the {0:0} m cap of a pillar reaches over a {1} {2:0.0} m below", cap * 2f, piece.Role, joint.Position.y - below);
                                }
                        if (what == null) continue;
                        found.Add(new GameRefusal(GameError.OverlapExisting, joint.Position, i, -1, what));
                        goto nextJoint;
                    }
                }
                nextJoint:;
            }
        }

        // ── slope and curves ──

        private static void Limits(List<PlannedPiece> pieces, Track[] tracks, List<GameRefusal> found)
        {
            for (int i = 0; i < pieces.Count; i++)
            {
                var piece = pieces[i];
                var track = tracks[i];
                float run = math.max(0.1f, track.Stations[track.Stations.Length - 1]);
                float grade = math.abs(piece.End.y - piece.Start.y) / run;
                float steepest = (piece.Prefab ?? "").IndexOf("alley", System.StringComparison.OrdinalIgnoreCase) >= 0 ? 0.3f : 0.2f;
                if (grade > steepest + 0.0005f)
                    found.Add(new GameRefusal(GameError.SteepSlope, Rules.Bezier(piece, 0.5f), i, -1, string.Format(CultureInfo.InvariantCulture,
                        "a {0:0} m {1} climbs {2:0.0} % (the game allows {3:0} %)", piece.Length, piece.Role, grade * 100f, steepest * 100f)));
                float tightest = GameShapes.Tightest(track.Points);
                if (piece.Class == LegClass.Train && tightest < 35f)
                    found.Add(new GameRefusal(GameError.TightCurve, Rules.Bezier(piece, 0.5f), i, -1, string.Format(CultureInfo.InvariantCulture,
                        "a train track curves at {0:0} m radius (the game refuses 30 m; 40 m builds)", tightest)));
                else if (tightest < Rules.Width(piece) * 0.5f + 0.5f)
                    found.Add(new GameRefusal(GameError.InvalidShape, Rules.Bezier(piece, 0.5f), i, -1, string.Format(CultureInfo.InvariantCulture,
                        "a {0} curves at {1:0.0} m radius, tighter than half its width: its inner edge folds", piece.Role, tightest)));
            }
        }
    }
}
