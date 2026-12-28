#define _GNU_SOURCE
#include "waddamburo/sound.h"

#include <errno.h>
#include <fcntl.h>
#include <math.h>
#include <pthread.h>
#include <sched.h>
#include <stdlib.h>
#include <string.h>
#include <sys/prctl.h>
#include <time.h>
#include <unistd.h>

#if defined(__ARM_NEON)
#include <arm_neon.h>
#endif

enum {
    RATE = 48000,
    CHUNK = 256,           /* frames written at a time: 5.3 ms */
    STREAMS = 128,
    RUN = 1 << 20,
    VOICES = 512,          /* sounds kept: the game holds on to every clip it has played */
    PLAYS = 48,            /* sounds of direct voices at once */
};

typedef struct {
    int16_t *samples;
    float scale; /* the samples are normalized: a clip may peak above 1 */
    int32_t frames;
} voice_t;

typedef struct {
    int32_t voice, at;
    float gain, step; /* step: a fade's change a frame, 0 without one */
    int32_t left;     /* a fade's frames left */
} play_t;

typedef struct block {
    struct block *next;
    int32_t frames, at;
    float scale;     /* of 16-bit samples; 0: they are floats */
    float samples[]; /* or the 16-bit ones */
} block_t;

typedef struct {
    int used, bound;
    float gain, now; /* asked for, and reached */
    block_t *first, *last;
    int32_t queued; /* frames the thread has not taken */
    /* The last chunk it had frames in, how many, and how many it had without a gap up to there. */
    uint32_t chunk;
    int32_t taken, run;
} stream_t;

struct waddamburo_sound {
    pthread_mutex_t gate;
    pthread_t thread;
    int stop;
    int fd;
    char path[64];
    int32_t (*gone)(void);
    int32_t device_frames;

    stream_t streams[STREAMS];
    block_t *done; /* taken whole: freed by the next call, not by the thread */
    voice_t voices[VOICES];
    int32_t voice_count;
    play_t plays[PLAYS];
    int32_t play_count;

    /* What a 48 kHz player would still hold at `clock`, set right by the device's own figure. */
    double held;
    struct timespec clock;
    /* Frames the thread may still write, topped up by the clock a little faster than they play: a device that reports
     * no queue whatever it is given cannot keep the thread busy. */
    double allowed;
    uint32_t written; /* chunks */
};

void waddamburo_sound_mix(float *dst, const int16_t *src, int32_t frames, float gain, float step)
{
    size_t i = 0;
    const size_t count = frames > 0 ? (size_t)frames : 0;
#if defined(__ARM_NEON)
    float32x4_t low = {gain, gain, gain + step, gain + step};
    float32x4_t high = vaddq_f32(low, vdupq_n_f32(2 * step));
    const float32x4_t on = vdupq_n_f32(4 * step);
    for (; i < (count & ~(size_t)3); i += 4) {
        const int16x8_t s = vld1q_s16(src + 2 * i);
        float32x4_t a = vld1q_f32(dst + 2 * i), b = vld1q_f32(dst + 2 * i + 4);
        a = vmlaq_f32(a, vcvtq_f32_s32(vmovl_s16(vget_low_s16(s))), low);
        b = vmlaq_f32(b, vcvtq_f32_s32(vmovl_s16(vget_high_s16(s))), high);
        vst1q_f32(dst + 2 * i, a);
        vst1q_f32(dst + 2 * i + 4, b);
        low = vaddq_f32(low, on);
        high = vaddq_f32(high, on);
    }
#endif
    for (; i < count; i++) {
        const float g = gain + step * (float)i;
        dst[2 * i] += (float)src[2 * i] * g;
        dst[2 * i + 1] += (float)src[2 * i + 1] * g;
    }
}

void waddamburo_sound_mix_float(float *dst, const float *src, int32_t frames, float gain, float step)
{
    size_t i = 0;
    const size_t count = frames > 0 ? (size_t)frames : 0;
#if defined(__ARM_NEON)
    float32x4_t low = {gain, gain, gain + step, gain + step};
    float32x4_t high = vaddq_f32(low, vdupq_n_f32(2 * step));
    const float32x4_t on = vdupq_n_f32(4 * step);
    for (; i < (count & ~(size_t)3); i += 4) {
        vst1q_f32(dst + 2 * i, vmlaq_f32(vld1q_f32(dst + 2 * i), vld1q_f32(src + 2 * i), low));
        vst1q_f32(dst + 2 * i + 4, vmlaq_f32(vld1q_f32(dst + 2 * i + 4), vld1q_f32(src + 2 * i + 4), high));
        low = vaddq_f32(low, on);
        high = vaddq_f32(high, on);
    }
#endif
    for (; i < count; i++) {
        const float g = gain + step * (float)i;
        dst[2 * i] += src[2 * i] * g;
        dst[2 * i + 1] += src[2 * i + 1] * g;
    }
}

void waddamburo_sound_convert(int16_t *dst, const float *src, int32_t samples)
{
    size_t i = 0;
    const size_t count = samples > 0 ? (size_t)samples : 0;
#if defined(__ARM_NEON)
    /* To 1.31 fixed point, which saturates at +-1, then rounded to its upper half. */
    for (; i < (count & ~(size_t)7); i += 8) {
        const int32x4_t a = vcvtq_n_s32_f32(vld1q_f32(src + i), 31), b = vcvtq_n_s32_f32(vld1q_f32(src + i + 4), 31);
        vst1q_s16(dst + i, vcombine_s16(vqrshrn_n_s32(a, 16), vqrshrn_n_s32(b, 16)));
    }
#endif
    for (; i < count; i++) {
        const float v = floorf(src[i] * 32768.0f + 0.5f);
        dst[i] = (int16_t)(v >= 32767.0f ? 32767.0f : v > -32768.0f ? v : -32768.0f);
    }
}

/* the gate held, all of these */

static double held_now(waddamburo_sound *s)
{
    struct timespec now;
    clock_gettime(CLOCK_MONOTONIC, &now);
    const double played = ((double)(now.tv_sec - s->clock.tv_sec) + (double)(now.tv_nsec - s->clock.tv_nsec) * 1e-9) * RATE;
    s->held = s->held > played ? s->held - played : 0;
    s->allowed = fmin(s->allowed + played * 1.01, s->device_frames + RATE / 4);
    s->clock = now;
    return s->held;
}

/* The stream's frames among the last `held` the device was given. */
static int32_t unheard(const waddamburo_sound *s, const stream_t *t, int32_t held)
{
    if (!t->run)
        return 0;
    const uint32_t since = s->written - 1 - t->chunk;
    if (since > RUN / CHUNK)
        return 0;
    const int32_t frames = held - (int32_t)since * CHUNK - (CHUNK - t->taken);
    return frames < 0 ? 0 : frames < t->run ? frames : t->run;
}

static void render_stream(waddamburo_sound *s, stream_t *t, float *mix)
{
    const float step = (t->gain - t->now) / CHUNK;
    int32_t count = 0;
    while (count < CHUNK && t->first) {
        block_t *b = t->first;
        const int32_t frames = b->frames - b->at < CHUNK - count ? b->frames - b->at : CHUNK - count;
        const float gain = t->now + step * (float)count;
        if (b->scale != 0)
            waddamburo_sound_mix(mix + 2 * count, (const int16_t *)(const void *)b->samples + 2 * b->at, frames, gain * b->scale, step * b->scale);
        else
            waddamburo_sound_mix_float(mix + 2 * count, b->samples + 2 * b->at, frames, gain, step);
        count += frames;
        b->at += frames;
        if (b->at < b->frames)
            break;
        t->first = b->next;
        if (!t->first)
            t->last = NULL;
        b->next = s->done;
        s->done = b;
    }
    t->now = t->gain;
    t->queued -= count;
    t->run = count + (t->run && t->taken == CHUNK && t->chunk == s->written - 1 ? t->run : 0);
    if (t->run > RUN)
        t->run = RUN;
    t->taken = count;
    t->chunk = s->written;
}

static void render(waddamburo_sound *s, float *mix)
{
    memset(mix, 0, 2 * CHUNK * sizeof(float));
    for (int32_t n = 0; n < STREAMS; n++)
        if (s->streams[n].used && s->streams[n].bound && s->streams[n].first)
            render_stream(s, &s->streams[n], mix);
    s->written++;

    int32_t kept = 0;
    for (int32_t n = 0; n < s->play_count; n++) {
        play_t p = s->plays[n];
        const voice_t *v = &s->voices[p.voice];
        int32_t frames = v->frames - p.at < CHUNK ? v->frames - p.at : CHUNK;
        if (p.step != 0 && p.left < frames)
            frames = p.left;
        waddamburo_sound_mix(mix, v->samples + 2 * p.at, frames, p.gain * v->scale, p.step * v->scale);
        p.at += frames;
        p.gain += p.step * (float)frames;
        p.left -= frames;
        if (p.at < v->frames && (p.step == 0 || p.left > 0))
            s->plays[kept++] = p;
    }
    s->play_count = kept;
}

/* The bytes the device has still to play, from its status line's "len:"; -1 without one. */
static long device_bytes(const char *path)
{
    char text[96];
    const int fd = open(path, O_RDONLY | O_CLOEXEC);
    if (fd < 0)
        return -1;
    const ssize_t n = read(fd, text, sizeof text - 1);
    close(fd);
    if (n <= 0)
        return -1;
    text[n] = 0;
    const char *len = strstr(text, "len:");
    return len ? strtol(len + 4, NULL, 10) : -1;
}

static int write_all(int fd, const void *data, size_t bytes)
{
    const char *at = data;
    while (bytes) {
        const ssize_t n = write(fd, at, bytes);
        if (n < 0 && errno == EINTR)
            continue;
        if (n <= 0)
            return 0;
        at += n;
        bytes -= (size_t)n;
    }
    return 1;
}

static void *run(void *argument)
{
    waddamburo_sound *s = argument;
    float mix[2 * CHUNK] __attribute__((aligned(16)));
    int16_t pcm[2 * CHUNK] __attribute__((aligned(16)));

    /* Pinedra's driver places SDL's audio thread, by this name, on the core with time to spare. */
    prctl(PR_SET_NAME, "SDLAudioMister", 0, 0, 0);
    const struct sched_param priority = {.sched_priority = 10};
    pthread_setschedparam(pthread_self(), SCHED_FIFO, &priority); /* refused without root: it runs as the others then */

    for (int failed = 0;;) {
        const int gone = failed || (s->gone && s->gone());
        const long bytes = gone ? -1 : device_bytes(s->path);

        pthread_mutex_lock(&s->gate);
        if (s->stop) {
            pthread_mutex_unlock(&s->gate);
            return NULL;
        }
        double held = held_now(s);
        /* A device holding a quarter second more than its player would have left is not being played. */
        if (bytes >= 0 && (double)(bytes / 4) <= held + RATE / 4)
            held = s->held = (double)(bytes / 4);
        const int due = held < s->device_frames && s->allowed >= CHUNK;
        if (due) {
            render(s, mix);
            s->held += CHUNK;
            s->allowed -= CHUNK;
        }
        pthread_mutex_unlock(&s->gate);

        if (due) {
            if (!gone) {
                waddamburo_sound_convert(pcm, mix, 2 * CHUNK);
                failed = !write_all(s->fd, pcm, sizeof pcm);
            }
            continue;
        }
        /* until the device is down to its share */
        long ns = (long)((held - s->device_frames) * (1e9 / RATE)) + 500000;
        ns = ns < 500000 ? 500000 : ns > 5000000 ? 5000000 : ns;
        nanosleep(&(struct timespec){0, ns}, NULL);
    }
}

waddamburo_sound *waddamburo_sound_open(const char *path, int32_t device_frames, int32_t (*gone)(void))
{
    waddamburo_sound *s = NULL;
    pthread_mutexattr_t inherit;
    const int fd = open(path, O_WRONLY | O_CLOEXEC);
    if (fd < 0)
        return NULL;
    if (strlen(path) >= sizeof s->path || !(s = calloc(1, sizeof *s)))
        goto failed;
    strcpy(s->path, path);
    s->fd = fd;
    s->gone = gone;
    s->device_frames = device_frames < CHUNK ? CHUNK : device_frames;
    clock_gettime(CLOCK_MONOTONIC, &s->clock);
    /* A core that has played nothing since it was loaded skips to the first write it sees, and only then reports a
     * queue that means something: silence first. */
    const int16_t silence[2 * 2 * CHUNK] = {0};
    if (!gone || !gone())
        (void)write_all(fd, silence, sizeof silence);
    s->held = 2 * CHUNK;
    s->written = 2;
    /* The thread runs above every other: one that holds the gate runs as it does while it waits. */
    pthread_mutexattr_init(&inherit);
    pthread_mutexattr_setprotocol(&inherit, PTHREAD_PRIO_INHERIT);
    pthread_mutex_init(&s->gate, &inherit);
    pthread_mutexattr_destroy(&inherit);
    if (!pthread_create(&s->thread, NULL, run, s))
        return s;
    pthread_mutex_destroy(&s->gate);
failed:
    free(s);
    close(fd);
    return NULL;
}

static void free_blocks(block_t *b)
{
    while (b) {
        block_t *next = b->next;
        free(b);
        b = next;
    }
}

void waddamburo_sound_close(waddamburo_sound *s)
{
    if (!s)
        return;
    pthread_mutex_lock(&s->gate);
    s->stop = 1;
    pthread_mutex_unlock(&s->gate);
    pthread_join(s->thread, NULL);
    close(s->fd);
    for (int32_t n = 0; n < s->voice_count; n++)
        free(s->voices[n].samples);
    for (int32_t n = 0; n < STREAMS; n++)
        free_blocks(s->streams[n].first);
    free_blocks(s->done);
    pthread_mutex_destroy(&s->gate);
    free(s);
}

/* the gate held */
static stream_t *stream_of(waddamburo_sound *s, int32_t stream)
{
    return stream >= 0 && stream < STREAMS && s->streams[stream].used ? &s->streams[stream] : NULL;
}

/* Lets go of the gate, then of the blocks played whole. */
static void unlock(waddamburo_sound *s)
{
    block_t *done = s->done;
    s->done = NULL;
    pthread_mutex_unlock(&s->gate);
    free_blocks(done);
}

int32_t waddamburo_sound_stream(waddamburo_sound *s)
{
    int32_t stream = 0;
    pthread_mutex_lock(&s->gate);
    while (stream < STREAMS && s->streams[stream].used)
        stream++;
    if (stream < STREAMS)
        s->streams[stream] = (stream_t){.used = 1, .bound = 1, .gain = 1, .now = 1};
    else
        stream = -1;
    unlock(s);
    return stream;
}

void waddamburo_sound_free(waddamburo_sound *s, int32_t stream)
{
    block_t *left = NULL;
    pthread_mutex_lock(&s->gate);
    stream_t *t = stream_of(s, stream);
    if (t) {
        left = t->first;
        t->first = NULL;
        t->used = 0;
    }
    unlock(s);
    free_blocks(left);
}

static int32_t put(waddamburo_sound *s, int32_t stream, const void *samples, size_t frame_bytes, int32_t frames, float scale)
{
    block_t *b = frames > 0 ? malloc(sizeof *b + (size_t)frames * frame_bytes) : NULL;
    if (!b)
        return 0;
    b->next = NULL;
    b->frames = frames;
    b->at = 0;
    b->scale = scale;
    memcpy(b->samples, samples, (size_t)frames * frame_bytes);
    pthread_mutex_lock(&s->gate);
    stream_t *t = stream_of(s, stream);
    if (t) {
        if (t->last)
            t->last->next = b;
        else
            t->first = b;
        t->last = b;
        t->queued += frames;
        b = NULL;
    }
    unlock(s);
    free(b);
    return t ? frames : 0;
}

int32_t waddamburo_sound_put(waddamburo_sound *s, int32_t stream, const float *samples, int32_t frames)
{
    return put(s, stream, samples, 2 * sizeof *samples, frames, 0);
}

int32_t waddamburo_sound_put_pcm(waddamburo_sound *s, int32_t stream, const int16_t *samples, int32_t frames, float scale)
{
    return put(s, stream, samples, 2 * sizeof *samples, frames, scale);
}

int32_t waddamburo_sound_queued(waddamburo_sound *s, int32_t stream)
{
    pthread_mutex_lock(&s->gate);
    const stream_t *t = stream_of(s, stream);
    const int32_t queued = t ? t->queued + unheard(s, t, (int32_t)held_now(s)) : 0;
    unlock(s);
    return queued;
}

void waddamburo_sound_gain(waddamburo_sound *s, int32_t stream, float gain)
{
    pthread_mutex_lock(&s->gate);
    stream_t *t = stream_of(s, stream);
    if (t) {
        t->gain = gain;
        if (!t->run) /* nothing of it was heard yet: no slope from the old gain */
            t->now = gain;
    }
    unlock(s);
}

void waddamburo_sound_bind(waddamburo_sound *s, int32_t stream, int32_t bound)
{
    pthread_mutex_lock(&s->gate);
    stream_t *t = stream_of(s, stream);
    if (t)
        t->bound = bound != 0;
    unlock(s);
}

int32_t waddamburo_sound_voice(waddamburo_sound *s, const float *samples, int32_t frames)
{
    float peak = 0;
    int16_t *copy = frames > 0 ? malloc((size_t)frames * 2 * sizeof(int16_t)) : NULL;
    if (!copy)
        return -1;
    for (int32_t n = 0; n < 2 * frames; n++)
        peak = fmaxf(peak, fabsf(samples[n]));
    const float scale = peak > 0 ? peak / 32767.0f : 1.0f;
    for (int32_t n = 0; n < 2 * frames; n++)
        copy[n] = (int16_t)lrintf(samples[n] / scale);

    int32_t voice = -1;
    pthread_mutex_lock(&s->gate);
    if (s->voice_count < VOICES) {
        voice = s->voice_count++;
        s->voices[voice] = (voice_t){copy, scale, frames};
    }
    pthread_mutex_unlock(&s->gate);
    if (voice < 0)
        free(copy);
    return voice;
}

void waddamburo_sound_play(waddamburo_sound *s, int32_t voice, float gain)
{
    pthread_mutex_lock(&s->gate);
    if (voice >= 0 && voice < s->voice_count) {
        /* Full: the oldest, the nearest to its end, goes. */
        if (s->play_count == PLAYS)
            memmove(s->plays, s->plays + 1, (size_t)--s->play_count * sizeof *s->plays);
        s->plays[s->play_count++] = (play_t){.voice = voice, .gain = gain};
    }
    pthread_mutex_unlock(&s->gate);
}

void waddamburo_sound_stop(waddamburo_sound *s, int32_t voice, int32_t fade_frames)
{
    pthread_mutex_lock(&s->gate);
    int32_t kept = 0;
    for (int32_t n = 0; n < s->play_count; n++) {
        play_t p = s->plays[n];
        if (p.voice == voice) {
            if (fade_frames <= 0 || p.gain == 0)
                continue;
            if (p.step == 0 || p.left > fade_frames) {
                p.step = -p.gain / (float)fade_frames;
                p.left = fade_frames;
            }
        }
        s->plays[kept++] = p;
    }
    s->play_count = kept;
    pthread_mutex_unlock(&s->gate);
}

int32_t waddamburo_sound_playing(waddamburo_sound *s, int32_t voice)
{
    int32_t playing = 0;
    pthread_mutex_lock(&s->gate);
    for (int32_t n = 0; n < s->play_count; n++)
        playing |= s->plays[n].voice == voice;
    pthread_mutex_unlock(&s->gate);
    return playing;
}
