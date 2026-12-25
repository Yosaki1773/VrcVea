using System;
using Affdata.Core.Geometry;
using ArcPractice.Chart;
using UnityEngine;

namespace ArcPractice.Gameplay3D
{
    /// <summary>
    /// Exact port of AffdataEdit's ArcCameraManager &amp; ArcadeAlphaAppearance camera framing:
    /// - 1280x720 (16:9) -> BaseCameraZ = 9.0, FOV = 50°
    /// - 1280x960 (4:3)  -> BaseCameraZ = 8.0, FOV = 65°
    /// - LookAt target (0, -5.5 + 4.5*ew, -20 + baseZ*0.5*ew)
    /// - Smooth horizontal Arc auto-tilt matching ArcadeAlphaAppearance.TiltTarget / StepTilt
    /// - Camera sits at +Z looking toward -Z so +X is left (Lane 1 = +6.375) and -X is right (Lane 4 = -6.375).
    /// </summary>
    public sealed class GameplayCameraRig
    {
        public const float DesignWidth = 1280f;
        public const float DesignHeight = 720f;
        public const float DesignHeight4By3 = 960f;
        public const float DesignWidthWide = 1560f;

        public readonly Camera Camera;

        public float CurrentTilt { get; private set; }
        public float EnwidenRatio { get; private set; }
        /// <summary>Exact Arc-mobile (0x10073d0fc) hitbox Z-scale factor: max(1, camera.z / baseCamZ), or 2 when camera.z &lt; 0.</summary>
        public float CameraHitboxScale { get; private set; } = 1f;
        /// <summary>Exact Arc-mobile (0x100739c28) sky height multiplier: 1.0 (4K) .. 1.5 (6K enwidenCamera).</summary>
        public float SkyHeightScale => 1f + 0.5f * EnwidenRatio;

        public Vector2 OutputResolution
        {
            get
            {
                RenderTexture rt = Camera.targetTexture;
                return new Vector2(
                    Mathf.Max(1, rt != null ? rt.width : Screen.width),
                    Mathf.Max(1, rt != null ? rt.height : Screen.height));
            }
        }

        public Vector2 DesignResolution
        {
            get
            {
                Vector2 output = OutputResolution;
                return output / Mathf.Min(output.x / DesignWidth, output.y / DesignHeight);
            }
        }

        public Vector2 GameplayDesignResolution => GameplayDesignSize(OutputResolution);

        public float AspectBlend => Blend(GameplayDesignResolution.y);

        public static Vector2 GameplayDesignSize(Vector2 output)
        {
            return output.y / output.x > DesignHeight / DesignWidth
                ? new Vector2(DesignWidth, (int)Mathf.Min(DesignHeight4By3, output.y * (DesignWidth / output.x)))
                : new Vector2((int)Mathf.Min(DesignWidthWide, output.x * (DesignHeight / output.y)), DesignHeight);
        }

        public static float Blend(float height)
            => Mathf.Clamp01((height - DesignHeight) / (DesignHeight4By3 - DesignHeight));

        public static float BaseCameraZ(float height)
            => (int)Mathf.Lerp(900f, 800f, Blend(height)) / 100f;

        public static float GameplayFieldOfView(Vector2 output, Vector2 design)
        {
            float fov = (int)Mathf.Lerp(50f, 65f, Blend(design.y));
            float heightFit = design.y * Mathf.Min(output.x / design.x, output.y / design.y) / output.y;
            return heightFit < 1f
                ? 2f * Mathf.Atan(Mathf.Tan(fov * Mathf.Deg2Rad * 0.5f) / heightFit) * Mathf.Rad2Deg
                : fov;
        }

        /// <summary>Exact AffdataEdit ArcadeAlphaAppearance.BackgroundOffset for wide viewports.</summary>
        public static float BackgroundOffset(Vector2 designResolution)
        {
            return Mathf.Abs(designResolution.y - DesignHeight) < 0.001f && designResolution.x >= 1281f
                ? -(int)Mathf.Min(designResolution.x, DesignWidthWide) * 50f / DesignWidthWide
                : 0f;
        }

        /// <summary>Exact SkyInputLabel local world X matching ArcCameraManager.ResetCamera.</summary>
        public float SkyInputLabelWorldX
        {
            get
            {
                Vector2 design = GameplayDesignResolution;
                return -(design.x * 0.5f + (int)Mathf.Lerp(70f, -10f, Blend(design.y))) / 100f;
            }
        }

        public GameplayCameraRig(Camera camera)
        {
            Camera = camera ?? throw new ArgumentNullException(nameof(camera));
            Camera.nearClipPlane = 0.01f;
            Camera.farClipPlane = 10000f;
            Camera.clearFlags = CameraClearFlags.SolidColor;
            Camera.backgroundColor = Color.black;
        }

        public void ResetTilt()
        {
            CurrentTilt = 0f;
        }

        public void ApplySnapshot(
            ChartVisualSnapshot snapshot,
            float arcJudgePosLeft = 0f,
            float arcJudgePosRight = 0f,
            bool enableArcTilt = true)
        {
            EnwidenRatio = snapshot != null ? Mathf.Clamp01((float)snapshot.Scene.EnwidenCameraProgress) : 0f;

            Vector2 output = OutputResolution;
            Vector2 design = GameplayDesignSize(output);
            float baseZ = BaseCameraZ(design.y);
            Camera.fieldOfView = GameplayFieldOfView(output, design);

            Vector3 resetPos = new Vector3(0f, 9f + 4.5f * EnwidenRatio, baseZ + baseZ * 0.5f * EnwidenRatio);
            Vector3 lookTarget = new Vector3(0f, -5.5f + 4.5f * EnwidenRatio, -20f + baseZ * 0.5f * EnwidenRatio);

            bool hasNonZeroTransform = snapshot != null && (
                Math.Abs(snapshot.Camera.MoveX) > 1e-4 ||
                Math.Abs(snapshot.Camera.MoveY) > 1e-4 ||
                Math.Abs(snapshot.Camera.MoveZ) > 1e-4 ||
                Math.Abs(snapshot.Camera.RotX) > 1e-4 ||
                Math.Abs(snapshot.Camera.RotY) > 1e-4 ||
                Math.Abs(snapshot.Camera.RotZ) > 1e-4);
            bool isReset = snapshot == null || snapshot.Camera.IsReset;

            if (isReset && !hasNonZeroTransform)
            {
                float targetTilt = enableArcTilt
                    ? Mathf.Clamp((arcJudgePosLeft - arcJudgePosRight) / (1f + EnwidenRatio * 0.5f) / 4.25f, -1f, 1f) * 0.05f
                    : 0f;
                CurrentTilt = CurrentTilt + (targetTilt != 0f ? 0.04f : 0.02f) * (targetTilt - CurrentTilt);

                Camera.transform.position = resetPos;
                Camera.transform.LookAt(lookTarget, new Vector3(CurrentTilt, 1f - CurrentTilt, 0f));
            }
            else
            {
                if (!isReset) CurrentTilt = 0f;
                var cam = snapshot.Camera;
                Vector3 pos = resetPos + new Vector3(
                    -(float)cam.MoveX * 0.01f,
                    (float)cam.MoveY * 0.01f,
                    (float)cam.MoveZ * 0.01f);

                // Base look rotation matching Matrix4x4.LookAt(resetPos, lookTarget, up)
                Quaternion baseRot = Quaternion.LookRotation(lookTarget - resetPos, Vector3.up);
                Vector3 baseEuler = baseRot.eulerAngles;
                Vector3 euler = new Vector3(
                    baseEuler.x - (float)cam.RotY,
                    baseEuler.y - (float)cam.RotX,
                    baseEuler.z + (float)cam.RotZ);

                Camera.transform.position = pos;
                Camera.transform.rotation = Quaternion.Euler(0f, 0f, euler.z) * Quaternion.Euler(euler.x, euler.y, 0f);
            }

            float camZ = Camera.transform.position.z;
            CameraHitboxScale = camZ < 0f ? 2f : Mathf.Max(1f, camZ / Mathf.Max(0.1f, baseZ));
        }

        /// <summary>
        /// Unprojects a screen pixel position into a TouchContactSample in Affdata.Core 1/100 world units,
        /// matching Arc-mobile's ray-plane intersection &amp; lane mapping (0x10073bd54):
        /// - Sky coordinates intersect z = 0.
        /// - Ground lanes intersect y = 0 only within z in (-5.0, +5.0) (or z &gt; -10.0 when camera Z &gt; 9.0 or &lt; 0),
        ///   so tapping sky notes (y = 5.5 -> hitY.z ≈ -14.1) never falsely hits ground lanes.
        /// - Outer lanes (1/4 in 4K, 0/5 in 6K) extend outward past the track border.
        /// - During 6K enwidenCamera (SkyHeightScale &gt; 1), checks ±(scale - 1) * 4.25 * 0.5 for a secondary border lane.
        /// </summary>
        public TouchContactSample UnprojectScreenPoint(
            int touchId,
            Vector2 screenPos,
            bool isNewTouchDown,
            bool isSixKeyActive)
        {
            Ray ray = Camera.ScreenPointToRay(screenPos);

            double skyX = 0.0;
            double skyY = 1.0;
            if (Mathf.Abs(ray.direction.z) > 1e-5f)
            {
                float tZ = -ray.origin.z / ray.direction.z;
                if (tZ > 0f)
                {
                    Vector3 hitZ = ray.origin + ray.direction * tZ;
                    skyX = hitZ.x;
                    skyY = hitZ.y;
                }
            }

            int? resolvedLane = null;
            int? secondaryLane = null;
            if (Mathf.Abs(ray.direction.y) > 1e-5f)
            {
                float tY = -ray.origin.y / ray.direction.y;
                if (tY > 0f)
                {
                    Vector3 hitY = ray.origin + ray.direction * tY;
                    float camZ = Camera.transform.position.z;
                    bool expandedGroundZ = camZ > 9.01f || camZ < 0f;
                    bool validGroundZ = expandedGroundZ
                        ? (hitY.z > -10.0f)
                        : (hitY.z > -5.0f && hitY.z < 5.0f);

                    if (validGroundZ)
                    {
                        resolvedLane = ResolveLaneFromGroundX(hitY.x, isSixKeyActive);

                        float skyScale = SkyHeightScale;
                        if (skyScale > 1.001f)
                        {
                            float halfExtra = (skyScale - 1f) * ArcCoordinates.LaneWidth * 0.5f;
                            int laneA = ResolveLaneFromGroundX(hitY.x + halfExtra, isSixKeyActive);
                            int laneB = ResolveLaneFromGroundX(hitY.x - halfExtra, isSixKeyActive);
                            if (laneA != resolvedLane.Value)
                                secondaryLane = laneA;
                            else if (laneB != resolvedLane.Value)
                                secondaryLane = laneB;
                        }
                    }
                }
            }

            return new TouchContactSample(touchId, resolvedLane, skyX, skyY, isNewTouchDown, secondaryLane);
        }

        private static int ResolveLaneFromGroundX(float worldX, bool isSixKeyActive)
        {
            // Unity +X is left (Lane 1 = +6.375, Lane 2 = +2.125, Lane 3 = -2.125, Lane 4 = -6.375)
            // Outer lanes extend past the track edges just like Arc-mobile 0x10073beb0..0x10073bf14.
            const float w = ArcCoordinates.LaneWidth; // 4.25
            if (isSixKeyActive && worldX > 2f * w) return 0;
            if (worldX > w) return 1;
            if (worldX > 0f) return 2;
            if (worldX >= -w) return 3;
            if (isSixKeyActive && worldX < -2f * w) return 5;
            return 4;
        }
    }
}
