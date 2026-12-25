#include "include/arc_signalsmith_dsp.h"
#include "signalsmith-stretch.h"

#include <algorithm>
#include <cmath>
#include <cstdint>
#include <stdexcept>
#include <vector>

namespace {

constexpr int32_t kBlockFrames = 4096;
constexpr double kPi = 3.14159265358979323846;

struct InterleavedChannelView {
    float *samples;
    int channels;

    struct ChannelProxy {
        float *base;
        int stride;
        float &operator[](int index) { return base[static_cast<size_t>(index) * stride]; }
    };

    ChannelProxy operator[](int ch) {
        return ChannelProxy{samples + ch, channels};
    }
};

template <typename EmitFn>
class SpectralStretchStage {
public:
    SpectralStretchStage(int sampleRate, int channels, double speed, EmitFn emit)
        : channels_(channels), rate_(speed), emit_(emit) {
        engine_.presetDefault(channels, static_cast<double>(sampleRate));
        seekFrames_ = engine_.outputSeekLength(speed);
        initialBuffer_.reserve(static_cast<size_t>(std::max(1, seekFrames_)) * channels);
        size_t maxOutFrames = static_cast<size_t>(std::ceil(kBlockFrames / 0.25)) + 8;
        outputBuffer_.resize(maxOutFrames * channels, 0.0f);
    }

    int32_t push(const float *input, int32_t frameCount) {
        if (totalInputFrames_ < static_cast<uint64_t>(seekFrames_)) {
            int32_t needed = seekFrames_ - static_cast<int32_t>(totalInputFrames_);
            int32_t take = std::min(frameCount, needed);
            initialBuffer_.insert(
                initialBuffer_.end(),
                input,
                input + static_cast<size_t>(take) * channels_
            );
            totalInputFrames_ += static_cast<uint64_t>(take);
            input += static_cast<size_t>(take) * channels_;
            frameCount -= take;
            if (totalInputFrames_ < static_cast<uint64_t>(seekFrames_)) {
                return 0;
            }
            engine_.outputSeek(InterleavedChannelView{initialBuffer_.data(), channels_}, seekFrames_);
        }

        while (frameCount > 0) {
            int32_t chunk = std::min(frameCount, kBlockFrames);
            totalInputFrames_ += static_cast<uint64_t>(chunk);
            uint64_t targetEmitted = static_cast<uint64_t>(
                std::llround(static_cast<double>(totalInputFrames_ - static_cast<uint64_t>(seekFrames_)) / rate_)
            );
            int32_t outFrames = static_cast<int32_t>(targetEmitted - emittedFrames_);
            if (static_cast<size_t>(outFrames) * channels_ > outputBuffer_.size()) {
                outputBuffer_.resize(static_cast<size_t>(outFrames) * channels_);
            }
            engine_.process(
                InterleavedChannelView{const_cast<float *>(input), channels_},
                chunk,
                InterleavedChannelView{outputBuffer_.data(), channels_},
                outFrames
            );
            int32_t status = flushChunk(outFrames);
            if (status != 0) return status;
            input += static_cast<size_t>(chunk) * channels_;
            frameCount -= chunk;
        }
        return 0;
    }

    int32_t finish(int64_t *outTotalEmitted) {
        if (totalInputFrames_ < static_cast<uint64_t>(seekFrames_)) {
            initialBuffer_.resize(static_cast<size_t>(seekFrames_) * channels_, 0.0f);
            engine_.outputSeek(InterleavedChannelView{initialBuffer_.data(), channels_}, seekFrames_);
        }
        uint64_t expectedTotal = static_cast<uint64_t>(std::llround(static_cast<double>(totalInputFrames_) / rate_));
        int32_t tailFrames = expectedTotal > emittedFrames_
            ? static_cast<int32_t>(expectedTotal - emittedFrames_)
            : 0;
        if (tailFrames > 0) {
            outputBuffer_.resize(static_cast<size_t>(tailFrames) * channels_, 0.0f);
            engine_.flush(InterleavedChannelView{outputBuffer_.data(), channels_}, tailFrames, rate_);
            int32_t status = flushChunk(tailFrames);
            if (status != 0) return status;
        }
        if (outTotalEmitted != nullptr) {
            *outTotalEmitted = static_cast<int64_t>(emittedFrames_);
        }
        return 0;
    }

private:
    int32_t flushChunk(int32_t frames) {
        if (frames <= 0) return 0;
        size_t sampleCount = static_cast<size_t>(frames) * channels_;
        for (size_t i = 0; i < sampleCount; ++i) {
            if (!std::isfinite(outputBuffer_[i])) {
                return -10; // Non-finite sample guard
            }
        }
        int32_t status = emit_(outputBuffer_.data(), frames);
        if (status != 0) return status;
        emittedFrames_ += static_cast<uint64_t>(frames);
        return 0;
    }

    signalsmith::stretch::SignalsmithStretch<double> engine_{0};
    int channels_;
    int seekFrames_ = 0;
    double rate_;
    EmitFn emit_;
    std::vector<float> initialBuffer_;
    std::vector<float> outputBuffer_;
    uint64_t totalInputFrames_ = 0;
    uint64_t emittedFrames_ = 0;
};

/// 64-tap Blackman-windowed Sinc anti-aliased Varispeed resampler (`preserve_pitch == 0`).
int32_t renderVarispeedSinc(
    int32_t channels,
    double rate,
    ArcAudioReadCallback readCb,
    ArcAudioWriteCallback writeCb,
    void *ctx,
    int64_t *outEmittedFrames
) {
    constexpr int kHalfTaps = 32; // 64 taps total
    // Anti-aliasing low-pass cutoff normalized to Nyquist (0.5 cycles/sample)
    const double cutoff = (rate > 1.0) ? std::min(0.485, 0.485 / rate) : 0.485;

    std::vector<float> ringHistory;
    int64_t historyStartFrame = 0;
    int64_t totalReadFrames = 0;
    bool eofReached = false;

    std::vector<float> readChunk(static_cast<size_t>(kBlockFrames) * channels);
    std::vector<float> outChunk(static_cast<size_t>(kBlockFrames) * channels);
    int32_t outBuffered = 0;
    int64_t emitted = 0;

    auto ensureInputThrough = [&](int64_t targetSourceFrame) -> int32_t {
        while (!eofReached && totalReadFrames <= targetSourceFrame) {
            int32_t got = readCb(ctx, readChunk.data(), kBlockFrames);
            if (got < 0) return -3;
            if (got == 0) {
                eofReached = true;
                break;
            }
            ringHistory.insert(
                ringHistory.end(),
                readChunk.data(),
                readChunk.data() + static_cast<size_t>(got) * channels
            );
            totalReadFrames += got;
        }
        return 0;
    };

    int64_t outIndex = 0;
    while (true) {
        double srcPos = static_cast<double>(outIndex) * rate;
        int64_t center = static_cast<int64_t>(std::floor(srcPos));
        int32_t status = ensureInputThrough(center + kHalfTaps + 2);
        if (status != 0) return status;

        if (eofReached) {
            int64_t expectedOut = static_cast<int64_t>(std::llround(static_cast<double>(totalReadFrames) / rate));
            if (outIndex >= expectedOut) {
                break;
            }
        }

        double frac = srcPos - static_cast<double>(center);
        double weightSum = 0.0;
        double accum[8] = {0.0};

        for (int tap = -kHalfTaps + 1; tap <= kHalfTaps; ++tap) {
            double x = static_cast<double>(tap) - frac;
            // Blackman window over [-kHalfTaps, +kHalfTaps]
            double wPos = (x + kHalfTaps) / (2.0 * kHalfTaps);
            if (wPos <= 0.0 || wPos >= 1.0) continue;
            double window = 0.42 - 0.5 * std::cos(2.0 * kPi * wPos) + 0.08 * std::cos(4.0 * kPi * wPos);
            double sincArg = 2.0 * cutoff * x;
            double sinc = (std::abs(sincArg) < 1e-9)
                ? 1.0
                : std::sin(kPi * sincArg) / (kPi * sincArg);
            double coeff = 2.0 * cutoff * sinc * window;
            weightSum += coeff;

            int64_t sampleIdx = std::clamp<int64_t>(center + tap, 0, std::max<int64_t>(0, totalReadFrames - 1));
            int64_t relIdx = sampleIdx - historyStartFrame;
            if (totalReadFrames > 0 && relIdx >= 0 && static_cast<size_t>((relIdx + 1) * channels) <= ringHistory.size()) {
                const float *framePtr = ringHistory.data() + static_cast<size_t>(relIdx) * channels;
                for (int c = 0; c < channels; ++c) {
                    accum[c] += static_cast<double>(framePtr[c]) * coeff;
                }
            }
        }

        double invWeight = (std::abs(weightSum) > 1e-9) ? (1.0 / weightSum) : 1.0;
        float *dst = outChunk.data() + static_cast<size_t>(outBuffered) * channels;
        for (int c = 0; c < channels; ++c) {
            float v = static_cast<float>(accum[c] * invWeight);
            dst[c] = std::isfinite(v) ? v : 0.0f;
        }

        ++outBuffered;
        ++outIndex;

        if (outBuffered >= kBlockFrames) {
            int32_t wStatus = writeCb(ctx, outChunk.data(), outBuffered);
            if (wStatus != 0) return -4;
            emitted += outBuffered;
            outBuffered = 0;

            // Discard old history safely behind `center - kHalfTaps - 4`
            int64_t keepFrom = std::max<int64_t>(historyStartFrame, center - kHalfTaps - 4);
            int64_t dropFrames = keepFrom - historyStartFrame;
            if (dropFrames >= kBlockFrames) {
                ringHistory.erase(
                    ringHistory.begin(),
                    ringHistory.begin() + static_cast<size_t>(dropFrames) * channels
                );
                historyStartFrame = keepFrom;
            }
        }
    }

    if (outBuffered > 0) {
        int32_t wStatus = writeCb(ctx, outChunk.data(), outBuffered);
        if (wStatus != 0) return -4;
        emitted += outBuffered;
    }

    if (outEmittedFrames != nullptr) {
        *outEmittedFrames = emitted;
    }
    return 0;
}

} // namespace

extern "C" int32_t arc_signalsmith_render_stream(
    int32_t sample_rate,
    int32_t channels,
    double playback_rate,
    int32_t preserve_pitch,
    ArcAudioReadCallback read_cb,
    ArcAudioWriteCallback write_cb,
    void *callback_context,
    int64_t *out_emitted_frames
) {
    if (sample_rate < 8000 || sample_rate > 192000 || channels < 1 || channels > 8
        || !std::isfinite(playback_rate) || playback_rate < 0.25 || playback_rate > 2.0
        || read_cb == nullptr || write_cb == nullptr) {
        return -1;
    }

    try {
        if (preserve_pitch == 0) {
            return renderVarispeedSinc(channels, playback_rate, read_cb, write_cb, callback_context, out_emitted_frames);
        }

        std::vector<float> inputChunk(static_cast<size_t>(kBlockFrames) * channels);
        auto emitToCallback = [&](const float *samples, int32_t frames) -> int32_t {
            return write_cb(callback_context, samples, frames);
        };

        // Below 0.50x: cascade two stages (rate * 2.0 -> 0.50) to prevent phase randomization
        if (playback_rate < 0.50) {
            SpectralStretchStage<decltype(emitToCallback)> secondStage(sample_rate, channels, 0.50, emitToCallback);
            auto forwardToSecond = [&](const float *samples, int32_t frames) -> int32_t {
                return secondStage.push(samples, frames);
            };
            SpectralStretchStage<decltype(forwardToSecond)> firstStage(sample_rate, channels, playback_rate * 2.0, forwardToSecond);

            while (true) {
                int32_t got = read_cb(callback_context, inputChunk.data(), kBlockFrames);
                if (got < 0) return -3;
                if (got == 0) break;
                int32_t status = firstStage.push(inputChunk.data(), got);
                if (status != 0) return status;
            }
            int64_t stage1Frames = 0;
            int32_t st1 = firstStage.finish(&stage1Frames);
            if (st1 != 0) return st1;
            return secondStage.finish(out_emitted_frames);
        }

        SpectralStretchStage<decltype(emitToCallback)> singleStage(sample_rate, channels, playback_rate, emitToCallback);
        while (true) {
            int32_t got = read_cb(callback_context, inputChunk.data(), kBlockFrames);
            if (got < 0) return -3;
            if (got == 0) break;
            int32_t status = singleStage.push(inputChunk.data(), got);
            if (status != 0) return status;
        }
        return singleStage.finish(out_emitted_frames);
    } catch (...) {
        return -99;
    }
}
