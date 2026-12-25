using System;
using System.Collections.Generic;
using Affdata.Core.Chart;
using Affdata.Core.Geometry;
using ArcPractice.Chart;
using ArcPractice.Library;
using UnityEngine;

namespace ArcPractice.Gameplay3D
{
    /// <summary>
    /// Exact port of AffdataEdit's Track, TrackBorderLeft/Right, ExtraTrackLanes, LaneDividers,
    /// Beatlines, CriticalLine, LaneHits, and BPM-pulsing SkyInputLine + 3D SkyInputLabel.
    /// </summary>
    public sealed class TrackAndGuidesRenderer : IDisposable
    {
        // Exact AffdataEdit TrackMain geometry: z in [-100, +53.5], total length = 153.5
        public const float TrackNearZ = 53.5f;
        public const float TrackFarZ = -100.0f;
        public const float TrackTotalLength = 153.5f;
        public const float TrackRepeat = 4.57142857f;
        public const float BorderWidth = 0.642857f; // 36 / 952 * 17.0
        public const float SkyInputY = ArcCoordinates.ArcY1; // 5.5f
        // Exact AffdataEdit Velocity = displayedSpeed * 30, BaseBpm = 100 -> 0.30 world units / (bpm * sec * speed)
        public const float WorldUnitsPerBpmSecond = 0.30f;

        private static readonly int MainTexId = Shader.PropertyToID("_MainTex");
        private static readonly int ColorId = Shader.PropertyToID("_Color");
        private static readonly int PhaseId = Shader.PropertyToID("_Phase");
        private static readonly int TextureWidthId = Shader.PropertyToID("_TextureWidth");
        private static readonly int XStartId = Shader.PropertyToID("_XStart");
        private static readonly int XEndId = Shader.PropertyToID("_XEnd");
        private static readonly int TrackLengthId = Shader.PropertyToID("_TrackLength");
        private static readonly int TrackRepeatId = Shader.PropertyToID("_TrackRepeat");
        private static readonly int ScrollModeId = Shader.PropertyToID("_ScrollMode");

        private readonly DynamicMeshBatch _coreTrackBatch = new DynamicMeshBatch("TrackMain");
        private readonly DynamicMeshBatch _borderLeftBatch = new DynamicMeshBatch("TrackBorderLeft");
        private readonly DynamicMeshBatch _borderRightBatch = new DynamicMeshBatch("TrackBorderRight");
        private readonly DynamicMeshBatch _extraLanesBatch = new DynamicMeshBatch("ExtraTrackLanes");
        private readonly DynamicMeshBatch _dividersBatch = new DynamicMeshBatch("TrackLaneDividers");
        private readonly DynamicMeshBatch _beatLinesBatch = new DynamicMeshBatch("BeatLines");
        private readonly DynamicMeshBatch _criticalLineBatch = new DynamicMeshBatch("CriticalLine");
        private readonly DynamicMeshBatch _criticalExtraBatch = new DynamicMeshBatch("CriticalExtra");
        private readonly DynamicMeshBatch _laneHitBatch = new DynamicMeshBatch("LaneHits");
        private readonly DynamicMeshBatch _skyInputBatch = new DynamicMeshBatch("SkyInputLine");
        private readonly DynamicMeshBatch _skyLabelBatch = new DynamicMeshBatch("SkyInputLabel");

        private readonly Material _trackMainMat;
        private readonly Material _borderLeftMat;
        private readonly Material _borderRightMat;
        private readonly Material _extraLaneMat;
        private readonly Material _dividerMat;
        private readonly Material _beatLineMat;
        private readonly Material _criticalLineMat;
        private readonly Material _criticalExtraMat;
        private readonly Material _laneHitMat;
        private readonly Material _skyInputMat;
        private readonly Material _skyLabelMat;

        private readonly List<int> _beatLineTimingsMs = new List<int>();
        private Texture2D _skyLabelTex;
        private Texture2D _skyLineTex;
        private bool _isReplacementFourKeyTrack;
        private bool _isDarkStyle;
        private float _scrollPhase;
        private float _skyPulse = 1f;

        public TrackAndGuidesRenderer(SkinTextureLoader loader)
        {
            Shader fallback = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Sprites/Default") ?? Shader.Find("UI/Default");
            Shader trackShader = Shader.Find("ArcPractice/Track") ?? fallback;
            Shader alphaVfxShader = Shader.Find("ArcPractice/AlphaVfx") ?? fallback;
            Shader additiveShader = Shader.Find("ArcPractice/AdditiveVfx") ?? fallback;

            _trackMainMat = CreateTrackMat(trackShader, loader.WhiteFallback, 2900, scrollMode: true, xStart: 36f, xEnd: 988f);
            _borderLeftMat = CreateTrackMat(trackShader, loader.WhiteFallback, 2901, scrollMode: true, xStart: 0f, xEnd: 36f);
            _borderRightMat = CreateTrackMat(trackShader, loader.WhiteFallback, 2901, scrollMode: true, xStart: 988f, xEnd: 1024f);
            _extraLaneMat = CreateTrackMat(trackShader, loader.WhiteFallback, 2902, scrollMode: false, xStart: 0f, xEnd: 1024f);
            _dividerMat = CreateTrackMat(trackShader, loader.WhiteFallback, 2905, scrollMode: false, xStart: 0f, xEnd: 1024f);
            _beatLineMat = CreateTrackMat(trackShader, loader.WhiteFallback, 2908, scrollMode: false, xStart: 0f, xEnd: 1024f);
            _criticalLineMat = CreateTrackMat(trackShader, loader.WhiteFallback, 2912, scrollMode: false, xStart: 0f, xEnd: 1024f);
            _criticalExtraMat = CreateTrackMat(trackShader, loader.WhiteFallback, 2913, scrollMode: false, xStart: 0f, xEnd: 1024f);
            _laneHitMat = CreateTrackMat(additiveShader, loader.WhiteFallback, 2916, scrollMode: false, xStart: 0f, xEnd: 1024f);
            // Sky Input & Sky Label use premultiplied Standard Alpha (never Additive!)
            _skyInputMat = CreateTrackMat(alphaVfxShader, loader.WhiteFallback, 3044, scrollMode: false, xStart: 0f, xEnd: 1024f);
            _skyLabelMat = CreateTrackMat(alphaVfxShader, loader.WhiteFallback, 3045, scrollMode: false, xStart: 0f, xEnd: 1024f);
        }

        public void ApplySkin(ResolvedGameplaySkin skin, SkinTextureLoader loader)
        {
            _isReplacementFourKeyTrack = skin.IsReplacementFourKeyTrack;
            _isDarkStyle = skin.Side.IsDarkTrackStyle();

            // TrackMain & Borders MUST use TextureWrapMode.Repeat so _Phase scrolls seamlessly!
            var trackTex = loader.LoadTexture(skin.TrackPath, TextureWrapMode.Repeat, mipChain: true) ?? loader.WhiteFallback;
            _trackMainMat.SetTexture(MainTexId, trackTex);
            _trackMainMat.SetFloat(TextureWidthId, trackTex.width);
            _borderLeftMat.SetTexture(MainTexId, trackTex);
            _borderLeftMat.SetFloat(TextureWidthId, trackTex.width);
            _borderRightMat.SetTexture(MainTexId, trackTex);
            _borderRightMat.SetFloat(TextureWidthId, trackTex.width);

            if (_isReplacementFourKeyTrack)
            {
                _extraLaneMat.SetTexture(MainTexId, trackTex);
            }
            else
            {
                var extraTex = loader.LoadTexture(skin.ExtraLanePath, TextureWrapMode.Clamp, mipChain: true) ?? trackTex;
                _extraLaneMat.SetTexture(MainTexId, extraTex);
            }

            var divTex = loader.LoadTexture(skin.LaneDividerPath, TextureWrapMode.Clamp, mipChain: true) ?? loader.WhiteFallback;
            _dividerMat.SetTexture(MainTexId, divTex);

            var critTex = loader.LoadTexture(skin.CriticalLinePath, TextureWrapMode.Clamp, mipChain: false) ?? loader.WhiteFallback;
            _criticalLineMat.SetTexture(MainTexId, critTex);

            var critExtraTex = loader.LoadTexture(skin.CriticalExtraPath, TextureWrapMode.Clamp, mipChain: false) ?? critTex;
            _criticalExtraMat.SetTexture(MainTexId, critExtraTex);

            var laneHitTex = loader.LoadTexture(skin.LaneHitPath, TextureWrapMode.Clamp, mipChain: false) ?? loader.WhiteFallback;
            _laneHitMat.SetTexture(MainTexId, laneHitTex);

            _skyLineTex = loader.LoadTexture(skin.AirInputLinePath, TextureWrapMode.Clamp, mipChain: false) ?? loader.WhiteFallback;
            _skyInputMat.SetTexture(MainTexId, _skyLineTex);

            _skyLabelTex = loader.LoadTexture(skin.SkyLabelPath, TextureWrapMode.Clamp, mipChain: false);
            _skyLabelMat.SetTexture(MainTexId, _skyLabelTex ?? loader.WhiteFallback);
        }

        public void LoadChart(ChartDocument document)
        {
            _beatLineTimingsMs.Clear();
            _scrollPhase = 0f;
            if (document == null) return;
            int audioLen = Math.Max(document.MaxTimeMs + 3000, 10000);
            foreach (int t in BeatLineGenerator.Generate(document.ToBaseBeatLineTimings(), audioLen))
                _beatLineTimingsMs.Add(t);
        }

        public void RenderFrame(
            double chartTimeMs,
            float deltaTime,
            float nowSec,
            bool isPlaying,
            GameplayCameraRig cameraRig,
            ChartTimingEngine timingEngine,
            PlaybackSpeedConfig speedConfig,
            ChartVisualSnapshot snapshot,
            IReadOnlyCollection<int> pressedLanes)
        {
            float alpha = snapshot != null ? Mathf.Clamp01((float)snapshot.Scene.TrackAlpha) : 1f;
            float enwiden = snapshot != null ? Mathf.Clamp01((float)snapshot.Scene.EnwidenLanesProgress) : 0f;
            float enwidenCam = snapshot != null ? Mathf.Clamp01((float)snapshot.Scene.EnwidenCameraProgress) : 0f;
            float lw = ArcCoordinates.LaneWidth; // 4.25f
            float halfCore = lw * 2f;            // 8.50f

            // Advance scrolling track texture phase exactly like AffdataEdit ArcTimingManager.UpdateTrackSpeed
            double baseBpm = timingEngine != null && timingEngine.BaseBpm > 1e-6 ? timingEngine.BaseBpm : 100.0;
            double currentBpm = timingEngine != null ? timingEngine.BpmAt(chartTimeMs, 0) : baseBpm;
            if (isPlaying)
            {
                float velocity = (float)(speedConfig.EffectiveScrollSpeed * 30.0);
                float currentSpeed = (float)(currentBpm / baseBpm);
                _scrollPhase += velocity / 172.25f * 10.5f * currentSpeed * deltaTime * (float)speedConfig.PlaybackRate;
                _scrollPhase -= Mathf.Floor(_scrollPhase);
            }
            _trackMainMat.SetFloat(PhaseId, _scrollPhase);
            _borderLeftMat.SetFloat(PhaseId, _scrollPhase);
            _borderRightMat.SetFloat(PhaseId, _scrollPhase);

            if (alpha > 0.001f)
            {
                Color32 trackCol = new Color32(255, 255, 255, (byte)(alpha * 255f));

                // 1. Core 4K Track Road (exact x in [-8.5, +8.5], z in [-100, +53.5])
                _coreTrackBatch.Clear();
                _coreTrackBatch.AddQuad(
                    new Vector3(halfCore, 0f, TrackNearZ),
                    new Vector3(halfCore, 0f, TrackFarZ),
                    new Vector3(-halfCore, 0f, TrackFarZ),
                    new Vector3(-halfCore, 0f, TrackNearZ),
                    new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(1f, 0f),
                    trackCol);
                _coreTrackBatch.Upload();
                DrawBatch(_coreTrackBatch, _trackMainMat);

                // 2. Left & Right Track Borders: exact AffdataEdit ArcSceneControlManager crossfade!
                // Inner 4K borders at ±8.50 fade out with (1 - enwiden) * alpha;
                // Outer 6K borders at ±12.75 fade in with enwiden * alpha.
                _borderLeftBatch.Clear();
                _borderRightBatch.Clear();
                if (enwiden < 0.999f)
                {
                    Color32 innerBorderCol = new Color32(255, 255, 255, (byte)(alpha * (1f - enwiden) * 255f));
                    _borderLeftBatch.AddQuad(
                        new Vector3(halfCore + BorderWidth, 0f, TrackNearZ),
                        new Vector3(halfCore + BorderWidth, 0f, TrackFarZ),
                        new Vector3(halfCore, 0f, TrackFarZ),
                        new Vector3(halfCore, 0f, TrackNearZ),
                        new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(1f, 0f),
                        innerBorderCol);
                    _borderRightBatch.AddQuad(
                        new Vector3(-halfCore, 0f, TrackNearZ),
                        new Vector3(-halfCore, 0f, TrackFarZ),
                        new Vector3(-halfCore - BorderWidth, 0f, TrackFarZ),
                        new Vector3(-halfCore - BorderWidth, 0f, TrackNearZ),
                        new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(1f, 0f),
                        innerBorderCol);
                }
                if (enwiden > 0.001f)
                {
                    float outerEdge = halfCore + lw;
                    Color32 outerBorderCol = new Color32(255, 255, 255, (byte)(alpha * enwiden * 255f));
                    _borderLeftBatch.AddQuad(
                        new Vector3(outerEdge + BorderWidth, 0f, TrackNearZ),
                        new Vector3(outerEdge + BorderWidth, 0f, TrackFarZ),
                        new Vector3(outerEdge, 0f, TrackFarZ),
                        new Vector3(outerEdge, 0f, TrackNearZ),
                        new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(1f, 0f),
                        outerBorderCol);
                    _borderRightBatch.AddQuad(
                        new Vector3(-outerEdge, 0f, TrackNearZ),
                        new Vector3(-outerEdge, 0f, TrackFarZ),
                        new Vector3(-outerEdge - BorderWidth, 0f, TrackFarZ),
                        new Vector3(-outerEdge - BorderWidth, 0f, TrackNearZ),
                        new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(1f, 0f),
                        outerBorderCol);
                }
                _borderLeftBatch.Upload();
                DrawBatch(_borderLeftBatch, _borderLeftMat);
                _borderRightBatch.Upload();
                DrawBatch(_borderRightBatch, _borderRightMat);

                // 3. 6K Extra Lanes (0 on left +X, 5 on right -X): exact AffdataEdit length 53.5 -> -100*enwiden
                if (enwiden > 0.001f)
                {
                    _extraLanesBatch.Clear();
                    float extFarZ = TrackFarZ * enwiden;
                    Color32 extCol = new Color32(255, 255, 255, (byte)(alpha * enwiden * 255f));

                    float leftMinU = 0f, leftMaxU = _isReplacementFourKeyTrack ? 0.25f : 1f;
                    float rightMinU = _isReplacementFourKeyTrack ? 0.75f : 0f, rightMaxU = 1f;

                    _extraLanesBatch.AddQuad(
                        new Vector3(halfCore + lw, 0.001f, TrackNearZ),
                        new Vector3(halfCore + lw, 0.001f, extFarZ),
                        new Vector3(halfCore, 0.001f, extFarZ),
                        new Vector3(halfCore, 0.001f, TrackNearZ),
                        new Vector2(leftMinU, 0f), new Vector2(leftMinU, 1f), new Vector2(leftMaxU, 1f), new Vector2(leftMaxU, 0f),
                        extCol);

                    _extraLanesBatch.AddQuad(
                        new Vector3(-halfCore, 0.001f, TrackNearZ),
                        new Vector3(-halfCore, 0.001f, extFarZ),
                        new Vector3(-halfCore - lw, 0.001f, extFarZ),
                        new Vector3(-halfCore - lw, 0.001f, TrackNearZ),
                        new Vector2(rightMinU, 0f), new Vector2(rightMinU, 1f), new Vector2(rightMaxU, 1f), new Vector2(rightMaxU, 0f),
                        extCol);

                    _extraLanesBatch.Upload();
                    DrawBatch(_extraLanesBatch, _extraLaneMat);
                }

                // 4. Lane Dividers (using track_lane_divider.png cleanly across full length)
                _dividersBatch.Clear();
                Color32 divCol = new Color32(255, 255, 255, (byte)(alpha * 255f));
                float divHalfW = 0.06f;
                float[] divXs = { lw, 0f, -lw };
                for (int i = 0; i < divXs.Length; i++)
                    AddStripZ(_dividersBatch, divXs[i] - divHalfW, divXs[i] + divHalfW, 0.01f, TrackNearZ, TrackFarZ, divCol);
                if (enwiden > 0.001f)
                {
                    Color32 extDivCol = new Color32(255, 255, 255, (byte)(alpha * enwiden * 255f));
                    AddStripZ(_dividersBatch, halfCore - divHalfW, halfCore + divHalfW, 0.01f, TrackNearZ, TrackFarZ, extDivCol);
                    AddStripZ(_dividersBatch, -halfCore - divHalfW, -halfCore + divHalfW, 0.01f, TrackNearZ, TrackFarZ, extDivCol);
                }
                _dividersBatch.Upload();
                DrawBatch(_dividersBatch, _dividerMat);

                // 5. Scrolling Beat Lines (AffdataEdit ArcTimingManager.SubmitBeatlines: scaleY = 20 + z)
                if (timingEngine != null && _beatLineTimingsMs.Count > 0)
                {
                    _beatLinesBatch.Clear();
                    float halfTrack = halfCore + lw * enwiden;
                    Color32 beatCol = _isDarkStyle
                        ? new Color32(195, 185, 225, (byte)(alpha * 110f))
                        : new Color32(180, 175, 198, (byte)(alpha * 125f));

                    for (int i = 0; i < _beatLineTimingsMs.Count; i++)
                    {
                        double dz = timingEngine.WorldForwardDistance(_beatLineTimingsMs[i], chartTimeMs, speedConfig, 0);
                        float pos = (float)dz; // forward positive distance
                        if (pos > 100f || pos < -TrackNearZ) continue;
                        float z = -pos;
                        float halfThickness = Mathf.Max(0.05f, (20f + Mathf.Max(0f, pos)) * 0.0042f);
                        _beatLinesBatch.AddQuad(
                            new Vector3(halfTrack, 0.015f, z + halfThickness),
                            new Vector3(halfTrack, 0.015f, z - halfThickness),
                            new Vector3(-halfTrack, 0.015f, z - halfThickness),
                            new Vector3(-halfTrack, 0.015f, z + halfThickness),
                            Vector2.zero, Vector2.up, Vector2.one, Vector2.right,
                            beatCol);
                    }
                    _beatLinesBatch.Upload();
                    DrawBatch(_beatLinesBatch, _beatLineMat);
                }

                // 6. Critical Judgment Line (exact y = 0.02, z = 0, height = 0.27 -> halfZ = 0.135..0.32)
                _criticalLineBatch.Clear();
                float critHalfZ = 0.34f;
                Color32 critCol = new Color32(255, 255, 255, (byte)(alpha * 255f));
                _criticalLineBatch.AddQuad(
                    new Vector3(halfCore, 0.02f, critHalfZ),
                    new Vector3(halfCore, 0.02f, -critHalfZ),
                    new Vector3(-halfCore, 0.02f, -critHalfZ),
                    new Vector3(-halfCore, 0.02f, critHalfZ),
                    new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(1f, 0f),
                    critCol);
                _criticalLineBatch.Upload();
                DrawBatch(_criticalLineBatch, _criticalLineMat);

                if (enwiden > 0.001f)
                {
                    // Exact AffdataEdit ArcSceneControlManager: full outer lane width, fading in by enwiden ratio
                    _criticalExtraBatch.Clear();
                    Color32 critExtCol = new Color32(255, 255, 255, (byte)(enwiden * 255f));
                    _criticalExtraBatch.AddQuad(
                        new Vector3(halfCore + lw, 0.021f, critHalfZ),
                        new Vector3(halfCore + lw, 0.021f, -critHalfZ),
                        new Vector3(halfCore, 0.021f, -critHalfZ),
                        new Vector3(halfCore, 0.021f, critHalfZ),
                        new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(1f, 0f),
                        critExtCol);
                    _criticalExtraBatch.AddQuad(
                        new Vector3(-halfCore, 0.021f, critHalfZ),
                        new Vector3(-halfCore, 0.021f, -critHalfZ),
                        new Vector3(-halfCore - lw, 0.021f, -critHalfZ),
                        new Vector3(-halfCore - lw, 0.021f, critHalfZ),
                        new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(1f, 0f),
                        critExtCol);
                    _criticalExtraBatch.Upload();
                    DrawBatch(_criticalExtraBatch, _criticalExtraMat);
                }

                // 7. Pressed Lane Glow Flashes (lane_hit.png)
                if (pressedLanes != null && pressedLanes.Count > 0)
                {
                    _laneHitBatch.Clear();
                    Color32 hitCol = new Color32(255, 255, 255, (byte)(alpha * 165f));
                    foreach (int lane in pressedLanes)
                    {
                        float cx = (float)ChartWorldCoordinates.LaneToWorldX(lane);
                        float halfW = lw * 0.495f;
                        _laneHitBatch.AddQuad(
                            new Vector3(cx + halfW, 0.028f, 0f),
                            new Vector3(cx + halfW, 0.028f, -55.0f),
                            new Vector3(cx - halfW, 0.028f, -55.0f),
                            new Vector3(cx - halfW, 0.028f, 0f),
                            new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(1f, 0f),
                            hitCol);
                    }
                    _laneHitBatch.Upload();
                    DrawBatch(_laneHitBatch, _laneHitMat);
                }
            }

            // 8. Exact AffdataEdit ArcSkyInputPulse (200/255 .. 1.0 every 120/BPM seconds, 30% rise / 70% fall)
            const float lowAlpha = 200f / 255f;
            if (isPlaying)
            {
                float bpm = Mathf.Max(50f, Mathf.Abs((float)currentBpm));
                float interval = 120f / bpm;
                float phase = Mathf.Repeat(nowSec, interval) / interval;
                _skyPulse = phase < 0.3f
                    ? Mathf.Lerp(lowAlpha, 1f, phase / 0.3f)
                    : Mathf.Lerp(1f, lowAlpha, (phase - 0.3f) / 0.7f);
            }
            else
            {
                _skyPulse = Mathf.MoveTowards(_skyPulse, 1f, deltaTime / 0.5f);
            }

            // Full-width Sky Input Line: exact AffdataEdit y = 5.5 * (1 + enwidenCamera * 0.5) so it rises to 8.25 in 6K!
            float skyY = SkyInputY * (1f + enwidenCam * 0.5f);
            float lineHeight = (_skyLineTex != null && _skyLineTex.height > 60 ? 0.34f : 0.30f) * (1f + enwidenCam * 0.35f);
            float skyHalfH = lineHeight * 0.5f;
            float skyHalfW = 48.0f;
            Color32 skyCol = new Color32(255, 255, 255, (byte)(_skyPulse * 255f));
            _skyInputBatch.Clear();
            _skyInputBatch.AddQuad(
                new Vector3(skyHalfW, skyY - skyHalfH, 0f),
                new Vector3(skyHalfW, skyY + skyHalfH, 0f),
                new Vector3(-skyHalfW, skyY + skyHalfH, 0f),
                new Vector3(-skyHalfW, skyY - skyHalfH, 0f),
                new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(1f, 0f),
                skyCol);
            _skyInputBatch.Upload();
            DrawBatch(_skyInputBatch, _skyInputMat);

            // 9. Exact 3D SkyInputLabel right above the Sky Input line (scales cleanly with enwidenCamera)
            if (_skyLabelTex != null && cameraRig != null)
            {
                float enwidenScale = 1f + enwidenCam * 0.5f;
                float labelScale = 0.6667f * (_skyLabelTex.width > 160 ? 0.6667f : 1.0f) * enwidenScale;
                float w = (_skyLabelTex.width / 100f) * labelScale;
                float h = (_skyLabelTex.height / 100f) * labelScale;
                float cx = cameraRig.SkyInputLabelWorldX * enwidenScale;
                float cy = skyY + 0.13f * enwidenScale + h * 0.5f;
                Color32 lblCol = new Color32(255, 255, 255, (byte)(_skyPulse * 0.78431374f * 255f));

                _skyLabelBatch.Clear();
                _skyLabelBatch.AddQuad(
                    new Vector3(cx + w * 0.5f, cy - h * 0.5f, 0f),
                    new Vector3(cx + w * 0.5f, cy + h * 0.5f, 0f),
                    new Vector3(cx - w * 0.5f, cy + h * 0.5f, 0f),
                    new Vector3(cx - w * 0.5f, cy - h * 0.5f, 0f),
                    new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(1f, 0f),
                    lblCol);
                _skyLabelBatch.Upload();
                DrawBatch(_skyLabelBatch, _skyLabelMat);
            }
        }

        private static void AddStripZ(
            DynamicMeshBatch batch, float minX, float maxX, float y, float nearZ, float farZ, Color32 color)
        {
            batch.AddQuad(
                new Vector3(maxX, y, nearZ),
                new Vector3(maxX, y, farZ),
                new Vector3(minX, y, farZ),
                new Vector3(minX, y, nearZ),
                new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(1f, 0f),
                color);
        }

        private static Material CreateTrackMat(
            Shader shader, Texture2D tex, int renderQueue, bool scrollMode, float xStart, float xEnd)
        {
            var mat = new Material(shader);
            mat.renderQueue = renderQueue;
            mat.SetTexture(MainTexId, tex);
            mat.SetColor(ColorId, Color.white);
            if (mat.HasProperty(ScrollModeId))
            {
                mat.SetFloat(ScrollModeId, scrollMode ? 1f : 0f);
                mat.SetFloat(TextureWidthId, 1024f);
                mat.SetFloat(XStartId, xStart);
                mat.SetFloat(XEndId, xEnd);
                mat.SetFloat(TrackLengthId, TrackTotalLength);
                mat.SetFloat(TrackRepeatId, TrackRepeat);
                mat.SetFloat(PhaseId, 0f);
            }
            return mat;
        }

        private static void DrawBatch(DynamicMeshBatch batch, Material mat)
        {
            if (batch.HasGeometry)
                Graphics.DrawMesh(batch.Mesh, Matrix4x4.identity, mat, 0);
        }

        public void Dispose()
        {
            _coreTrackBatch.Dispose();
            _borderLeftBatch.Dispose();
            _borderRightBatch.Dispose();
            _extraLanesBatch.Dispose();
            _dividersBatch.Dispose();
            _beatLinesBatch.Dispose();
            _criticalLineBatch.Dispose();
            _criticalExtraBatch.Dispose();
            _laneHitBatch.Dispose();
            _skyInputBatch.Dispose();
            _skyLabelBatch.Dispose();

            DestroyMat(_trackMainMat);
            DestroyMat(_borderLeftMat);
            DestroyMat(_borderRightMat);
            DestroyMat(_extraLaneMat);
            DestroyMat(_dividerMat);
            DestroyMat(_beatLineMat);
            DestroyMat(_criticalLineMat);
            DestroyMat(_criticalExtraMat);
            DestroyMat(_laneHitMat);
            DestroyMat(_skyInputMat);
            DestroyMat(_skyLabelMat);
        }

        private static void DestroyMat(Material mat)
        {
            if (mat != null) UnityEngine.Object.Destroy(mat);
        }
    }
}
