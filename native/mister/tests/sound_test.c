/* The sound thread against a plain file in place of /dev/MrAudio (no "len:" line: the clock alone counts), and its
 * arithmetic against the same in plain C. */
#define _GNU_SOURCE
#include "waddamburo/sound.h"

#include <fcntl.h>
#include <math.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <time.h>
#include <unistd.h>

#define CHECK(condition) \
    do { \
        if (!(condition)) { \
            fprintf(stderr, "%s:%d: %s\n", __FILE__, __LINE__, #condition); \
            return 1; \
        } \
    } while (0)

static void wait_ms(long ms)
{
    nanosleep(&(struct timespec){ms / 1000, ms % 1000 * 1000000}, NULL);
}

static int arithmetic(void)
{
    enum { FRAMES = 263 }; /* not a multiple of the vectors */
    float mixed[2 * FRAMES], expected[2 * FRAMES], wide[2 * FRAMES], floats[2 * FRAMES];
    int16_t samples[2 * FRAMES], narrow[2 * FRAMES];
    for (int n = 0; n < 2 * FRAMES; n++) {
        samples[n] = (int16_t)(n * 7919 % 65536 - 32768);
        mixed[n] = expected[n] = (float)(n % 17) * 0.01f;
        wide[n] = (float)(n - FRAMES) / 200.0f; /* past +-1 at both ends */
        floats[n] = (float)n * 0.003f;
    }
    waddamburo_sound_mix(mixed, samples, FRAMES, 0.5f / 32768, -0.001f / 32768);
    for (int n = 0; n < 2 * FRAMES; n++) {
        const float gain = 0.5f / 32768 - 0.001f / 32768 * (float)(n / 2);
        CHECK(fabsf(mixed[n] - (expected[n] + (float)samples[n] * gain)) < 1e-5f);
    }
    memcpy(expected, mixed, sizeof mixed);
    waddamburo_sound_mix_float(mixed, floats, FRAMES, 0.5f, -0.001f);
    for (int n = 0; n < 2 * FRAMES; n++)
        CHECK(fabsf(mixed[n] - (expected[n] + floats[n] * (0.5f - 0.001f * (float)(n / 2)))) < 1e-5f);
    waddamburo_sound_convert(narrow, wide, 2 * FRAMES);
    for (int n = 0; n < 2 * FRAMES; n++) {
        const double exact = fmin(32767, fmax(-32768, floor((double)wide[n] * 32768 + 0.5)));
        CHECK(fabs(narrow[n] - exact) <= 1);
    }
    return 0;
}

static int thread(void)
{
    enum { RAMP = 24000, HIT = 4800 };
    char path[] = "/tmp/waddamburo-sound-XXXXXX";
    const int made = mkstemp(path);
    CHECK(made >= 0);
    close(made);
    waddamburo_sound *sound = waddamburo_sound_open(path, 1024, NULL);
    CHECK(sound);

    float *ramp = malloc(RAMP * 2 * sizeof(float)), *hit = malloc(HIT * 2 * sizeof(float));
    CHECK(ramp && hit);
    for (int n = 0; n < RAMP; n++) { /* left counts up, right is silent */
        ramp[2 * n] = (float)(n + 1) / 32768;
        ramp[2 * n + 1] = 0;
    }
    for (int n = 0; n < HIT; n++) { /* the hit is heard on the right, and peaks above 1 */
        hit[2 * n] = 0;
        hit[2 * n + 1] = 1.5f;
    }
    const int32_t voice = waddamburo_sound_voice(sound, hit, HIT);
    CHECK(voice == 0);
    const int32_t song = waddamburo_sound_stream(sound);
    CHECK(song == 0);
    /* in pieces that are no multiple of the chunks */
    int16_t *piece = malloc(1000 * 2 * sizeof *piece); /* every other piece as 16-bit samples */
    CHECK(piece);
    for (int at = 0; at < RAMP; at += 1000) {
        for (int n = 0; n < 2000; n++)
            piece[n] = (int16_t)lrintf(ramp[2 * at + n] * 32768);
        if (at % 2000)
            CHECK(waddamburo_sound_put_pcm(sound, song, piece, 1000, 1.0f / 32768) == 1000);
        else
            CHECK(waddamburo_sound_put(sound, song, ramp + 2 * at, 1000) == 1000);
    }
    free(piece);
    int32_t unheard = waddamburo_sound_queued(sound, song);
    CHECK(unheard > RAMP - 4800 && unheard <= RAMP);
    wait_ms(100);
    CHECK(!waddamburo_sound_playing(sound, voice));
    waddamburo_sound_play(sound, voice, 0.5f);
    CHECK(waddamburo_sound_playing(sound, voice));
    wait_ms(50);
    waddamburo_sound_stop(sound, voice, 480);
    wait_ms(50);
    CHECK(!waddamburo_sound_playing(sound, voice));
    /* A second stream, silent and then held: held, it keeps what it has. */
    const int32_t second = waddamburo_sound_stream(sound);
    CHECK(second == 1);
    waddamburo_sound_gain(sound, second, 0);
    CHECK(waddamburo_sound_put(sound, second, hit, HIT) == HIT);
    wait_ms(30);
    waddamburo_sound_bind(sound, second, 0);
    wait_ms(60);
    const int32_t kept = waddamburo_sound_queued(sound, second);
    CHECK(kept > 0 && kept < HIT);
    wait_ms(60);
    CHECK(waddamburo_sound_queued(sound, second) == kept);
    waddamburo_sound_bind(sound, second, 1);
    wait_ms(350);
    /* dry: their own frames have all been heard, whatever silence the device was given since */
    CHECK(waddamburo_sound_queued(sound, second) == 0);
    CHECK(waddamburo_sound_queued(sound, song) == 0);
    waddamburo_sound_free(sound, second);
    CHECK(waddamburo_sound_put(sound, second, hit, HIT) == 0);
    CHECK(waddamburo_sound_stream(sound) == second);
    CHECK(waddamburo_sound_put(sound, second, hit, 1) == 1); /* left for close */
    waddamburo_sound_gain(sound, second, 0);
    waddamburo_sound_close(sound);

    const int file = open(path, O_RDONLY);
    const off_t bytes = lseek(file, 0, SEEK_END);
    int16_t *pcm = malloc((size_t)bytes);
    CHECK(pcm && pread(file, pcm, (size_t)bytes, 0) == bytes);
    close(file);
    unlink(path);
    const long frames = (long)(bytes / 4);
    /* The first chunks are silence, then the ramp without a gap, then silence. */
    long at = 0, hits = 0, peak = 0;
    while (at < frames && pcm[2 * at] == 0)
        at++;
    for (long n = 0; n < RAMP; n++)
        CHECK(at + n < frames && abs(pcm[2 * (at + n)] - (int)(n + 1)) <= 1);
    for (long n = 0; n < frames; n++) {
        hits += pcm[2 * n + 1] != 0;
        peak = pcm[2 * n + 1] > peak ? pcm[2 * n + 1] : peak;
    }
    CHECK(labs(peak - 24576) <= 1); /* 1.5 at half gain */
    CHECK(hits > 480 && hits <= HIT);
    /* The clock's pace: about 0.7 s, and what is queued ahead. */
    CHECK(frames > 30000 && frames < 60000);
    free(pcm);
    free(ramp);
    free(hit);
    return 0;
}

int main(void)
{
    return arithmetic() || thread();
}
