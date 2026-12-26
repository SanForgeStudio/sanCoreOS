/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;
using System.Text;

namespace sanCore.ai
{
    /// <summary>Splits what the model writes in text for the user and a request for a tool, while it is still writing.</summary>
    public sealed class AnswerFilter
    {
        private const string CallStart = "<tool_call>";
        private const string CallEnd = "</tool_call>";
        private const string BareCallStart = "{\"name\":";

        private readonly Action<string> show;
        private readonly StringBuilder all = new StringBuilder();
        private int shown;
        private bool hasText;

        public AnswerFilter(Action<string> show)
        {
            this.show = show;
        }

        /// <summary>The request for a tool, or null when the model wants none.</summary>
        public string ToolCall { get; private set; }

        /// <summary>True when the model has asked for a tool, so it must wait for the result.</summary>
        public bool IsComplete { get; private set; }

        public void Add(string piece)
        {
            all.Append(piece);
            string text = all.ToString();
            if (StartsBareCall(text))
            {
                return;
            }

            int call = text.IndexOf(CallStart, StringComparison.Ordinal);
            if (call < 0)
            {
                // Keep back what could be the start of a marker
                int marker = text.LastIndexOf('<');
                bool isUnsure = marker >= shown && CallStart.StartsWith(text.Substring(marker), StringComparison.Ordinal);
                Show(text, isUnsure ? marker : text.Length);
                return;
            }

            Show(text, call);
            ToolCall = text.Substring(call + CallStart.Length);
            int end = ToolCall.IndexOf(CallEnd, StringComparison.Ordinal);
            if (end >= 0)
            {
                ToolCall = ToolCall.Substring(0, end);
                IsComplete = true;
            }
        }

        /// <summary>Shows what was kept back.</summary>
        public void Finish()
        {
            string text = all.ToString();
            if (ToolCall == null && text.TrimStart().StartsWith(BareCallStart, StringComparison.Ordinal))
            {
                ToolCall = text;
            }
            else if (ToolCall == null)
            {
                Show(text, text.Length);
            }
        }

        /// <summary>Small models sometimes forget the marker, and write only the request itself.</summary>
        private static bool StartsBareCall(string text)
        {
            text = text.TrimStart();
            return text.StartsWith(BareCallStart, StringComparison.Ordinal) || BareCallStart.StartsWith(text, StringComparison.Ordinal);
        }

        private void Show(string text, int end)
        {
            if (end <= shown)
            {
                return;
            }

            string part = text.Substring(shown, end - shown);
            shown = end;
            part = hasText ? part : part.TrimStart();
            if (part != "")
            {
                hasText = true;
                show(part);
            }
        }
    }
}
