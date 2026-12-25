using System;
using System.Collections.Generic;
using ArcPractice.Chart;
using ArcPractice.Library;
using UnityEngine;

namespace ArcPractice.Gameplay3D
{
    /// <summary>
    /// Exact AffdataEdit-parity hit VFX renderer:
    /// 1. particle/note_light|conflict|colorless.png (4x4 16-frame burst, Premultiplied Alpha matching JudgeParticle.shader,
    ///    exact screen-relative scale from ArcTapNoteEffectComponent.cs, 0.26s lifetime)
    /// 2. img/touch_effect.png (4x4 14-frame thin expanding ring, Premultiplied Alpha)
    /// 3. particle/particle_arc.png (exact particle_arc.plist / ArcLongNoteParticlePool 5-particle inward-contracting
    ///    spinning Additive vortex on active Arc &amp; Hold contacts, 0.49s lifespan, 206 -> 23px linear shrink)
    /// 4. Native-aspect (114x108) floating PURE/FAR/LOST judgment badges matching ArcHitTypeEffects.cs motion &amp; fade.
    /// </summary>
    public sealed class HitVfxRenderer : IDisposable
    {
        private static readonly int MainTexId = Shader.PropertyToID("_MainTex");
        private static readonly int ColorId = Shader.PropertyToID("_Color");

        private readonly DynamicMeshBatch _touchRingBatch = new DynamicMeshBatch("VfxTouchRing");
        private readonly DynamicMeshBatch _crystalShatterBatch = new DynamicMeshBatch("VfxCrystalShatter");
        private readonly DynamicMeshBatch _sfxShatterBatch = new DynamicMeshBatch("VfxSfxShatter");
        private readonly DynamicMeshBatch _longNoteVortexBatch = new DynamicMeshBatch("VfxLongNoteVortex");
        private readonly DynamicMeshBatch _pureBadgeBatch = new DynamicMeshBatch("VfxPureBadge");
        private readonly DynamicMeshBatch _farBadgeBatch = new DynamicMeshBatch("VfxFarBadge");
        private readonly DynamicMeshBatch _lostBadgeBatch = new DynamicMeshBatch("VfxLostBadge");

        private readonly Material _touchRingMat;
        private readonly Material _crystalShatterMat;
        private readonly Material _sfxShatterMat;
        private readonly Material _longNoteVortexMat;
        private readonly Material _pureBadgeMat;
        private readonly Material _farBadgeMat;
        private readonly Material _lostBadgeMat;

        private readonly List<LiveBurst> _liveBursts = new List<LiveBurst>(64);
        private readonly Dictionary<int, ArcTailFade> _arcTailFades = new Dictionary<int, ArcTailFade>();
        private readonly Dictionary<int, HoldTailFade> _holdTailFades = new Dictionary<int, HoldTailFade>();
        private readonly Dictionary<long, int> _frameCellBadgeCounts = new Dictionary<long, int>(32);
        private float _badgeAspect = 114f / 108f;

        private struct LiveBurst
        {
            public HitEffectEvent Event;
            public float SpawnTime;
            public float BurstDuration;
            public float BadgeDuration;
        }

        private struct ArcTailFade
        {
            public Vector3 LastWorldPos;
            public Color Tint;
            public float StopTime;
            public bool ActiveThisFrame;
        }

        private struct HoldTailFade
        {
            public Vector3 LastWorldPos;
            public float StopTime;
            public bool ActiveThisFrame;
        }

        public HitVfxRenderer(SkinTextureLoader loader)
        {
            Shader fallback = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Sprites/Default") ?? Shader.Find("UI/Default");
            Shader alphaShader = Shader.Find("ArcPractice/AlphaVfx") ?? fallback;
            Shader additiveShader = Shader.Find("ArcPractice/AdditiveVfx") ?? fallback;

            // JudgeParticle.shader uses Premultiplied Alpha (One OneMinusSrcAlpha) so purple-white shatter pops over white track!
            _touchRingMat = CreateMat(alphaShader, loader.WhiteFallback, 3050);
            _crystalShatterMat = CreateMat(alphaShader, loader.WhiteFallback, 3055);
            _sfxShatterMat = CreateMat(alphaShader, loader.WhiteFallback, 3056);
            // LongNoteParticle.shader uses Additive (One One) for particle_arc.png!
            _longNoteVortexMat = CreateMat(additiveShader, loader.WhiteFallback, 3060);
            _pureBadgeMat = CreateMat(alphaShader, loader.WhiteFallback, 3070);
            _farBadgeMat = CreateMat(alphaShader, loader.WhiteFallback, 3071);
            _lostBadgeMat = CreateMat(alphaShader, loader.WhiteFallback, 3072);
        }

        public void ApplySkin(ResolvedGameplaySkin skin, SkinTextureLoader loader)
        {
            _touchRingMat.SetTexture(MainTexId, loader.LoadTexture(skin.TouchEffectSheetPath, TextureWrapMode.Clamp, false) ?? loader.WhiteFallback);
            var hitSheet = loader.LoadTexture(skin.HitParticleSheetPath, TextureWrapMode.Clamp, false) ?? loader.WhiteFallback;
            _crystalShatterMat.SetTexture(MainTexId, hitSheet);
            _sfxShatterMat.SetTexture(MainTexId, loader.LoadTexture(skin.SfxHitParticleSheetPath, TextureWrapMode.Clamp, false) ?? hitSheet);
            _longNoteVortexMat.SetTexture(MainTexId, loader.LoadTexture(skin.ArcHoldParticlePath, TextureWrapMode.Clamp, false) ?? loader.WhiteFallback);

            var pureTex = loader.LoadTexture(skin.HitPureBadgePath, TextureWrapMode.Clamp, false);
            if (pureTex != null && pureTex.height > 0)
                _badgeAspect = (float)pureTex.width / pureTex.height;

            _pureBadgeMat.SetTexture(MainTexId, pureTex ?? loader.WhiteFallback);
            _farBadgeMat.SetTexture(MainTexId, loader.LoadTexture(skin.HitFarBadgePath, TextureWrapMode.Clamp, false) ?? loader.WhiteFallback);
            _lostBadgeMat.SetTexture(MainTexId, loader.LoadTexture(skin.HitLostBadgePath, TextureWrapMode.Clamp, false) ?? loader.WhiteFallback);
        }

        public void Clear()
        {
            _liveBursts.Clear();
            _arcTailFades.Clear();
            _holdTailFades.Clear();
        }

        /// <summary>
        /// Exact AffdataEdit ArcEffectManager.PlayInstantArcContact:
        /// Pulses the shared color particle_arc vortex at a zero-length slam Arc's position with a 200ms fade-out.
        /// </summary>
        public void IngestInstantArcContacts(IReadOnlyList<InstantArcContactEvent> contacts, float nowSec)
        {
            if (contacts == null || contacts.Count == 0) return;
            for (int i = 0; i < contacts.Count; i++)
            {
                var c = contacts[i];
                var (highCol, _) = Affdata.Core.Chart.ArcColors.GetColor(
                    c.ColorId, Affdata.Core.Chart.ArcColors.NormalHigh, Affdata.Core.Chart.ArcColors.NormalLow);
                _arcTailFades[c.ColorId] = new ArcTailFade
                {
                    LastWorldPos = new Vector3((float)c.WorldX, (float)c.WorldY, 0f),
                    Tint = highCol,
                    StopTime = nowSec + 0.2f,
                    ActiveThisFrame = false
                };
            }
        }

        public void IngestJudgmentEffects(IReadOnlyList<HitEffectEvent> currentEffects, float nowSec)
        {
            if (currentEffects == null) return;
            for (int i = 0; i < currentEffects.Count; i++)
            {
                var ev = currentEffects[i];
                bool alreadyTracked = false;
                for (int j = _liveBursts.Count - 1; j >= 0; j--)
                {
                    var existing = _liveBursts[j].Event;
                    if (Math.Abs(existing.SpawnChartTimeMs - ev.SpawnChartTimeMs) < 0.01
                        && Math.Abs(existing.WorldX - ev.WorldX) < 0.01
                        && Math.Abs(existing.WorldY - ev.WorldY) < 0.01
                        && existing.IsContinuousTick == ev.IsContinuousTick
                        && existing.Grade == ev.Grade)
                    {
                        alreadyTracked = true;
                        break;
                    }
                }
                if (!alreadyTracked)
                {
                    _liveBursts.Add(new LiveBurst
                    {
                        Event = ev,
                        SpawnTime = nowSec,
                        // Exact AffdataEdit lifetimes: TapParticle = 0.26s, SfxTapParticle = 0.48s, HitPure = 0.50s (0.30s for long-note ticks)
                        BurstDuration = ev.IsSfxArcTap ? 0.48f : 0.26f,
                        BadgeDuration = ev.IsContinuousTick ? 0.30f : 0.50f
                    });
                }
            }
        }

        public void RenderFrame(
            Camera camera,
            float nowSec,
            IReadOnlyList<ActiveArcCursorContact> activeArcContacts,
            IReadOnlyList<Vector3> activeHoldContacts)
        {
            if (camera == null) return;

            _touchRingBatch.Clear();
            _crystalShatterBatch.Clear();
            _sfxShatterBatch.Clear();
            _longNoteVortexBatch.Clear();
            _pureBadgeBatch.Clear();
            _farBadgeBatch.Clear();
            _lostBadgeBatch.Clear();
            _frameCellBadgeCounts.Clear();

            Vector3 camPos = camera.transform.position;
            Vector3 camFwd = camera.transform.forward;
            Vector3 camRight = camera.transform.right;
            Vector3 camUp = camera.transform.up;
            float tanHalfFov = Mathf.Tan(camera.fieldOfView * Mathf.Deg2Rad * 0.5f);
            float aspect = Mathf.Max(0.5f, camera.aspect);
            float tapAspectScale = Mathf.Min(aspect / (16f / 9f), 1f);
            float arcUnitScale = 1.15f * Mathf.Min(1f / 720f, aspect / 1280f);

            // 1. Tap / ArcTap 4x4 shatter bursts + touch_effect ring + native-aspect PURE/FAR/LOST badges
            for (int i = _liveBursts.Count - 1; i >= 0; i--)
            {
                var b = _liveBursts[i];
                float age = nowSec - b.SpawnTime;
                float maxLife = Mathf.Max(b.BurstDuration, b.BadgeDuration < 0.4f ? 0.4f : b.BadgeDuration);
                if (age < 0f || age > maxLife)
                {
                    _liveBursts.RemoveAt(i);
                    continue;
                }

                var ev = b.Event;
                Vector3 center = new Vector3((float)ev.WorldX, ev.IsSkyHit ? (float)ev.WorldY : 0.08f, 0f);
                float depth = Mathf.Max(0.1f, Vector3.Dot(center - camPos, camFwd));
                float frustumHeight = 2f * depth * tanHalfFov;

                // Non-tick hits trigger exact AffdataEdit 4x4 JudgeParticle + subtle touch_effect ring
                if (!ev.IsContinuousTick && ev.Grade != JudgmentGrade.Lost && age <= b.BurstDuration)
                {
                    float p = Mathf.Clamp01(age / b.BurstDuration);

                    // Exact AffdataEdit ArcTapNoteEffectComponent.cs line 102 size:
                    // 9.5 * 1.5 * 1.8 * height / 40 * Min(aspect / (16/9), 1)
                    float burstSize = 9.5f * 1.5f * 1.8f * (frustumHeight / 40f) * tapAspectScale;
                    int shatterFrame = Mathf.Clamp(Mathf.FloorToInt(p * 16f), 0, 15);
                    Color32 shatterCol = ev.Grade == JudgmentGrade.Far
                        ? new Color32(255, 225, 165, 255)
                        : new Color32(255, 255, 255, 255);
                    var targetShatterBatch = ev.IsSfxArcTap ? _sfxShatterBatch : _crystalShatterBatch;
                    AddBillboardFlipbook(targetShatterBatch, center, camRight, camUp, burstSize, burstSize, 4, 4, shatterFrame, shatterCol);

                    // Companion thin expanding touch ring (img/touch_effect.png, 14 frames)
                    float easeOut = 1f - (1f - p) * (1f - p) * (1f - p);
                    int ringFrame = Mathf.Clamp(Mathf.FloorToInt(p * 14f), 0, 13);
                    float ringSize = burstSize * Mathf.Lerp(0.45f, 0.92f, easeOut);
                    byte ringAlpha = (byte)(Mathf.Clamp01(1f - p * 0.85f) * 210f);
                    AddBillboardFlipbook(_touchRingBatch, center, camRight, camUp, ringSize, ringSize, 4, 4, ringFrame, new Color32(255, 255, 255, ringAlpha));
                }

                // Native-aspect floating PURE/FAR/LOST badge (exact ArcHitTypeEffects.cs motion, fade & PureHitLimiter!)
                if (age <= b.BadgeDuration)
                {
                    int cellX = Mathf.FloorToInt((float)ev.WorldX * 2f + 0.5f);
                    int cellY = Mathf.FloorToInt((ev.IsSkyHit ? (float)ev.WorldY : 0f) * 2f + 0.5f);
                    long cellKey = ((long)cellX << 32) | (uint)cellY;
                    _frameCellBadgeCounts.TryGetValue(cellKey, out int cellCount);
                    if (cellCount >= 10) continue;
                    _frameCellBadgeCounts[cellKey] = cellCount + 1;
                    float moveT = Mathf.Clamp01(age / 0.4f);
                    float cubicMove = 1f - (1f - moveT) * (1f - moveT) * (1f - moveT);
                    float alpha = Mathf.Clamp01(1f - age / b.BadgeDuration);

                    // Scale cleanly to screen height so badges match 114x108 at 1280x720 design resolution
                    float worldPerDesignPx = frustumHeight / 720f;
                    float yOffset = ((ev.IsContinuousTick ? 110f : 80f) + 30f * cubicMove) * worldPerDesignPx;
                    float badgeH = 108f * worldPerDesignPx;
                    float badgeW = badgeH * _badgeAspect;

                    Vector3 badgeCenter = center + camUp * yOffset;
                    Color32 badgeCol = new Color32(255, 255, 255, (byte)(alpha * 255f));

                    var targetBadgeBatch = ev.Grade == JudgmentGrade.Lost
                        ? _lostBadgeBatch
                        : (ev.Grade == JudgmentGrade.Far ? _farBadgeBatch : _pureBadgeBatch);
                    AddBillboardQuad(targetBadgeBatch, badgeCenter, camRight, camUp, badgeW, badgeH, badgeCol);
                }
            }

            // 2. Active Arc Contact Vortex (exact AffdataEdit ArcLongNoteParticlePool + 200ms stop-fade!)
            var keysToClean = new List<int>();
            foreach (var kv in _arcTailFades)
                keysToClean.Add(kv.Key);
            for (int i = 0; i < keysToClean.Count; i++)
            {
                var st = _arcTailFades[keysToClean[i]];
                st.ActiveThisFrame = false;
                _arcTailFades[keysToClean[i]] = st;
            }

            if (activeArcContacts != null)
            {
                for (int i = 0; i < activeArcContacts.Count; i++)
                {
                    var contact = activeArcContacts[i];
                    _arcTailFades[contact.ColorId] = new ArcTailFade
                    {
                        LastWorldPos = contact.WorldPosition,
                        Tint = contact.IsRedConflict ? new Color(1f, 0.2f, 0.25f, 1f) : contact.Color,
                        StopTime = -1f,
                        ActiveThisFrame = true
                    };
                }
            }

            keysToClean.Clear();
            var activeKeys = new List<int>(_arcTailFades.Keys);
            for (int i = 0; i < activeKeys.Count; i++)
            {
                int cid = activeKeys[i];
                var st = _arcTailFades[cid];
                float fadeOpacity = 1f;
                if (!st.ActiveThisFrame)
                {
                    if (st.StopTime < 0f) st.StopTime = nowSec + 0.2f;
                    float rem = st.StopTime - nowSec;
                    if (rem <= 0f)
                    {
                        keysToClean.Add(cid);
                        continue;
                    }
                    // Exact ArcLongNoteEffect: holds full opacity for 100ms, fades for 100ms
                    fadeOpacity = Mathf.Clamp01(rem / 0.1f);
                    _arcTailFades[cid] = st;
                }

                float depth = Mathf.Max(0.1f, Vector3.Dot(st.LastWorldPos - camPos, camFwd));
                float frustumHeight = 2f * depth * tanHalfFov;
                float worldUnit = frustumHeight * arcUnitScale;
                EmitArcLongNoteVortex(_longNoteVortexBatch, st.LastWorldPos, camRight, camUp, nowSec, worldUnit, st.Tint, fadeOpacity);
            }
            for (int i = 0; i < keysToClean.Count; i++)
                _arcTailFades.Remove(keysToClean[i]);

            // 3. Active Ground Hold Contact Vortex (with exact 200ms AffdataEdit ArcLongNoteEffect stop delay!)
            keysToClean.Clear();
            foreach (var kv in _holdTailFades) keysToClean.Add(kv.Key);
            for (int i = 0; i < keysToClean.Count; i++)
            {
                var st = _holdTailFades[keysToClean[i]];
                st.ActiveThisFrame = false;
                _holdTailFades[keysToClean[i]] = st;
            }
            if (activeHoldContacts != null)
            {
                for (int i = 0; i < activeHoldContacts.Count; i++)
                {
                    Vector3 pos = activeHoldContacts[i];
                    int slot = Mathf.RoundToInt(pos.x * 10f);
                    _holdTailFades[slot] = new HoldTailFade
                    {
                        LastWorldPos = pos,
                        StopTime = -1f,
                        ActiveThisFrame = true
                    };
                }
            }
            keysToClean.Clear();
            Color holdTint = new Color(0.55f, 0.45f, 0.92f, 1f);
            var holdKeys = new List<int>(_holdTailFades.Keys);
            for (int i = 0; i < holdKeys.Count; i++)
            {
                int slot = holdKeys[i];
                var st = _holdTailFades[slot];
                float fadeOpacity = 1f;
                if (!st.ActiveThisFrame)
                {
                    if (st.StopTime < 0f) st.StopTime = nowSec + 0.2f;
                    float rem = st.StopTime - nowSec;
                    if (rem <= 0f)
                    {
                        keysToClean.Add(slot);
                        continue;
                    }
                    fadeOpacity = Mathf.Clamp01(rem / 0.1f);
                    _holdTailFades[slot] = st;
                }
                float depth = Mathf.Max(0.1f, Vector3.Dot(st.LastWorldPos - camPos, camFwd));
                float frustumHeight = 2f * depth * tanHalfFov;
                float worldUnit = frustumHeight * arcUnitScale * 0.92f;
                EmitArcLongNoteVortex(_longNoteVortexBatch, st.LastWorldPos, camRight, camUp, nowSec, worldUnit, holdTint, fadeOpacity);
            }
            for (int i = 0; i < keysToClean.Count; i++)
                _holdTailFades.Remove(keysToClean[i]);

            UploadAndDraw(_touchRingBatch, _touchRingMat);
            UploadAndDraw(_crystalShatterBatch, _crystalShatterMat);
            UploadAndDraw(_sfxShatterBatch, _sfxShatterMat);
            UploadAndDraw(_longNoteVortexBatch, _longNoteVortexMat);
            UploadAndDraw(_pureBadgeBatch, _pureBadgeMat);
            UploadAndDraw(_farBadgeBatch, _farBadgeMat);
            UploadAndDraw(_lostBadgeBatch, _lostBadgeMat);
        }

        /// <summary>
        /// Exact particle_arc.plist / ArcLongNoteParticlePool 5-particle inward-contracting &amp; rotating Additive vortex:
        /// - lifespan = 0.49s, startSize = 188 +/- 18 (170..206) -> finishSize = 23
        /// - StartColor = (0.4, 0.2, 0.4), EndColor = (0.4, 0.2, 0.8), subtle hint of arc color
        /// </summary>
        private static void EmitArcLongNoteVortex(
            DynamicMeshBatch batch, Vector3 center, Vector3 right, Vector3 up,
            float nowSec, float designUnit, Color arcHint, float opacity)
        {
            const int particleCount = 5;
            const float lifespan = 0.49f;
            Color startBase = Color.Lerp(new Color(0.40f, 0.20f, 0.40f, 1f), arcHint, 0.20f);
            Color endBase = Color.Lerp(new Color(0.40f, 0.20f, 0.80f, 1f), arcHint, 0.15f);

            for (int k = 0; k < particleCount; k++)
            {
                float phase = ((nowSec / lifespan) + (k / (float)particleCount)) % 1f;
                float startPx = 170f + (k / (float)(particleCount - 1)) * 36f; // 170..206
                float sizeWorld = Mathf.Lerp(startPx, 23f, phase) * designUnit;

                // Subtle orbital radius 0 -> 15 design px matching ArcLongNoteParticlePool
                float orbitRad = (109f + k * 72f + nowSec * 140f) * Mathf.Deg2Rad;
                float radius = phase * 15f * designUnit * 0.45f;
                Vector3 pos = center + right * (Mathf.Cos(orbitRad) * radius) + up * (Mathf.Sin(orbitRad) * radius);

                float rotDeg = nowSec * (260f + k * 55f) + k * 72f;
                Color c = Color.Lerp(startBase, endBase, phase);
                // Smooth envelope to avoid pop-in/pop-out and keep delicate star core
                float env = Mathf.Min(1f, phase * 6f) * Mathf.Clamp01((1f - phase) * 3.5f);
                c.a = Mathf.Clamp01(env * opacity * 0.56f);
                AddRotatedBillboard(batch, pos, right, up, sizeWorld, sizeWorld, rotDeg, c);
            }
        }

        private static void AddBillboardQuad(
            DynamicMeshBatch batch, Vector3 center, Vector3 right, Vector3 up, float width, float height, Color32 color)
        {
            Vector3 r = right * (width * 0.5f);
            Vector3 u = up * (height * 0.5f);
            batch.AddQuad(
                center - r - u, center - r + u, center + r + u, center + r - u,
                Vector2.zero, Vector2.up, Vector2.one, Vector2.right,
                color);
        }

        private static void AddRotatedBillboard(
            DynamicMeshBatch batch, Vector3 center, Vector3 right, Vector3 up, float width, float height, float angleDeg, Color32 color)
        {
            float rad = angleDeg * Mathf.Deg2Rad;
            float cs = Mathf.Cos(rad);
            float sn = Mathf.Sin(rad);
            Vector3 rRot = (right * cs + up * sn) * (width * 0.5f);
            Vector3 uRot = (-right * sn + up * cs) * (height * 0.5f);
            batch.AddQuad(
                center - rRot - uRot, center - rRot + uRot, center + rRot + uRot, center + rRot - uRot,
                Vector2.zero, Vector2.up, Vector2.one, Vector2.right,
                color);
        }

        private static void AddBillboardFlipbook(
            DynamicMeshBatch batch, Vector3 center, Vector3 right, Vector3 up,
            float width, float height, int cols, int rows, int frameIndex, Color32 color)
        {
            int col = frameIndex % cols;
            int rowFromTop = frameIndex / cols;
            float u0 = col / (float)cols;
            float u1 = (col + 1) / (float)cols;
            float v1 = 1f - (rowFromTop / (float)rows);
            float v0 = 1f - ((rowFromTop + 1) / (float)rows);

            Vector3 r = right * (width * 0.5f);
            Vector3 u = up * (height * 0.5f);
            batch.AddQuad(
                center - r - u, center - r + u, center + r + u, center + r - u,
                new Vector2(u0, v0), new Vector2(u0, v1), new Vector2(u1, v1), new Vector2(u1, v0),
                color);
        }

        private static Material CreateMat(Shader shader, Texture2D tex, int renderQueue)
        {
            var mat = new Material(shader);
            mat.renderQueue = renderQueue;
            mat.SetTexture(MainTexId, tex);
            mat.SetColor(ColorId, Color.white);
            return mat;
        }

        private static void UploadAndDraw(DynamicMeshBatch batch, Material mat)
        {
            batch.Upload();
            if (batch.HasGeometry)
                Graphics.DrawMesh(batch.Mesh, Matrix4x4.identity, mat, 0);
        }

        public void Dispose()
        {
            _touchRingBatch.Dispose();
            _crystalShatterBatch.Dispose();
            _sfxShatterBatch.Dispose();
            _longNoteVortexBatch.Dispose();
            _pureBadgeBatch.Dispose();
            _farBadgeBatch.Dispose();
            _lostBadgeBatch.Dispose();

            DestroyMat(_touchRingMat);
            DestroyMat(_crystalShatterMat);
            DestroyMat(_sfxShatterMat);
            DestroyMat(_longNoteVortexMat);
            DestroyMat(_pureBadgeMat);
            DestroyMat(_farBadgeMat);
            DestroyMat(_lostBadgeMat);
        }

        private static void DestroyMat(Material mat)
        {
            if (mat != null) UnityEngine.Object.Destroy(mat);
        }
    }
}
