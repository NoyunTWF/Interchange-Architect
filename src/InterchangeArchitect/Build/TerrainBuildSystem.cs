// Placemaker — terraform brushes, lake water and zoning (GPL-3.0).
// Terraform: the desired ground (TerraformRaster) is applied directly with TerrainSystem.ApplyBrush (Shift kernel, one
// generated mask texture per tile) and verified against the CPU height readback.
// Adapted from Placemaker (jackwrichards, GPL-3.0). Modified by TevBenji, 2026-11: by way of Stepped Streets' TerrainBuildSystem
// (standalone terrain apply system and report, the brush-orientation calibration and its rollback); no dabs, water, zoning,
// curtains or debug hooks; the raster comes ready-made (the planner's graded ground, or the heights read before a build for
// its undo).
// The original header above describes the source file; none of its ParkManager or GridRoadGenerator code is included here.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using Colossal.Mathematics;
using Colossal.Serialization.Entities;
using Game;
using Game.Prefabs;
using Game.Simulation;
using Game.Tools;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Scripting;

namespace InterchangeArchitect.Build
{
    public sealed class TerrainBuildReport
    {
        /// <summary>At most 2 % of the texels over 0.3 m off, and none over 0.75 m.</summary>
        public bool Reached;
        public int Passes;
        public float WorstError;
        public float FractionOff;
        public double Milliseconds;
        public string Summary = "";
    }

    /// <summary>Shapes the ground to a target raster through the game's own terrain brush, pass by pass until it is there.</summary>
    public sealed partial class TerrainBuildSystem : GameSystemBase
    {
        private const float Tolerance = 0.3f;
        private const float AllowedOffFraction = 0.02f;
        private const int MaximumPasses = 4;
        private const int WaitFrames = 6;
        private const int MaximumStaleWaits = 3;
        private const int TileTexels = 1024;
        // Correction passes stop here; the first pass always lands, and big areas need more brush tiles per pass.
        private const double MaximumSeconds = 15.0;
        private const float ShiftToolStrength = 2000f;

        // The brush orientation the game maps mask textures with, found once by calibration and kept for the session.
        private static int s_shiftOrientation = -1;

        private struct AppliedBrush
        {
            public Texture2D Texture;
            public Brush Brush;
            public Bounds2 Area;
        }

        private TerrainSystem _terrain;
        private TerrainHeightData _liveHeights;
        private TerraformRaster _raster;
        private Action<TerrainBuildReport> _whenDone;
        private readonly Stopwatch _clock = new Stopwatch();
        private readonly List<AppliedBrush> _applied = new List<AppliedBrush>();
        private readonly List<Texture2D> _textures = new List<Texture2D>();
        private int _frame, _waitUntil, _passes, _orientation, _orientationTries, _staleWaits;
        private float _lastRms, _appliedDeltaTime, _rmsBeforeRevert;
        private bool _awaitingPass, _reverting;
        private string _failureAfterRevert;

        public bool Busy { get; private set; }

        [Preserve]
        protected override void OnCreate()
        {
            base.OnCreate();
            _terrain = World.GetOrCreateSystemManaged<TerrainSystem>();
        }

        /// <summary>Starts shaping the ground to <paramref name="raster"/>; the report comes once, on the game thread.</summary>
        public void Begin(TerraformRaster raster, Action<TerrainBuildReport> whenDone)
        {
            if (Busy) { Mod.Logger.Warn("Interchange Architect terrain: Begin ignored while a build is busy."); return; }
            _clock.Restart();
            Busy = true;
            _whenDone = whenDone;
            _awaitingPass = _reverting = false;
            _failureAfterRevert = null;
            _frame = _waitUntil = _passes = _orientationTries = _staleWaits = 0;
            _orientation = s_shiftOrientation >= 0 ? s_shiftOrientation : 0;
            _raster = raster;
            if (_raster == null) Finish("nothing to shape", preventSuccess: true);
        }

        /// <summary>The live ground as it is now, read once, for the undo raster: one read rather than one per texel.</summary>
        public Func<float2, float> LiveGround()
        {
            ReadLiveHeights();
            var data = _liveHeights;
            return position => TerrainUtils.SampleHeight(ref data, new float3(position.x, 0f, position.y));
        }

        [Preserve]
        protected override void OnUpdate()
        {
            if (!Busy) return;
            _frame++;
            try
            {
                if (_frame < _waitUntil) return;
                // The deadline stops new passes; an outstanding calibration rollback must settle before the final live measurement.
                ReadLiveHeights();
                var deltas = _raster.Deltas(LiveHeight, Tolerance, out var residual);
                if (_reverting)
                {
                    if (WaitForReadback(residual.Rms, _rmsBeforeRevert)) return;
                    _reverting = false;
                    DestroyTextures();
                    if (_failureAfterRevert != null) { Finish(_failureAfterRevert, preventSuccess: true); return; }
                    _orientation = (_orientation + 1) & 3;
                }
                else if (_awaitingPass)
                {
                    if (WaitForReadback(residual.Rms, _lastRms)) return;
                    _awaitingPass = false;
                    bool improved = residual.Rms < _lastRms * 0.8f;
                    if (!improved && s_shiftOrientation < 0)
                    {
                        _orientationTries++;
                        // ponytail: four failed mirrors stop the build; Placemaker's dabs fallback if the game ever needs it.
                        string failure = _orientationTries >= 4 ? "four brush orientations failed calibration"
                            : _clock.Elapsed.TotalSeconds >= MaximumSeconds ? "time limit during calibration" : null;
                        BeginRevert(residual.Rms, failure);
                        return;
                    }
                    if (improved && s_shiftOrientation < 0)
                    {
                        s_shiftOrientation = _orientation;
                        Mod.Logger.Info($"Interchange Architect terrain: brush orientation {_orientation} confirmed.");
                    }
                    DestroyTextures();
                }

                Mod.Logger.Info(string.Format(CultureInfo.InvariantCulture, "Interchange Architect terrain pass {0}: {1}/{2} texels off, worst {3:F2} m at ({5:0}, {6:0}), rms {4:F2} m.",
                    _passes, residual.InsideOff, residual.Inside, residual.MaxAbs, residual.Rms, residual.WorstAt.x, residual.WorstAt.y));
                if (residual.Inside == 0) { Finish("no texels to shape", preventSuccess: true); return; }
                if (residual.Done(Tolerance, AllowedOffFraction)) { Finish("target measured"); return; }
                if (_clock.Elapsed.TotalSeconds >= MaximumSeconds) { Finish("time limit"); return; }
                if (_passes >= MaximumPasses) { Finish("pass limit"); return; }

                _lastRms = residual.Rms;
                _passes++;
                int applications = ApplyShiftPass(deltas);
                if (applications == 0) { Finish("no brush changes above minimum"); return; }
                _awaitingPass = true;
                _waitUntil = _frame + WaitFrames;
            }
            catch (Exception exception)
            {
                Mod.Logger.Error(exception, "Interchange Architect terrain apply failed.");
                if (!_reverting && s_shiftOrientation < 0 && _applied.Count > 0)
                {
                    try { BeginRevert(_lastRms, exception.Message); return; }
                    catch (Exception rollbackException) { Mod.Logger.Error(rollbackException, "Interchange Architect terrain rollback failed."); }
                }
                Finish(exception.Message, preventSuccess: true);
            }
        }

        private bool WaitForReadback(float currentRms, float previousRms)
        {
            if (_clock.Elapsed.TotalSeconds < MaximumSeconds && _staleWaits < MaximumStaleWaits
                && math.abs(currentRms - previousRms) < 0.01f * math.max(0.05f, previousRms))
            {
                _staleWaits++;
                _waitUntil = _frame + WaitFrames;
                return true;
            }
            _staleWaits = 0;
            return false;
        }

        private void BeginRevert(float currentRms, string failure)
        {
            Mod.Logger.Info($"Interchange Architect terrain: reverting orientation {_orientation}, rms {_lastRms:F2} -> {currentRms:F2} m.");
            _awaitingPass = false;
            _reverting = true;
            _rmsBeforeRevert = currentRms;
            _failureAfterRevert = failure;
            _staleWaits = 0;
            foreach (var applied in _applied)
            {
                var brush = applied.Brush;
                brush.m_Strength = TerraformRaster.ReverseStrength(brush.m_Strength, _appliedDeltaTime, UnityEngine.Time.unscaledDeltaTime);
                _terrain.ApplyBrush(TerraformingType.Shift, applied.Area, brush, applied.Texture);
            }
            _applied.Clear();
            _waitUntil = _frame + WaitFrames;
        }

        private int ApplyShiftPass(float[] deltas)
        {
            bool flipX = (_orientation & 1) != 0, flipY = (_orientation & 2) != 0;
            int applications = 0;
            _appliedDeltaTime = UnityEngine.Time.unscaledDeltaTime;
            foreach (var tile in _raster.Tiles(TileTexels))
            {
                float metres = TerraformRaster.Masks(deltas, _raster.Width, _raster.Height, tile, flipX, flipY,
                    Tolerance * 0.25f, out var raise, out var lower, out bool anyRaise, out bool anyLower);
                if (metres <= 0f) continue;
                float strength = TerraformRaster.ShiftStrength(metres, _appliedDeltaTime, ShiftToolStrength, out float maskScale);
                _raster.TileWorld(tile, out var center, out float size);
                if (anyRaise) { ApplyShift(raise, tile.Size, maskScale, center, size, strength); applications++; }
                if (anyLower) { ApplyShift(lower, tile.Size, maskScale, center, size, -strength); applications++; }
            }
            return applications;
        }

        private void ApplyShift(float[] mask, int texels, float maskScale, float2 center, float size, float strength)
        {
            var texture = MaskTexture(mask, texels, maskScale);
            float height = LiveHeight(center);
            var brush = new Brush
            {
                m_Tool = Entity.Null, // The game's default Shift tool speed is 2000.
                m_Position = new float3(center.x, height, center.y),
                m_Target = new float3(center.x, height, center.y),
                m_Start = new float3(center.x, height, center.y),
                m_Angle = 0f, m_Size = size, m_Strength = strength, m_Opacity = 1f,
            };
            var area = new Bounds2(center - size * 0.5f, center + size * 0.5f);
            _terrain.ApplyBrush(TerraformingType.Shift, area, brush, texture);
            _applied.Add(new AppliedBrush { Texture = texture, Brush = brush, Area = area });
        }

        private Texture2D MaskTexture(float[] mask, int texels, float scale)
        {
            var texture = new Texture2D(texels, texels, TextureFormat.RGBAHalf, false, true)
            {
                wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, name = "InterchangeArchitectMask",
            };
            _textures.Add(texture);
            var pixels = new Color[mask.Length];
            for (int index = 0; index < pixels.Length; index++)
            {
                float value = mask[index] * scale;
                pixels[index] = new Color(value, value, value, value);
            }
            texture.SetPixels(pixels);
            texture.Apply(false, false);
            return texture;
        }

        private void ReadLiveHeights()
        {
            _liveHeights = _terrain.GetHeightData(true);
            if (!_liveHeights.isCreated) throw new InvalidOperationException("Live terrain heights are unavailable.");
        }

        private float LiveHeight(float2 position)
        {
            float height = TerrainUtils.SampleHeight(ref _liveHeights, new float3(position.x, 0f, position.y));
            if (!math.isfinite(height)) throw new InvalidOperationException("A terrain height is not finite.");
            return height;
        }

        private void Finish(string reason, bool preventSuccess = false, bool measure = true)
        {
            var report = new TerrainBuildReport { Passes = _passes, WorstError = float.PositiveInfinity, FractionOff = 1f };
            try
            {
                if (measure && _raster != null)
                {
                    ReadLiveHeights();
                    _raster.Deltas(LiveHeight, Tolerance, out var residual);
                    report.WorstError = residual.MaxAbs;
                    report.FractionOff = residual.Inside > 0 ? (float)residual.InsideOff / residual.Inside : 1f;
                    report.Reached = !preventSuccess && residual.Inside > 0 && residual.Done(Tolerance, AllowedOffFraction);
                }
            }
            catch (Exception exception)
            {
                report.Reached = false;
                reason += "; final measurement failed: " + exception.Message;
                Mod.Logger.Error(exception, "Interchange Architect terrain final measurement failed.");
            }
            DestroyTextures();
            _raster = null;
            Busy = false;
            _clock.Stop();
            report.Milliseconds = _clock.Elapsed.TotalMilliseconds;
            report.Summary = string.Format(CultureInfo.InvariantCulture,
                "Interchange Architect terrain: reached={0}, passes={1}, worst={2:F3} m, fractionOff={3:F4}, milliseconds={4:F1}; {5}.",
                report.Reached, report.Passes, report.WorstError, report.FractionOff, report.Milliseconds, reason);
            if (report.Reached) Mod.Logger.Info(report.Summary); else Mod.Logger.Warn(report.Summary);
            var callback = _whenDone;
            _whenDone = null;
            try { callback?.Invoke(report); }
            catch (Exception exception) { Mod.Logger.Error(exception, "Interchange Architect terrain completion callback failed."); }
        }

        private void DestroyTextures()
        {
            foreach (var texture in _textures) if (texture != null) UnityEngine.Object.Destroy(texture);
            _textures.Clear();
            _applied.Clear();
        }

        protected override void OnGamePreload(Purpose purpose, GameMode mode)
        {
            if (Busy) Finish("game reloading", preventSuccess: true, measure: false);
            _raster = null;
            base.OnGamePreload(purpose, mode);
        }

        [Preserve]
        protected override void OnDestroy()
        {
            if (Busy) Finish("system destroyed", preventSuccess: true, measure: false);
            base.OnDestroy();
        }
    }
}
