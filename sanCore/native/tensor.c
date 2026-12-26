/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

// The arithmetic of the language model. It is in C because .NET in the kernel
// cannot use the AVX2 instructions of the processor, which are about twice as
// fast. Without AVX2 it uses SSSE3, which nearly all 64-bit PCs have.
//
// Only one thread may use these functions: the scheduler saves half of each
// AVX register, so a second thread would overwrite the other half.

#define BLOCK 32
#define ROWS_AT_ONCE 16
#define FETCH_AHEAD 2048 // bytes; loading weights early nearly doubles the speed

// As numbered in GGUF files
#define TYPE_F16 1
#define TYPE_Q4 2
#define TYPE_Q4_K 12
#define TYPE_Q6_K 14

typedef struct { unsigned short scale; signed char values[BLOCK]; } block_q8;
typedef struct { unsigned short scale; unsigned char values[BLOCK / 2]; } block_q4;

typedef float f128 __attribute__((vector_size(16)));
typedef int i128 __attribute__((vector_size(16)));
typedef short s128 __attribute__((vector_size(16)));
typedef char b128 __attribute__((vector_size(16)));
typedef float f256 __attribute__((vector_size(32)));
typedef int i256 __attribute__((vector_size(32)));
typedef short s256 __attribute__((vector_size(32)));
typedef char b256 __attribute__((vector_size(32)));
typedef char ub128 __attribute__((vector_size(16), aligned(1)));
typedef char ub256 __attribute__((vector_size(32), aligned(1)));
typedef signed char sb4 __attribute__((vector_size(4), aligned(1)));
typedef signed char sb8 __attribute__((vector_size(8), aligned(1)));

static float half_to_float[65536];

static float expand_half(unsigned int half)
{
    union { unsigned int bits; float value; } result;
    unsigned int sign = (half & 0x8000) << 16, exponent = (half >> 10) & 31, fraction = half & 1023;
    if (exponent == 0)
    {
        result.value = fraction / 16777216.0f;
        result.bits |= sign;
    }
    else
    {
        result.bits = sign | (exponent == 31 ? 255u << 23 : (exponent + 112) << 23) | (fraction << 13);
    }

    return result.value;
}

// For the scales of blocks, which are never negative
static inline unsigned short float_to_half(float value)
{
    union { float value; unsigned int bits; } input = {value};
    if (value < 6.103515625e-5f)
    {
        return (unsigned short)(value * 16777216.0f + 0.5f);
    }

    return value >= 65504.0f ? 0x7BFF : (unsigned short)((input.bits - (112u << 23) + 0x1000) >> 13);
}

static inline float square_root(float value)
{
    return __builtin_ia32_sqrtss((f128){value})[0];
}

// ---- SSSE3 ----

#define SSE __attribute__((target("ssse3")))
#define AVX __attribute__((target("avx2,fma")))

SSE static inline f128 sse_min(f128 a, f128 b) { return __builtin_ia32_minps(a, b); }
SSE static inline f128 sse_max(f128 a, f128 b) { return __builtin_ia32_maxps(a, b); }
SSE static inline i128 sse_round(f128 a) { return __builtin_ia32_cvtps2dq(a); }
SSE static inline f128 sse_widen(const signed char *p) { return __builtin_convertvector(*(const sb4 *)p, f128); }

SSE static inline i128 sse_multiply_bytes(b128 a, b128 b)
{
    const s128 ones = (s128){0} + 1;
    b128 size = __builtin_ia32_psignb128(a, a);
    return __builtin_ia32_pmaddwd128(__builtin_ia32_pmaddubsw128(size, __builtin_ia32_psignb128(b, a)), ones);
}

SSE static inline f128 sse_multiply_q8(const signed char *a, const signed char *b)
{
    i128 low = sse_multiply_bytes(*(const ub128 *)a, *(const ub128 *)b);
    i128 high = sse_multiply_bytes(*(const ub128 *)(a + 16), *(const ub128 *)(b + 16));
    return __builtin_convertvector(low + high, f128);
}

SSE static inline f128 sse_multiply_q4(const unsigned char *a, const signed char *b)
{
    b128 packed = *(const ub128 *)a;
    b128 low = (packed & 15) - 8;
    b128 high = (b128)(((s128)packed >> 4) & 0x0F0F) - 8;
    return __builtin_convertvector(sse_multiply_bytes(low, *(const ub128 *)b) + sse_multiply_bytes(high, *(const ub128 *)(b + 16)), f128);
}

#define WIDTH 4
#define NAME(x) sse_##x
#define TARGET SSE
#include "kernels.inc"

// ---- AVX2 ----

AVX static inline f256 avx_min(f256 a, f256 b) { return __builtin_ia32_minps256(a, b); }
AVX static inline f256 avx_max(f256 a, f256 b) { return __builtin_ia32_maxps256(a, b); }
AVX static inline i256 avx_round(f256 a) { return __builtin_ia32_cvtps2dq256(a); }
AVX static inline f256 avx_widen(const signed char *p) { return __builtin_convertvector(*(const sb8 *)p, f256); }

AVX static inline f256 avx_multiply_bytes(b256 a, b256 b)
{
    const s256 ones = (s256){0} + 1;
    b256 size = __builtin_ia32_psignb256(a, a);
    return __builtin_convertvector((i256)__builtin_ia32_pmaddwd256(__builtin_ia32_pmaddubsw256(size, __builtin_ia32_psignb256(b, a)), ones), f256);
}

AVX static inline f256 avx_multiply_q8(const signed char *a, const signed char *b)
{
    return avx_multiply_bytes(*(const ub256 *)a, *(const ub256 *)b);
}

AVX static inline f256 avx_multiply_q4(const unsigned char *a, const signed char *b)
{
    b128 packed = *(const ub128 *)a;
    b128 high = (b128)((s128)packed >> 4);
    b256 both = __builtin_shufflevector(packed, high, 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15,
        16, 17, 18, 19, 20, 21, 22, 23, 24, 25, 26, 27, 28, 29, 30, 31);
    return avx_multiply_bytes((both & 15) - 8, *(const ub256 *)b);
}

#define WIDTH 8
#define NAME(x) avx_##x
#define TARGET AVX
#include "kernels.inc"

// ---- What C# calls ----

static int level;

static void cpuid(unsigned int leaf, unsigned int *b, unsigned int *c)
{
    unsigned int a = leaf, d;
    *c = 0;
    __asm__ volatile("cpuid" : "+a"(a), "=b"(*b), "+c"(*c), "=d"(d));
}

// 0: this processor cannot run the model, 1: SSSE3, 2: AVX2. In the kernel,
// nobody has switched AVX on yet, so that happens here.
int san_ai_setup(int isKernel)
{
    unsigned int b, features, extended, unused;
    cpuid(1, &b, &features);
    cpuid(7, &extended, &unused);
    for (int i = 0; i < 65536; i++)
    {
        half_to_float[i] = expand_half(i);
    }

    int hasAvx = (features >> 26 & 1) && (features >> 28 & 1) && (features >> 12 & 1) && (extended >> 5 & 1);
    level = hasAvx ? 2 : features >> 9 & 1;
    if (hasAvx && isKernel)
    {
        unsigned long cr4;
        __asm__ volatile("mov %%cr4, %0" : "=r"(cr4));
        __asm__ volatile("mov %0, %%cr4" : : "r"(cr4 | 1ul << 18));
        __asm__ volatile("xsetbv" : : "a"(7), "d"(0), "c"(0));
    }

    return level;
}

// For tests: use the slower instructions on purpose
void san_ai_use(int wanted) { level = wanted; }

#define CHOOSE(function, ...) if (level == 2) { avx_##function(__VA_ARGS__); } else { sse_##function(__VA_ARGS__); }

void san_ai_multiply(const void *matrix, int type, int rows, int blocks, const block_q8 *inputs, int count, float *out)
{
    CHOOSE(multiply, matrix, type, rows, blocks, inputs, count, out)
}

void san_ai_attend(float *out, const block_q8 *query, const block_q8 *keys, const block_q8 *values, int positions, int blocks, float scale, float *scores)
{
    CHOOSE(attend, out, query, keys, values, positions, blocks, scale, scores)
}

void san_ai_quantize(block_q8 *out, const float *x, int blocks)
{
    CHOOSE(quantize, out, x, blocks)
}

void san_ai_normalize(float *out, const float *x, const float *weight, int count, float epsilon)
{
    CHOOSE(normalize, out, x, weight, count, epsilon)
}

void san_ai_gate(float *gate, const float *x, int count)
{
    CHOOSE(gate, gate, x, count)
}

void san_ai_softmax(float *x, int count)
{
    CHOOSE(softmax, x, count)
}

// out = row, as floats
void san_ai_expand(float *out, const void *row, int type, int blocks)
{
    for (int i = 0; i < blocks; i++)
    {
        for (int j = 0; j < BLOCK; j++)
        {
            if (type == TYPE_Q4)
            {
                const block_q4 *b = (const block_q4 *)row + i;
                int packed = b->values[j % 16];
                out[i * BLOCK + j] = ((j < 16 ? packed & 15 : packed >> 4) - 8) * half_to_float[b->scale];
            }
            else
            {
                const block_q8 *b = (const block_q8 *)row + i;
                out[i * BLOCK + j] = b->values[j] * half_to_float[b->scale];
            }
        }
    }
}

// Unpacks the number formats that the model is not calculated in. Q4_K and Q6_K
// keep 256 numbers in blocks with a scale for every few numbers.
void san_ai_unpack(float *out, const unsigned char *in, int type, int count)
{
    if (type == TYPE_F16)
    {
        for (int i = 0; i < count; i++)
        {
            out[i] = half_to_float[((const unsigned short *)in)[i]];
        }
    }
    else if (type == TYPE_Q4_K)
    {
        for (; count >= 256; count -= 256, in += 144)
        {
            float scale = half_to_float[*(const unsigned short *)in];
            float lowest = half_to_float[*(const unsigned short *)(in + 2)];
            const unsigned char *scales = in + 4, *q = in + 16;
            for (int i = 0; i < 8; i++)
            {
                int s = i < 4 ? scales[i] & 63 : (scales[i + 4] & 15) | (scales[i - 4] >> 6 << 4);
                int m = i < 4 ? scales[i + 4] & 63 : (scales[i + 4] >> 4) | (scales[i] >> 6 << 4);
                for (int j = 0; j < 32; j++)
                {
                    int packed = q[i / 2 * 32 + j];
                    *out++ = scale * s * (i & 1 ? packed >> 4 : packed & 15) - lowest * m;
                }
            }
        }
    }
    else if (type == TYPE_Q6_K)
    {
        for (; count >= 256; count -= 256, in += 210)
        {
            float scale = half_to_float[*(const unsigned short *)(in + 208)];
            const signed char *scales = (const signed char *)in + 192;
            for (int i = 0; i < 256; i++)
            {
                int half = i / 128, part = i % 128 / 32, j = i % 32;
                int low = in[half * 64 + (part & 1) * 32 + j] >> (part & 2 ? 4 : 0) & 15;
                int high = in[128 + half * 32 + j] >> (part * 2) & 3;
                *out++ = scale * scales[i / 16] * ((low | high << 4) - 32);
            }
        }
    }
}
