/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;
using System.Collections.Generic;

namespace sanCore.ai
{
    /// <summary>The messages so far. When they no longer fit, the oldest are forgotten.</summary>
    public sealed class Conversation
    {
        private readonly ModelSession session;
        private readonly List<int> system;
        private readonly List<(bool IsQuestion, List<int> Tokens)> messages = new List<(bool, List<int>)>();

        public Conversation(ModelSession session, string systemText)
        {
            this.session = session;
            system = session.Format.Message(ChatFormat.System, systemText);
        }

        public void AddQuestion(string text) => messages.Add((true, session.Format.Message(ChatFormat.User, "", text)));

        public void AddToolResult(string text)
            => messages.Add((false, session.Format.Message(ChatFormat.User, "<tool_response>\n", text, "\n</tool_response>")));

        public void AddAnswer(List<int> answer)
        {
            List<int> tokens = session.Format.AnswerStart();
            tokens.AddRange(answer);
            tokens.AddRange(session.Format.AnswerEnd());
            messages.Add((false, tokens));
        }

        /// <summary>Everything for the model to answer to, with at least <paramref name="room"/> tokens left for the answer.</summary>
        public List<int> Prompt(int room)
        {
            int most = session.ContextLength - room;
            if (Length() > most)
            {
                // Forget more than needed, because after this the model has to read everything again
                while (Length() > most / 2 && DropOldest())
                {
                }
            }

            List<int> prompt = new List<int>(system);
            foreach ((bool _, List<int> tokens) in messages)
            {
                prompt.AddRange(tokens);
            }

            prompt.AddRange(session.Format.AnswerStart());
            if (prompt.Count > most)
            {
                throw new InvalidOperationException("That is too much text for me to read at once.");
            }

            return prompt;
        }

        public List<int> SystemPrompt() => system;

        /// <summary>Takes out the last question and what came after it, for when it cannot be answered.</summary>
        public void Undo()
        {
            int last = messages.FindLastIndex(message => message.IsQuestion);
            if (last >= 0)
            {
                messages.RemoveRange(last, messages.Count - last);
            }
        }

        private int Length()
        {
            int length = system.Count;
            foreach ((bool _, List<int> tokens) in messages)
            {
                length += tokens.Count;
            }

            return length;
        }

        /// <summary>Drops the oldest question with its answer, but never the question being answered now.</summary>
        private bool DropOldest()
        {
            int next = messages.FindIndex(1, message => message.IsQuestion);
            if (next < 0)
            {
                return false;
            }

            messages.RemoveRange(0, next);
            return true;
        }
    }
}
