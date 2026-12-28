/* The posing (NEON on the MiSTer) against the same in plain C, as the shader it stands in for has it. */
#include "waddamburo/don.h"

#include <math.h>
#include <stdio.h>
#include <string.h>

#define CHECK(condition) \
    do { \
        if (!(condition)) { \
            fprintf(stderr, "%s:%d: %s\n", __FILE__, __LINE__, #condition); \
            return 1; \
        } \
    } while (0)

enum { BONES = 5, VERTICES = 101 };

/* row vector times matrix */
static void times(const float v[4], const float *m, float out[4])
{
    for (int c = 0; c < 4; c++)
        out[c] = v[0] * m[c] + v[1] * m[4 + c] + v[2] * m[8 + c] + v[3] * m[12 + c];
}

static float near_to(float a, float b) { return fabsf(a - b) < 2e-4f; }

int main(void)
{
    float bones[BONES * 16], palette[BONES * 16];
    for (int b = 0; b < BONES; b++) {
        const float turn = 0.4f * (float)b, s = sinf(turn), c = cosf(turn), size = 1 + 0.1f * (float)b;
        const float m[16] = {c * size, s * size, 0, 0, -s * size, c * size, 0, 0, 0, 0, size, 0, (float)b * 3, 5 - (float)b, (float)b, 1};
        memcpy(bones + b * 16, m, sizeof m);
    }
    /* a camera as the game's menu has it: its x, y and w columns are square to each other */
    const float camera[16] = {50.531f, 0.4728f, 0.5763f, 0.4715f, 0, 57.2952f, -0.0214f, -0.0175f,
        27.0253f, -0.8839f, -1.0776f, -0.8817f, 0.0008f, -866.3033f, 1675.5881f, 2280.0266f};
    waddamburo_don_outline outline = {300, 300, 3, {0}};
    const int columns[3] = {0, 1, 3};
    float axis[3] = {camera[3], camera[7], camera[11]}, axis_length = 0;
    for (int n = 0; n < 3; n++) {
        const float *c = camera + columns[n];
        outline.axes[n] = 1 / sqrtf(c[0] * c[0] + c[4] * c[4] + c[8] * c[8]);
        axis_length += axis[n] * axis[n];
    }
    waddamburo_don_vertex vertices[VERTICES];
    memset(vertices, 0, sizeof vertices);
    for (int n = 0; n < VERTICES; n++) {
        waddamburo_don_vertex *v = vertices + n;
        const float a = (float)n * 0.7f;
        v->position[0] = 12 * cosf(a), v->position[1] = (float)(n % 30), v->position[2] = 9 * sinf(a);
        v->normal[0] = cosf(a) * 0.8f, v->normal[1] = 0.6f, v->normal[2] = sinf(a) * 0.8f;
        v->outline = (float)(n % 3) * 0.5f;
        v->uv[0] = (float)n * 0.01f, v->uv[1] = 1 - v->uv[0];
        for (int k = 0; k < 4; k++)
            v->bones[k] = (uint8_t)((n + k * 2) % BONES);
        const float weights[4][4] = {{1, 0, 0, 0}, {0.75f, 0.25f, 0, 0}, {0.5f, 0.3f, 0.2f, 0}, {0.4f, 0.3f, 0.2f, 0.1f}};
        memcpy(v->weights, weights[n % 4], sizeof v->weights);
    }
    waddamburo_don_corner corners[VERTICES], hull[VERTICES], plain[VERTICES];
    float facing[VERTICES], bounds[4], low = INFINITY, high = -INFINITY;
    waddamburo_don_palette(bones, BONES, camera, palette);
    waddamburo_don_pose(vertices, VERTICES, palette, &outline, corners, hull, facing, bounds);
    waddamburo_don_pose(vertices, VERTICES, palette, NULL, plain, NULL, NULL, bounds);
    CHECK(memcmp(plain, corners, sizeof plain) == 0);
    for (int n = 0; n < VERTICES; n++) {
        const waddamburo_don_vertex *v = vertices + n;
        const float position[4] = {v->position[0], v->position[1], v->position[2], 1}, normal[4] = {v->normal[0], v->normal[1], v->normal[2], 0};
        float world[4] = {0}, way[4] = {0}, clip[4], projected[4], part[4];
        for (int k = 0; k < 4; k++) {
            times(position, bones + v->bones[k] * 16, part);
            for (int c = 0; c < 4; c++)
                world[c] += part[c] * v->weights[k];
            times(normal, bones + v->bones[k] * 16, part);
            for (int c = 0; c < 4; c++)
                way[c] += part[c] * v->weights[k];
        }
        world[3] = 1, way[3] = 0;
        times(world, camera, clip);
        times(way, camera, projected);
        const float x = clip[0] / clip[3], y = clip[1] / clip[3];
        CHECK(near_to(corners[n].x, x) && near_to(corners[n].y, y) && near_to(corners[n].z, clip[2] / clip[3]));
        CHECK(corners[n].u == v->uv[0] && corners[n].v == v->uv[1] && hull[n].u == v->uv[0] && hull[n].v == v->uv[1]);
        const float px = projected[0] * 300, py = projected[1] * 300, length = sqrtf(px * px + py * py);
        CHECK(near_to(hull[n].x, x + px / length * 3 * v->outline / 300) && near_to(hull[n].y, y + py / length * 3 * v->outline / 300));
        const float looks = -(way[0] * axis[0] + way[1] * axis[1] + way[2] * axis[2])
            / sqrtf((way[0] * way[0] + way[1] * way[1] + way[2] * way[2]) * axis_length);
        CHECK(fabsf(facing[n] - looks) < 2e-3f);
        low = fminf(low, x), high = fmaxf(high, x);
    }
    CHECK(near_to(bounds[0], low) && near_to(bounds[2], high));

    /* one triangle each way round, and one without a surface */
    const waddamburo_don_corner square[4] = {{0, 0, 0, 0, 0}, {1, 0, 0, 0, 0}, {1, 1, 0, 0, 0}, {0, 1, 0, 0, 0}};
    const uint16_t indices[9] = {0, 1, 2, 0, 3, 2, 1, 1, 2};
    const float looks[4] = {1, 1, 0.5f, -1};
    uint16_t shown[9];
    CHECK(waddamburo_don_triangles(square, indices, 9, 0, NULL, 0, shown) == 6);
    CHECK(waddamburo_don_triangles(square, indices, 9, 1, NULL, 0, shown) == 3 && shown[1] == 3);
    CHECK(waddamburo_don_triangles(square, indices, 9, -1, NULL, 0, shown) == 3 && shown[1] == 1);
    CHECK(waddamburo_don_triangles(square, indices, 9, 0, looks, 0.3f, shown) == 3 && shown[1] == 3);
    return 0;
}
