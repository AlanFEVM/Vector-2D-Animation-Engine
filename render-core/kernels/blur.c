// Separate input and output planes. A job owns complete rows or complete
// columns. Scan vertical stripes across adjacent columns for cache locality.
#include <stddef.h>
#include <stdint.h>

enum { stripe = 128 };

// Keep the sliding sum and the fractional edge contributions in the same
// order as the managed double-precision pass. Outside samples are transparent.
static void blur_float(const float *src, float *dst, int length, int step,
                       int lanes, int whole, double fraction, double inverse)
{
    double sum[stripe] = {0};
    for (int i = 0; i <= whole && i < length; ++i)
        for (int k = 0; k < lanes; ++k)
            sum[k] += src[i * step + k];

    for (int i = 0; i < length; ++i) {
        int leaving = i - whole;
        // Test the distance before adding it. Very large legal radii can
        // exceed the length of the image by many orders of magnitude.
        const float *left = leaving > 0 ? src + (leaving - 1) * step : NULL;
        const float *right = whole < length - i - 1 ? src + (i + whole + 1) * step : NULL;
        for (int k = 0; k < lanes; ++k) {
            double value = sum[k];
            if (left) value += fraction * left[k];
            if (right) value += fraction * right[k];
            value *= inverse;
            dst[i * step + k] = (float)(value < 0 ? 0 : value > 1 ? 1 : value);
            if (leaving >= 0) sum[k] -= src[leaving * step + k];
            if (right) sum[k] += right[k];
        }
    }
}

// The Flash kernel is at most 255 samples wide. The largest numerator
// fits in 24 bits. Divide in double and truncate on every axis.
static void blur_byte(const uint8_t *src, uint8_t *dst, int length, int step,
                      int lanes, int whole, int weight, double divisor)
{
    int sum[stripe] = {0};
    for (int i = 0; i <= whole && i < length; ++i)
        for (int k = 0; k < lanes; ++k)
            sum[k] += src[i * step + k];

    for (int i = 0; i < length; ++i) {
        int leaving = i - whole;
        const uint8_t *left = leaving > 0 ? src + (leaving - 1) * step : NULL;
        const uint8_t *right = whole < length - i - 1 ? src + (i + whole + 1) * step : NULL;
        for (int k = 0; k < lanes; ++k) {
            int first = left ? left[k] : 0;
            int last = right ? right[k] : 0;
            dst[i * step + k] = (uint8_t)((sum[k] * 255 + weight * (first + last)) / divisor);
            if (leaving >= 0) sum[k] -= src[leaving * step + k];
            sum[k] += last;
        }
    }
}

// The managed boundary validates the dimensions, non-overlap and parameters
// once per axis before partitioning [first, end) into disjoint jobs.
__declspec(dllexport) void v2d_blur_axis_v1(const void *src, void *dst,
    int width, int height, int first, int end, int horizontal, int flash,
    int whole, double edge, double normalizer)
{
    const int length = horizontal ? width : height;
    const int step = horizontal ? 1 : width;
    while (first < end) {
        int lanes = horizontal ? 1 : (end - first < stripe ? end - first : stripe);
        int start = horizontal ? first * width : first;
        if (flash)
            blur_byte((const uint8_t *)src + start, (uint8_t *)dst + start,
                      length, step, lanes, whole, (int)edge, normalizer);
        else
            blur_float((const float *)src + start, (float *)dst + start,
                       length, step, lanes, whole, edge, normalizer);
        first += lanes;
    }
}
