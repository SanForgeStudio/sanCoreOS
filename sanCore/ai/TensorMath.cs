/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;
using System.IO;
using System.Runtime.InteropServices;

namespace sanCore.ai
{
    /// <summary>The number formats of GGUF files that sanCore reads.</summary>
    public enum TensorType
    {
        F32 = 0,
        F16 = 1,
        Q4 = 2,
        Q8 = 8,
        Q4K = 12,
        Q6K = 14,
    }

    /// <summary>The arithmetic in native/tensor.c. Only one thread at a time may use it.</summary>
    internal static unsafe class TensorMath
    {
        /// <summary>Q4 and Q8 keep this many numbers with one scale.</summary>
        public const int BlockLength = 32;
        public const int Q8BlockBytes = 34;
        public const int Q4BlockBytes = 18;
        private const int KBlockLength = 256;

        private static bool isReady;

        /// <summary>Whether the fast AVX2 instructions are in use.</summary>
        public static bool IsFast { get; private set; }

        public static void SetUp()
        {
            if (!isReady)
            {
                int level = Setup(OperatingSystem.IsLinux() && Environment.GetEnvironmentVariable("SANCORE_HOST") != null ? 0 : 1);
                if (level == 0)
                {
                    throw new NotSupportedException("This processor is too old for the AI");
                }

                IsFast = level == 2;
                isReady = true;
            }
        }

        /// <summary>How many bytes <paramref name="count"/> numbers take.</summary>
        public static long SizeOf(TensorType type, long count)
        {
            return type switch
            {
                TensorType.F32 => count * 4,
                TensorType.F16 => count * 2,
                TensorType.Q4 => Blocks(count, BlockLength) * Q4BlockBytes,
                TensorType.Q8 => Blocks(count, BlockLength) * Q8BlockBytes,
                TensorType.Q4K => Blocks(count, KBlockLength) * 144,
                TensorType.Q6K => Blocks(count, KBlockLength) * 210,
                _ => throw new InvalidDataException($"This model uses number format {(int)type}, which sanCore cannot read. Use a Q8_0, Q4_0 or Q4_K_M file."),
            };
        }

        private static long Blocks(long count, int length)
            => count % length == 0 ? count / length : throw new InvalidDataException("The size of this model is not supported");

        [DllImport("*", EntryPoint = "san_ai_setup")]
        private static extern int Setup(int isKernel);

        [DllImport("*", EntryPoint = "san_ai_multiply")]
        public static extern void Multiply(void* matrix, TensorType type, int rows, int blocks, byte* inputs, int count, float* result);

        [DllImport("*", EntryPoint = "san_ai_attend")]
        public static extern void Attend(float* result, byte* query, byte* keys, byte* values, int positions, int blocks, float scale, float* scores);

        [DllImport("*", EntryPoint = "san_ai_quantize")]
        public static extern void Quantize(byte* result, float* x, int blocks);

        [DllImport("*", EntryPoint = "san_ai_normalize")]
        public static extern void Normalize(float* result, float* x, float* weight, int count, float epsilon);

        [DllImport("*", EntryPoint = "san_ai_gate")]
        public static extern void Gate(float* gate, float* x, int count);

        [DllImport("*", EntryPoint = "san_ai_softmax")]
        public static extern void Softmax(float* x, int count);

        [DllImport("*", EntryPoint = "san_ai_expand")]
        public static extern void Expand(float* result, void* row, TensorType type, int blocks);

        [DllImport("*", EntryPoint = "san_ai_unpack")]
        public static extern void Unpack(float* result, byte* data, TensorType type, int count);
    }
}
