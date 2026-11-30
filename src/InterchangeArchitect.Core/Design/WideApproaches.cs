// Interchange Architect. Original work by TevBenji, 2026-11. GPL-3.0.
using System.Collections.Generic;
using Unity.Mathematics;

namespace InterchangeArchitect.Core.Design
{
    internal static partial class Network
    {
        /// <summary>Work from the city to the one-lane nose, using the actual piece ends so a lane change cannot
        /// introduce a short bridge piece or move a support onto the road below.</summary>
        private static bool FitApproachLanes(Layout layout, InterchangePlan plan)
        {
            bool changed = false;
            foreach (var road in layout.Strands)
            {
                if (road.TwoWay || road.Class != LegClass.Highway) continue;
                if (layout.Nodes[road.StartNode].End >= 0 && layout.Nodes[road.EndNode].End >= 0) continue;
                int city = layout.Nodes[road.StartNode].End;
                bool inbound = city >= 0;
                if (!inbound) city = layout.Nodes[road.EndNode].End;
                if (city < 0) continue;
                var end = layout.Site.Request.Ends[city];
                int lanes = inbound ? end.LanesIn : end.LanesOut;
                int existing = inbound ? road.Lanes : road.LanesAt(road.Path.Length);
                if (lanes <= existing) continue;
                var pieces = plan.Pieces.FindAll(piece => piece.Strand == road.Id);
                if (!inbound) pieces.Reverse();
                float width = Standards.OneWayWidth(lanes);
                float spacing = math.max(Standards.MinimumPiece(width) + 2f, layout.Standards.LaneChangeSpacing * 0.5f);
                float limit = road.Path.Length - (inbound ? road.LeadEnd : road.LeadStart) - spacing;
                if (road.LaneChanges.Count > 0)
                {
                    float firstChange = inbound ? road.LaneChanges[0].Station : road.Path.Length - road.LaneChanges[road.LaneChanges.Count - 1].Station;
                    limit = math.min(limit, firstChange - spacing);
                }
                var stops = new List<(float Station, bool AtBranch, int Joint)>();
                float along = 0f;
                foreach (var piece in pieces)
                {
                    along += piece.Length;
                    if (along < spacing || along > limit) continue;
                    var joint = plan.Joints[inbound ? piece.EndJoint : piece.StartJoint];
                    bool branch = inbound ? joint.Kind == JointKind.Diverge || joint.Kind == JointKind.Fork :
                        joint.Kind == JointKind.Merge || joint.Kind == JointKind.Join;
                    if (branch || joint.Kind == JointKind.Joint) stops.Add((along, branch, inbound ? piece.EndJoint : piece.StartJoint));
                }
                var chosen = new List<(float Station, bool AtBranch, int Joint)>();
                // A real exit takes a lane before a plain taper is considered.
                foreach (bool branch in new[] { true, false })
                    foreach (var stop in stops)
                    {
                        if (chosen.Count == lanes - existing || stop.AtBranch != branch) continue;
                        if (chosen.Exists(other => math.abs(other.Station - stop.Station) < spacing)) continue;
                        chosen.Add(stop);
                    }
                if (chosen.Count != lanes - existing) continue;
                chosen.Sort((first, second) => inbound ? first.Station.CompareTo(second.Station) : second.Station.CompareTo(first.Station));
                road.WidthFollowsLanes = true;
                if (inbound) road.Lanes = lanes;
                int current = inbound ? lanes : existing;
                foreach (var stop in chosen)
                {
                    float station = inbound ? stop.Station : road.Path.Length - stop.Station;
                    current += inbound ? -1 : 1;
                    road.LaneChanges.Add((station, current));
                    if (!stop.AtBranch) plan.Joints[stop.Joint].Kind = JointKind.LaneChange;
                }
                road.LaneChanges.Sort((first, second) => first.Station.CompareTo(second.Station));
                if (!inbound) pieces.Reverse();
                float stationAlong = 0f;
                foreach (var piece in pieces)
                {
                    int count = road.LanesAt(stationAlong + piece.Length * 0.5f);
                    stationAlong += piece.Length;
                    if (count == piece.Lanes) continue;
                    piece.Lanes = count;
                    bool sameRoad = end.OneWay && count == lanes && !string.IsNullOrEmpty(end.Prefab);
                    piece.Prefab = sameRoad ? end.Prefab : Layout.OneWayPrefab(count);
                    piece.Width = sameRoad && end.Width > 0f ? end.Width : Standards.OneWayWidth(count);
                    piece.MergesWithEnd = Pieces.MergesWithEnd(piece, plan.Joints[piece.StartJoint], plan.Joints[piece.EndJoint], layout.Site);
                }
                changed = true;
            }
            return changed;
        }
    }
}
