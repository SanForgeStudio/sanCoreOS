/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;
using System.Collections.Generic;
using System.Text;

namespace sanCore.ai
{
    /// <summary>
    /// Lets the model answer. It knows what the model has read already, so of a
    /// longer and longer conversation only the new part has to be read.
    /// </summary>
    public sealed unsafe class ModelSession
    {
        private readonly LanguageModel model;
        private readonly Sampler sampler = new Sampler();
        private readonly List<int> seen = new List<int>();

        public ModelSession(LanguageModel model)
        {
            this.model = model;
            Format = new ChatFormat(model.Tokenizer);
        }

        public ChatFormat Format { get; }

        public int ContextLength => model.ContextLength;

        /// <summary>Reads a conversation without answering yet, so that the answer comes sooner later.</summary>
        public void Read(IReadOnlyList<int> prompt, Action<float> progress, Func<bool> isCancelled) => Read(prompt, progress, isCancelled, false);

        /// <summary>
        /// Writes an answer, and gives each piece of text as it comes. Returns the
        /// tokens of the answer. Runs until the model is done or there is no more room.
        /// </summary>
        public List<int> Answer(IReadOnlyList<int> prompt, float temperature, int maxTokens, Action<string> write, Func<bool> isCancelled)
        {
            List<int> answer = new List<int>();
            Decoder decoder = Encoding.UTF8.GetDecoder(); // one character can be spread over tokens
            char[] characters = new char[1024];
            if (!Read(prompt, _ => { }, isCancelled, true))
            {
                return answer;
            }

            while (!isCancelled())
            {
                int token = sampler.Pick(model.Logits, model.Tokenizer.Count, answer, temperature);
                if (Format.IsEnd(token))
                {
                    break;
                }

                answer.Add(token);
                ReadOnlySpan<byte> bytes = model.Tokenizer.BytesOf(token);
                int length = decoder.GetChars(bytes.Slice(0, Math.Min(bytes.Length, characters.Length)), characters, false);
                write(new string(characters, 0, length));
                if (answer.Count >= maxTokens || seen.Count >= model.ContextLength)
                {
                    break;
                }

                ReadOnlySpan<int> next = stackalloc int[] { token };
                model.Forward(next, seen.Count, true);
                seen.Add(token);
            }

            return answer;
        }

        private bool Read(IReadOnlyList<int> prompt, Action<float> progress, Func<bool> isCancelled, bool wantsLogits)
        {
            int same = 0;
            while (same < seen.Count && same < prompt.Count && seen[same] == prompt[same])
            {
                same++;
            }

            // The last token is always read again, because its scores are needed
            same = Math.Min(same, prompt.Count - 1);
            seen.RemoveRange(same, seen.Count - same);
            Span<int> batch = stackalloc int[LanguageModel.BatchSize];
            while (seen.Count < prompt.Count)
            {
                if (isCancelled())
                {
                    return false;
                }

                int start = seen.Count;
                int count = Math.Min(batch.Length, prompt.Count - start);
                for (int i = 0; i < count; i++)
                {
                    batch[i] = prompt[start + i];
                }

                model.Forward(batch.Slice(0, count), start, wantsLogits && start + count == prompt.Count);
                for (int i = 0; i < count; i++)
                {
                    seen.Add(batch[i]);
                }

                progress((float)seen.Count / prompt.Count);
            }

            return true;
        }
    }
}
