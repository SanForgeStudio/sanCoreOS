/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;
using System.Collections.Generic;

namespace sanCore.ai
{
    /// <summary>Picks the next token: usually the best one, sometimes another good one, so that answers do not get stuck.</summary>
    public sealed unsafe class Sampler
    {
        private const int Candidates = 20;
        private const float KeepShare = 0.8f; // of the total chance
        private const int RepeatWindow = 64;
        private const float RepeatPenalty = 1.08f;

        private readonly Random random = new Random();
        private readonly int[] best = new int[Candidates];
        private readonly float[] scores = new float[Candidates];

        /// <param name="temperature">0 always takes the best token, which is best for programs. Higher values vary more, and avoid repeating.</param>
        public int Pick(float* logits, int count, IReadOnlyList<int> answer, float temperature)
        {
            // Not for programs, which have to repeat the same names and numbers
            for (int i = Math.Max(0, answer.Count - RepeatWindow); temperature > 0 && i < answer.Count; i++)
            {
                ref float logit = ref logits[answer[i]];
                logit = logit > 0 ? logit / RepeatPenalty : logit * RepeatPenalty;
            }

            FindBest(logits, count);
            if (temperature <= 0)
            {
                return best[0];
            }

            float total = 0;
            float highest = scores[0];
            for (int i = 0; i < Candidates; i++)
            {
                scores[i] = MathF.Exp((scores[i] - highest) / temperature);
                total += scores[i];
            }

            // Leave out the unlikely tail
            float kept = 0;
            int last = 0;
            while (last < Candidates && kept < total * KeepShare)
            {
                kept += scores[last++];
            }

            float pick = random.NextSingle() * kept;
            for (int i = 0; i < last; i++)
            {
                pick -= scores[i];
                if (pick <= 0)
                {
                    return best[i];
                }
            }

            return best[0];
        }

        /// <summary>The highest scores, in order.</summary>
        private void FindBest(float* logits, int count)
        {
            Array.Fill(scores, float.NegativeInfinity);
            for (int i = 0; i < count; i++)
            {
                if (logits[i] <= scores[Candidates - 1])
                {
                    continue;
                }

                int at = Candidates - 1;
                for (; at > 0 && scores[at - 1] < logits[i]; at--)
                {
                    scores[at] = scores[at - 1];
                    best[at] = best[at - 1];
                }

                scores[at] = logits[i];
                best[at] = i;
            }
        }
    }
}
