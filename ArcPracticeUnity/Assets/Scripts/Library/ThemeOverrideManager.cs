using System;
using System.Collections.Generic;
using System.IO;

namespace ArcPractice.Library
{
    public sealed class GlobalThemeOverrideState
    {
        public bool IsGlobalBackgroundOverrideEnabled { get; set; }
        public string GlobalBackgroundFileName { get; set; }
        public bool IsGlobalTrackOverrideEnabled { get; set; }
        public string GlobalTrackFileName { get; set; }
        /// <summary>When replacing a 4K custom track texture, enables synthesized 6K outer lane extension (lanes 0 &amp; 5).</summary>
        public bool EnableSixKeyReplacementCompatibility { get; set; } = true;

        public JsonValue ToJson()
        {
            var pairs = new List<KeyValuePair<string, JsonValue>>
            {
                new KeyValuePair<string, JsonValue>("isGlobalBackgroundOverrideEnabled", JsonValue.FromBool(IsGlobalBackgroundOverrideEnabled)),
                new KeyValuePair<string, JsonValue>("globalBackgroundFileName", GlobalBackgroundFileName != null ? JsonValue.FromString(GlobalBackgroundFileName) : JsonValue.Null),
                new KeyValuePair<string, JsonValue>("isGlobalTrackOverrideEnabled", JsonValue.FromBool(IsGlobalTrackOverrideEnabled)),
                new KeyValuePair<string, JsonValue>("globalTrackFileName", GlobalTrackFileName != null ? JsonValue.FromString(GlobalTrackFileName) : JsonValue.Null),
                new KeyValuePair<string, JsonValue>("enableSixKeyReplacementCompatibility", JsonValue.FromBool(EnableSixKeyReplacementCompatibility))
            };
            return JsonValue.FromObject(pairs);
        }

        public static GlobalThemeOverrideState FromJson(JsonValue obj)
        {
            var state = new GlobalThemeOverrideState();
            if (obj == null || obj.Kind != JsonValueKind.Object) return state;
            if (obj.TryGetProperty("isGlobalBackgroundOverrideEnabled", out var bgEn)) state.IsGlobalBackgroundOverrideEnabled = bgEn.AsBool(false);
            if (obj.TryGetProperty("globalBackgroundFileName", out var bgFn)) state.GlobalBackgroundFileName = bgFn.AsString(null);
            if (obj.TryGetProperty("isGlobalTrackOverrideEnabled", out var trEn)) state.IsGlobalTrackOverrideEnabled = trEn.AsBool(false);
            if (obj.TryGetProperty("globalTrackFileName", out var trFn)) state.GlobalTrackFileName = trFn.AsString(null);
            if (obj.TryGetProperty("enableSixKeyReplacementCompatibility", out var sixK)) state.EnableSixKeyReplacementCompatibility = sixK.AsBool(true);
            return state;
        }
    }

    /// <summary>
    /// Manages full-library background &amp; track replacement and instant one-tap restoration,
    /// storing override assets separately so original song backgrounds and default tracks are never mutated.
    /// </summary>
    public sealed class ThemeOverrideManager
    {
        public string OverridesDirectory { get; }
        public string BackgroundOverridePath { get; }
        public string TrackOverridePath { get; }
        private readonly string _stateFilePath;

        public GlobalThemeOverrideState State { get; private set; } = new GlobalThemeOverrideState();
        public int AssetRevision { get; private set; }

        public event Action Changed;

        public ThemeOverrideManager(string overridesDirectory)
        {
            OverridesDirectory = Path.GetFullPath(overridesDirectory);
            BackgroundOverridePath = Path.Combine(OverridesDirectory, "global_background.png");
            TrackOverridePath = Path.Combine(OverridesDirectory, "global_track.png");
            _stateFilePath = Path.Combine(OverridesDirectory, "theme_override_state.json");
            Directory.CreateDirectory(OverridesDirectory);
            LoadState();
        }

        public void ReplaceGlobalBackground(byte[] imageData)
        {
            Directory.CreateDirectory(OverridesDirectory);
            File.WriteAllBytes(BackgroundOverridePath, imageData);
            State.IsGlobalBackgroundOverrideEnabled = true;
            State.GlobalBackgroundFileName = Path.GetFileName(BackgroundOverridePath);
            SaveState();
            AssetRevision++;
            Changed?.Invoke();
        }

        public void ReplaceGlobalTrack(byte[] imageData)
        {
            Directory.CreateDirectory(OverridesDirectory);
            File.WriteAllBytes(TrackOverridePath, imageData);
            State.IsGlobalTrackOverrideEnabled = true;
            State.GlobalTrackFileName = Path.GetFileName(TrackOverridePath);
            SaveState();
            AssetRevision++;
            Changed?.Invoke();
        }

        public void SetSixKeyReplacementCompatibility(bool enabled)
        {
            State.EnableSixKeyReplacementCompatibility = enabled;
            SaveState();
            Changed?.Invoke();
        }

        public void RestoreGlobalBackground()
        {
            try { if (File.Exists(BackgroundOverridePath)) File.Delete(BackgroundOverridePath); } catch { }
            State.IsGlobalBackgroundOverrideEnabled = false;
            State.GlobalBackgroundFileName = null;
            SaveState();
            AssetRevision++;
            Changed?.Invoke();
        }

        public void RestoreGlobalTrack()
        {
            try { if (File.Exists(TrackOverridePath)) File.Delete(TrackOverridePath); } catch { }
            State.IsGlobalTrackOverrideEnabled = false;
            State.GlobalTrackFileName = null;
            SaveState();
            AssetRevision++;
            Changed?.Invoke();
        }

        public void RestoreAllOverrides()
        {
            RestoreGlobalBackground();
            RestoreGlobalTrack();
        }

        public string ResolvedBackgroundPath(string defaultSongBackgroundPath)
        {
            if (State.IsGlobalBackgroundOverrideEnabled && File.Exists(BackgroundOverridePath))
                return BackgroundOverridePath;
            return defaultSongBackgroundPath;
        }

        public (string path, bool isReplacementMode) ResolvedTrackTexture(string defaultTrackPath)
        {
            if (State.IsGlobalTrackOverrideEnabled && File.Exists(TrackOverridePath))
                return (TrackOverridePath, State.EnableSixKeyReplacementCompatibility);
            return (defaultTrackPath, false);
        }

        private void LoadState()
        {
            if (!File.Exists(_stateFilePath)) return;
            try
            {
                var root = JsonValue.Parse(File.ReadAllBytes(_stateFilePath));
                State = GlobalThemeOverrideState.FromJson(root);
            }
            catch
            {
                State = new GlobalThemeOverrideState();
            }
        }

        private void SaveState()
        {
            Directory.CreateDirectory(OverridesDirectory);
            File.WriteAllBytes(_stateFilePath, FourSpaceJsonSerializer.SerializeUtf8Bytes(State.ToJson()));
        }
    }
}
