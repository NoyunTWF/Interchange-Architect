// Interchange Architect. Original work by TevBenji, 2026-11. GPL-3.0.
using Unity.Mathematics;

namespace InterchangeArchitect.Core.Design
{
    internal enum Family { Motor, Walk, Rail }

    /// <summary>
    /// What each class of open end is, which classes may join, and the limits their roads keep.
    /// Path values are the game's, measured for Footbridge Builder (its docs/GAME-FACTS.md, 5–6 November 2026): Pavement Path
    /// 3 m wide, steepest 0.20, a raised piece at most 40 m (36 m used), a deck 6.2–6.3 m over a road, 3 m over a path.
    /// Track clearances are the game's (docs/GAME-FACTS.md 10, 27 November 2026): a road 8.6 m over a track, a track 8.0 m over
    /// a road, a tunnel under a ground road from 12.1 m down, no error down to a 40 m curve; the planned grades and radii are
    /// a real railway's, far gentler than the game's 20 % and 40 m.
    /// </summary>
    internal static class Modes
    {
        public static LegClass Of(OpenEnd end)
        {
            if (end == null) return LegClass.Unknown;
            if (end.Class != LegClass.Unknown) return end.Class;
            string name = (end.Prefab ?? "").ToLowerInvariant();
            bool road = name.Contains("road") || name.Contains("street") || name.Contains("avenue") || name.Contains("highway");
            if (name.Contains("subway")) return LegClass.Subway;
            if (name.Contains("tram") && !road) return LegClass.Tram;
            if ((name.Contains("train") || name.Contains("rail")) && !road) return LegClass.Train;
            bool lanes = end.LanesIn + end.LanesOut > 0;
            if (!lanes && (name.Contains("bicycle") || name.Contains("bike") || name.Contains("cycle"))) return LegClass.BikePath;
            if (!lanes && (name.Contains("path") || name.Contains("pedestrian") || name.Contains("pavement") || name.Contains("walk"))) return LegClass.Path;
            if (end.Highway) return LegClass.Highway;
            if (name.Contains("bus")) return LegClass.BusRoad;
            if (name.Contains("bicycle") || name.Contains("bike")) return LegClass.BikeRoad;
            return end.LanesIn + end.LanesOut >= 4 || end.Width >= 24f ? LegClass.Arterial : LegClass.Local;
        }

        public static Family FamilyOf(LegClass kind)
        {
            switch (kind)
            {
                case LegClass.Path: case LegClass.BikePath: return Family.Walk;
                case LegClass.Train: case LegClass.Tram: case LegClass.Subway: return Family.Rail;
                default: return Family.Motor;
            }
        }

        public static bool IsStreet(LegClass kind) => FamilyOf(kind) == Family.Motor && kind != LegClass.Highway;

        /// <summary>
        /// How much a link between two classes costs on top of its length, or NaN when they never join: streets join streets,
        /// paths join paths (a bike path a path, at a price), tracks only their own kind; highways are the interchange's.
        /// </summary>
        public static float JoinCost(LegClass a, LegClass b)
        {
            if (a == b) return 0f;
            if (IsStreet(a) && IsStreet(b)) return 40f;
            if (FamilyOf(a) == Family.Walk && FamilyOf(b) == Family.Walk) return 40f;
            return float.NaN;
        }

        /// <summary>The role a link of this class plays.</summary>
        public static Role RoleOf(LegClass kind) =>
            kind == LegClass.Highway ? Role.Mainline : FamilyOf(kind) == Family.Walk ? Role.Path : FamilyOf(kind) == Family.Rail ? Role.Track : Role.Street;

        /// <summary>Roads of these roles meet at grade where they cross (a junction or a crossing of a path), not on a bridge.</summary>
        public static bool MeetAtGrade(Role a, Role b) => AtGrade(a) && AtGrade(b);

        private static bool AtGrade(Role role) => role == Role.Street || role == Role.Crossroad || role == Role.Path;

        public static float DesignRadius(LegClass kind, Standards standards)
        {
            switch (kind)
            {
                case LegClass.Train: return 300f;
                case LegClass.Subway: return 160f;
                case LegClass.Tram: return 40f;
                case LegClass.Path: case LegClass.BikePath: return 15f;
                case LegClass.Highway: return standards.MainlineRadius;
                default: return standards.CrossroadRadius;
            }
        }

        public static float LeastRadius(LegClass kind)
        {
            switch (kind)
            {
                case LegClass.Train: return 150f;
                case LegClass.Subway: return 80f;
                // The game's tightest train curve is 40 m (TightCurve at 30 m); a tram keeps to it as well.
                case LegClass.Tram: return 40f;
                case LegClass.Path: case LegClass.BikePath: return 6f;
                case LegClass.Highway: return Standards.MinimumRadius(Role.Mainline) * 0.5f;
                default: return Standards.MinimumRadius(Role.Crossroad);
            }
        }

        /// <summary>The grade a road of this class is planned at.</summary>
        public static float DesignGrade(LegClass kind, Standards standards)
        {
            switch (kind)
            {
                case LegClass.Train: return 0.03f;
                case LegClass.Subway: return 0.04f;
                case LegClass.Tram: return 0.07f;
                case LegClass.Path: case LegClass.BikePath: return 0.12f;
                case LegClass.Highway: return standards.Grade(Role.Mainline);
                default: return standards.Grade(Role.Crossroad);
            }
        }

        /// <summary>The steepest a piece of this class may be built (the rule check's limit).</summary>
        public static float SteepestGrade(LegClass kind)
        {
            switch (kind)
            {
                case LegClass.Train: return 0.04f;
                case LegClass.Subway: return 0.05f;
                case LegClass.Tram: return 0.09f;
                // 0.95 of the path's 0.20, as Footbridge Builder builds them.
                case LegClass.Path: case LegClass.BikePath: return 0.19f;
                default: return Standards.SteepestGrade;
            }
        }

        public static float DefaultWidth(LegClass kind, int lanes)
        {
            switch (kind)
            {
                case LegClass.Path: case LegClass.BikePath: return 3f;
                case LegClass.Train: case LegClass.Subway: return 8f;
                case LegClass.Tram: return 6f;
                default: return 8f + 4f * math.max(0, lanes - 2);
            }
        }

        /// <summary>The longest raised piece the game builds of this class.</summary>
        public static float LongestRaisedPiece(LegClass kind) => FamilyOf(kind) == Family.Walk ? 36f : Standards.MaximumElevatedPiece;

        /// <summary>
        /// Deck to deck over a crossing, by what goes over what: 8 m between roads (GAME-FACTS 2); a path 6.8 m over a road
        /// (the game's least 6.5 m and a margin) and 3 m over a path; a road 5.5 m over a path (its 1.75 m underside and
        /// the path's 2 m top, with a margin); 9 m over a track (the game's 8.6 m) and 8.5 m for a track over anything (8.0 m).
        /// </summary>
        public static float Gap(LegClass over, LegClass under)
        {
            Family top = FamilyOf(over), bottom = FamilyOf(under);
            if (bottom == Family.Rail) return 9f;
            if (top == Family.Rail) return 8.5f;
            if (top == Family.Walk) return bottom == Family.Walk ? 3f : 6.8f;
            if (bottom == Family.Walk) return 5.5f;
            return Standards.CrossingGap;
        }

        /// <summary>
        /// How deep under the ground a track or path is planned where it passes under a road in a tunnel: a train track 12.1 m
        /// (between 3.4 and 12 m the game's own cutting hits the road), a path 6.5 m (GAME-FACTS 10, runs 20261127-232454 and
        /// 20261128-065022), each with a margin, since the game draws each piece straight between its ends and reads the depth
        /// from the ground it finds. 0 where the class doesn't tunnel.
        /// </summary>
        public static float TunnelDepth(LegClass kind) => FamilyOf(kind) == Family.Rail ? 13f : FamilyOf(kind) == Family.Walk ? 7f : 0f;

        /// <summary>
        /// The first piece into a tunnel from its portal: the game builds it as its own cutting, open to the sky (GAME-FACTS 10:
        /// a 28 m track piece from the cut floor into the cliff), so a road on the ground keeps this far clear of a portal. A
        /// path's pieces can be far shorter (no node offset).
        /// </summary>
        public static float PortalPiece(LegClass kind) => FamilyOf(kind) == Family.Rail ? 30f : 10f;

        /// <summary>Whether this class can pass under a ground road in a tunnel.</summary>
        public static bool Tunnels(LegClass kind) => TunnelDepth(kind) > 0f;

        /// <summary>Whether this class may drop under a road (a cutting, or for a track a tunnel) instead of the road lifting over it.</summary>
        public static bool Dips(LegClass kind) => FamilyOf(kind) == Family.Rail || FamilyOf(kind) == Family.Walk;
    }
}
