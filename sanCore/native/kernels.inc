// The inner loops of the language model. tensor.c includes this file once per
// vector size, with WIDTH (floats per vector), NAME(x), TARGET and the integer
// helpers defined.

typedef float NAME(vf) __attribute__((vector_size(WIDTH * 4)));
typedef float NAME(uvf) __attribute__((vector_size(WIDTH * 4), aligned(4)));
typedef int NAME(vi) __attribute__((vector_size(WIDTH * 4)));

#define VF NAME(vf)
#define UVF NAME(uvf)
#define VI NAME(vi)
#define LOAD(p) (*(const UVF *)(p))
#define STORE(p, v) (*(UVF *)(p) = (v))

TARGET static inline float NAME(sum)(VF v)
{
    float total = 0;
    for (int i = 0; i < WIDTH; i++)
    {
        total += v[i];
    }

    return total;
}

TARGET static float NAME(dot_q8)(const block_q8 *a, const block_q8 *b, int blocks)
{
    VF even = {0}, odd = {0};
    int i = 0;
    for (; i + 1 < blocks; i += 2)
    {
        __builtin_prefetch((const char *)(a + i) + FETCH_AHEAD);
        even += NAME(multiply_q8)(a[i].values, b[i].values) * (half_to_float[a[i].scale] * half_to_float[b[i].scale]);
        odd += NAME(multiply_q8)(a[i + 1].values, b[i + 1].values) * (half_to_float[a[i + 1].scale] * half_to_float[b[i + 1].scale]);
    }

    if (i < blocks)
    {
        even += NAME(multiply_q8)(a[i].values, b[i].values) * (half_to_float[a[i].scale] * half_to_float[b[i].scale]);
    }

    return NAME(sum)(even + odd);
}

TARGET static float NAME(dot_q4)(const block_q4 *a, const block_q8 *b, int blocks)
{
    VF even = {0}, odd = {0};
    int i = 0;
    for (; i + 1 < blocks; i += 2)
    {
        __builtin_prefetch((const char *)(a + i) + FETCH_AHEAD);
        even += NAME(multiply_q4)(a[i].values, b[i].values) * (half_to_float[a[i].scale] * half_to_float[b[i].scale]);
        odd += NAME(multiply_q4)(a[i + 1].values, b[i + 1].values) * (half_to_float[a[i + 1].scale] * half_to_float[b[i + 1].scale]);
    }

    if (i < blocks)
    {
        even += NAME(multiply_q4)(a[i].values, b[i].values) * (half_to_float[a[i].scale] * half_to_float[b[i].scale]);
    }

    return NAME(sum)(even + odd);
}

// out += factor * row
TARGET static void NAME(add_q8)(float *out, const block_q8 *row, int blocks, float factor)
{
    for (int i = 0; i < blocks; i++, out += BLOCK)
    {
        float scale = factor * half_to_float[row[i].scale];
        for (int j = 0; j < BLOCK; j += WIDTH)
        {
            STORE(out + j, LOAD(out + j) + NAME(widen)(row[i].values + j) * scale);
        }
    }
}

// e^x, by splitting x in a power of two and a small rest
TARGET static inline VF NAME(exp)(VF x)
{
    const VF one = (VF){0} + 1.0f;
    x = NAME(max)(NAME(min)(x, one * 88.0f), one * -87.0f);
    VI power = NAME(round)(x * 1.44269504f);
    VF n = __builtin_convertvector(power, VF);
    VF r = x - n * 0.693359375f + n * 2.12194440e-4f;
    VF y = one * 1.9875691500e-4f;
    y = y * r + 1.3981999507e-3f;
    y = y * r + 8.3334519073e-3f;
    y = y * r + 4.1665795894e-2f;
    y = y * r + 1.6666665459e-1f;
    y = y * r + 5.0000001201e-1f;
    y = y * r * r + r + 1.0f;
    return y * (VF)((power + 127) << 23);
}

TARGET static void NAME(softmax)(float *x, int count)
{
    float largest = x[0];
    for (int i = 1; i < count; i++)
    {
        largest = x[i] > largest ? x[i] : largest;
    }

    float total = 0;
    for (int i = 0; i < count; i += WIDTH)
    {
        VF part = (VF){0} - 1000.0f;
        int size = count - i < WIDTH ? count - i : WIDTH;
        for (int j = 0; j < size; j++)
        {
            part[j] = x[i + j] - largest;
        }

        part = NAME(exp)(part);
        for (int j = 0; j < size; j++)
        {
            x[i + j] = part[j];
            total += part[j];
        }
    }

    for (int i = 0; i < count; i++)
    {
        x[i] /= total;
    }
}

// gate = silu(gate) * x
TARGET static void NAME(gate)(float *gate, const float *x, int count)
{
    for (int i = 0; i < count; i += WIDTH)
    {
        VF g = LOAD(gate + i);
        STORE(gate + i, g / (1.0f + NAME(exp)(-g)) * LOAD(x + i));
    }
}

TARGET static void NAME(normalize)(float *out, const float *x, const float *weight, int count, float epsilon)
{
    VF squares = {0};
    for (int i = 0; i < count; i += WIDTH)
    {
        squares += LOAD(x + i) * LOAD(x + i);
    }

    float scale = 1.0f / square_root(NAME(sum)(squares) / count + epsilon);
    for (int i = 0; i < count; i += WIDTH)
    {
        STORE(out + i, LOAD(x + i) * LOAD(weight + i) * scale);
    }
}

TARGET static void NAME(quantize)(block_q8 *out, const float *x, int blocks)
{
    for (int i = 0; i < blocks; i++, x += BLOCK)
    {
        VF largest = {0};
        for (int j = 0; j < BLOCK; j += WIDTH)
        {
            VF v = LOAD(x + j);
            largest = NAME(max)(largest, NAME(max)(v, -v));
        }

        float limit = 0;
        for (int j = 0; j < WIDTH; j++)
        {
            limit = largest[j] > limit ? largest[j] : limit;
        }

        out[i].scale = float_to_half(limit / 127.0f);
        float inverse = limit > 0 ? 127.0f / limit : 0;
        for (int j = 0; j < BLOCK; j += WIDTH)
        {
            VI rounded = NAME(round)(LOAD(x + j) * inverse);
            for (int k = 0; k < WIDTH; k++)
            {
                out[i].values[j + k] = (signed char)rounded[k];
            }
        }
    }
}

// Every row of a matrix times every input. A few rows at a time, so that they
// stay in the cache while all inputs are done.
TARGET static void NAME(multiply)(const void *matrix, int type, int rows, int blocks, const block_q8 *inputs, int count, float *out)
{
    const block_q8 *q8 = matrix;
    const block_q4 *q4 = matrix;
    for (int first = 0; first < rows; first += ROWS_AT_ONCE)
    {
        int end = first + ROWS_AT_ONCE < rows ? first + ROWS_AT_ONCE : rows;
        for (int n = 0; n < count; n++)
        {
            const block_q8 *input = inputs + (long)n * blocks;
            float *result = out + (long)n * rows;
            for (int row = first; row < end; row++)
            {
                result[row] = type == TYPE_Q4
                    ? NAME(dot_q4)(q4 + (long)row * blocks, input, blocks)
                    : NAME(dot_q8)(q8 + (long)row * blocks, input, blocks);
            }
        }
    }
}

// One attention head: compares the query with every earlier position, then
// mixes their values in out
TARGET static void NAME(attend)(float *out, const block_q8 *query, const block_q8 *keys, const block_q8 *values, int positions, int blocks, float scale, float *scores)
{
    for (int i = 0; i < positions; i++)
    {
        scores[i] = scale * NAME(dot_q8)(keys + (long)i * blocks, query, blocks);
    }

    NAME(softmax)(scores, positions);
    for (int i = 0; i < blocks * BLOCK; i++)
    {
        out[i] = 0;
    }

    for (int i = 0; i < positions; i++)
    {
        if (scores[i] > 1e-6f)
        {
            NAME(add_q8)(out, values + (long)i * blocks, blocks, scores[i]);
        }
    }
}

#undef VF
#undef UVF
#undef VI
#undef LOAD
#undef STORE
#undef WIDTH
#undef NAME
#undef TARGET
