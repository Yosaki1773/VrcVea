#define STB_VORBIS_HEADER_ONLY
#include "stb_vorbis.c"
#include "include/arc_stb_vorbis_bridge.h"

#include <stdlib.h>

struct ArcVorbisStream {
    stb_vorbis *handle;
};

ArcVorbisStream *arc_vorbis_open_file(
    const char *path,
    ArcVorbisInfo *out_info,
    int32_t *out_error
) {
    if (path == NULL) {
        if (out_error != NULL) {
            *out_error = -1;
        }
        return NULL;
    }

    int err = 0;
    stb_vorbis *v = stb_vorbis_open_filename(path, &err, NULL);
    if (v == NULL) {
        if (out_error != NULL) {
            *out_error = (int32_t)err;
        }
        return NULL;
    }

    ArcVorbisStream *stream = (ArcVorbisStream *)calloc(1, sizeof(ArcVorbisStream));
    if (stream == NULL) {
        stb_vorbis_close(v);
        if (out_error != NULL) {
            *out_error = -2;
        }
        return NULL;
    }

    stream->handle = v;

    if (out_info != NULL) {
        stb_vorbis_info info = stb_vorbis_get_info(v);
        out_info->channels = (int32_t)info.channels;
        out_info->sample_rate = (int32_t)info.sample_rate;
        out_info->total_frames = (int64_t)stb_vorbis_stream_length_in_samples64(v);
    }
    if (out_error != NULL) {
        *out_error = 0;
    }

    return stream;
}

int32_t arc_vorbis_read_float_planar(
    ArcVorbisStream *stream,
    int32_t channels,
    float **channel_buffers,
    int32_t max_frames
) {
    if (stream == NULL || stream->handle == NULL || channel_buffers == NULL || channels <= 0 || max_frames <= 0) {
        return 0;
    }
    return (int32_t)stb_vorbis_get_samples_float(stream->handle, (int)channels, channel_buffers, (int)max_frames);
}

int32_t arc_vorbis_read_float_interleaved(
    ArcVorbisStream *stream,
    int32_t channels,
    float *buffer,
    int32_t max_floats
) {
    if (stream == NULL || stream->handle == NULL || buffer == NULL || channels <= 0 || max_floats <= 0) {
        return 0;
    }
    return (int32_t)stb_vorbis_get_samples_float_interleaved(stream->handle, (int)channels, buffer, (int)max_floats);
}

void arc_vorbis_close(ArcVorbisStream *stream) {
    if (stream == NULL) {
        return;
    }
    if (stream->handle != NULL) {
        stb_vorbis_close(stream->handle);
        stream->handle = NULL;
    }
    free(stream);
}
