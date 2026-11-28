// Interchange Architect. Original work by TevBenji, 2026-11 (the area drawing from Stepped Streets' preview). GPL-3.0.
using System;
using System.Collections.Generic;
using Colossal.Mathematics;
using Game;
using Game.Rendering;
using Game.Simulation;
using InterchangeArchitect.Core;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Scripting;

namespace InterchangeArchitect.Tool
{
    /// <summary>
    /// Draws the area and the open ends found in it as an overlay projected on the ground: each end as a dot with an arrow out
    /// of its road, green where traffic comes in, orange where it goes out, blue where it does both.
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

        private OverlayRenderSystem overlay;
        private TerrainSystem terrain;
        private InterchangeToolSystem tool;
        private float nextErrorLog;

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
                var buffer = overlay.GetBuffer(out JobHandle dependencies);
                dependencies.Complete();
                // Sized from the picking reach, which follows the camera: lines stay clear when zoomed out.
                float width = math.clamp(tool.Reach * 0.22f, 2f, 16f);
                DrawArea(buffer, width);
                foreach (var end in tool.Snapshot?.Ends ?? new OpenEnd[0]) DrawEnd(buffer, end, width);
            }
            catch (Exception exception)
            {
                float now = UnityEngine.Time.realtimeSinceStartup;
                if (now < nextErrorLog) return;
                nextErrorLog = now + 5f;
                Mod.Logger.Error(exception, "Interchange Architect: drawing the preview failed");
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
            for (int index = 0; index < corners.Count; index++)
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
            var crossings = new List<float>();
            for (float z = low + 5f; z < high; z += 10f)
            {
                crossings.Clear();
                for (int index = 0; index < corners.Count; index++)
                {
                    float2 a = corners[index], b = corners[(index + 1) % corners.Count];
                    if ((a.y <= z) == (b.y <= z)) continue;
                    crossings.Add(a.x + (z - a.y) / (b.y - a.y) * (b.x - a.x));
                }
                crossings.Sort();
                for (int index = 0; index + 1 < crossings.Count; index += 2)
                    Line(buffer, ground(new float2(crossings[index], z)), ground(new float2(crossings[index + 1], z)), Fill, 10f);
            }
        }

        private static void Line(OverlayRenderSystem.Buffer buffer, float3 start, float3 end, Color colour, float width) =>
            buffer.DrawLine(colour, colour, 0f, OverlayRenderSystem.StyleFlags.Projected, new Line3.Segment(start, end), width, float2.zero);
    }
}
