/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace sanCore.ai
{
    /// <summary>
    /// A small language model from a GGUF file (Qwen, Llama, SmolLM or Granite).
    /// It lives outside the memory of .NET, because it is hundreds of megabytes.
    /// </summary>
    public sealed unsafe class LanguageModel : IDisposable
    {
        /// <summary>How many tokens are calculated together, which is faster than one by one.</summary>
        public const int BatchSize = 32;

        private const int LoadStep = 256 * 1024;
        private const long SpareBytes = 160L << 20;
        private const int SmallestContext = 1024;

        private sealed class Matrix
        {
            public byte* Data;
            public TensorType Type;
            public int Rows;
            public int Columns;

            public int Blocks => Columns / TensorMath.BlockLength;
            public float* Floats => (float*)Data;
        }

        private sealed class Layer
        {
            public Matrix AttentionNorm, Query, Key, Value, Output, QueryNorm, KeyNorm;
            public Matrix QueryBias, KeyBias, ValueBias;
            public Matrix FeedNorm, Gate, Up, Down;
        }

        private readonly List<IntPtr> memory = new List<IntPtr>();
        private readonly Dictionary<string, Matrix> matrices = new Dictionary<string, Matrix>();
        private readonly GgufFile header;
        private readonly string family;

        // The shape of the model
        private readonly int width;
        private readonly int feedWidth;
        private readonly int heads;
        private readonly int keyHeads;
        private readonly int headWidth;
        private readonly float epsilon;
        private readonly double ropeBase;
        private readonly bool swapsHalves; // which numbers the position rotates together
        private readonly float embeddingScale;
        private readonly float residualScale;
        private readonly float attentionScale;
        private readonly float logitScale;

        private Layer[] layers;
        private Matrix embedding;
        private Matrix outputNorm;
        private Matrix output;

        // Working memory. Keys and values remember every earlier position.
        private byte* keys;
        private byte* values;
        private byte* packed;
        private float* state;
        private float* normal;
        private float* query;
        private float* key;
        private float* value;
        private float* mixed;
        private float* gate;
        private float* up;
        private float* scores;
        private float* cosine;
        private float* sine;

        private LanguageModel(GgufFile file, Tokenizer tokenizer)
        {
            header = file;
            Tokenizer = tokenizer;
            family = file.Text("general.architecture");
            if (family is not ("llama" or "qwen2" or "qwen3" or "granite"))
            {
                throw new InvalidDataException($"sanCore cannot run '{family}' models. Use a Qwen3, Qwen2.5, SmolLM2 or Granite 4 model.");
            }

            Name = file.Text("general.name");
            width = Setting("embedding_length");
            feedWidth = Setting("feed_forward_length");
            heads = Setting("attention.head_count");

            // Some files list this for every layer; Connect refuses a model where layers differ
            keyHeads = file.List(family + ".attention.head_count_kv") is { Length: > 0 } perLayer
                ? perLayer[0]
                : (int)file.Number(family + ".attention.head_count_kv", heads);
            headWidth = (int)file.Number(family + ".attention.key_length", heads > 0 ? width / heads : 0);
            layers = new Layer[Setting("block_count")];
            epsilon = (float)file.Number(family + ".attention.layer_norm_rms_epsilon");
            ropeBase = file.Number(family + ".rope.freq_base", 10000);
            swapsHalves = family is "qwen2" or "qwen3";
            embeddingScale = (float)file.Number(family + ".embedding_scale", 1);
            residualScale = (float)file.Number(family + ".residual_scale", 1);
            attentionScale = (float)file.Number(family + ".attention.scale", 0);
            logitScale = (float)file.Number(family + ".logit_scale", 1);
            if (attentionScale == 0)
            {
                attentionScale = 1 / MathF.Sqrt(headWidth);
            }

            int block = TensorMath.BlockLength;
            if (keyHeads < 1 || heads % keyHeads != 0 || headWidth % block != 0 || width % block != 0 || feedWidth % block != 0)
            {
                throw new InvalidDataException("The size of this model is not supported");
            }
        }

        public string Name { get; }

        public Tokenizer Tokenizer { get; }

        /// <summary>How many tokens the model can keep in view.</summary>
        public int ContextLength { get; private set; }

        /// <summary>The score of every token as the next one, after <see cref="Forward"/>.</summary>
        public float* Logits { get; private set; }

        /// <summary>Loads a model, with a pause at every yield. <paramref name="progress"/> gets how much is done, from 0 to 1.</summary>
        public static IEnumerator<bool> Load(Stream file, int context, long freeBytes, Action<float> progress, Action<LanguageModel> done)
        {
            TensorMath.SetUp();
            GgufFile header = new GgufFile(file);
            Tokenizer tokenizer = null;
            foreach (IEnumerator<bool> steps in new[] { header.Read(), null })
            {
                using IEnumerator<bool> part = steps ?? Tokenizer.Create(header, found => tokenizer = found);
                while (part.MoveNext())
                {
                    yield return true;
                }
            }

            LanguageModel model = new LanguageModel(header, tokenizer);
            bool isLoaded = false;
            try
            {
                model.Reserve(context, freeBytes);
                TensorInfo[] tensors = header.Tensors.Values.OrderBy(tensor => tensor.Offset).ToArray();
                for (int i = 0; i < tensors.Length; i++)
                {
                    using IEnumerator<bool> part = model.LoadMatrix(file, tensors[i]);
                    while (part.MoveNext())
                    {
                        progress(file.Position / (float)file.Length);
                        yield return true;
                    }
                }

                model.Connect();
                isLoaded = true;
            }
            finally
            {
                if (!isLoaded)
                {
                    model.Dispose();
                }
            }

            done(model);
        }

        /// <summary>
        /// Lets the model read tokens, which come after the first <paramref name="position"/>
        /// ones it has read before. With <paramref name="wantsLogits"/> it then scores what could follow.
        /// </summary>
        public void Forward(ReadOnlySpan<int> tokens, int position, bool wantsLogits)
        {
            int count = tokens.Length;
            if (count is < 1 or > BatchSize || position < 0 || position + count > ContextLength)
            {
                throw new ArgumentOutOfRangeException(nameof(tokens));
            }

            for (int i = 0; i < count; i++)
            {
                float* x = state + i * width;
                TensorMath.Expand(x, embedding.Data + tokens[i] * TensorMath.SizeOf(embedding.Type, width), embedding.Type, embedding.Blocks);
                Scale(x, width, embeddingScale);
                PreparePosition(i, position + i);
            }

            for (int i = 0; i < layers.Length; i++)
            {
                Attend(layers[i], i, position, count);
                Feed(layers[i], count);
            }

            if (wantsLogits)
            {
                TensorMath.Normalize(normal, state + (count - 1) * width, outputNorm.Floats, width, epsilon);
                Multiply(output, normal, 1, Logits);
                Scale(Logits, Tokenizer.Count, 1 / logitScale);
            }
        }

        public void Dispose()
        {
            foreach (IntPtr block in memory)
            {
                NativeMemory.Free((void*)block);
            }

            memory.Clear();
            layers = null;
        }

        // ---- Loading ----

        private int Setting(string name)
        {
            double value = header.Number(family + "." + name);
            return value is >= 1 and <= 1 << 20 ? (int)value : throw new InvalidDataException("The size of this model is not supported");
        }

        /// <summary>
        /// Takes all memory at once, so that a model that does not fit is refused
        /// before anything is loaded. The kernel stops when it runs out of memory.
        /// </summary>
        private void Reserve(int context, long freeBytes)
        {
            long weights = 0;
            foreach (TensorInfo tensor in header.Tensors.Values)
            {
                weights += TensorMath.SizeOf(StoredType(tensor), tensor.Columns) * tensor.Rows;
            }

            long perPosition = 2L * layers.Length * keyHeads * headWidth / TensorMath.BlockLength * TensorMath.Q8BlockBytes;
            context = Math.Min(context, Setting("context_length"));
            long room = freeBytes - SpareBytes - weights;
            if (room < perPosition * SmallestContext)
            {
                long needed = (weights + SpareBytes + perPosition * SmallestContext) >> 20;
                throw new InvalidDataException($"This model needs {needed} MB of free memory, and there is {freeBytes >> 20} MB. Use a smaller model.");
            }

            ContextLength = (int)Math.Min(context, room / perPosition);
            int batchWidth = BatchSize * Math.Max(width, heads * headWidth);
            keys = Allocate(perPosition / 2 * ContextLength);
            values = Allocate(perPosition / 2 * ContextLength);
            packed = Allocate((long)BatchSize * Math.Max(feedWidth, Math.Max(width, heads * headWidth)) / TensorMath.BlockLength * TensorMath.Q8BlockBytes);
            state = AllocateFloats(batchWidth);
            normal = AllocateFloats(batchWidth);
            query = AllocateFloats(batchWidth);
            key = AllocateFloats(batchWidth);
            value = AllocateFloats(batchWidth);
            mixed = AllocateFloats(batchWidth);
            gate = AllocateFloats(BatchSize * feedWidth);
            up = AllocateFloats(BatchSize * feedWidth);
            scores = AllocateFloats(ContextLength);
            cosine = AllocateFloats(BatchSize * headWidth);
            sine = AllocateFloats(BatchSize * headWidth);
            Logits = AllocateFloats(Tokenizer.Count);
        }

        private float* AllocateFloats(int count) => (float*)Allocate(count * 4L);

        private byte* Allocate(long size)
        {
            void* block = size is > 0 and < uint.MaxValue ? NativeMemory.Alloc((nuint)size) : null;
            if (block == null)
            {
                throw new InvalidDataException("There is not enough memory for this model");
            }

            memory.Add((IntPtr)block);
            return (byte*)block;
        }

        /// <summary>Matrices are kept as Q8 or Q4, because the arithmetic is made for those.</summary>
        private static TensorType StoredType(TensorInfo tensor)
        {
            if (tensor.Rows == 1)
            {
                return TensorType.F32;
            }

            return tensor.Type is TensorType.Q4 or TensorType.Q8 ? tensor.Type : TensorType.Q8;
        }

        private IEnumerator<bool> LoadMatrix(Stream file, TensorInfo tensor)
        {
            TensorType type = StoredType(tensor);
            long size = TensorMath.SizeOf(type, tensor.Columns) * tensor.Rows;
            Matrix matrix = CreateMatrix(tensor, type, size);
            file.Position = tensor.Offset;
            if (type == tensor.Type)
            {
                for (long at = 0; at < size; at += LoadStep)
                {
                    ReadPart(file, matrix, at, (int)Math.Min(LoadStep, size - at));
                    yield return true;
                }

                yield break;
            }

            byte[] row = new byte[TensorMath.SizeOf(tensor.Type, tensor.Columns)];
            float[] numbers = new float[tensor.Columns];
            for (int i = 0; i < tensor.Rows; i++)
            {
                file.ReadExactly(row);
                Convert(tensor.Type, row, numbers, matrix, i);
                yield return true;
            }
        }

        // Iterators cannot use pointers themselves
        private Matrix CreateMatrix(TensorInfo tensor, TensorType type, long size)
        {
            Matrix matrix = new Matrix { Data = Allocate(size), Type = type, Rows = tensor.Rows, Columns = tensor.Columns };
            matrices[tensor.Name] = matrix;
            return matrix;
        }

        private static void ReadPart(Stream file, Matrix matrix, long at, int length)
            => file.ReadExactly(new Span<byte>(matrix.Data + at, length));

        private static void Convert(TensorType from, byte[] row, float[] numbers, Matrix matrix, int rowIndex)
        {
            fixed (byte* data = row)
            fixed (float* floats = numbers)
            {
                if (from == TensorType.F32)
                {
                    row.CopyTo(new Span<byte>(floats, row.Length));
                }
                else
                {
                    TensorMath.Unpack(floats, data, from, numbers.Length);
                }

                if (matrix.Type == TensorType.F32)
                {
                    numbers.CopyTo(new Span<float>(matrix.Floats, numbers.Length));
                }
                else
                {
                    TensorMath.Quantize(matrix.Data + rowIndex * TensorMath.SizeOf(TensorType.Q8, numbers.Length), floats, matrix.Blocks);
                }
            }
        }

        /// <summary>Finds the matrices of each layer, and checks their sizes: a wrong one would read outside the memory.</summary>
        private void Connect()
        {
            int words = Tokenizer.Count;
            int queryWidth = heads * headWidth;
            int keyWidth = keyHeads * headWidth;
            embedding = Take("token_embd.weight", width, words);
            outputNorm = Take("output_norm.weight", width, 1);
            output = matrices.ContainsKey("output.weight") ? Take("output.weight", width, words) : embedding;
            for (int i = 0; i < layers.Length; i++)
            {
                string layer = $"blk.{i}.";
                layers[i] = new Layer
                {
                    AttentionNorm = Take(layer + "attn_norm.weight", width, 1),
                    Query = Take(layer + "attn_q.weight", width, queryWidth),
                    Key = Take(layer + "attn_k.weight", width, keyWidth),
                    Value = Take(layer + "attn_v.weight", width, keyWidth),
                    Output = Take(layer + "attn_output.weight", queryWidth, width),
                    FeedNorm = Take(layer + "ffn_norm.weight", width, 1),
                    Gate = Take(layer + "ffn_gate.weight", width, feedWidth),
                    Up = Take(layer + "ffn_up.weight", width, feedWidth),
                    Down = Take(layer + "ffn_down.weight", feedWidth, width),
                };
                if (family == "qwen3")
                {
                    layers[i].QueryNorm = Take(layer + "attn_q_norm.weight", headWidth, 1);
                    layers[i].KeyNorm = Take(layer + "attn_k_norm.weight", headWidth, 1);
                }
                else if (family == "qwen2")
                {
                    layers[i].QueryBias = Take(layer + "attn_q.bias", queryWidth, 1);
                    layers[i].KeyBias = Take(layer + "attn_k.bias", keyWidth, 1);
                    layers[i].ValueBias = Take(layer + "attn_v.bias", keyWidth, 1);
                }
            }

            matrices.Clear();
        }

        private Matrix Take(string name, int columns, int rows)
        {
            if (!matrices.TryGetValue(name, out Matrix matrix) || matrix.Columns != columns || matrix.Rows != rows)
            {
                throw new InvalidDataException("This model is built differently from what sanCore expects: " + name);
            }

            return matrix;
        }

        // ---- Calculating ----

        private void Attend(Layer layer, int index, int position, int count)
        {
            int queryWidth = heads * headWidth;
            int keyWidth = keyHeads * headWidth;
            int blocks = headWidth / TensorMath.BlockLength;
            int rowBytes = blocks * TensorMath.Q8BlockBytes;
            for (int i = 0; i < count; i++)
            {
                TensorMath.Normalize(normal + i * width, state + i * width, layer.AttentionNorm.Floats, width, epsilon);
            }

            Pack(normal, width, count);
            TensorMath.Multiply(layer.Query.Data, layer.Query.Type, queryWidth, layer.Query.Blocks, packed, count, query);
            TensorMath.Multiply(layer.Key.Data, layer.Key.Type, keyWidth, layer.Key.Blocks, packed, count, key);
            TensorMath.Multiply(layer.Value.Data, layer.Value.Type, keyWidth, layer.Value.Blocks, packed, count, value);
            for (int i = 0; i < count; i++)
            {
                Add(query + i * queryWidth, layer.QueryBias, queryWidth);
                Add(key + i * keyWidth, layer.KeyBias, keyWidth);
                Add(value + i * keyWidth, layer.ValueBias, keyWidth);
                for (int head = 0; head < keyHeads; head++)
                {
                    float* k = key + i * keyWidth + head * headWidth;
                    if (layer.KeyNorm != null)
                    {
                        TensorMath.Normalize(k, k, layer.KeyNorm.Floats, headWidth, epsilon);
                    }

                    Rotate(k, i);
                    TensorMath.Quantize(Remembered(keys, index, head, rowBytes) + (long)(position + i) * rowBytes, k, blocks);
                    TensorMath.Quantize(Remembered(values, index, head, rowBytes) + (long)(position + i) * rowBytes, value + i * keyWidth + head * headWidth, blocks);
                }
            }

            byte* packedQuery = stackalloc byte[rowBytes];
            int shared = heads / keyHeads;
            for (int i = 0; i < count; i++)
            {
                for (int head = 0; head < heads; head++)
                {
                    float* q = query + i * queryWidth + head * headWidth;
                    if (layer.QueryNorm != null)
                    {
                        TensorMath.Normalize(q, q, layer.QueryNorm.Floats, headWidth, epsilon);
                    }

                    Rotate(q, i);
                    TensorMath.Quantize(packedQuery, q, blocks);
                    TensorMath.Attend(mixed + i * queryWidth + head * headWidth, packedQuery, Remembered(keys, index, head / shared, rowBytes),
                        Remembered(values, index, head / shared, rowBytes), position + i + 1, blocks, attentionScale, scores);
                }
            }

            Multiply(layer.Output, mixed, count, normal);
            AddScaled(state, normal, count * width, residualScale);
        }

        private void Feed(Layer layer, int count)
        {
            for (int i = 0; i < count; i++)
            {
                TensorMath.Normalize(normal + i * width, state + i * width, layer.FeedNorm.Floats, width, epsilon);
            }

            Pack(normal, width, count);
            TensorMath.Multiply(layer.Gate.Data, layer.Gate.Type, feedWidth, layer.Gate.Blocks, packed, count, gate);
            TensorMath.Multiply(layer.Up.Data, layer.Up.Type, feedWidth, layer.Up.Blocks, packed, count, up);
            TensorMath.Gate(gate, up, count * feedWidth);
            Multiply(layer.Down, gate, count, normal);
            AddScaled(state, normal, count * width, residualScale);
        }

        private byte* Remembered(byte* all, int layer, int head, int rowBytes)
            => all + ((long)layer * keyHeads + head) * ContextLength * rowBytes;

        private void Pack(float* x, int columns, int count)
            => TensorMath.Quantize(packed, x, columns / TensorMath.BlockLength * count);

        private void Multiply(Matrix matrix, float* x, int count, float* result)
        {
            Pack(x, matrix.Columns, count);
            TensorMath.Multiply(matrix.Data, matrix.Type, matrix.Rows, matrix.Blocks, packed, count, result);
        }

        private void PreparePosition(int slot, int position)
        {
            int half = headWidth / 2;
            for (int i = 0; i < half; i++)
            {
                double angle = position / Math.Pow(ropeBase, (double)i / half);
                cosine[slot * half + i] = (float)Math.Cos(angle);
                sine[slot * half + i] = (float)Math.Sin(angle);
            }
        }

        /// <summary>Tells the model where a word is, by turning pairs of numbers by an angle that depends on the position.</summary>
        private void Rotate(float* x, int slot)
        {
            int half = headWidth / 2;
            float* cos = cosine + slot * half;
            float* sin = sine + slot * half;
            int step = swapsHalves ? 1 : 2;
            int partner = swapsHalves ? half : 1;
            for (int i = 0; i < half; i++)
            {
                float* first = x + i * step;
                float a = *first;
                float b = first[partner];
                *first = a * cos[i] - b * sin[i];
                first[partner] = a * sin[i] + b * cos[i];
            }
        }

        private static void Add(float* x, Matrix bias, int count)
        {
            if (bias != null)
            {
                AddScaled(x, bias.Floats, count, 1);
            }
        }

        private static void AddScaled(float* x, float* y, int count, float scale)
        {
            for (int i = 0; i < count; i++)
            {
                x[i] += y[i] * scale;
            }
        }

        private static void Scale(float* x, int count, float scale)
        {
            for (int i = 0; scale != 1 && i < count; i++)
            {
                x[i] *= scale;
            }
        }
    }
}
