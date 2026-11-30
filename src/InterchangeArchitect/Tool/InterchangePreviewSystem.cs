// Interchange Architect. Original work by TevBenji, 2026-11 (the area drawing from Stepped Streets' preview). GPL-3.0.
using System;
using System.Collections.Generic;
using Colossal.Mathematics;
using Game;
using Game.Rendering;
using Game.Simulation;
using InterchangeArchitect.Build;
using InterchangeArchitect.Core;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Scripting;

namespace InterchangeArchitect.Tool
{
    /// <summary>
    /// Draws the area, the open ends found in it and the design on show as an overlay. Ends: a dot with an arrow out of its
    /// road, green where traffic comes in, orange where it goes out, blue where it does both. The design: every piece at its
    /// planned height, coloured by level (ground white, then green, yellow, orange, red going up), a pillar line under each
    /// raised node, a white ring where two roads cross, the ground the build will shape (red where it cuts, green where it
    /// fills), and in solid red the stretches of road it takes up and rebuilds.
    /// </summary>
    public sealed partial class InterchangePreviewSystem : GameSystemBase
    {
        private static readonly Color Outline = new Color(0.75f, 0.9f, 1f, 0.95f);
        private static readonly Color Fill = new Color(0.45f, 0.7f, 1f, 0.10f);
        private static readonly Color CornerColour = new Color(0.35f, 0.65f, 1f, 1f);
        private static readonly Color HoverColour = new Color(1f, 1f, 1f, 1f);
        private static readonly Color Incoming = new Color(0.3f, 0.9f, 0.4f, 1f);
        private static readonly Color Outgoing = new Color(1f, 0.6f, 0.2f, 1f);
        private static readonly Color BothWays = new Color(0.35f, 0.65f, 1f, 1f);
        private static readonly Color[] Levels =
        {
            new Color(0.9f, 0.94f, 1f, 0.85f), new Color(0.35f, 0.85f, 0.45f, 0.85f), new Color(1f, 0.85f, 0.25f, 0.85f),
            new Color(1f, 0.55f, 0.2f, 0.85f), new Color(0.95f, 0.3f, 0.3f, 0.85f),
        };
        private static readonly Color Edge = new Color(0.1f, 0.12f, 0.15f, 0.9f);
        private static readonly Color Pillar = new Color(0.75f, 0.75f, 0.75f, 0.9f);
        private static readonly Color CrossingColour = new Color(1f, 1f, 1f, 1f);
        private static readonly Color Cut = new Color(0.95f, 0.35f, 0.3f, 1f);
        private static readonly Color Filled = new Color(0.4f, 0.85f, 0.4f, 1f);
        private static readonly Color TakenUp = new Color(1f, 0.15f, 0.15f, 0.75f);
        // A tunnel is drawn on the ground over it, dashed: what runs beneath.
        private static readonly Color Tunnel = new Color(0.55f, 0.45f, 0.85f, 0.9f);
        // A forced end above this stands on a pillar (GAME-FACTS 4: Elevated from 2 m with the flags).
        private const float PillarFrom = 2f;
        // Ground change shown every this many metres, and only where it is at least this much.
        private const float GroundStep = 12f;
        private const float GroundShown = 0.5f;
        private const int MostGroundDots = 6000;

        private OverlayRenderSystem overlay;
        private TerrainSystem terrain;
        private InterchangeToolSystem tool;
        private float nextErrorLog;
        private InterchangePlan cachedPlan;
        private readonly List<float3> crossings = new List<float3>();
        private readonly List<(float3 Point, float Change)> groundDots = new List<(float3, float)>();

        [Preserve]
        protected override void OnCreate()
        {
            try
            {
                base.OnCreate();
                overlay = World.GetOrCreateSystemManaged<OverlayRenderSystem>();
                terrain = World.GetOrCreateSystemManaged<TerrainSystem>();
                tool = World.GetOrCreateSystemManaged<InterchangeToolSystem>();
            }
            catch (Exception exception)
            {
                Mod.Logger.Error(exception, "Interchange Architect: the preview failed to start");
                Enabled = false;
            }
        }

        [Preserve]
        protected override void OnUpdate()
        {
            try
            {
                if (tool == null || !tool.IsActive) return;
                bool hidden = false;
                DevHidden(ref hidden);
                if (hidden) return;
                var buffer = overlay.GetBuffer(out JobHandle dependencies);
                dependencies.Complete();
                // Sized from the picking reach, which follows the camera: lines stay clear when zoomed out.
                float width = math.clamp(tool.Reach * 0.22f, 2f, 16f);
                DrawArea(buffer, width);
                var shown = tool.State.Stage == ToolStage.Planned ? tool.ShownPlan : null;
                // The roads the design takes up and rebuilds, under it in red.
                if (shown != null && shown.Buildable && shown.Rebuilt)
                    foreach (var stretch in LastStretch.TakenUp(shown, tool.PlannedSnapshot))
                    {
                        float roadWidth = math.max(tool.PlannedSnapshot.Ends[stretch.End].Width, 4f);
                        foreach (var curve in stretch.Removed())
                            buffer.DrawCurve(Edge, TakenUp, math.max(0.6f, width * 0.15f), OverlayRenderSystem.StyleFlags.Projected, curve, roadWidth, new float2(0f, 0f));
                    }
                if (shown != null && shown.Buildable) DrawDesign(buffer, shown, width);
                foreach (var end in tool.Snapshot?.Ends ?? new OpenEnd[0]) DrawEnd(buffer, end, width);
                // The end whose lanes the panel shows.
                if (tool.LaneEndShown is float3 laneEnd)
                    buffer.DrawCircle(HoverColour, new Color(1f, 1f, 1f, 0f), width * 0.6f, OverlayRenderSystem.StyleFlags.Projected, new float2(0f, 1f), laneEnd, width * 9f);
            }
            catch (Exception exception)
            {
                float now = UnityEngine.Time.realtimeSinceStartup;
                if (now < nextErrorLog) return;
                nextErrorLog = now + 5f;
                Mod.Logger.Error(exception, "Interchange Architect: drawing the preview failed");
            }
        }

        // A seam for the local test runner (its Dev folder), which hides the overlay for clean screenshots. A release build has none.
        partial void DevHidden(ref bool hidden);

        private void DrawDesign(OverlayRenderSystem.Buffer buffer, InterchangePlan plan, float width)
        {
            if (!ReferenceEquals(plan, cachedPlan)) Prepare(plan);
            foreach (var (point, change) in groundDots)
            {
                var colour = change < 0f ? Cut : Filled;
                colour.a = math.saturate(math.abs(change) / 6f) * 0.5f + 0.15f;
                buffer.DrawCircle(colour, point, GroundStep * 0.9f);
            }
            foreach (var piece in plan.Pieces)
            {
                var curve = new Bezier4x3(piece.Start, piece.StartControl, piece.EndControl, piece.End);
                if (piece.Structure == Structure.Tunnel)
                {
                    buffer.DrawDashedCurve(Edge, Tunnel, math.max(0.6f, width * 0.15f), OverlayRenderSystem.StyleFlags.Projected, curve, math.max(piece.Width, 4f), 8f, 6f);
                    continue;
                }
                float high = math.max(piece.StartElevation, piece.EndElevation);
                bool raised = high > 0.75f;
                var style = raised ? (OverlayRenderSystem.StyleFlags)0 : OverlayRenderSystem.StyleFlags.Projected;
                var colour = Levels[math.clamp(raised ? 1 + (int)math.floor(high / 8.5f) : 0, 0, Levels.Length - 1)];
                buffer.DrawCurve(Edge, colour, math.max(0.6f, width * 0.15f), style, curve, math.max(piece.Width, 4f), new float2(0f, 0f));
                foreach (var (at, elevation) in new[] { (piece.Start, piece.StartElevation), (piece.End, piece.EndElevation) })
                    if (elevation >= PillarFrom)
                        buffer.DrawLine(Pillar, Pillar, 0f, 0, new Line3.Segment(at, at - new float3(0f, elevation, 0f)), 1.5f, new float2(1f, 1f));
            }
            foreach (var point in crossings)
                buffer.DrawCircle(CrossingColour, new Color(1f, 1f, 1f, 0f), width * 0.5f, OverlayRenderSystem.StyleFlags.Projected, new float2(0f, 1f), point, width * 5f);
        }

        /// <summary>The design's crossings and ground changes, once per design: they don't move while it is on show.</summary>
        private void Prepare(InterchangePlan plan)
        {
            cachedPlan = plan;
            crossings.Clear();
            groundDots.Clear();
            var roads = new List<BuildChecks.Road>();
            foreach (var piece in plan.Pieces)
            {
                var line = new float3[9];
                for (int step = 0; step <= 8; step++) line[step] = BuildChecks.Bezier(piece.Start, piece.StartControl, piece.EndControl, piece.End, step / 8f);
                roads.Add(new BuildChecks.Road { Id = roads.Count, Line = line, StartNode = 1000L + piece.StartJoint, EndNode = 1000L + piece.EndJoint, Ours = true });
            }
            foreach (var crossing in BuildChecks.Crossings(roads)) crossings.Add(crossing.At);
            var ground = plan.Ground;
            if (ground == null || ground.Target == null || tool.PlannedRequest?.ShapeGround != true) return;
            var heights = terrain.GetHeightData();
            int every = math.max(1, (int)math.round(GroundStep / math.max(0.5f, ground.Cell)));
            for (int row = 0; row < ground.Rows && groundDots.Count < MostGroundDots; row += every)
                for (int column = 0; column < ground.Columns && groundDots.Count < MostGroundDots; column += every)
                {
                    float target = ground.Target[row * ground.Columns + column];
                    if (!math.isfinite(target)) continue;
                    float2 at = ground.Origin + new float2(column, row) * ground.Cell;
                    float now = TerrainUtils.SampleHeight(ref heights, new float3(at.x, 0f, at.y));
                    if (!math.isfinite(now) || math.abs(target - now) < GroundShown) continue;
                    groundDots.Add((new float3(at.x, now, at.y), target - now));
                }
        }

        private void DrawEnd(OverlayRenderSystem.Buffer buffer, OpenEnd end, float width)
        {
            var colour = end.LanesOut == 0 ? Incoming : end.LanesIn == 0 ? Outgoing : BothWays;
            float3 tip = end.Position + new float3(end.Direction.x, 0f, end.Direction.z) * math.max(12f, end.Width);
            Line(buffer, end.Position, tip, colour, width * 0.8f);
            buffer.DrawCircle(colour, end.Position, math.max(width * 4f, end.Width * 0.6f));
        }

        private void DrawArea(OverlayRenderSystem.Buffer buffer, float width)
        {
            var corners = tool.Corners;
            if (corners.Count == 0 && !tool.Cursor.HasValue) return;
            var heights = terrain.GetHeightData();
            float3 Ground(float2 point)
            {
                float height = TerrainUtils.SampleHeight(ref heights, new float3(point.x, 0f, point.y));
                return new float3(point.x, math.isfinite(height) ? height : 0f, point.y);
            }
            int edges = tool.AreaClosed ? corners.Count : corners.Count - 1;
            for (int index = 0; index < edges; index++)
                Line(buffer, Ground(corners[index]), Ground(corners[(index + 1) % corners.Count]), Outline, width);
            var snapped = tool.Snapped;
            if (!tool.AreaClosed && corners.Count > 0 && tool.Cursor.HasValue)
            {
                float3 end = snapped.HasValue ? Ground(snapped.Value) : tool.Cursor.Value;
                Line(buffer, Ground(corners[corners.Count - 1]), end, new Color(Outline.r, Outline.g, Outline.b, 0.6f), width * 0.75f);
            }
            // A light fill, so the drawn area reads as one shape.
            if (tool.AreaClosed && corners.Count >= 3) FillArea(buffer, corners, Ground);
            // A picked area is the tool's own: no corners to drag.
            for (int index = 0; index < corners.Count && !tool.State.Picking; index++)
            {
                bool hovered = index == tool.HoveredCorner;
                bool closesArea = !tool.AreaClosed && index == 0 && corners.Count >= 3;
                buffer.DrawCircle(hovered || closesArea ? HoverColour : CornerColour, Ground(corners[index]), width * (hovered ? 5f : 3.5f));
            }
            // A ring where the cursor has snapped to a corner.
            if (snapped.HasValue)
                buffer.DrawCircle(HoverColour, new Color(1f, 1f, 1f, 0f), width * 0.6f, OverlayRenderSystem.StyleFlags.Projected,
                    new float2(0f, 1f), Ground(snapped.Value), width * 7f);
        }

        private static void FillArea(OverlayRenderSystem.Buffer buffer, IReadOnlyList<float2> corners, Func<float2, float3> ground)
        {
            // ponytail: a scanline fill of 10 m strips; a mesh would be smoother if the strips show.
            float low = float.MaxValue, high = float.MinValue;
            foreach (var corner in corners) { low = math.min(low, corner.y); high = math.max(high, corner.y); }
            var crossingsAtZ = new List<float>();
            for (float z = low + 5f; z < high; z += 10f)
            {
                crossingsAtZ.Clear();
                for (int index = 0; index < corners.Count; index++)
                {
                    float2 a = corners[index], b = corners[(index + 1) % corners.Count];
                    if ((a.y <= z) == (b.y <= z)) continue;
                    crossingsAtZ.Add(a.x + (z - a.y) / (b.y - a.y) * (b.x - a.x));
                }
                crossingsAtZ.Sort();
                for (int index = 0; index + 1 < crossingsAtZ.Count; index += 2)
                    Line(buffer, ground(new float2(crossingsAtZ[index], z)), ground(new float2(crossingsAtZ[index + 1], z)), Fill, 10f);
            }
        }

        private static void Line(OverlayRenderSystem.Buffer buffer, float3 start, float3 end, Color colour, float width) =>
            buffer.DrawLine(colour, colour, 0f, OverlayRenderSystem.StyleFlags.Projected, new Line3.Segment(start, end), width, float2.zero);
    }
}
