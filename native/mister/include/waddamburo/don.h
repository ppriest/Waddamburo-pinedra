#ifndef WADDAMBURO_DON_H
#define WADDAMBURO_DON_H

/* Don-chan's 3D model for the MiSTer: the GPU transforms nothing, so his vertices are posed here (NEON), and the
 * triangles that would not show are left out. Matrices are row-vector 4x4, as System.Numerics has them. */

#include <stdint.h>

#if defined(__GNUC__)
#define WADDAMBURO_DON_API __attribute__((visibility("default")))
#else
#define WADDAMBURO_DON_API
#endif

#ifdef __cplusplus
extern "C" {
#endif

/* A vertex of the model, at rest. The weights fall: the first 0 ends them. */
typedef struct waddamburo_don_vertex {
    float position[3];
    float outline; /* the share of the outline's width it moves by */
    float normal[3];
    uint8_t bones[4];
    float weights[4];
    float uv[2];
    float unused[2];
} waddamburo_don_vertex;

/* A posed one, -1 to 1 on the target. */
typedef struct waddamburo_don_corner {
    float x, y, z, u, v;
} waddamburo_don_corner;

typedef struct waddamburo_don_outline {
    float half_width, half_height; /* half the target's size, in the outline's unit */
    float width;
    float axes[3]; /* the lengths of the camera's x, y and w columns */
} waddamburo_don_outline;

/* Each bone's matrix, then the camera's. */
WADDAMBURO_DON_API void waddamburo_don_palette(const float *bones, int32_t count, const float *camera, float *palette);

/* Poses the vertices. With an outline also into hull, moved outward along their normals, and facing: how far each looks
 * at the camera (1: straight). bounds takes the least x and y and the most of what was posed. */
WADDAMBURO_DON_API void waddamburo_don_pose(const waddamburo_don_vertex *vertices, int32_t count, const float *palette,
    const waddamburo_don_outline *outline, waddamburo_don_corner *corners, waddamburo_don_corner *hull, float *facing,
    float *bounds);

/* The triangles that show, their count of indices returned: not those wound counter-clockwise (y up; cull 1) or clockwise
 * (cull -1), and with facing (may be NULL) not those that look at the camera by more than limit. */
WADDAMBURO_DON_API int32_t waddamburo_don_triangles(const waddamburo_don_corner *corners, const uint16_t *indices, int32_t count,
    int32_t cull, const float *facing, float limit, uint16_t *shown);

#ifdef __cplusplus
}
#endif

#endif
