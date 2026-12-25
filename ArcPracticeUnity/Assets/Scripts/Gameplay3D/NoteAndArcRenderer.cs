using System;
using System.Collections.Generic;
using Affdata.Core.Chart;
using Affdata.Core.Geometry;
using ArcPractice.Chart;
using ArcPractice.Library;
using UnityEngine;

namespace ArcPractice.Gameplay3D
{
    public readonly struct ActiveArcCursorContact
    {
        public readonly int ColorId;
        public readonly Vector3 WorldPosition;
        public readonly Color Color;
        public readonly bool IsRedConflict;

        public ActiveArcCursorContact(int colorId, Vector3 worldPosition, Color color, bool isRedConflict)
        {
            ColorId = colorId;
            WorldPosition = worldPosition;
            Color = color;
            IsRedConflict = isRedConflict;
        }
    }

    /// <summary>
    /// Exact AffdataEdit-parity 3D Note, Hold, Arc, Trace, ArcCap, ArcHead, ArcTap,
    /// Shadow, Connection Line, and Height Indicator renderer using Affdata.Core primitives.
    /// </summary>
    public sealed class NoteAndArcRenderer : IDisposable
    {
        public const float ArcOpacity = 225f / 255f;
        private const float FarVisibleZ = -100.0f;
        private const float NearPassZ = 10.0f;
        private const float ArcHalfWidth = 0.9f;       // ArcArcRenderer.OffsetNormal
        private const float ArcHalfHeight = 0.45f;
        private const float TraceHalfWidth = 0.15f;    // ArcArcRenderer.OffsetVoid
        private const float TraceHalfHeight = 0.07f;   // 14/2 = 7 -> .14 full height (ArcSegmentData.cs)
        private const float SlamShadowDepth = 3.0f;    // ArcSegmentData.SlamShadowDepth
        private const float ArcCapBaseWorldSize = 2.52f;

        private static readonly int MainTexId = Shader.PropertyToID("_MainTex");
        private static readonly int ColorId = Shader.PropertyToID("_Color");
        private static readonly int ClipAtJudgePlaneId = Shader.PropertyToID("_ClipAtJudgePlane");
        private static readonly int ClipAbsZ90Id = Shader.PropertyToID("_ClipAbsZ90");
        private static readonly int UseTexAlphaId = Shader.PropertyToID("_UseTexAlpha");

        private readonly DynamicMeshBatch _holdBatch = new DynamicMeshBatch("Holds");
        private readonly DynamicMeshBatch _holdHiBatch = new DynamicMeshBatch("HoldsHighlighted");
        private readonly DynamicMeshBatch _tapBatch = new DynamicMeshBatch("Taps");
        private readonly DynamicMeshBatch _arcShadowBatch = new DynamicMeshBatch("ArcShadows");
        private readonly DynamicMeshBatch _arcTapShadowBatch = new DynamicMeshBatch("ArcTapShadows");
        private readonly DynamicMeshBatch _connectionLineBatch = new DynamicMeshBatch("ConnectionLines");
        private readonly DynamicMeshBatch _heightIndicatorBatch = new DynamicMeshBatch("HeightIndicators");
        private readonly DynamicMeshBatch _voidTraceBatch = new DynamicMeshBatch("VoidTraces");
        private readonly DynamicMeshBatch _solidArcBatch = new DynamicMeshBatch("SolidArcs");
        private readonly DynamicMeshBatch _solidArcHiBatch = new DynamicMeshBatch("SolidArcsHi");
        private readonly DynamicMeshBatch _arcCapBatch = new DynamicMeshBatch("ArcCaps");

        private readonly Mesh _arcTapMesh;
        private readonly Mesh _sfxArcTapMesh;

        private readonly Material _tapMat;
        private readonly Material _holdMat;
        private readonly Material _holdHiMat;
        private readonly Material _arcShadowMat;
        private readonly Material _arcTapShadowMat;
        private readonly Material _connectionMat;
        private readonly Material _heightIndMat;
        private readonly Material _traceMat;
        private readonly Material _arcBodyMat;
        private readonly Material _arcBodyHiMat;
        private readonly Material _arcCapMat;
        private readonly Material _arcTapMat;
        private readonly Material _sfxArcTapMat;
        private readonly MaterialPropertyBlock _arcTapProps = new MaterialPropertyBlock();

        private readonly List<PrecomputedArc> _precomputedArcs = new List<PrecomputedArc>();
        private readonly List<SimultaneousLink> _simultaneousLinks = new List<SimultaneousLink>();
        private readonly List<SortableArcFace> _sortableArcFaces = new List<SortableArcFace>(1024);
        private readonly List<SortableArcFace> _sortableArcHiFaces = new List<SortableArcFace>(512);
        private readonly List<ActiveArcCursorContact> _activeArcContacts = new List<ActiveArcCursorContact>(16);
        private readonly List<Vector3> _activeHoldContacts = new List<Vector3>(16);
        private readonly List<double> _sampleScratch = new List<double>(64);
        private readonly HashSet<int> _judgingArcGroups = new HashSet<int>();
        private readonly Dictionary<int, TimingGroupAttributes> _groupAttributesById = new Dictionary<int, TimingGroupAttributes>();

        private bool _isDarkStyle;
        private ChartDocument _document;
        private int _frameCounter;

        public IReadOnlyList<ActiveArcCursorContact> ActiveArcContacts => _activeArcContacts;
        public IReadOnlyList<Vector3> ActiveHoldContacts => _activeHoldContacts;
        public float ArcJudgePosLeft { get; private set; }
        public float ArcJudgePosRight { get; private set; }

        private sealed class PrecomputedArc
        {
            public readonly int GlobalIndex;
            public readonly ArcNote Note;
            public readonly bool EffectiveIsVoid;
            public readonly int NoteKey;
            public ArcSamplePoint[] Samples;
            public bool RenderHead = true;
            public bool IsStationaryCarrier;
            public bool HasTraceSuccessor;
            public int ArcGroupId;
            public int ArcGroupSize = 1;
            public int ArcGroupBeginTimeMs;
            public int RenderEndTimeMs;
            public HeightIndicatorClipState HeightClip;
            public Vector3 LastTraceCapWorldPos;
            public float LastTraceCapScale;
            public float LastTraceCapAlpha;
            public float TraceCapFadeElapsed = -1f;

            public PrecomputedArc(int globalIndex, ArcNote note, bool effectiveIsVoid, int noteKey, ArcSamplePoint[] samples)
            {
                GlobalIndex = globalIndex;
                Note = note;
                EffectiveIsVoid = effectiveIsVoid;
                NoteKey = noteKey;
                Samples = samples;
                ArcGroupBeginTimeMs = Math.Min(note.StartTimeMs, note.EndTimeMs);
                RenderEndTimeMs = note.EndTimeMs;
            }
        }

        private readonly struct ArcSamplePoint
        {
            public readonly double TimeMs;
            public readonly float WorldX;
            public readonly float WorldY;
            public readonly float HeightT;

            public ArcSamplePoint(double timeMs, float worldX, float worldY, float heightT)
            {
                TimeMs = timeMs;
                WorldX = worldX;
                WorldY = worldY;
                HeightT = heightT;
            }
        }

        private readonly struct SimultaneousLink
        {
            public readonly int TimeMs;
            public readonly int TimingGroupId;
            public readonly Vector3 Start;
            public readonly Vector3 End;

            public SimultaneousLink(int timeMs, int timingGroupId, Vector3 start, Vector3 end)
            {
                TimeMs = timeMs;
                TimingGroupId = timingGroupId;
                Start = start;
                End = end;
            }
        }

        private readonly struct SortableArcFace
        {
            public readonly int Order;
            public readonly int Key;
            public readonly bool FlipU;
            public readonly Vector3 P0;
            public readonly Vector3 P1;
            public readonly Vector3 P2;
            public readonly Vector3 P3;
            public readonly Color32 Color;

            public SortableArcFace(
                int order, int key, bool flipU,
                Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3,
                Color32 color)
            {
                Order = order;
                Key = key;
                FlipU = flipU;
                P0 = p0;
                P1 = p1;
                P2 = p2;
                P3 = p3;
                Color = color;
            }
        }

        public NoteAndArcRenderer(SkinTextureLoader loader)
        {
            Shader fallback = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Sprites/Default") ?? Shader.Find("UI/Default");
            Shader noteShader = Shader.Find("ArcPractice/Note") ?? fallback;
            Shader arcShader = Shader.Find("ArcPractice/Arc") ?? fallback;
            Shader arcTapShader = Shader.Find("ArcPractice/ArcTap") ?? fallback;
            Shader alphaVfxShader = Shader.Find("ArcPractice/AlphaVfx") ?? fallback;

            _arcTapMesh = NoteMeshDefinitions.CreateArcTap();
            _sfxArcTapMesh = NoteMeshDefinitions.CreateSfxArcTap();

            _holdMat = CreateNoteMat(noteShader, loader.WhiteFallback, 2930, clipAtJudgePlane: true, clipAbs90: false, useTexAlpha: false);
            _holdHiMat = CreateNoteMat(noteShader, loader.WhiteFallback, 2931, clipAtJudgePlane: true, clipAbs90: false, useTexAlpha: false);
            _tapMat = CreateNoteMat(noteShader, loader.WhiteFallback, 2940, clipAtJudgePlane: false, clipAbs90: false, useTexAlpha: true);

            _arcShadowMat = CreateNoteMat(noteShader, loader.WhiteFallback, 2950, clipAtJudgePlane: true, clipAbs90: true, useTexAlpha: false);
            _arcTapShadowMat = CreateNoteMat(noteShader, loader.WhiteFallback, 2952, clipAtJudgePlane: false, clipAbs90: false, useTexAlpha: true);
            _connectionMat = CreateNoteMat(noteShader, loader.WhiteFallback, 2954, clipAtJudgePlane: false, clipAbs90: false, useTexAlpha: false);

            _heightIndMat = CreateArcMat(arcShader, loader.WhiteFallback, 2960, clipAtJudgePlane: true, clipAbs90: false);
            _traceMat = CreateArcMat(arcShader, loader.WhiteFallback, 2970, clipAtJudgePlane: true, clipAbs90: true);
            _arcBodyMat = CreateArcMat(arcShader, loader.WhiteFallback, 2985, clipAtJudgePlane: true, clipAbs90: true);
            _arcBodyHiMat = CreateArcMat(arcShader, loader.WhiteFallback, 2990, clipAtJudgePlane: true, clipAbs90: true);

            _arcTapMat = new Material(arcTapShader) { renderQueue = 3010 };
            _arcTapMat.SetTexture(MainTexId, loader.WhiteFallback);
            _arcTapMat.SetColor(ColorId, Color.white);

            _sfxArcTapMat = new Material(arcTapShader) { renderQueue = 3012 };
            _sfxArcTapMat.SetTexture(MainTexId, loader.WhiteFallback);
            _sfxArcTapMat.SetColor(ColorId, Color.white);

            _arcCapMat = new Material(alphaVfxShader) { renderQueue = 3025 };
            _arcCapMat.SetTexture(MainTexId, loader.WhiteFallback);
            _arcCapMat.SetColor(ColorId, Color.white);
        }

        public void ApplySkin(ResolvedGameplaySkin skin, SkinTextureLoader loader)
        {
            _isDarkStyle = skin.Side.IsDarkTrackStyle();

            _tapMat.SetTexture(MainTexId, loader.LoadTexture(skin.TapNotePath, TextureWrapMode.Clamp, true) ?? loader.WhiteFallback);
            _holdMat.SetTexture(MainTexId, loader.LoadTexture(skin.HoldNotePath, TextureWrapMode.Clamp, true) ?? loader.WhiteFallback);
            _holdHiMat.SetTexture(MainTexId, loader.LoadTexture(skin.HoldNoteHighlightPath, TextureWrapMode.Clamp, true) ?? loader.WhiteFallback);
            _arcTapShadowMat.SetTexture(MainTexId, loader.LoadTexture(skin.ArcTapShadowPath, TextureWrapMode.Clamp, false) ?? loader.WhiteFallback);
            _heightIndMat.SetTexture(MainTexId, loader.LoadTexture(skin.HeightIndicatorPath, TextureWrapMode.Clamp, false) ?? loader.WhiteFallback);
            _arcBodyMat.SetTexture(MainTexId, loader.LoadTexture(skin.ArcBodyPath, TextureWrapMode.Clamp, true) ?? loader.WhiteFallback);
            _arcBodyHiMat.SetTexture(MainTexId, loader.LoadTexture(skin.ArcBodyHighlightPath, TextureWrapMode.Clamp, true) ?? loader.WhiteFallback);
            _traceMat.SetTexture(MainTexId, loader.LoadTexture(skin.ArcBodyHighlightPath, TextureWrapMode.Clamp, true) ?? loader.WhiteFallback);
            _arcCapMat.SetTexture(MainTexId, loader.LoadTexture(skin.ArcCapPath, TextureWrapMode.Clamp, false) ?? loader.WhiteFallback);
            _arcTapMat.SetTexture(MainTexId, loader.LoadTexture(skin.ArcTapBoxPath, TextureWrapMode.Clamp, true) ?? loader.WhiteFallback);
            _sfxArcTapMat.SetTexture(MainTexId, loader.LoadTexture(skin.ArcTapSfxBoxPath, TextureWrapMode.Clamp, true) ?? loader.WhiteFallback);
        }

        public void LoadChart(ChartDocument document)
        {
            _document = document;
            _precomputedArcs.Clear();
            _simultaneousLinks.Clear();
            _groupAttributesById.Clear();
            if (document == null) return;

            int arcGlobalIdx = 0;
            var notesByTime = new Dictionary<int, List<(int tgId, Vector3 pos)>>();

            for (int g = 0; g < document.TimingGroups.Count; g++)
            {
                var group = document.TimingGroups[g];
                _groupAttributesById[group.Id] = group.Attributes;
                bool judgable = !group.Attributes.NoInput;

                if (judgable)
                {
                    for (int i = 0; i < group.Taps.Count; i++)
                    {
                        var tap = group.Taps[i];
                        float wx = (float)ChartWorldCoordinates.LaneToWorldX(tap.Lane);
                        AddTimePoint(notesByTime, tap.TimeMs, group.Id, new Vector3(wx, 0.04f, 0f));
                    }
                }

                for (int i = 0; i < group.Arcs.Count; i++)
                {
                    var arc = group.Arcs[i];
                    // Exact AffdataEdit ArcChart.cs: an arc carrying ArcTaps is always treated as a void trace
                    bool effectiveIsVoid = arc.IsVoid || arc.ArcTaps.Count > 0;
                    int duration = Math.Max(0, arc.EndTimeMs - arc.StartTimeMs);
                    int noteKey = ArcRenderOrder.NoteKey(group.Id, arc.StartTimeMs, arc.EndTimeMs, arc.Color);

                    var pre = new PrecomputedArc(judgable ? arcGlobalIdx : -1, arc, effectiveIsVoid, noteKey, Array.Empty<ArcSamplePoint>())
                    {
                        // Exact AffdataEdit ArcArcVisual.Trace: <=1ms stationary carrier with 1 arctap has no body/head
                        IsStationaryCarrier = effectiveIsVoid
                            && duration <= 1
                            && arc.ArcTaps.Count == 1
                            && Math.Abs(arc.StartX - arc.EndX) < 1e-5
                            && Math.Abs(arc.StartY - arc.EndY) < 1e-5
                    };
                    _precomputedArcs.Add(pre);

                    if (judgable)
                    {
                        for (int k = 0; k < arc.ArcTaps.Count; k++)
                        {
                            var at = arc.ArcTaps[k];
                            var (ax, ay) = arc.PositionAt(at.TimeMs);
                            float wx = ArcCoordinates.ArcXToWorld((float)ax);
                            float wy = ArcCoordinates.ArcYToWorld((float)ay) + NoteMeshDefinitions.ArcTapAnchorYOffset;
                            AddTimePoint(notesByTime, at.TimeMs, group.Id, new Vector3(wx, wy, 0f));
                        }
                        arcGlobalIdx++;
                    }
                }
            }

            // Exact AffdataEdit ArcArcManager.CalculateArcGroups (Union-Find + RenderHead + RenderEndTiming + AppearanceBegin)
            int arcCount = _precomputedArcs.Count;
            int[] parents = new int[arcCount];
            for (int i = 0; i < arcCount; i++) parents[i] = -1;

            int FindRoot(int idx)
            {
                int r = idx;
                while (parents[r] >= 0) r = parents[r];
                while (idx != r)
                {
                    int next = parents[idx];
                    parents[idx] = r;
                    idx = next;
                }
                return r;
            }

            for (int i = 0; i < arcCount; i++)
            {
                var preA = _precomputedArcs[i];
                var a = preA.Note;
                for (int j = 0; j < arcCount; j++)
                {
                    if (i == j) continue;
                    var preB = _precomputedArcs[j];
                    var b = preB.Note;
                    if (preA.EffectiveIsVoid != preB.EffectiveIsVoid) continue;
                    if (Math.Abs((long)a.EndTimeMs - b.StartTimeMs) <= 9
                        && Math.Abs(a.EndX - b.StartX) < 0.1
                        && Math.Abs(a.EndY - b.StartY) < 0.00001)
                    {
                        preB.RenderHead = false;
                        if (b.StartTimeMs > preA.RenderEndTimeMs)
                            preA.RenderEndTimeMs = b.StartTimeMs;
                        if (preA.EffectiveIsVoid)
                            preA.HasTraceSuccessor = true;

                        int rA = FindRoot(i);
                        int rB = FindRoot(j);
                        if (rA != rB)
                        {
                            if (parents[rA] > parents[rB]) { int tmp = rA; rA = rB; rB = tmp; }
                            parents[rA] += parents[rB];
                            parents[rB] = rA;
                        }
                    }
                }
            }

            var groupBeginByRoot = new Dictionary<int, int>();
            for (int i = 0; i < arcCount; i++)
            {
                int root = FindRoot(i);
                int beg = Math.Min(_precomputedArcs[i].Note.StartTimeMs, _precomputedArcs[i].Note.EndTimeMs);
                if (!groupBeginByRoot.TryGetValue(root, out int cur) || beg < cur)
                    groupBeginByRoot[root] = beg;
            }
            for (int i = 0; i < arcCount; i++)
            {
                var pre = _precomputedArcs[i];
                int root = FindRoot(i);
                pre.ArcGroupId = root;
                pre.ArcGroupSize = -parents[root];
                pre.ArcGroupBeginTimeMs = groupBeginByRoot[root];

                // Build geometry samples using exact RenderEndTimeMs (bridging up-to-9ms micro-gaps)
                var arc = pre.Note;
                int duration = Math.Max(0, arc.EndTimeMs - arc.StartTimeMs);
                int renderDuration = Math.Max(duration, pre.RenderEndTimeMs - arc.StartTimeMs);
                bool straightTrace = pre.EffectiveIsVoid && arc.Easing == ArcEasing.S;
                ArcSampling.FillProgress(_sampleScratch, duration, renderDuration, 1.0f, straightTrace);

                var samples = new ArcSamplePoint[_sampleScratch.Count];
                ArcCurveType curveType = arc.Easing.ToAffdataCurveType();
                for (int s = 0; s < _sampleScratch.Count; s++)
                {
                    float p = (float)_sampleScratch[s];
                    double tMs = arc.StartTimeMs + renderDuration * _sampleScratch[s];
                    bool isLast = s == _sampleScratch.Count - 1;
                    float ax = isLast ? (float)arc.EndX : ArcCurve.X((float)arc.StartX, (float)arc.EndX, p, curveType);
                    float ay = isLast ? (float)arc.EndY : ArcCurve.Y((float)arc.StartY, (float)arc.EndY, p, curveType);
                    samples[s] = new ArcSamplePoint(
                        tMs,
                        ArcCoordinates.ArcXToWorld(ax),
                        ArcCoordinates.ArcYToWorld(ay),
                        Mathf.Clamp01(ay));
                }
                pre.Samples = samples;
            }

            // Build simultaneous Tap <-> ArcTap connection links (within +/- 1ms matching ArcTapNoteManager)
            foreach (var kv in notesByTime)
            {
                var pts = kv.Value;
                if (pts.Count < 2) continue;
                pts.Sort((a, b) => b.pos.x.CompareTo(a.pos.x));
                for (int i = 0; i < pts.Count - 1; i++)
                {
                    if (Mathf.Abs(pts[i].pos.y - pts[i + 1].pos.y) > 0.25f)
                        _simultaneousLinks.Add(new SimultaneousLink(kv.Key, pts[i].tgId, pts[i].pos, pts[i + 1].pos));
                }
            }
        }

        public void RenderFrame(
            double chartTimeMs,
            ChartTimingEngine timingEngine,
            PlaybackSpeedConfig speedConfig,
            ChartVisualSnapshot snapshot,
            JudgmentFrameResult judgment)
        {
            if (_document == null || timingEngine == null) return;

            _frameCounter++;
            _holdBatch.Clear();
            _holdHiBatch.Clear();
            _tapBatch.Clear();
            _arcShadowBatch.Clear();
            _arcTapShadowBatch.Clear();
            _connectionLineBatch.Clear();
            _heightIndicatorBatch.Clear();
            _voidTraceBatch.Clear();
            _solidArcBatch.Clear();
            _solidArcHiBatch.Clear();
            _arcCapBatch.Clear();
            _sortableArcFaces.Clear();
            _sortableArcHiFaces.Clear();
            _activeArcContacts.Clear();
            _activeHoldContacts.Clear();
            ArcJudgePosLeft = 0f;
            ArcJudgePosRight = 0f;

            var consumedTaps = judgment?.ConsumedTapIndices;
            var consumedArcTaps = judgment?.ConsumedArcTapKeys;
            var holdStates = judgment?.HoldActiveStates;
            var arcStates = judgment?.ArcVisualStates;

            float enwidenCam = snapshot != null ? Mathf.Clamp01((float)snapshot.Scene.EnwidenCameraProgress) : 0f;

            // 1. Ground Taps & Holds (exact AffdataEdit ArcTapNoteManager & ArcHoldNoteManager)
            int tapGlobalIdx = 0;
            int holdGlobalIdx = 0;
            for (int g = 0; g < _document.TimingGroups.Count; g++)
            {
                var group = _document.TimingGroups[g];
                bool hidden = snapshot != null && snapshot.Scene.IsTimingGroupHidden(group.Id);
                float groupAlpha = snapshot != null ? Mathf.Clamp01((float)snapshot.Scene.TimingGroupAlpha(group.Id)) : 1f;
                bool judgable = !group.Attributes.NoInput;
                float worldUnitsPerSec = (float)Math.Abs(timingEngine.WorldUnitsPerSecondAt(chartTimeMs, speedConfig, group.Id));

                for (int i = 0; i < group.Taps.Count; i++)
                {
                    int curIdx = judgable ? tapGlobalIdx++ : -1;
                    if (hidden || groupAlpha <= 0.001f) continue;
                    if (curIdx >= 0 && consumedTaps != null && ContainsInt(consumedTaps, curIdx)) continue;

                    var tap = group.Taps[i];
                    float pos = (float)timingEngine.WorldForwardDistance(tap.TimeMs, chartTimeMs, speedConfig, group.Id);
                    if (pos > 100f || pos < -NearPassZ) continue;

                    float tapAlpha = TapAlpha(pos) * groupAlpha;
                    if (tapAlpha <= 0.001f) continue;

                    float z = -pos;
                    float wx = (float)ChartWorldCoordinates.LaneToWorldX(tap.Lane);
                    float halfW = NoteMeshDefinitions.TapWidth * 0.5f;
                    float len = Mathf.Max(0.2f, NoteMeshDefinitions.TapLength(pos, worldUnitsPerSec));
                    Color32 col = new Color32(255, 255, 255, (byte)(tapAlpha * 255f));

                    // NoteLayer y = 0.04 matching ArcTapNoteManager.RenderHeight
                    _tapBatch.AddQuad(
                        new Vector3(wx + halfW, 0.04f, z),
                        new Vector3(wx + halfW, 0.04f, z - len),
                        new Vector3(wx - halfW, 0.04f, z - len),
                        new Vector3(wx - halfW, 0.04f, z),
                        new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(1f, 0f),
                        col);
                }

                for (int i = 0; i < group.Holds.Count; i++)
                {
                    int curIdx = judgable ? holdGlobalIdx++ : -1;
                    if (hidden || groupAlpha <= 0.001f) continue;

                    var hold = group.Holds[i];
                    if (hold.EndTimeMs < chartTimeMs - 120.0) continue;

                    float head = (float)timingEngine.WorldForwardDistance(hold.StartTimeMs, chartTimeMs, speedConfig, group.Id);
                    float tail = (float)timingEngine.WorldForwardDistance(hold.EndTimeMs, chartTimeMs, speedConfig, group.Id);

                    bool isActiveHold = curIdx >= 0 && holdStates != null && holdStates.TryGetValue(curIdx, out bool active) && active;
                    bool judgingOrNoInput = isActiveHold || !judgable;
                    if (judgingOrNoInput && chartTimeMs > hold.EndTimeMs) continue;
                    if (isActiveHold || (!judgable && head < 0f)) head = 0f;

                    float nearPos = Mathf.Min(head, tail);
                    float farPos = Mathf.Max(head, tail);
                    nearPos = Mathf.Max(-100f, nearPos);
                    farPos = Mathf.Min(100f, farPos);
                    if (nearPos >= farPos) continue;

                    float clippedNearZ = -Mathf.Max(0f, nearPos);
                    float clippedFarZ = -farPos;
                    if (clippedNearZ - clippedFarZ <= 0.02f) continue;

                    // Exact AffdataEdit Hold highlight 4-frame flash, fadingholds & 0.8627451f opacity
                    float holdAlpha = 1f;
                    if (isActiveHold)
                    {
                        if ((_frameCounter % 4) == 0) holdAlpha = 0.85f;
                    }
                    else if (hold.StartTimeMs < chartTimeMs)
                    {
                        if (!group.Attributes.FadingHolds || chartTimeMs > hold.StartTimeMs + 100.0)
                            holdAlpha = 0.5f;
                    }
                    holdAlpha *= 0.8627451f * groupAlpha;

                    float wx = (float)ChartWorldCoordinates.LaneToWorldX(hold.Lane);
                    float halfW = NoteMeshDefinitions.HoldWidth * 0.5f;
                    var batch = isActiveHold ? _holdHiBatch : _holdBatch;
                    Color32 col = new Color32(255, 255, 255, (byte)(holdAlpha * 255f));

                    // Clean V = 0..1 stretch along visible hold span (matching Arcade/HoldNote shader!)
                    batch.AddQuad(
                        new Vector3(wx + halfW, 0.06f, clippedNearZ),
                        new Vector3(wx + halfW, 0.06f, clippedFarZ),
                        new Vector3(wx - halfW, 0.06f, clippedFarZ),
                        new Vector3(wx - halfW, 0.06f, clippedNearZ),
                        new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(1f, 0f),
                        col);

                    if (isActiveHold)
                        _activeHoldContacts.Add(new Vector3(wx, 0.06f, 0f));
                }
            }

            // 2. Simultaneous Tap <-> ArcTap Connection Lines (exact AffdataEdit ConnectionLineStyle)
            Color baseLinkColor = _isDarkStyle ? ConnectionLineStyle.Conflict : ConnectionLineStyle.Light;
            float enwidenLinkFactor = 1f - 0.333335f * enwidenCam;
            for (int i = 0; i < _simultaneousLinks.Count; i++)
            {
                var link = _simultaneousLinks[i];
                if (snapshot != null && snapshot.Scene.IsTimingGroupHidden(link.TimingGroupId)) continue;
                if (link.TimeMs < chartTimeMs - 100.0) continue;

                float pos = (float)timingEngine.WorldForwardDistance(link.TimeMs, chartTimeMs, speedConfig, link.TimingGroupId);
                if (pos > 90f || pos < -1.5f) continue;

                float linkAlpha = TapAlpha(pos) * ConnectionLineStyle.Opacity * enwidenLinkFactor;
                if (linkAlpha <= 0.005f) continue;

                float z = -pos;
                Vector3 a = new Vector3(link.Start.x, link.Start.y, z);
                Vector3 b = new Vector3(link.End.x, link.End.y, z);
                Vector3 dir = (b - a).normalized;
                Vector3 perp = Vector3.Cross(dir, Vector3.forward).normalized * 0.075f; // exact halfWidth = 0.075f
                Color c = baseLinkColor;
                c.a = linkAlpha;
                _connectionLineBatch.AddQuad(
                    a - perp, b - perp, b + perp, a + perp,
                    Vector2.zero, Vector2.up, Vector2.one, Vector2.right,
                    c);
            }

            // 3. Arcs, Void Traces, ArcCaps, Shadows, Height Indicators & 3D ArcTaps
            float shadowDepthScale = NoteMeshDefinitions.ArcTapShadowDepthScale(
                (float)Math.Abs(timingEngine.WorldUnitsPerSecondAt(chartTimeMs, speedConfig, 0)));

            // Exact AffdataEdit ArcSkinManager shadow tints
            Color arcTapShadowColor = _isDarkStyle
                ? new Color(1f, 1f, 1f, 70f / 255f)
                : new Color(0f, 0f, 0f, 100f / 255f);
            Color solidArcShadowBase = _isDarkStyle
                ? new Color(1f, 1f, 1f, (20f / 255f) * ArcOpacity)
                : new Color(0f, 0f, 0f, (50f / 255f) * ArcOpacity);
            Color traceShadowBase = _isDarkStyle
                ? new Color(1f, 1f, 1f, (10f / 255f) * (125f / 255f))
                : new Color(0f, 0f, 0f, (30f / 255f) * (125f / 255f));
            Color voidTraceColor = _isDarkStyle
                ? new Color(0.84f, 0.80f, 0.94f, 1f)
                : new Color(0.56f, 0.54f, 0.68f, 1f);

            // Pre-pass: propagate active judging highlight across entire connected ArcGroups (matching ArcArcManager.JudgeArcs)
            _judgingArcGroups.Clear();
            if (arcStates != null)
            {
                for (int i = 0; i < _precomputedArcs.Count; i++)
                {
                    var pre = _precomputedArcs[i];
                    if (pre.EffectiveIsVoid || pre.GlobalIndex < 0) continue;
                    if (arcStates.TryGetValue(pre.GlobalIndex, out var st) && st == ArcTrackingVisualState.Active)
                        _judgingArcGroups.Add(pre.ArcGroupId);
                }
            }

            for (int i = 0; i < _precomputedArcs.Count; i++)
            {
                var pre = _precomputedArcs[i];
                var arc = pre.Note;
                if (snapshot != null && snapshot.Scene.IsTimingGroupHidden(arc.TimingGroupId)) continue;
                float groupAlpha = snapshot != null ? Mathf.Clamp01((float)snapshot.Scene.TimingGroupAlpha(arc.TimingGroupId)) : 1f;
                if (groupAlpha <= 0.001f) continue;

                _groupAttributesById.TryGetValue(arc.TimingGroupId, out var tgAttrs);
                bool noClip = tgAttrs != null && tgAttrs.NoClip;
                bool noShadow = tgAttrs != null && tgAttrs.NoShadow;
                float shadowOpacity = tgAttrs != null ? Mathf.Clamp01((float)tgAttrs.ShadowOpacity) : 1f;
                Vector3 fallDir = ComputeFallDirection(tgAttrs);

                // 3a. 3D ArcTaps & ArcTap Shadows attached to this arc
                if (arc.ArcTaps.Count > 0)
                {
                    bool hasCustomSfx = !string.IsNullOrEmpty(arc.HitSound)
                                        && !string.Equals(arc.HitSound, "none", StringComparison.OrdinalIgnoreCase);

                    for (int k = 0; k < arc.ArcTaps.Count; k++)
                    {
                        var at = arc.ArcTaps[k];
                        if (pre.GlobalIndex >= 0 && consumedArcTaps != null)
                        {
                            long key = ((long)pre.GlobalIndex << 20) | (uint)k;
                            if (ContainsLong(consumedArcTaps, key)) continue;
                        }

                        float pos = (float)timingEngine.WorldForwardDistance(at.TimeMs, chartTimeMs, speedConfig, arc.TimingGroupId);
                        if (pos > 90f || pos < -NearPassZ) continue;

                        float atAlpha = (pos <= 80f ? 1f : TapAlpha(pos)) * (240f / 255f) * groupAlpha;
                        if (atAlpha <= 0.002f) continue;

                        var (ax, ay) = arc.PositionAt(at.TimeMs);
                        float wx = ArcCoordinates.ArcXToWorld((float)ax);
                        float wy = ArcCoordinates.ArcYToWorld((float)ay);
                        Vector3 anchorPos = new Vector3(wx, wy, 0f) - pos * fallDir;

                        // ArcTap ground shadow at y = 0.06
                        if (!noShadow && shadowOpacity > 0.001f)
                        {
                            float sw = NoteMeshDefinitions.ArcTapShadowWidth * 0.5f;
                            float sd = NoteMeshDefinitions.ArcTapShadowDepth * shadowDepthScale;
                            Color shC = arcTapShadowColor;
                            shC.a *= TapAlpha(pos) * shadowOpacity * groupAlpha;
                            _arcTapShadowBatch.AddQuad(
                                new Vector3(anchorPos.x + sw, NoteMeshDefinitions.ArcTapShadowHeight, anchorPos.z),
                                new Vector3(anchorPos.x + sw, NoteMeshDefinitions.ArcTapShadowHeight, anchorPos.z - sd),
                                new Vector3(anchorPos.x - sw, NoteMeshDefinitions.ArcTapShadowHeight, anchorPos.z - sd),
                                new Vector3(anchorPos.x - sw, NoteMeshDefinitions.ArcTapShadowHeight, anchorPos.z),
                                Vector2.zero, Vector2.up, Vector2.one, Vector2.right,
                                shC);
                        }

                        // Solid 3D ArcTap mesh (exact AffdataEdit ArcTap.shader / NoteMeshDefinitions)
                        _arcTapProps.SetColor(ColorId, new Color(1f, 1f, 1f, atAlpha));
                        if (hasCustomSfx)
                        {
                            Matrix4x4 m = Matrix4x4.TRS(
                                new Vector3(anchorPos.x, anchorPos.y + NoteMeshDefinitions.ArcTapAnchorYOffset, anchorPos.z),
                                Quaternion.identity,
                                Vector3.one * NoteMeshDefinitions.SfxArcTapScale);
                            Graphics.DrawMesh(_sfxArcTapMesh, m, _sfxArcTapMat, 0, null, 0, _arcTapProps);
                        }
                        else
                        {
                            Matrix4x4 m = Matrix4x4.TRS(
                                new Vector3(anchorPos.x, anchorPos.y + NoteMeshDefinitions.ArcTapCenter.y, anchorPos.z + NoteMeshDefinitions.ArcTapCenter.z),
                                Quaternion.identity,
                                new Vector3(4.4625f, 0.6f, 1.2f));
                            Graphics.DrawMesh(_arcTapMesh, m, _arcTapMat, 0, null, 0, _arcTapProps);
                        }
                    }
                }

                // Skip stationary <=1ms ArcTap carrier traces and expired arcs
                if (pre.IsStationaryCarrier) continue;
                bool isVoid = pre.EffectiveIsVoid;
                if (pre.RenderEndTimeMs < chartTimeMs - 150.0)
                {
                    // Allow void trace endpoint ArcCap 70ms fade-out to complete cleanly
                    if (isVoid && !pre.HasTraceSuccessor && pre.TraceCapFadeElapsed >= 0f && pre.TraceCapFadeElapsed < 0.07f)
                    {
                        pre.TraceCapFadeElapsed += Time.unscaledDeltaTime;
                        float fade = Mathf.Clamp01(1f - pre.TraceCapFadeElapsed / 0.07f);
                        if (fade > 0.005f)
                            EmitArcCap(pre.LastTraceCapWorldPos, pre.LastTraceCapScale, pre.LastTraceCapAlpha * fade, Color.white);
                    }
                    continue;
                }

                ArcTrackingVisualState state = ArcTrackingVisualState.Idle;
                if (pre.GlobalIndex >= 0 && arcStates != null && arcStates.TryGetValue(pre.GlobalIndex, out var st))
                    state = st;

                // Exact AffdataEdit: highlight propagates across the entire connected ArcGroup!
                bool isGroupHighlighted = !isVoid && (state == ArcTrackingVisualState.Active || _judgingArcGroups.Contains(pre.ArcGroupId));
                bool isRedConflict = !isVoid && state == ArcTrackingVisualState.RedConflict;

                var (highColor, lowColor) = ArcColors.GetColor(arc.Color, ArcColors.NormalHigh, ArcColors.NormalLow);
                if (isRedConflict)
                {
                    // Exact Arc-mobile RenderArcNote (0x100890638) red tint: RGB(230, 50, 50)
                    highColor = new Color(230f / 255f, 50f / 255f, 50f / 255f, 1f);
                    lowColor = new Color(210f / 255f, 35f / 255f, 35f / 255f, 1f);
                }

                // Exact AffdataEdit ArcArcManager alpha + 5-frame flash + NonJudgingArcAlpha (0.65 for unheld multi-arc chains)
                float baseArcAlpha;
                if (isVoid)
                {
                    baseArcAlpha = 0.85f * (125f / 255f) * groupAlpha;
                }
                else
                {
                    float alphaFactor;
                    if (isGroupHighlighted)
                        alphaFactor = (_frameCounter % 5) == 0 ? 0.85f : 1.0f;
                    else
                        alphaFactor = (pre.ArcGroupSize > 1 && chartTimeMs > pre.ArcGroupBeginTimeMs) ? 0.65f : 1.0f;
                    baseArcAlpha = alphaFactor * ArcOpacity * groupAlpha;
                }

                float rootPos = (float)timingEngine.WorldForwardDistance(arc.StartTimeMs, chartTimeMs, speedConfig, arc.TimingGroupId);

                // 3b. Active Arc contact + Camera Tilt recording + Active/Approaching ArcCap (exact ArcArcVisual.UpdateArcCap!)
                if (!arc.IsZeroLength && chartTimeMs >= arc.StartTimeMs && chartTimeMs <= arc.EndTimeMs)
                {
                    var (curAx, curAy) = arc.PositionAt(chartTimeMs);
                    Vector3 contactPos = new Vector3(
                        ArcCoordinates.ArcXToWorld((float)curAx),
                        ArcCoordinates.ArcYToWorld((float)curAy),
                        0f);

                    if (!isVoid)
                    {
                        Color curColor = Color.Lerp(lowColor, highColor, Mathf.Clamp01((float)curAy));
                        // Emit continuous particle_arc vortex only when actively held (not on red conflict / missed)
                        if (state == ArcTrackingVisualState.Active)
                            _activeArcContacts.Add(new ActiveArcCursorContact(arc.Color, contactPos, curColor, isRedConflict: false));
                        // Record for exact ArcCameraManager auto-tilt
                        ArcJudgePosLeft = Mathf.Max(ArcJudgePosLeft, -contactPos.x);
                        ArcJudgePosRight = Mathf.Max(ArcJudgePosRight, contactPos.x);
                    }

                    // Active ArcCap diamond at z = 0
                    float progress = Mathf.Clamp01(1f - Mathf.Max(rootPos, 0f) / 100f);
                    float capScale = (isVoid ? 0.21f : 0.35f) + 0.5f * (1f - progress);
                    float capAlpha = progress * (isVoid ? 0.5f : 1f) * groupAlpha;
                    EmitArcCap(contactPos, capScale, capAlpha, isRedConflict ? new Color(1f, 0.3f, 0.35f, 1f) : Color.white);

                    if (isVoid)
                    {
                        pre.LastTraceCapWorldPos = contactPos;
                        pre.LastTraceCapScale = capScale;
                        pre.LastTraceCapAlpha = capAlpha;
                        pre.TraceCapFadeElapsed = -1f;
                    }
                }
                else if (isVoid && !pre.HasTraceSuccessor && chartTimeMs > arc.EndTimeMs && pre.LastTraceCapAlpha > 0.001f)
                {
                    // Exact ArcArcVisual.Trace.UpdateTraceCap: 70ms fade-out on trace chain endpoint!
                    if (pre.TraceCapFadeElapsed < 0f) pre.TraceCapFadeElapsed = 0f;
                    else pre.TraceCapFadeElapsed += Time.unscaledDeltaTime;
                    float fade = Mathf.Clamp01(1f - pre.TraceCapFadeElapsed / 0.07f);
                    if (fade > 0.005f)
                        EmitArcCap(pre.LastTraceCapWorldPos, pre.LastTraceCapScale, pre.LastTraceCapAlpha * fade, Color.white);
                }
                else if (!isVoid && pre.RenderHead && arc.StartTimeMs >= chartTimeMs && rootPos >= 0f && rootPos <= 100f)
                {
                    // Approaching ArcCap diamond hovering at z = 0 at the start X/Y (exact ArcArcVisual.UpdateArcCap!)
                    float p = Mathf.Clamp01(1f - rootPos / 100f);
                    float capScale = 0.35f + 0.5f * (1f - p);
                    Vector3 capPos = new Vector3(
                        ArcCoordinates.ArcXToWorld((float)arc.StartX),
                        ArcCoordinates.ArcYToWorld((float)arc.StartY),
                        0f);
                    EmitArcCap(capPos, capScale, p * groupAlpha, Color.white);
                }

                // 3c. Height Indicator (exact AffdataEdit ArcArcVisual.UpdateHeightIndicator using HeightIndicatorClipState!)
                var samples = pre.Samples;
                if (!isVoid && samples.Length >= 2)
                {
                    bool showHeightInd = pre.RenderHead || Math.Abs(arc.StartY - arc.EndY) > 1e-4;
                    if (showHeightInd)
                    {
                        float firstStartZ = -(float)timingEngine.WorldForwardDistance(samples[0].TimeMs, chartTimeMs, speedConfig, arc.TimingGroupId);
                        float firstEndZ = -(float)timingEngine.WorldForwardDistance(samples[1].TimeMs, chartTimeMs, speedConfig, arc.TimingGroupId);
                        Vector3 firstStartPos = new Vector3(samples[0].WorldX, samples[0].WorldY, firstStartZ);

                        Vector3 judgePt = firstStartPos;
                        for (int s = 0; s < samples.Length - 1; s++)
                        {
                            float z0 = -(float)timingEngine.WorldForwardDistance(samples[s].TimeMs, chartTimeMs, speedConfig, arc.TimingGroupId);
                            float z1 = -(float)timingEngine.WorldForwardDistance(samples[s + 1].TimeMs, chartTimeMs, speedConfig, arc.TimingGroupId);
                            float denom = z0 - z1;
                            float t = Math.Abs(denom) > 1e-6f ? z0 / denom : 0f;
                            judgePt = Vector3.Lerp(
                                new Vector3(samples[s].WorldX, samples[s].WorldY, z0),
                                new Vector3(samples[s + 1].WorldX, samples[s + 1].WorldY, z1),
                                Mathf.Clamp01(t));
                            if (t >= 0f && t <= 1f) break;
                        }

                        bool clipping = (isGroupHighlighted || (tgAttrs != null && tgAttrs.NoInput)) && arc.StartTimeMs < chartTimeMs;
                        float startVel = (float)timingEngine.WorldUnitsPerSecondAt(arc.StartTimeMs, speedConfig, arc.TimingGroupId);

                        if (pre.HeightClip.TryGetPosition(
                            (int)Math.Round(chartTimeMs),
                            chartTimeMs > arc.StartTimeMs,
                            clipping,
                            startVel,
                            firstStartPos,
                            firstEndZ,
                            judgePt,
                            out Vector3 indPos)
                            && indPos.z >= -98f && indPos.z <= 0.1f
                            && indPos.y > NoteMeshDefinitions.HeightIndicatorFloor + ArcHalfHeight + 0.05f)
                        {
                            float halfW = NoteMeshDefinitions.HeightIndicatorWidth * 0.5f;
                            float topY = indPos.y - ArcHalfHeight;
                            float botY = NoteMeshDefinitions.HeightIndicatorFloor;
                            Color indColor = HeightIndicatorStyle.GetColor(highColor, baseArcAlpha, firstEndZ, arc.IsZeroLength);
                            _heightIndicatorBatch.AddQuad(
                                new Vector3(indPos.x + halfW, botY, indPos.z),
                                new Vector3(indPos.x + halfW, topY, indPos.z),
                                new Vector3(indPos.x - halfW, topY, indPos.z),
                                new Vector3(indPos.x - halfW, botY, indPos.z),
                                Vector2.zero, Vector2.up, Vector2.one, Vector2.right,
                                indColor);
                        }
                    }
                }

                // 3d. Arc / Trace V-Prism Segments + Ground Shadows (exact AffdataEdit ArcSegmentData!)
                float hw = isVoid ? TraceHalfWidth : ArcHalfWidth;
                float hh = isVoid ? TraceHalfHeight : ArcHalfHeight;
                var targetFaceList = isGroupHighlighted ? _sortableArcHiFaces : _sortableArcFaces;
                bool clipAtZero = !(isVoid && noClip);

                for (int s = 0; s < samples.Length - 1; s++)
                {
                    var spA = samples[s];
                    var spB = samples[s + 1];

                    float zA = -(float)timingEngine.WorldForwardDistance(spA.TimeMs, chartTimeMs, speedConfig, arc.TimingGroupId);
                    float zB = -(float)timingEngine.WorldForwardDistance(spB.TimeMs, chartTimeMs, speedConfig, arc.TimingGroupId);

                    if (clipAtZero && zA > 0f && zB > 0f) continue;
                    if (zA < FarVisibleZ && zB < FarVisibleZ) continue;
                    if (!clipAtZero && zA > NearPassZ && zB > NearPassZ) continue;

                    Vector3 pA = new Vector3(spA.WorldX, spA.WorldY, zA);
                    Vector3 pB = new Vector3(spB.WorldX, spB.WorldY, zB);

                    // Analytical exact clip at z = 0 judgment plane (skipped for noclip traces)
                    if (clipAtZero)
                    {
                        if (pA.z > 0f && pB.z <= 0f)
                        {
                            float t = (0f - pA.z) / (pB.z - pA.z);
                            pA = Vector3.Lerp(pA, pB, t);
                        }
                        else if (pB.z > 0f && pA.z <= 0f)
                        {
                            float t = (0f - pB.z) / (pA.z - pB.z);
                            pB = Vector3.Lerp(pB, pA, t);
                        }
                    }

                    float endForwardDist = -pB.z;
                    float distAlpha = isVoid ? 1f : ArcDistanceAlpha(endForwardDist, arc.IsZeroLength);
                    float segAlpha = baseArcAlpha * distAlpha;

                    // Ground Shadow at y = 0.05 (solid arcs AND traces, plus SlamShadowDepth = 3f on slams!)
                    if (!noShadow && shadowOpacity > 0.001f)
                    {
                        float shY = NoteMeshDefinitions.ArcShadowHeight;
                        Color shCol = isVoid ? traceShadowBase : solidArcShadowBase;
                        shCol.a *= shadowOpacity * groupAlpha;
                        if (!isVoid) shCol.a *= segAlpha;
                        if (shCol.a > 0.002f)
                        {
                            if (!isVoid && arc.IsZeroLength && Math.Abs(pA.z - pB.z) < 0.01f)
                            {
                                // Exact horizontal slam shadow depth = 3.0 units
                                float minX = Mathf.Min(pA.x, pB.x) - hw;
                                float maxX = Mathf.Max(pA.x, pB.x) + hw;
                                _arcShadowBatch.AddQuad(
                                    new Vector3(maxX, shY, pA.z),
                                    new Vector3(maxX, shY, pA.z - SlamShadowDepth),
                                    new Vector3(minX, shY, pA.z - SlamShadowDepth),
                                    new Vector3(minX, shY, pA.z),
                                    Vector2.zero, Vector2.up, Vector2.one, Vector2.right,
                                    shCol);
                            }
                            else
                            {
                                _arcShadowBatch.AddQuad(
                                    new Vector3(pA.x + hw, shY, pA.z),
                                    new Vector3(pB.x + hw, shY, pB.z),
                                    new Vector3(pB.x - hw, shY, pB.z),
                                    new Vector3(pA.x - hw, shY, pA.z),
                                    Vector2.zero, Vector2.up, Vector2.one, Vector2.right,
                                    shCol);
                            }
                        }
                    }

                    // V-prism vertices matching NoteMeshDefinitions.CreateArcSegment
                    Vector3 topA = new Vector3(pA.x, pA.y + hh, pA.z);
                    Vector3 topB = new Vector3(pB.x, pB.y + hh, pB.z);
                    Vector3 leftA = new Vector3(pA.x + hw, pA.y - hh, pA.z);
                    Vector3 leftB = new Vector3(pB.x + hw, pB.y - hh, pB.z);
                    Vector3 rightA = new Vector3(pA.x - hw, pA.y - hh, pA.z);
                    Vector3 rightB = new Vector3(pB.x - hw, pB.y - hh, pB.z);

                    if (isVoid)
                    {
                        Color tc = voidTraceColor;
                        tc.a = segAlpha;
                        Color32 tc32 = tc;
                        _voidTraceBatch.AddQuad(topA, leftA, leftB, topB, Vector2.zero, Vector2.right, Vector2.one, Vector2.up, tc32);
                        _voidTraceBatch.AddQuad(topA, rightA, rightB, topB, Vector2.zero, Vector2.right, Vector2.one, Vector2.up, tc32);
                    }
                    else
                    {
                        // Exact AffdataEdit ArcSegmentData: whole segment colored by end height (spB.HeightT)
                        // and multiplied by ArcOpacityMultiplier (225/255)
                        Color segColor = Color.Lerp(lowColor, highColor, spB.HeightT);
                        segColor.a = segAlpha * ArcOpacity;
                        Color32 c32 = segColor;

                        int baseOrder = ArcRenderOrder.SegmentOrder(arc.Color, pB.y);
                        int segKey = ArcRenderOrder.SegmentKey(pre.NoteKey, s, isTrace: false);

                        // Single-face optimization for horizontal slams (exact ArcSegmentData lines 55-66)
                        bool singleFace = arc.IsZeroLength && Math.Abs(pA.y - pB.y) < 1e-4f;
                        if (!singleFace || pA.x < pB.x)
                        {
                            // Submesh 1 (X+ / left slope): flipped U (-1, 1, 1, 0) so right edge meets ridge
                            targetFaceList.Add(new SortableArcFace(
                                baseOrder, segKey, flipU: true, topA, leftA, leftB, topB, c32));
                        }
                        if (!singleFace || pA.x >= pB.x)
                        {
                            // Submesh 2 (X- / right slope): normal U (0 -> 1)
                            targetFaceList.Add(new SortableArcFace(
                                baseOrder + ArcRenderOrder.RightHalfOffset, segKey, flipU: false, topA, rightA, rightB, topB, c32));
                        }
                    }
                }

                // 3e. Pyramid Arc Head Cap (exact ArcArcVisual.UpdateHead: slides along segment 0 during judging!)
                if (!isVoid && pre.RenderHead && !arc.IsZeroLength && samples.Length >= 2)
                {
                    float zStart = -(float)timingEngine.WorldForwardDistance(samples[0].TimeMs, chartTimeMs, speedConfig, arc.TimingGroupId);
                    Vector3 headCenter;
                    bool drawHead = false;

                    if (chartTimeMs <= arc.StartTimeMs)
                    {
                        headCenter = new Vector3(samples[0].WorldX, samples[0].WorldY, zStart);
                        drawHead = zStart >= -90f && zStart <= 0.05f;
                    }
                    else if ((isGroupHighlighted || (tgAttrs != null && tgAttrs.NoInput)) && chartTimeMs <= samples[1].TimeMs)
                    {
                        float segDur = (float)(samples[1].TimeMs - samples[0].TimeMs);
                        if (segDur > 0.001f)
                        {
                            float t = Mathf.Clamp01((float)(chartTimeMs - samples[0].TimeMs) / segDur);
                            headCenter = new Vector3(
                                Mathf.Lerp(samples[0].WorldX, samples[1].WorldX, t),
                                Mathf.Lerp(samples[0].WorldY, samples[1].WorldY, t),
                                0f);
                            drawHead = true;
                        }
                        else headCenter = default;
                    }
                    else
                    {
                        headCenter = default;
                    }

                    if (drawHead)
                    {
                        float distAlpha = ArcDistanceAlpha(-headCenter.z, arc.IsZeroLength);
                        Color headCol = Color.Lerp(lowColor, highColor, samples[0].HeightT);
                        headCol.a = baseArcAlpha * distAlpha * ArcOpacity * ArcOpacity;
                        Color32 hc = headCol;

                        Vector3 tip = new Vector3(headCenter.x, headCenter.y - hh, headCenter.z + ArcHalfWidth);
                        Vector3 top = new Vector3(headCenter.x, headCenter.y + hh, headCenter.z);
                        Vector3 left = new Vector3(headCenter.x + hw, headCenter.y - hh, headCenter.z);
                        Vector3 right = new Vector3(headCenter.x - hw, headCenter.y - hh, headCenter.z);

                        var batch = isGroupHighlighted ? _solidArcHiBatch : _solidArcBatch;
                        batch.AddTriangle(top, Vector2.zero, hc, tip, Vector2.one, hc, left, Vector2.right, hc);
                        batch.AddTriangle(top, Vector2.zero, hc, right, Vector2.one, hc, tip, Vector2.right, hc);
                    }
                }
            }

            EmitSortedFaces(_sortableArcFaces, _solidArcBatch);
            EmitSortedFaces(_sortableArcHiFaces, _solidArcHiBatch);

            UploadAndDraw(_holdBatch, _holdMat);
            UploadAndDraw(_holdHiBatch, _holdHiMat);
            UploadAndDraw(_tapBatch, _tapMat);
            UploadAndDraw(_arcShadowBatch, _arcShadowMat);
            UploadAndDraw(_arcTapShadowBatch, _arcTapShadowMat);
            UploadAndDraw(_connectionLineBatch, _connectionMat);
            UploadAndDraw(_heightIndicatorBatch, _heightIndMat);
            UploadAndDraw(_voidTraceBatch, _traceMat);
            UploadAndDraw(_solidArcBatch, _arcBodyMat);
            UploadAndDraw(_solidArcHiBatch, _arcBodyHiMat);
            UploadAndDraw(_arcCapBatch, _arcCapMat);
        }

        /// <summary>Exact AffdataEdit ArcChartExtension.FallDirection for anglex / angley timing groups.</summary>
        private static Vector3 ComputeFallDirection(TimingGroupAttributes attrs)
        {
            if (attrs == null || (!attrs.AngleX.HasValue && !attrs.AngleY.HasValue))
                return Vector3.forward;
            Vector3 direction = Vector3.forward;
            if (attrs.AngleX.HasValue && attrs.AngleX.Value != 0.0)
                direction = Quaternion.AngleAxis((float)(attrs.AngleX.Value / 10.0), Vector3.right) * direction;
            if (attrs.AngleY.HasValue && attrs.AngleY.Value != 0.0)
                direction = Quaternion.AngleAxis((float)(attrs.AngleY.Value / 10.0), Vector3.down) * direction;
            return direction;
        }

        private void EmitArcCap(Vector3 worldPos, float scale, float alpha, Color tint)
        {
            if (alpha <= 0.005f) return;
            float half = ArcCapBaseWorldSize * 0.5f * scale;
            tint.a = Mathf.Clamp01(alpha);
            Color32 c32 = tint;
            _arcCapBatch.AddQuad(
                new Vector3(worldPos.x + half, worldPos.y - half, worldPos.z),
                new Vector3(worldPos.x + half, worldPos.y + half, worldPos.z),
                new Vector3(worldPos.x - half, worldPos.y + half, worldPos.z),
                new Vector3(worldPos.x - half, worldPos.y - half, worldPos.z),
                Vector2.zero, Vector2.up, Vector2.one, Vector2.right,
                c32);
        }

        /// <summary>Exact AffdataEdit ArcadeAlphaAppearance.TapAlpha.</summary>
        private static float TapAlpha(float forwardDistance)
            => Mathf.Clamp01((90f - forwardDistance) / 10f);

        /// <summary>Exact AffdataEdit ArcadeAlphaAppearance.ArcDistanceAlpha.</summary>
        private static float ArcDistanceAlpha(float forwardDistance, bool zeroDuration)
        {
            float threshold = zeroDuration ? 80f : 85f;
            return forwardDistance < threshold
                ? 1f
                : Mathf.Lerp(225f / 255f, 75f / 255f, (forwardDistance - threshold) * 0.1f);
        }

        private static void EmitSortedFaces(List<SortableArcFace> faces, DynamicMeshBatch batch)
        {
            if (faces.Count == 0) return;
            faces.Sort((a, b) => ArcRenderOrder.Compare(a.Order, a.Key, b.Order, b.Key));
            for (int i = 0; i < faces.Count; i++)
            {
                var f = faces[i];
                if (f.FlipU)
                {
                    // Exact AffdataEdit submesh 1 UV transform (-1, 1, 1, 0): ridge at U=1, outer at U=0
                    batch.AddQuad(
                        f.P0, new Vector2(1f, 0f), f.Color,
                        f.P1, new Vector2(0f, 0f), f.Color,
                        f.P2, new Vector2(0f, 1f), f.Color,
                        f.P3, new Vector2(1f, 1f), f.Color);
                }
                else
                {
                    batch.AddQuad(
                        f.P0, new Vector2(0f, 0f), f.Color,
                        f.P1, new Vector2(1f, 0f), f.Color,
                        f.P2, new Vector2(1f, 1f), f.Color,
                        f.P3, new Vector2(0f, 1f), f.Color);
                }
            }
        }

        private static void UploadAndDraw(DynamicMeshBatch batch, Material mat)
        {
            batch.Upload();
            if (batch.HasGeometry)
                Graphics.DrawMesh(batch.Mesh, Matrix4x4.identity, mat, 0);
        }

        private static void AddTimePoint(Dictionary<int, List<(int tgId, Vector3 pos)>> map, int timeMs, int tgId, Vector3 pos)
        {
            if (!map.TryGetValue(timeMs, out var list))
            {
                list = new List<(int, Vector3)>(4);
                map[timeMs] = list;
            }
            list.Add((tgId, pos));
        }

        private static bool ContainsInt(IReadOnlyCollection<int> col, int value)
        {
            if (col is HashSet<int> hs) return hs.Contains(value);
            foreach (int item in col) if (item == value) return true;
            return false;
        }

        private static bool ContainsLong(IReadOnlyCollection<long> col, long value)
        {
            if (col is HashSet<long> hs) return hs.Contains(value);
            foreach (long item in col) if (item == value) return true;
            return false;
        }

        private static Material CreateNoteMat(
            Shader shader, Texture2D tex, int renderQueue, bool clipAtJudgePlane, bool clipAbs90, bool useTexAlpha)
        {
            var mat = new Material(shader) { renderQueue = renderQueue };
            mat.SetTexture(MainTexId, tex);
            mat.SetColor(ColorId, Color.white);
            if (mat.HasProperty(ClipAtJudgePlaneId)) mat.SetFloat(ClipAtJudgePlaneId, clipAtJudgePlane ? 1f : 0f);
            if (mat.HasProperty(ClipAbsZ90Id)) mat.SetFloat(ClipAbsZ90Id, clipAbs90 ? 1f : 0f);
            if (mat.HasProperty(UseTexAlphaId)) mat.SetFloat(UseTexAlphaId, useTexAlpha ? 1f : 0f);
            return mat;
        }

        private static Material CreateArcMat(
            Shader shader, Texture2D tex, int renderQueue, bool clipAtJudgePlane, bool clipAbs90)
        {
            var mat = new Material(shader) { renderQueue = renderQueue };
            mat.SetTexture(MainTexId, tex);
            mat.SetColor(ColorId, Color.white);
            if (mat.HasProperty(ClipAtJudgePlaneId)) mat.SetFloat(ClipAtJudgePlaneId, clipAtJudgePlane ? 1f : 0f);
            if (mat.HasProperty(ClipAbsZ90Id)) mat.SetFloat(ClipAbsZ90Id, clipAbs90 ? 1f : 0f);
            return mat;
        }

        public void Dispose()
        {
            _holdBatch.Dispose();
            _holdHiBatch.Dispose();
            _tapBatch.Dispose();
            _arcShadowBatch.Dispose();
            _arcTapShadowBatch.Dispose();
            _connectionLineBatch.Dispose();
            _heightIndicatorBatch.Dispose();
            _voidTraceBatch.Dispose();
            _solidArcBatch.Dispose();
            _solidArcHiBatch.Dispose();
            _arcCapBatch.Dispose();

            if (_arcTapMesh != null) UnityEngine.Object.Destroy(_arcTapMesh);
            if (_sfxArcTapMesh != null) UnityEngine.Object.Destroy(_sfxArcTapMesh);

            DestroyMat(_tapMat);
            DestroyMat(_holdMat);
            DestroyMat(_holdHiMat);
            DestroyMat(_arcShadowMat);
            DestroyMat(_arcTapShadowMat);
            DestroyMat(_connectionMat);
            DestroyMat(_heightIndMat);
            DestroyMat(_traceMat);
            DestroyMat(_arcBodyMat);
            DestroyMat(_arcBodyHiMat);
            DestroyMat(_arcCapMat);
            DestroyMat(_arcTapMat);
            DestroyMat(_sfxArcTapMat);
        }

        private static void DestroyMat(Material mat)
        {
            if (mat != null) UnityEngine.Object.Destroy(mat);
        }
    }
}
