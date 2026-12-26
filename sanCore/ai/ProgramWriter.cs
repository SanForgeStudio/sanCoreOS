/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;
using System.Collections.Generic;
using sanCore.lang;

namespace sanCore.ai
{
    /// <summary>
    /// Lets the model write a SanScript program. The compiler checks it, and the
    /// model gets its mistakes back to try again.
    /// </summary>
    public sealed class ProgramWriter
    {
        private const int Attempts = 2;
        private const int MaxTokens = 900;
        private const float Temperature = 0;

        private readonly ModelSession session;

        public ProgramWriter(ModelSession session)
        {
            this.session = session;
        }

        /// <summary>The last program that was written.</summary>
        public string Source { get; private set; } = "";

        /// <summary>What is still wrong with it, or null when it is fine.</summary>
        public string Mistake { get; private set; }

        /// <summary>Runs on a background thread. <paramref name="example"/> is a program that is a bit like it, or null. <paramref name="progress"/> gets how many lines there are so far.</summary>
        public void Write(string description, string example, Action<int> progress, Func<bool> isCancelled)
        {
            List<int> prompt = session.Format.Message(ChatFormat.System, Prompts.ProgramWriter);
            string request = example == null
                ? "Write this SanScript program: " + description
                : $"This SanScript program works:\n\n{example}\nChange it into this program, and keep what still fits: {description}";
            prompt.AddRange(session.Format.Message(ChatFormat.User, "", request));
            for (int attempt = 0; attempt < Attempts && !isCancelled(); attempt++)
            {
                List<int> start = session.Format.AnswerStart();
                if (prompt.Count + start.Count + MaxTokens > session.ContextLength)
                {
                    return;
                }

                prompt.AddRange(start);
                string text = "";
                List<int> answer = session.Answer(prompt, Temperature, MaxTokens, piece =>
                {
                    text += piece;
                    if (piece.Contains('\n'))
                    {
                        progress(text.Split('\n').Length);
                    }
                }, isCancelled);

                Source = CodeIn(text);
                Mistake = Check(Source);
                if (Mistake == null)
                {
                    return;
                }

                prompt.AddRange(answer);
                prompt.AddRange(session.Format.AnswerEnd());
                prompt.AddRange(session.Format.Message(ChatFormat.User, "", $"SanScript stops with this mistake: {Mistake} Write the whole program again without it."));
            }
        }

        private static string Check(string source)
        {
            if (source == "")
            {
                return "There is no program.";
            }

            try
            {
                Compiler.Compile(source);
                return null;
            }
            catch (ScriptError error)
            {
                string[] lines = source.Split('\n');
                string line = error.Line >= 1 && error.Line <= lines.Length ? lines[error.Line - 1].Trim() : "";
                return $"Line {error.Line}, \"{line}\": {error.Message}";
            }
        }

        /// <summary>Models like to put code between lines with ```.</summary>
        private static string CodeIn(string text)
        {
            const string Fence = "```";
            int start = text.IndexOf(Fence, StringComparison.Ordinal);
            if (start >= 0)
            {
                int line = text.IndexOf('\n', start);
                int end = line < 0 ? -1 : text.IndexOf(Fence, line, StringComparison.Ordinal);
                text = line < 0 ? "" : text.Substring(line + 1, (end < 0 ? text.Length : end) - line - 1);
            }

            return text.Replace("\r", "").Trim();
        }
    }
}
