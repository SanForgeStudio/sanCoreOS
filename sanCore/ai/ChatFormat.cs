/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System.Collections.Generic;
using System.IO;

namespace sanCore.ai
{
    /// <summary>
    /// How a model expects a conversation to be written down. Qwen and SmolLM use
    /// one way (ChatML) and Granite another.
    /// </summary>
    public sealed class ChatFormat
    {
        public const string System = "system";
        public const string User = "user";
        public const string Assistant = "assistant";

        private readonly Tokenizer tokenizer;
        private readonly string start;
        private readonly string afterRole;
        private readonly string end;

        public ChatFormat(Tokenizer tokenizer)
        {
            this.tokenizer = tokenizer;
            if (tokenizer.Special("<|im_start|>") >= 0 && tokenizer.Special("<|im_end|>") >= 0)
            {
                start = "<|im_start|>";
                afterRole = "\n";
                end = "<|im_end|>";
            }
            else if (tokenizer.Special("<|start_of_role|>") >= 0 && tokenizer.Special("<|end_of_role|>") >= 0)
            {
                start = "<|start_of_role|>";
                afterRole = "<|end_of_role|>";
                end = "<|end_of_text|>";
            }
            else
            {
                throw new InvalidDataException("This model is not made for conversations. Use an 'Instruct' model.");
            }
        }

        public bool IsEnd(int token) => token == tokenizer.Special(end) || token == tokenizer.Special("<|endoftext|>");

        /// <summary>
        /// One message. Only <paramref name="trusted"/> text, written by sanCore itself,
        /// may contain markers; in <paramref name="text"/> they are plain text.
        /// </summary>
        public List<int> Message(string role, string trusted, string text = "", string trustedEnd = "")
        {
            List<int> tokens = new List<int>();
            EncodeTrusted(start + role + afterRole + trusted, tokens);
            tokenizer.Encode(text, tokens);
            EncodeTrusted(trustedEnd + end + "\n", tokens);
            return tokens;
        }

        /// <summary>The start of an answer, for the model to go on from.</summary>
        public List<int> AnswerStart()
        {
            List<int> tokens = new List<int>();

            // Qwen3 thinks aloud first, which takes too long on one processor core
            string noThinking = tokenizer.Special("<think>") >= 0 ? "<think>\n\n</think>\n\n" : "";
            EncodeTrusted(start + Assistant + afterRole + noThinking, tokens);
            return tokens;
        }

        public List<int> AnswerEnd()
        {
            List<int> tokens = new List<int>();
            EncodeTrusted(end + "\n", tokens);
            return tokens;
        }

        private void EncodeTrusted(string text, List<int> tokens)
        {
            int plainStart = 0;
            for (int at = text.IndexOf('<'); at >= 0; at = text.IndexOf('<', at + 1))
            {
                int close = text.IndexOf('>', at);
                int marker = close < 0 ? -1 : tokenizer.Special(text.Substring(at, close + 1 - at));
                if (marker >= 0)
                {
                    tokenizer.Encode(text.Substring(plainStart, at - plainStart), tokens);
                    tokens.Add(marker);
                    plainStart = close + 1;
                    at = close;
                }
            }

            tokenizer.Encode(text.Substring(plainStart), tokens);
        }
    }
}
