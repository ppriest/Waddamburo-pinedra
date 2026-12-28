#include "waddamburo/don.h"

#include <math.h>
#include <stddef.h>

#if defined(__ARM_NEON)
#include <arm_neon.h>

typedef float32x4_t row;
static inline row load(const float *from) { return vld1q_f32(from); }
static inline void store(float *to, row a) { vst1q_f32(to, a); }
static inline row scale(row a, float by) { return vmulq_n_f32(a, by); }
static inline row add_scaled(row sum, row a, float by) { return vmlaq_n_f32(sum, a, by); }

/* x, y and z over w */
static inline row divided(row a)
{
    const float32x2_t w = vdup_lane_f32(vget_high_f32(a), 1);
    float32x2_t over = vrecpe_f32(w);
    over = vmul_f32(over, vrecps_f32(w, over));
    over = vmul_f32(over, vrecps_f32(w, over));
    return vmulq_lane_f32(a, over, 0);
}

/* 1 / sqrt of both */
static inline void inverse_roots(float *a, float *b)
{
    const float32x2_t of = vset_lane_f32(*b, vdup_n_f32(*a), 1);
    float32x2_t root = vrsqrte_f32(of);
    root = vmul_f32(root, vrsqrts_f32(vmul_f32(of, root), root));
    root = vmul_f32(root, vrsqrts_f32(vmul_f32(of, root), root));
    *a = vget_lane_f32(root, 0);
    *b = vget_lane_f32(root, 1);
}

typedef struct { float32x4_t least, most; } span;
static inline span span_none(void) { return (span){vdupq_n_f32(INFINITY), vdupq_n_f32(-INFINITY)}; }
static inline void span_add(span *s, row a)
{
    s->least = vminq_f32(s->least, a);
    s->most = vmaxq_f32(s->most, a);
}
#else
typedef struct { float at[4]; } row;
static inline row load(const float *from) { return (row){{from[0], from[1], from[2], from[3]}}; }
static inline void store(float *to, row a)
{
    for (int n = 0; n < 4; n++)
        to[n] = a.at[n];
}
static inline row add_scaled(row sum, row a, float by)
{
    for (int n = 0; n < 4; n++)
        sum.at[n] += a.at[n] * by;
    return sum;
}
static inline row scale(row a, float by) { return add_scaled((row){{0}}, a, by); }
static inline row divided(row a) { return scale(a, 1 / a.at[3]); }
static inline void inverse_roots(float *a, float *b)
{
    *a = 1 / sqrtf(*a);
    *b = 1 / sqrtf(*b);
}

typedef struct { row least, most; } span;
static inline span span_none(void)
{
    return (span){{{INFINITY, INFINITY, INFINITY, INFINITY}}, {{-INFINITY, -INFINITY, -INFINITY, -INFINITY}}};
}
static inline void span_add(span *s, row a)
{
    for (int n = 0; n < 4; n++) {
        s->least.at[n] = fminf(s->least.at[n], a.at[n]);
        s->most.at[n] = fmaxf(s->most.at[n], a.at[n]);
    }
}
#endif

void waddamburo_don_palette(const float *bones, int32_t count, const float *camera, float *palette)
{
    const row c0 = load(camera), c1 = load(camera + 4), c2 = load(camera + 8), c3 = load(camera + 12);
    for (int32_t n = 0; n < count * 16; n += 4) {
        const float *b = bones + n;
        store(palette + n, add_scaled(add_scaled(add_scaled(scale(c0, b[0]), c1, b[1]), c2, b[2]), c3, b[3]));
    }
}

void waddamburo_don_pose(const waddamburo_don_vertex *vertices, int32_t count, const float *palette,
    const waddamburo_don_outline *outline, waddamburo_don_corner *corners, waddamburo_don_corner *hull, float *facing,
    float *bounds)
{
    span shown = span_none();
    for (int32_t n = 0; n < count; n++) {
        const waddamburo_don_vertex *v = vertices + n;
#if defined(__GNUC__)
        __builtin_prefetch(v + 4);
#endif
        const float *bone = palette + v->bones[0] * 16;
        row r0 = load(bone), r1 = load(bone + 4), r2 = load(bone + 8), r3 = load(bone + 12);
        if (v->weights[0] != 1) {
            const float first = v->weights[0];
            r0 = scale(r0, first), r1 = scale(r1, first), r2 = scale(r2, first), r3 = scale(r3, first);
            for (int k = 1; k < 4 && v->weights[k] != 0; k++) {
                const float weight = v->weights[k];
                bone = palette + v->bones[k] * 16;
                r0 = add_scaled(r0, load(bone), weight);
                r1 = add_scaled(r1, load(bone + 4), weight);
                r2 = add_scaled(r2, load(bone + 8), weight);
                r3 = add_scaled(r3, load(bone + 12), weight);
            }
        }
        const row clip = add_scaled(add_scaled(add_scaled(r3, r0, v->position[0]), r1, v->position[1]), r2, v->position[2]);
        const row at = divided(clip);
        /* (u goes over the row's fourth value) */
        store(&corners[n].x, at);
        corners[n].u = v->uv[0];
        corners[n].v = v->uv[1];
        span_add(&shown, at);
        if (outline == NULL)
            continue;
        /* the normal in clip space: x and y for the outline's way, and all three for the way it looks */
        float normal[4], point[4];
        store(normal, add_scaled(add_scaled(scale(r0, v->normal[0]), r1, v->normal[1]), r2, v->normal[2]));
        store(point, at);
        const float px = normal[0] * outline->half_width, py = normal[1] * outline->half_height;
        const float nx = normal[0] * outline->axes[0], ny = normal[1] * outline->axes[1], nw = normal[3] * outline->axes[2];
        float flat = px * px + py * py + 1e-20f, whole = nx * nx + ny * ny + nw * nw + 1e-20f;
        inverse_roots(&flat, &whole);
        const float out = flat * outline->width * v->outline;
        hull[n] = (waddamburo_don_corner){point[0] + normal[0] * out, point[1] + normal[1] * out, point[2], v->uv[0], v->uv[1]};
        facing[n] = -nw * whole;
    }
    float least[4], most[4];
    store(least, shown.least);
    store(most, shown.most);
    bounds[0] = least[0], bounds[1] = least[1], bounds[2] = most[0], bounds[3] = most[1];
}

int32_t waddamburo_don_triangles(const waddamburo_don_corner *corners, const uint16_t *indices, int32_t count,
    int32_t cull, const float *facing, float limit, uint16_t *shown)
{
    const float side = (float)cull;
    uint16_t *next = shown;
    for (int32_t n = 0; n + 2 < count; n += 3) {
        const uint16_t i = indices[n], j = indices[n + 1], k = indices[n + 2];
        if (facing != NULL && facing[i] + facing[j] + facing[k] > 3 * limit)
            continue;
        const waddamburo_don_corner *a = corners + i, *b = corners + j, *c = corners + k;
        const float area = (b->x - a->x) * (c->y - a->y) - (c->x - a->x) * (b->y - a->y);
        if (area * side > 0 || area == 0)
            continue;
        next[0] = i, next[1] = j, next[2] = k;
        next += 3;
    }
    return (int32_t)(next - shown);
}
