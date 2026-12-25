#pragma once
// ArcPracticeEngine.h - Verified Arcaea iOS 6.0.0 (moe.low.arc.v5) practice control engine.
// Uses 100% writable __DATA vtable hooks + direct calls to native functions (0 bytes of __TEXT modified).

#include "ArcTransport.h"
#include <algorithm>
#include <atomic>
#include <cmath>
#include <cstdint>
#include <ctime>
#include <unordered_map>
#include <unordered_set>
#include <vector>

namespace arc_practice {

// ============================================================================
// Verified unslid ARM64 addresses in Arc-mobile (Arcaea iOS 6.0.0, build 1208013)
// ============================================================================
namespace addr {
// Writable __DATA vtable slots
constexpr uintptr_t kGameSceneVtableInitSlot     = 0x10106b7a8ULL; // GameScene vtable[155]
constexpr uintptr_t kGameSceneInitExpected       = 0x100991fe8ULL;

constexpr uintptr_t kGameSceneVtableVisitSlot    = 0x10106b608ULL; // GameScene vtable[103]
constexpr uintptr_t kGameSceneVisitExpected      = 0x100997920ULL;

constexpr uintptr_t kGameSceneVtableDtorSlot     = 0x10106b2d8ULL; // GameScene vtable[1]
constexpr uintptr_t kGameSceneDtorExpected       = 0x10099a708ULL;

// GameModelDelegate secondary vtable in GameScene (this - 0x2a8 = GameScene*)
constexpr uintptr_t kGameSceneVtableFinishSlot   = 0x10106b838ULL; // secondary vt1[2]
constexpr uintptr_t kGameSceneFinishExpected     = 0x100998ee4ULL; // sub x0,#0x2a8; b 0x100998d44

// Globals
constexpr uintptr_t kCoreSingletonPtr            = 0x10116e268ULL; // Core*
constexpr uintptr_t kGlobalChartTimeMs           = 0x101156710ULL; // int32_t

// Cocos2d-x / GameScene / GameModel / GameClock functions
constexpr uintptr_t kDirectorGetInstance         = 0x100a97c44ULL; // Director* ()
constexpr uintptr_t kGameClockUpdate             = 0x1007a1228ULL; // void (GameClock*)
constexpr uintptr_t kGameModelGetCurrentTime     = 0x100739b14ULL; // int32_t (GameModel*)
constexpr uintptr_t kGameSceneOnRetry            = 0x100999a10ULL; // void (GameScene*, bool)
constexpr uintptr_t kGameSceneOnQuit             = 0x100998eecULL; // void (GameScene*, bool)
constexpr uintptr_t kGameSceneSetPaused          = 0x100997da8ULL; // void (GameScene*, bool, bool)

// Note RTTI vtables (for safe note pruning before A without touching Camera/SceneControl)
constexpr uintptr_t kVtableLogicArcNote          = 0x101006dd8ULL;
constexpr uintptr_t kVtableLogicHoldNote         = 0x10101d148ULL;
constexpr uintptr_t kVtableLogicCameraControl    = 0x101040ee8ULL;
constexpr uintptr_t kVtableLogicSceneControl     = 0x101010e20ULL;

// Statically linked FMOD C++ API inside Arc-mobile
constexpr uintptr_t kFmodSetPitch                = 0x100d20a40ULL; // FMOD::ChannelControl::setPitch(float)
constexpr uintptr_t kFmodGetPitch                = 0x100d20b2cULL; // FMOD::ChannelControl::getPitch(float*)
constexpr uintptr_t kFmodSetPaused               = 0x100d203c0ULL; // FMOD::ChannelControl::setPaused(bool)
constexpr uintptr_t kFmodGetPaused               = 0x100d204acULL; // FMOD::ChannelControl::getPaused(bool*)
constexpr uintptr_t kFmodGetSystemObject         = 0x100d2021cULL; // FMOD::ChannelControl::getSystemObject(System**)
constexpr uintptr_t kFmodAddDSP                  = 0x100d227c0ULL; // FMOD::ChannelControl::addDSP(int, DSP*)
constexpr uintptr_t kFmodRemoveDSP               = 0x100d228f0ULL; // FMOD::ChannelControl::removeDSP(DSP*)
constexpr uintptr_t kFmodGetPosition             = 0x100c757ccULL; // FMOD::Channel::getPosition(uint32_t*, uint32_t)
constexpr uintptr_t kFmodSetPosition             = 0x100c756a4ULL; // FMOD::Channel::setPosition(uint32_t, uint32_t)
constexpr uintptr_t kFmodGetCurrentSound         = 0x100c75da0ULL; // FMOD::Channel::getCurrentSound(Sound**)
constexpr uintptr_t kFmodCreateDSPByType         = 0x100ced5f0ULL; // FMOD::System::createDSPByType(int, DSP**)
constexpr uintptr_t kFmodDspRelease              = 0x100ca84c8ULL; // FMOD::DSP::release()
constexpr uintptr_t kFmodDspSetParamFloat        = 0x100ca9ad8ULL; // FMOD::DSP::setParameterFloat(int, float)
constexpr uintptr_t kFmodDspSetParamInt          = 0x100ca9bf0ULL; // FMOD::DSP::setParameterInt(int, int)
constexpr uintptr_t kFmodDspSetBypass            = 0x100ca90a8ULL; // FMOD::DSP::setBypass(bool)

// Struct field offsets
constexpr size_t kCoreAudioManagerOff            = 0x10;
constexpr size_t kCoreSettingsOff                = 0x70;
constexpr size_t kAudioMgrProviderOff            = 0x280;
constexpr size_t kProviderChannelsBeginOff       = 0x38;
constexpr size_t kProviderChannelsEndOff         = 0x40;

constexpr size_t kSettingsAudioRouteOff          = 0x00;
constexpr size_t kSettingsSpeakerOffsetOff       = 0x04;
constexpr size_t kSettingsAltOffsetOff           = 0x08;
constexpr size_t kSettingsNoteSpeedTenthsOff     = 0x0c;

constexpr size_t kDirectorTotalFramesOff         = 0x134;

constexpr size_t kGameSceneModelOff              = 0x398;
constexpr size_t kGameSceneFinishedOff           = 0x452;
constexpr size_t kGameScenePausedOff             = 0x468;
constexpr size_t kGameSceneOverrideSpeedOff      = 0x474;
constexpr size_t kGameSceneLastFrameOff          = 0x488;
constexpr size_t kGameSceneDelegateThisDelta     = 0x2a8;

constexpr size_t kModelChartOff                  = 0x28;
constexpr size_t kModelClockOff                  = 0x30;
constexpr size_t kModelScoreMgrOff               = 0x38;
constexpr size_t kModelNoteBucketsBeginOff       = 0x88;
constexpr size_t kModelNoteBucketsEndOff         = 0x90;

constexpr size_t kChartDurationOff               = 0xbc;
constexpr size_t kChartAffOffsetOff              = 0xc4;

constexpr size_t kClockRawTimeOff                = 0x20;
constexpr size_t kClockPausedTimeOff             = 0x24;
constexpr size_t kClockCompensationOff           = 0x28;
constexpr size_t kClockIsPausedOff               = 0x2c;
constexpr size_t kClockIsStartedOff              = 0x2d;
constexpr size_t kClockMusicStartedOff           = 0x2e;
constexpr size_t kClockCombinedOffsetOff         = 0x30;
constexpr size_t kClockAudioOriginOff            = 0x38;

constexpr size_t kScoreMgrRecollectionOff        = 0x1c; // float 0..100
} // namespace addr

struct PracticeConfig {
    std::atomic<bool> enabled{true};
    std::atomic<float> speed{1.0f};
    std::atomic<bool> preservePitch{true};
    std::atomic<bool> fixedFlow{false};
    std::atomic<bool> loopEnabled{false};
    std::atomic<bool> leadInEnabled{true};
    std::atomic<int32_t> loopAMs{0};
    std::atomic<int32_t> loopBMs{0}; // 0 = end of song
    std::atomic<bool> noFail{true};
};

struct PracticeStatusSnapshot {
    bool inSong = false;
    bool paused = false;
    bool leadInActive = false;
    int32_t leadInRemainingMs = 0;
    int32_t chartTimeMs = 0;
    int32_t durationMs = 0;
    uint32_t rounds = 0;
    float effectiveFlowRatio = 1.0f;
    int32_t lastFmodError = 0;
};

class PracticeEngine {
public:
    PracticeConfig config;

    // UI -> Cocos2d-x frame commands
    std::atomic<bool> pendingRetry{false};
    std::atomic<int32_t> pendingPauseCmd{0}; // 0=none, 1=pause, 2=resume

    // Live telemetry
    std::atomic<void*> activeScene{nullptr};
    std::atomic<void*> activeModel{nullptr};
    std::atomic<int32_t> lastChartTimeMs{-999999};
    std::atomic<int32_t> durationMs{0};
    std::atomic<int32_t> leadInRemainingMs{0};
    std::atomic<bool> leadInActive{false};
    std::atomic<bool> scenePaused{false};
    std::atomic<uint32_t> rounds{0};
    std::atomic<uint64_t> sceneEnterCount{0};
    std::atomic<uint64_t> sceneExitCount{0};
    std::atomic<uint64_t> frameCount{0};
    std::atomic<int32_t> lastFmodError{0};

    void setSlide(intptr_t slide) { slide_ = slide; }
    intptr_t slide() const { return slide_; }

    static int64_t monotonicNs() {
        timespec t{};
        clock_gettime(CLOCK_MONOTONIC, &t);
        return static_cast<int64_t>(t.tv_sec) * 1000000000LL + t.tv_nsec;
    }

    template <typename T>
    static T& at(void* p, size_t off) {
        return *reinterpret_cast<T*>(static_cast<char*>(p) + off);
    }

    template <typename Fn>
    Fn fn(uintptr_t unslid) const {
        return reinterpret_cast<Fn>(static_cast<uintptr_t>(slide_) + unslid);
    }

    void* corePtr() const {
        if (slide_ == 0) return nullptr;
        auto** slot = reinterpret_cast<void**>(static_cast<uintptr_t>(slide_) + addr::kCoreSingletonPtr);
        return slot ? *slot : nullptr;
    }

    void* audioProvider() const {
        void* core = corePtr();
        if (!core) return nullptr;
        void* mgr = at<void*>(core, addr::kCoreAudioManagerOff);
        return mgr ? at<void*>(mgr, addr::kAudioMgrProviderOff) : nullptr;
    }

    bool readConfiguredDeviceOffset(int32_t& outOffset) const {
        void* core = corePtr();
        if (!core) return false;
        void* settings = at<void*>(core, addr::kCoreSettingsOff);
        if (!settings) return false;
        int32_t route = at<int32_t>(settings, addr::kSettingsAudioRouteOff);
        outOffset = at<int32_t>(settings, route == 0 ? addr::kSettingsSpeakerOffsetOff : addr::kSettingsAltOffsetOff);
        return true;
    }

    int32_t readNoteSpeedTenths() const {
        void* core = corePtr();
        if (!core) return 0;
        void* settings = at<void*>(core, addr::kCoreSettingsOff);
        if (!settings) return 0;
        return at<int32_t>(settings, addr::kSettingsNoteSpeedTenthsOff);
    }

    // Called right BEFORE GameScene::init runs
    void onBeforeSceneInit(void* scene) {
        if (!scene) return;
        const bool on = config.enabled.load();
        const float rate = std::clamp(config.speed.load(), 0.25f, 2.0f);
        if (on && config.fixedFlow.load() && std::abs(rate - 1.0f) > 0.001f) {
            int32_t baseTenths = readNoteSpeedTenths();
            if (baseTenths > 0 && at<int32_t>(scene, addr::kGameSceneOverrideSpeedOff) == 0) {
                int32_t compensated = static_cast<int32_t>(std::lround(static_cast<double>(baseTenths) / rate));
                compensated = std::clamp<int32_t>(compensated, 5, 160);
                at<int32_t>(scene, addr::kGameSceneOverrideSpeedOff) = compensated;
                sceneFlowRatio_ = rate;
            } else {
                sceneFlowRatio_ = 1.0f;
            }
        } else {
            sceneFlowRatio_ = 1.0f;
        }
    }

    // Called right AFTER GameScene::init succeeds
    void onAfterSceneInit(void* scene) {
        if (!scene) return;
        activeScene.store(scene, std::memory_order_relaxed);
        void* model = at<void*>(scene, addr::kGameSceneModelOff);
        activeModel.store(model, std::memory_order_relaxed);
        sceneEnterCount.fetch_add(1, std::memory_order_relaxed);

        clearPitchEffects();
        appliedPitches_.clear();
        lastPitchRefreshNs_ = 0;
        refreshedRatio_ = -1.0f;
        refreshedPreservePitch_ = true;

        transitioning_ = false;
        scenePracticed_ = config.enabled.load();
        lastClock_ = nullptr;
        calibratedClock_ = nullptr;
        lastRaw_ = 0;
        fraction_ = 0.0;
        wasPaused_ = false;
        lastSpeed_ = config.speed.load();
        smoothAudioSync_.reset();
        musicSyncing_ = false;
        leadIn_.reset();
        leadInActive.store(false, std::memory_order_relaxed);
        leadInRemainingMs.store(0, std::memory_order_relaxed);
        seekStage_ = SeekStage::None;
        audioStartPending_ = false;
        notesPruned_ = false;

        if (model) {
            void* chart = at<void*>(model, addr::kModelChartOff);
            void* clock = at<void*>(model, addr::kModelClockOff);
            if (chart) {
                int32_t dur = at<int32_t>(chart, addr::kChartDurationOff);
                durationMs.store(dur, std::memory_order_relaxed);
                int32_t curB = config.loopBMs.load();
                if (curB <= 0 || curB > dur) {
                    // Keep 0 meaning "full song" unless user explicitly clamped within this song
                }
            }
            if (clock && chart) {
                calibratedClock_ = clock;
                int32_t devOff = 0;
                if (readConfiguredDeviceOffset(devOff)) {
                    offsetCal_.capture(at<int32_t>(clock, addr::kClockCombinedOffsetOff),
                                       at<int32_t>(chart, addr::kChartAffOffsetOff),
                                       devOff);
                    updateOffset(model, true);
                }
            }
        }

        // If Practice Mode is enabled and A > 0 (or loop enabled with A > 0), arm jump-to-A seek
        if (config.enabled.load() && config.loopAMs.load() > 0) {
            int32_t dur = durationMs.load();
            int32_t targetA = std::clamp<int32_t>(config.loopAMs.load(), 0, std::max<int32_t>(0, dur - 500));
            if (targetA > 0) {
                seekTargetAMs_ = targetA;
                seekStage_ = SeekStage::WaitClockStart;
            }
        }
    }

    void onSceneDestroy(void* scene) {
        if (scene && activeScene.load(std::memory_order_relaxed) == scene) {
            clearPitchEffects();
            appliedPitches_.clear();
            activeScene.store(nullptr, std::memory_order_relaxed);
            activeModel.store(nullptr, std::memory_order_relaxed);
            calibratedClock_ = nullptr;
            lastClock_ = nullptr;
            leadIn_.reset();
            leadInActive.store(false, std::memory_order_relaxed);
            leadInRemainingMs.store(0, std::memory_order_relaxed);
            scenePaused.store(false, std::memory_order_relaxed);
            durationMs.store(0, std::memory_order_relaxed);
            seekStage_ = SeekStage::None;
            sceneExitCount.fetch_add(1, std::memory_order_relaxed);
        }
    }

    // Returns true if we handled song finish (caller should NOT invoke original onSongFinished)
    bool onSongFinished(void* scene) {
        if (!scene || activeScene.load(std::memory_order_relaxed) != scene) {
            return false;
        }
        if (seekStage_ != SeekStage::None || leadIn_.active) {
            return true; // suppress accidental finish while seeking/leading in
        }
        if (scenePracticed_) {
            if (config.enabled.load() && config.loopEnabled.load()) {
                triggerRetry(scene, true);
                return true;
            }
            // Practice run finished: exit cleanly to song select without submitting practice score
            if (!transitioning_) {
                transitioning_ = true;
                fn<void (*)(void*, bool)>(addr::kGameSceneOnQuit)(scene, true);
            }
            return true;
        }
        return false;
    }

    // Called at the start of GameScene::visit (once per rendered frame, BEFORE GameModel::update)
    void onBeforeSceneVisit(void* scene) {
        if (!scene || activeScene.load(std::memory_order_relaxed) != scene) return;

        // Match GameScene::visit's once-per-frame gate (Director::totalFrames != scene->lastUpdatedFrame)
        void* director = fn<void* (*)()>(addr::kDirectorGetInstance)();
        if (director) {
            int32_t totalFrames = at<int32_t>(director, addr::kDirectorTotalFramesOff);
            if (totalFrames == at<int32_t>(scene, addr::kGameSceneLastFrameOff)) {
                return;
            }
        }

        void* model = at<void*>(scene, addr::kGameSceneModelOff);
        activeModel.store(model, std::memory_order_relaxed);
        if (!model || transitioning_) return;

        // Handle UI pause/resume command safely on Cocos2d-x frame boundary
        int32_t pauseCmd = pendingPauseCmd.exchange(0);
        if (pauseCmd == 1 && !at<uint8_t>(scene, addr::kGameScenePausedOff)) {
            fn<void (*)(void*, bool, bool)>(addr::kGameSceneSetPaused)(scene, true, false);
        } else if (pauseCmd == 2 && at<uint8_t>(scene, addr::kGameScenePausedOff)) {
            fn<void (*)(void*, bool, bool)>(addr::kGameSceneSetPaused)(scene, false, false);
        }

        const bool isPaused = at<uint8_t>(scene, addr::kGameScenePausedOff) != 0;
        const bool isFinished = at<uint8_t>(scene, addr::kGameSceneFinishedOff) != 0;
        scenePaused.store(isPaused, std::memory_order_relaxed);

        // Handle UI Retry / Jump-to-A command
        if (pendingRetry.exchange(false) && !isFinished) {
            triggerRetry(scene, false);
            return;
        }

        const bool enabled = config.enabled.load();
        if (enabled) {
            scenePracticed_ = true;
        }

        void* clock = at<void*>(model, addr::kModelClockOff);
        if (!clock) return;

        // Keep device offset scaled to current speed
        updateOffset(model, seekStage_ != SeekStage::None || leadIn_.active);

        // No-Fail protection in Practice Mode (keep recollection gauge safely above 0/70)
        if (enabled && config.noFail.load()) {
            void* scoreMgr = at<void*>(model, addr::kModelScoreMgrOff);
            if (scoreMgr) {
                float& gauge = at<float>(scoreMgr, addr::kScoreMgrRecollectionOff);
                if (gauge < 70.0f) {
                    gauge = 70.0f;
                }
            }
        }

        const bool clockStarted = at<uint8_t>(clock, addr::kClockIsStartedOff) != 0;
        // Only call GameClock::update when clock is started (when !started it accumulates +0x34)
        if (clockStarted) {
            fn<void (*)(void*)>(addr::kGameClockUpdate)(clock);
        }

        if (!enabled) {
            // Ensure pitch & DSP are restored to 1.0x if user disabled practice mid-song
            applyMusicPitch(1.0f);
            return;
        }

        const float rate = std::clamp(config.speed.load(), 0.25f, 2.0f);
        const bool clockPaused = at<uint8_t>(clock, addr::kClockIsPausedOff) != 0 || isPaused;
        const bool musicStarted = at<uint8_t>(clock, addr::kClockMusicStartedOff) != 0;
        const int32_t raw = at<int32_t>(clock, addr::kClockRawTimeOff);

        // ---- State Machine: Seek to A + Optional 3s Wall-Clock Lead-In ----
        if (seekStage_ == SeekStage::WaitClockStart && clockStarted) {
            if (!musicStarted) {
                // Fast-forward past the initial -3000ms countdown so FMOD starts music immediately
                int32_t combined = at<int32_t>(clock, addr::kClockCombinedOffsetOff);
                at<int32_t>(clock, addr::kClockCompensationOff) = raw + combined - 50;
                fn<void (*)(void*)>(addr::kGameClockUpdate)(clock);
            }
            if (at<uint8_t>(clock, addr::kClockMusicStartedOff) != 0) {
                seekStage_ = SeekStage::PerformSeek;
            }
        }

        if (seekStage_ == SeekStage::PerformSeek) {
            pauseMusic(true);
            if (!notesPruned_) {
                pruneNotesBefore(model, seekTargetAMs_);
                notesPruned_ = true;
            }
            const int32_t leadFrom = ComputeLeadStartMs(seekTargetAMs_, rate, config.leadInEnabled.load());
            const int32_t audioOrigin = at<int32_t>(clock, addr::kClockAudioOriginOff);
            const bool beforeMusic = leadFrom < audioOrigin;

            seekMusic(clock, leadFrom);
            applyMusicPitch(rate);

            if (config.leadInEnabled.load() && leadFrom < seekTargetAMs_) {
                leadIn_.begin(leadFrom, seekTargetAMs_, monotonicNs());
                leadInActive.store(true, std::memory_order_relaxed);
                leadInRemainingMs.store(3000, std::memory_order_relaxed);
                at<int32_t>(clock, addr::kClockCompensationOff) = raw - leadFrom;
                audioStartPending_ = beforeMusic;
                pauseMusic(beforeMusic);
            } else {
                at<int32_t>(clock, addr::kClockCompensationOff) = raw - seekTargetAMs_;
                audioStartPending_ = beforeMusic;
                pauseMusic(beforeMusic);
                smoothAudioSync_.reset();
                musicSyncing_ = true;
            }

            lastClock_ = clock;
            lastRaw_ = raw;
            fraction_ = 0.0;
            seekStage_ = SeekStage::None;
        }

        // ---- Active 3-Second Absolute Wall-Clock Lead-In ----
        if (leadIn_.active) {
            const int32_t target = leadIn_.sample(monotonicNs(), clockPaused);
            at<int32_t>(clock, addr::kClockCompensationOff) = raw - target;
            leadInRemainingMs.store(leadIn_.remainingMs(), std::memory_order_relaxed);
            leadInActive.store(leadIn_.active, std::memory_order_relaxed);
            lastClock_ = clock;
            lastRaw_ = raw;
            fraction_ = 0.0;

            if (audioStartPending_ && !clockPaused) {
                const int32_t audioOrigin = at<int32_t>(clock, addr::kClockAudioOriginOff);
                if (target >= audioOrigin) {
                    seekMusic(clock, target);
                    pauseMusic(false);
                    audioStartPending_ = false;
                }
            }
            if (!leadIn_.active) {
                smoothAudioSync_.reset();
                musicSyncing_ = true;
            }
            applyMusicPitch(rate);
            return;
        }

        // ---- Normal Rate-Scaled Playback + Smooth Audio Sync ----
        if (clockPaused) {
            wasPaused_ = true;
        }

        if (lastClock_ != clock || !musicStarted || clockPaused) {
            lastClock_ = clock;
            lastRaw_ = raw;
            fraction_ = 0.0;
        } else {
            if (wasPaused_ || std::abs(lastSpeed_ - rate) > 0.0001f) {
                smoothAudioSync_.reset();
                musicSyncing_ = true;
                wasPaused_ = false;
                lastSpeed_ = rate;
            }

            const int32_t delta = raw - lastRaw_;
            lastRaw_ = raw;
            if (delta >= 0 && delta < 2000) {
                fraction_ += static_cast<double>(delta) * (static_cast<double>(rate) - 1.0);
                const int32_t extra = static_cast<int32_t>(fraction_);
                fraction_ -= extra;
                at<int32_t>(clock, addr::kClockCompensationOff) -= extra;
            }

            // Slew gently toward FMOD audio position over the first 3s after seek/resume/rate-change
            if (musicSyncing_) {
                const int32_t chartNow = raw - at<int32_t>(clock, addr::kClockCompensationOff);
                if (smoothAudioSync_.due(raw)) {
                    uint32_t audioMs = 0;
                    const bool avail = queryMusicPositionMs(audioMs);
                    const int64_t musicChartMs = static_cast<int64_t>(at<int32_t>(clock, addr::kClockAudioOriginOff)) + audioMs;
                    smoothAudioSync_.observe(raw, musicChartMs, chartNow, rate, avail);
                }
                at<int32_t>(clock, addr::kClockCompensationOff) -= smoothAudioSync_.advance(raw, rate);
                if (smoothAudioSync_.expired(raw)) {
                    musicSyncing_ = false;
                }
            }
        }

        if (audioStartPending_ && !clockPaused) {
            const int32_t chartNow = fn<int32_t (*)(void*)>(addr::kGameModelGetCurrentTime)(model);
            if (chartNow >= at<int32_t>(clock, addr::kClockAudioOriginOff)) {
                seekMusic(clock, chartNow);
                pauseMusic(false);
                audioStartPending_ = false;
            }
        }

        // Apply FMOD pitch + optional PitchShift DSP
        applyMusicPitch(rate);

        // ---- A-B Loop Endpoint Check ----
        const int32_t curTime = fn<int32_t (*)(void*)>(addr::kGameModelGetCurrentTime)(model);
        if (config.loopEnabled.load() && !clockPaused && !isFinished) {
            int32_t bMs = config.loopBMs.load();
            int32_t dur = durationMs.load();
            if (bMs <= 0 && dur > 0) bMs = dur - 200;
            if (bMs > config.loopAMs.load() + 500 && curTime >= bMs) {
                triggerRetry(scene, true);
                return;
            }
        }
    }

    // Called right AFTER GameScene::visit finishes
    void onAfterSceneVisit(void* scene) {
        if (!scene) return;
        const auto* ptr = reinterpret_cast<const int32_t*>(static_cast<uintptr_t>(slide_) + addr::kGlobalChartTimeMs);
        lastChartTimeMs.store(*ptr, std::memory_order_relaxed);
        frameCount.fetch_add(1, std::memory_order_relaxed);
    }

    PracticeStatusSnapshot snapshot() const {
        PracticeStatusSnapshot s{};
        s.inSong = activeScene.load(std::memory_order_relaxed) != nullptr;
        s.paused = scenePaused.load(std::memory_order_relaxed);
        s.leadInActive = leadInActive.load(std::memory_order_relaxed);
        s.leadInRemainingMs = leadInRemainingMs.load(std::memory_order_relaxed);
        s.chartTimeMs = lastChartTimeMs.load(std::memory_order_relaxed);
        s.durationMs = durationMs.load(std::memory_order_relaxed);
        s.rounds = rounds.load(std::memory_order_relaxed);
        s.effectiveFlowRatio = sceneFlowRatio_;
        s.lastFmodError = lastFmodError.load(std::memory_order_relaxed);
        return s;
    }

private:
    enum class SeekStage { None, WaitClockStart, PerformSeek };

    struct PitchPair {
        void* first = nullptr;
        void* second = nullptr;
    };

    struct AppliedPitch {
        void* sound = nullptr;
        float pitch = 1.0f;
        bool preservePitch = true;
    };

    intptr_t slide_ = 0;
    bool transitioning_ = false;
    bool scenePracticed_ = false;
    float sceneFlowRatio_ = 1.0f;

    void* calibratedClock_ = nullptr;
    OffsetCalibration offsetCal_;

    void* lastClock_ = nullptr;
    int32_t lastRaw_ = 0;
    double fraction_ = 0.0;
    bool wasPaused_ = false;
    float lastSpeed_ = 1.0f;
    SmoothAudioSync smoothAudioSync_;
    bool musicSyncing_ = false;

    SeekStage seekStage_ = SeekStage::None;
    int32_t seekTargetAMs_ = 0;
    bool audioStartPending_ = false;
    bool notesPruned_ = false;
    LeadIn leadIn_;

    std::unordered_map<void*, PitchPair> pitchEffects_;
    std::unordered_map<void*, AppliedPitch> appliedPitches_;
    int64_t lastPitchRefreshNs_ = 0;
    float refreshedRatio_ = -1.0f;
    bool refreshedPreservePitch_ = true;

    void triggerRetry(void* scene, bool countRound) {
        if (transitioning_ || !scene) return;
        transitioning_ = true;
        if (countRound) {
            rounds.fetch_add(1, std::memory_order_relaxed);
        }
        fn<void (*)(void*, bool)>(addr::kGameSceneOnRetry)(scene, false);
    }

    void updateOffset(void* model, bool fixedTimeline) {
        void* clock = at<void*>(model, addr::kModelClockOff);
        if (!clock || clock != calibratedClock_) return;
        int32_t devOff = 0;
        if (readConfiguredDeviceOffset(devOff)) {
            offsetCal_.setConfiguredDevice(devOff);
        }
        const float rate = config.enabled.load() ? std::clamp(config.speed.load(), 0.25f, 2.0f) : 1.0f;
        const int32_t delta = offsetCal_.apply(
            rate,
            at<int32_t>(clock, addr::kClockCombinedOffsetOff),
            at<int32_t>(clock, addr::kClockAudioOriginOff),
            at<int32_t>(clock, addr::kClockCompensationOff),
            at<int32_t>(clock, addr::kClockPausedTimeOff),
            at<uint8_t>(clock, addr::kClockMusicStartedOff) != 0,
            at<uint8_t>(clock, addr::kClockIsPausedOff) != 0,
            fixedTimeline);
        if (delta != 0) {
            fraction_ = 0.0;
        }
    }

    void clearPitchEffects() {
        auto removeDSP = fn<int (*)(void*, void*)>(addr::kFmodRemoveDSP);
        auto releaseDSP = fn<int (*)(void*)>(addr::kFmodDspRelease);
        for (auto& kv : pitchEffects_) {
            if (kv.second.first) {
                removeDSP(kv.first, kv.second.first);
                releaseDSP(kv.second.first);
            }
            if (kv.second.second) {
                removeDSP(kv.first, kv.second.second);
                releaseDSP(kv.second.second);
            }
        }
        pitchEffects_.clear();
    }

    int correctPitchDSP(void* channel, float ratio, bool preserve) {
        const bool active = preserve && std::abs(ratio - 1.0f) > 0.001f;
        auto it = pitchEffects_.find(channel);
        if (active && it == pitchEffects_.end()) {
            auto getSystem = fn<int (*)(void*, void**)>(addr::kFmodGetSystemObject);
            auto createDSP = fn<int (*)(void*, int, void**)>(addr::kFmodCreateDSPByType);
            auto addDSP = fn<int (*)(void*, int, void*)>(addr::kFmodAddDSP);
            auto removeDSP = fn<int (*)(void*, void*)>(addr::kFmodRemoveDSP);
            auto releaseDSP = fn<int (*)(void*)>(addr::kFmodDspRelease);
            auto setInt = fn<int (*)(void*, int, int)>(addr::kFmodDspSetParamInt);

            void* system = nullptr;
            PitchPair pair{};
            int r = getSystem(channel, &system);
            if (r == 0 && system) r = createDSP(system, 13 /* FMOD_DSP_TYPE_PITCHSHIFT */, &pair.first);
            if (r == 0 && system) r = createDSP(system, 13 /* FMOD_DSP_TYPE_PITCHSHIFT */, &pair.second);
            if (r == 0) {
                setInt(pair.first, 1 /* FFT_SIZE */, 2048);
                setInt(pair.second, 1 /* FFT_SIZE */, 2048);
                r = addDSP(channel, 0, pair.first);
            }
            if (r == 0) {
                r = addDSP(channel, 0, pair.second);
            }
            if (r != 0) {
                if (pair.first) { removeDSP(channel, pair.first); releaseDSP(pair.first); }
                if (pair.second) { removeDSP(channel, pair.second); releaseDSP(pair.second); }
                lastFmodError.store(r, std::memory_order_relaxed);
                return r;
            }
            it = pitchEffects_.emplace(channel, pair).first;
        }
        if (it != pitchEffects_.end()) {
            auto setFloat = fn<int (*)(void*, int, float)>(addr::kFmodDspSetParamFloat);
            auto setBypass = fn<int (*)(void*, bool)>(addr::kFmodDspSetBypass);
            const float inv = 1.0f / std::max(0.25f, ratio);
            const float first = std::clamp(inv, 0.5f, 2.0f);
            const float second = std::clamp(inv / first, 0.5f, 2.0f);
            int r = setFloat(it->second.first, 0 /* PITCH */, first);
            r |= setFloat(it->second.second, 0 /* PITCH */, second);
            r |= setBypass(it->second.first, !active);
            r |= setBypass(it->second.second, !active || std::abs(second - 1.0f) < 0.0005f);
            lastFmodError.store(r, std::memory_order_relaxed);
            return r;
        }
        return 0;
    }

    void applyMusicPitch(float ratio) {
        const int64_t now = monotonicNs();
        const bool preserve = config.preservePitch.load();
        const bool changed = (std::abs(ratio - refreshedRatio_) > 0.0005f) || (preserve != refreshedPreservePitch_);
        if (!changed && lastPitchRefreshNs_ != 0 && (now - lastPitchRefreshNs_) < 250000000LL) {
            return;
        }
        lastPitchRefreshNs_ = now;
        refreshedRatio_ = ratio;
        refreshedPreservePitch_ = preserve;

        void* provider = audioProvider();
        if (!provider) return;
        auto* begin = at<uintptr_t*>(provider, addr::kProviderChannelsBeginOff);
        auto* end = at<uintptr_t*>(provider, addr::kProviderChannelsEndOff);
        if (!begin || end < begin || (end - begin) > 128) return;

        auto getSound = fn<int (*)(void*, void**)>(addr::kFmodGetCurrentSound);
        auto setPitch = fn<int (*)(void*, float)>(addr::kFmodSetPitch);
        auto getPitch = fn<int (*)(void*, float*)>(addr::kFmodGetPitch);

        for (auto* p = begin; p < end; p += 2) {
            if (!p[1]) continue;
            void* ch = reinterpret_cast<void*>(p[1]);
            void* snd = nullptr;
            if (getSound(ch, &snd) != 0 || !snd) {
                appliedPitches_.erase(ch);
                continue;
            }
            auto prev = appliedPitches_.find(ch);
            bool dirty = (prev == appliedPitches_.end()) ||
                         (prev->second.sound != snd) ||
                         (std::abs(prev->second.pitch - ratio) > 0.0005f) ||
                         (prev->second.preservePitch != preserve);
            if (!dirty) {
                float actual = 0.0f;
                dirty = (getPitch(ch, &actual) != 0) || (std::abs(actual - ratio) > 0.001f);
            }
            if (dirty) {
                int r = setPitch(ch, ratio);
                int r2 = correctPitchDSP(ch, ratio, preserve);
                if (r == 0 && r2 == 0) {
                    appliedPitches_[ch] = {snd, ratio, preserve};
                } else {
                    lastFmodError.store(r != 0 ? r : r2, std::memory_order_relaxed);
                }
            }
        }
    }

    bool queryMusicPositionMs(uint32_t& outMs) const {
        void* provider = audioProvider();
        if (!provider) return false;
        auto* begin = at<uintptr_t*>(provider, addr::kProviderChannelsBeginOff);
        auto* end = at<uintptr_t*>(provider, addr::kProviderChannelsEndOff);
        if (!begin || end < begin || (end - begin) < 2 || (end - begin) > 128 || !begin[1]) return false;
        auto getPos = fn<int (*)(void*, uint32_t*, uint32_t)>(addr::kFmodGetPosition);
        return getPos(reinterpret_cast<void*>(begin[1]), &outMs, 1 /* FMOD_TIMEUNIT_MS */) == 0;
    }

    void pauseMusic(bool paused) {
        void* provider = audioProvider();
        if (!provider) return;
        auto* begin = at<uintptr_t*>(provider, addr::kProviderChannelsBeginOff);
        auto* end = at<uintptr_t*>(provider, addr::kProviderChannelsEndOff);
        if (!begin || end < begin || (end - begin) > 128) return;
        auto setPaused = fn<int (*)(void*, bool)>(addr::kFmodSetPaused);
        for (auto* p = begin; p < end; p += 2) {
            if (p[1]) {
                setPaused(reinterpret_cast<void*>(p[1]), paused);
            }
        }
    }

    bool seekMusic(void* clock, int32_t targetChartMs) {
        void* provider = audioProvider();
        if (!provider || !clock) return false;
        auto* begin = at<uintptr_t*>(provider, addr::kProviderChannelsBeginOff);
        auto* end = at<uintptr_t*>(provider, addr::kProviderChannelsEndOff);
        if (!begin || (end - begin) < 2 || (end - begin) > 128 || !begin[1]) return false;
        const int32_t audioMs = std::max<int32_t>(0, targetChartMs - at<int32_t>(clock, addr::kClockAudioOriginOff));
        auto setPos = fn<int (*)(void*, uint32_t, uint32_t)>(addr::kFmodSetPosition);
        const int r = setPos(reinterpret_cast<void*>(begin[1]), static_cast<uint32_t>(audioMs), 1 /* FMOD_TIMEUNIT_MS */);
        lastFmodError.store(r, std::memory_order_relaxed);
        return r == 0;
    }

    // Silently marks all playable notes/ticks strictly before targetMs as already handled
    // so jumping straight to point A never causes spurious LOSTs or phantom holds.
    void pruneNotesBefore(void* model, int32_t targetMs) {
        auto* groups = at<void**>(model, addr::kModelNoteBucketsBeginOff);
        auto* groupsEnd = at<void**>(model, addr::kModelNoteBucketsEndOff);
        if (!groups || groupsEnd < groups || (groupsEnd - groups) > 4096) return;

        std::unordered_set<void*> visitedNotes;
        const uintptr_t arcVt = static_cast<uintptr_t>(slide_) + addr::kVtableLogicArcNote;
        const uintptr_t holdVt = static_cast<uintptr_t>(slide_) + addr::kVtableLogicHoldNote;
        const uintptr_t camVt = static_cast<uintptr_t>(slide_) + addr::kVtableLogicCameraControl;
        const uintptr_t scVt = static_cast<uintptr_t>(slide_) + addr::kVtableLogicSceneControl;

        for (auto* g = groups; g < groupsEnd; ++g) {
            if (!*g) continue;
            std::vector<void*> stack;
            void* root = at<void*>(*g, 8);
            if (root) stack.push_back(root);
            size_t safety = 0;
            while (!stack.empty() && ++safety < 100000) {
                void* node = stack.back();
                stack.pop_back();
                if (void* left = at<void*>(node, 0)) stack.push_back(left);
                if (void* right = at<void*>(node, 8)) stack.push_back(right);
                auto* notes = at<void**>(node, 0x28);
                auto* notesEnd = at<void**>(node, 0x30);
                if (!notes || notesEnd < notes || (notesEnd - notes) > 65536) continue;
                for (auto* it = notes; it < notesEnd; ++it) {
                    void* note = *it;
                    if (!note || !visitedNotes.insert(note).second) continue;
                    const uintptr_t vt = reinterpret_cast<uintptr_t>(at<void*>(note, 0));
                    if (vt == camVt || vt == scVt) continue;

                    const int32_t endMs = at<int32_t>(note, 0x1c);
                    if (endMs < targetMs) {
                        at<uint8_t>(note, 0x0c) = 1; // judged
                        continue;
                    }
                    if (vt == arcVt) {
                        auto* taps = at<void**>(note, 0x120);
                        auto* tapsEnd = at<void**>(note, 0x128);
                        if (taps && tapsEnd >= taps && (tapsEnd - taps) < 65536) {
                            for (auto* tp = taps; tp < tapsEnd; ++tp) {
                                if (*tp && at<int32_t>(*tp, 0x18) < targetMs) {
                                    at<uint8_t>(*tp, 0x0c) = 1;
                                }
                            }
                        }
                    }
                    if (vt == arcVt || vt == holdVt) {
                        auto* ticks = at<uint8_t*>(note, 0x78);
                        auto* ticksEnd = at<uint8_t*>(note, 0x80);
                        if (ticks && ticksEnd >= ticks && (ticksEnd - ticks) < 1200000) {
                            for (auto* tk = ticks; tk < ticksEnd; tk += 12) {
                                if (at<int32_t>(tk, 0) < targetMs) {
                                    at<uint8_t>(tk, 8) |= 1;
                                }
                            }
                        }
                    }
                }
            }
        }
    }
};

} // namespace arc_practice
