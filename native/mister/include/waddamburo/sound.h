#ifndef WADDAMBURO_SOUND_H
#define WADDAMBURO_SOUND_H

/* The MiSTer's sound (/dev/MrAudio, 16-bit stereo at 48 kHz) from a native thread. Each sound is a
 * stream of its own, queued ahead, or a direct voice (drum hits); both start at the next chunk. A pause of every
 * managed thread (a garbage collection) is not heard as long as the streams' queues last.
 *
 * Every call may come from any thread. */

#include <stdint.h>

#if defined(__GNUC__)
#define WADDAMBURO_SOUND_API __attribute__((visibility("default")))
#else
#define WADDAMBURO_SOUND_API
#endif

#ifdef __cplusplus
extern "C" {
#endif

typedef struct waddamburo_sound waddamburo_sound;

/* Opens the device and starts the thread; NULL without the device. device_frames: how much the thread keeps queued in
 * the device itself, the delay of a direct voice. gone (may be NULL): not 0 once the core that plays the device is no
 * longer loaded; nothing is written then, and the queues run down by the clock. */
WADDAMBURO_SOUND_API waddamburo_sound *waddamburo_sound_open(const char *path, int32_t device_frames, int32_t (*gone)(void));
WADDAMBURO_SOUND_API void waddamburo_sound_close(waddamburo_sound *sound);

/* A stream, bound and at gain 1; -1 when there is no room for another. */
WADDAMBURO_SOUND_API int32_t waddamburo_sound_stream(waddamburo_sound *sound);
/* Ends the stream with whatever it still holds; its number may come back for another. */
WADDAMBURO_SOUND_API void waddamburo_sound_free(waddamburo_sound *sound, int32_t stream);
/* Queues a copy of interleaved stereo frames; the frames taken (0 without memory for them). */
WADDAMBURO_SOUND_API int32_t waddamburo_sound_put(waddamburo_sound *sound, int32_t stream, const float *samples, int32_t frames);
/* The same for 16-bit samples, each times scale. */
WADDAMBURO_SOUND_API int32_t waddamburo_sound_put_pcm(waddamburo_sound *sound, int32_t stream, const int16_t *samples, int32_t frames, float scale);
/* The stream's frames not heard yet, those the device has still to play included. */
WADDAMBURO_SOUND_API int32_t waddamburo_sound_queued(waddamburo_sound *sound, int32_t stream);
/* Reached over the next chunk, for what is queued too. */
WADDAMBURO_SOUND_API void waddamburo_sound_gain(waddamburo_sound *sound, int32_t stream, float gain);
/* An unbound stream (bound 0) keeps its queue and goes on from there. */
WADDAMBURO_SOUND_API void waddamburo_sound_bind(waddamburo_sound *sound, int32_t stream, int32_t bound);

/* A direct voice with a copy of its sound; -1 when there is no room for another. */
WADDAMBURO_SOUND_API int32_t waddamburo_sound_voice(waddamburo_sound *sound, const float *samples, int32_t frames);
/* Starts the voice's sound over whatever of it still sounds. */
WADDAMBURO_SOUND_API void waddamburo_sound_play(waddamburo_sound *sound, int32_t voice, float gain);
/* Ends the voice's sound, fading out over fade_frames (0: at once). */
WADDAMBURO_SOUND_API void waddamburo_sound_stop(waddamburo_sound *sound, int32_t voice, int32_t fade_frames);
WADDAMBURO_SOUND_API int32_t waddamburo_sound_playing(waddamburo_sound *sound, int32_t voice);

/* The thread's arithmetic, for the tests: dst += src * gain (the gain moving by step each frame), and floats to 16 bits,
 * rounded and saturated. */
WADDAMBURO_SOUND_API void waddamburo_sound_mix(float *dst, const int16_t *src, int32_t frames, float gain, float step);
WADDAMBURO_SOUND_API void waddamburo_sound_mix_float(float *dst, const float *src, int32_t frames, float gain, float step);
WADDAMBURO_SOUND_API void waddamburo_sound_convert(int16_t *dst, const float *src, int32_t samples);

#ifdef __cplusplus
}
#endif

#endif
