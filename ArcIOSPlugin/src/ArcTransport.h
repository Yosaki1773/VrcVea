#pragma once
// ArcTransport.h - Rate-aware offset calibration, 3-second wall-clock lead-in, and smooth audio sync.
// Adapted from Arcaea-practice-main (transport.h & playback_sync.h) for iOS 6.0.0.

#include <algorithm>
#include <cmath>
#include <cstdint>
#include <limits>

namespace arc_practice {

constexpr int32_t kNoSeek = std::numeric_limits<int32_t>::min();

// AFF AudioOffset is in chart time; device calibration is in real elapsed time.
// Native GameClock stores their sum at +0x30. Scale only the device part when
// playback speed changes so judgment timing stays calibrated at every speed.
struct OffsetCalibration {
    int32_t chart = 0;
    int32_t device = 0;
    int32_t applied = 0;

    void capture(int32_t combined, int32_t aff, int32_t configuredDevice) {
        chart = aff;
        device = configuredDevice;
        applied = combined;
    }

    void setConfiguredDevice(int32_t original) {
        device = original;
    }

    int32_t combinedAt(float rate) const {
        return chart + static_cast<int32_t>(std::lround(static_cast<double>(device) * rate));
    }

    int32_t apply(float rate,
                  int32_t& combined,
                  int32_t& audioOrigin,
                  int32_t& compensation,
                  int32_t& pausedTime,
                  bool started,
                  bool paused,
                  bool fixedTimeline) {
        const int32_t wanted = combinedAt(rate);
        const int32_t delta = wanted - applied;
        combined = wanted;
        applied = wanted;
        if (started && delta != 0) {
            audioOrigin -= delta;
            if (!fixedTimeline) {
                compensation += delta;
                if (paused) {
                    pausedTime -= delta;
                }
            }
        }
        return delta;
    }
};

inline int32_t ComputeLeadStartMs(int32_t aMs, float speed, bool useLeadIn) {
    if (!useLeadIn) {
        return aMs;
    }
    const int32_t lead = aMs - static_cast<int32_t>(std::lround(3000.0 * static_cast<double>(speed)));
    return std::max<int32_t>(-3000, lead);
}

struct LeadIn {
    bool active = false;
    int32_t startMs = 0;
    int32_t endMs = 0;
    int64_t lastNs = 0;
    int64_t elapsedNs = 0;

    void begin(int32_t fromMs, int32_t toMs, int64_t nowNs) {
        startMs = fromMs;
        endMs = toMs;
        lastNs = nowNs;
        elapsedNs = 0;
        active = true;
    }

    void reset() {
        active = false;
        elapsedNs = 0;
    }

    int32_t sample(int64_t nowNs, bool paused) {
        if (!active) return endMs;
        if (!paused) {
            elapsedNs += std::max<int64_t>(0, nowNs - lastNs);
        }
        lastNs = nowNs;
        const double frac = std::min(1.0, static_cast<double>(elapsedNs) / 3000000000.0);
        const int32_t cur = startMs + static_cast<int32_t>(std::lround(static_cast<double>(endMs - startMs) * frac));
        if (elapsedNs >= 3000000000LL) {
            active = false;
        }
        return cur;
    }

    int32_t remainingMs() const {
        if (!active) return 0;
        return static_cast<int32_t>(std::max<int64_t>(0, 3000000000LL - elapsedNs) / 1000000LL);
    }
};

// Smoothly slews render clock toward FMOD audio position without stepped 120Hz jitter.
struct SmoothAudioSync {
    static constexpr int32_t kPollMs = 32;
    static constexpr int32_t kWindowMs = 3000;

    bool started = false;
    int32_t began = 0;
    int32_t nextSample = 0;
    int32_t lastFrame = 0;
    double pending = 0.0;
    double remainder = 0.0;
    uint32_t samples = 0;

    void reset() { *this = SmoothAudioSync{}; }

    bool due(int32_t wallMs) {
        if (!started || wallMs < lastFrame) {
            reset();
            started = true;
            began = lastFrame = nextSample = wallMs;
        }
        return !expired(wallMs) && wallMs >= nextSample;
    }

    bool expired(int32_t wallMs) const {
        return started && (static_cast<int64_t>(wallMs) - began >= kWindowMs);
    }

    void observe(int32_t wallMs, int64_t musicMs, int32_t chartMs, float rate, bool available) {
        nextSample = wallMs + kPollMs;
        ++samples;
        const double error = static_cast<double>(musicMs) - static_cast<double>(chartMs);
        if (!available || std::abs(error) > std::max(120.0, 250.0 * rate)) {
            pending = 0.0;
            return;
        }
        const double margin = 24.0 * rate;
        pending = error - std::clamp(error, -margin, margin);
    }

    int32_t advance(int32_t wallMs, float rate) {
        const double elapsed = static_cast<double>(std::clamp<int64_t>(static_cast<int64_t>(wallMs) - lastFrame, 0, 50));
        lastFrame = wallMs;
        const double limit = elapsed * rate * 0.08;
        const double step = std::clamp(pending, -limit, limit);
        pending -= step;
        remainder += step;
        const int32_t correction = static_cast<int32_t>(remainder);
        remainder -= correction;
        return correction;
    }
};

} // namespace arc_practice
