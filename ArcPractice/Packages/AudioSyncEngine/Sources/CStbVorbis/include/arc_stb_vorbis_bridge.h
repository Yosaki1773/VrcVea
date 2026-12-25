#ifndef ARC_STB_VORBIS_BRIDGE_H
#define ARC_STB_VORBIS_BRIDGE_H

#include <stdint.h>

#ifdef __cplusplus
extern "C" {
#endif

typedef struct ArcVorbisStream ArcVorbisStream;

typedef struct {
    int32_t channels;
    int32_t sample_rate;
    int64_t total_frames;
} ArcVorbisInfo;

/// Opens an Ogg Vorbis file from disk for streaming float PCM decoding.
/// Returns NULL on failure and writes a non-zero stb_vorbis error code into `out_error` (if non-NULL).
ArcVorbisStream *arc_vorbis_open_file(
    const char *path,
    ArcVorbisInfo *out_info,
    int32_t *out_error
);

/// Reads up to `max_frames` per channel into non-interleaved planar float buffers (`channel_buffers[0..channels-1]`).
/// Returns the number of frames decoded per channel, or 0 at end-of-stream.
int32_t arc_vorbis_read_float_planar(
    ArcVorbisStream *stream,
    int32_t channels,
    float **channel_buffers,
    int32_t max_frames
);

/// Reads up to `max_floats` interleaved float samples (`max_frames * channels`).
/// Returns the number of frames decoded per channel, or 0 at end-of-stream.
int32_t arc_vorbis_read_float_interleaved(
    ArcVorbisStream *stream,
    int32_t channels,
    float *buffer,
    int32_t max_floats
);

/// Closes the decoder stream and frees all associated memory. Safe to call with NULL.
void arc_vorbis_close(ArcVorbisStream *stream);

#ifdef __cplusplus
}
#endif

#endif /* ARC_STB_VORBIS_BRIDGE_H */
