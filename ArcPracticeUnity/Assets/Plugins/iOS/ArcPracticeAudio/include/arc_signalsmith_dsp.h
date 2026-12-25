#ifndef ARC_SIGNALSMITH_DSP_H
#define ARC_SIGNALSMITH_DSP_H

#include <stdint.h>

#if defined(_WIN32)
#define ARC_DSP_EXPORT __declspec(dllexport)
#else
#define ARC_DSP_EXPORT __attribute__((visibility("default")))
#endif

#ifdef __cplusplus
extern "C" {
#endif

/// Streaming input callback providing up to `max_frames` interleaved Float32 samples (`max_frames * channels`).
/// Returns the number of frames read (`0` on EOF, negative on error).
typedef int32_t (*ArcAudioReadCallback)(
    void *context,
    float *interleaved_out,
    int32_t max_frames
);

/// Streaming output callback receiving `frame_count` interleaved Float32 samples (`frame_count * channels`).
/// Returns `0` on success, non-zero to abort rendering (e.g. cancellation or disk full).
typedef int32_t (*ArcAudioWriteCallback)(
    void *context,
    const float *interleaved_in,
    int32_t frame_count
);

/// Renders speed-shifted Float32 audio (`rate` in `0.25 ... 2.00`):
/// - `preserve_pitch != 0`: Double-precision Signalsmith Stretch 1.3.2 polyphonic spectral processor,
///   using a two-stage cascade (`rate * 2.0` -> `0.50`) below `0.50x` to prevent extreme-stretch phase
///   randomization, plus `outputSeek` + `flush` for zero-latency exact frame length.
/// - `preserve_pitch == 0`: 64-tap Blackman-windowed Sinc anti-aliased Varispeed fractional resampler.
///
/// Writes total emitted output frames to `out_emitted_frames` (if non-NULL).
/// Returns `0` on success, negative error code on failure.
ARC_DSP_EXPORT int32_t arc_signalsmith_render_stream(
    int32_t sample_rate,
    int32_t channels,
    double playback_rate,
    int32_t preserve_pitch,
    ArcAudioReadCallback read_cb,
    ArcAudioWriteCallback write_cb,
    void *callback_context,
    int64_t *out_emitted_frames
);

/// Zero-callback iOS-friendly pipeline: decodes an Ogg Vorbis file via stb_vorbis,
/// applies Signalsmith Stretch 1.3.2 (or 64-tap Blackman Sinc when preserve_pitch == 0,
/// or lossless passthrough when rate == 1.0), and writes a 32-bit IEEE Float WAV file.
ARC_DSP_EXPORT int32_t arc_audio_render_ogg_to_float_wav(
    const char *ogg_path,
    const char *wav_out_path,
    double playback_rate,
    int32_t preserve_pitch,
    int32_t *out_sample_rate,
    int32_t *out_channels,
    int64_t *out_emitted_frames
);

/// Extracts `bucket_count` real peak-amplitude waveform buckets (0..1) directly from an Ogg Vorbis file,
/// aligned by `audio_offset_ms` into `[0, chart_duration_ms]`.
ARC_DSP_EXPORT int32_t arc_audio_extract_waveform_ogg(
    const char *ogg_path,
    int32_t audio_offset_ms,
    double chart_duration_ms,
    int32_t bucket_count,
    float *out_peaks
);

#ifdef __cplusplus
}
#endif

#endif /* ARC_SIGNALSMITH_DSP_H */
