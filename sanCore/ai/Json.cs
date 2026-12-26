/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace sanCore.ai
{
    /// <summary>
    /// Reads and writes the bit of JSON that a language model uses to ask for a
    /// tool. It is forgiving, because small models forget a bracket now and then.
    /// Objects become dictionaries; everything else becomes text.
    /// </summary>
    public static class Json
    {
        private const int MaxDepth = 8;

        /// <summary>The object at the start of a text, or null when there is none.</summary>
        public static Dictionary<string, object> ReadObject(string text)
        {
            int at = text.IndexOf('{');
            return at < 0 ? null : ReadObject(text, ref at, 0);
        }

        public static string Quote(string text)
        {
            StringBuilder result = new StringBuilder("\"");
            foreach (char c in text)
            {
                result.Append(c switch
                {
                    '"' => "\\\"",
                    '\\' => "\\\\",
                    '\n' => "\\n",
                    '\r' => "",
                    '\t' => "\\t",
                    _ => c < ' ' ? " " : c.ToString(),
                });
            }

            return result.Append('"').ToString();
        }

        private static Dictionary<string, object> ReadObject(string text, ref int at, int depth)
        {
            Dictionary<string, object> result = new Dictionary<string, object>();
            at++;
            while (true)
            {
                SkipTo(text, ref at, '"', '}');
                if (at >= text.Length || text[at] == '}')
                {
                    at++;
                    return result;
                }

                string name = ReadText(text, ref at);
                SkipTo(text, ref at, ':', '}');
                if (at >= text.Length || text[at] == '}')
                {
                    at++;
                    return result;
                }

                at++;
                result[name] = ReadValue(text, ref at, depth + 1);
            }
        }

        private static object ReadValue(string text, ref int at, int depth)
        {
            while (at < text.Length && char.IsWhiteSpace(text[at]))
            {
                at++;
            }

            if (at < text.Length && text[at] == '"')
            {
                return ReadText(text, ref at);
            }

            if (at < text.Length && text[at] == '{' && depth < MaxDepth)
            {
                return ReadObject(text, ref at, depth);
            }

            int start = at;
            while (at < text.Length && text[at] is not (',' or '}' or '\n'))
            {
                at++;
            }

            return text.Substring(start, at - start).Trim();
        }

        private static string ReadText(string text, ref int at)
        {
            StringBuilder result = new StringBuilder();
            at++;
            while (at < text.Length && text[at] != '"')
            {
                char c = text[at++];
                if (c != '\\' || at >= text.Length)
                {
                    result.Append(c);
                    continue;
                }

                c = text[at++];
                if (c == 'u' && at + 4 <= text.Length && ushort.TryParse(text.AsSpan(at, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ushort code))
                {
                    result.Append((char)code);
                    at += 4;
                }
                else
                {
                    result.Append(c switch { 'n' => '\n', 't' => '\t', 'r' => '\r', _ => c });
                }
            }

            at++;
            return result.ToString();
        }

        private static void SkipTo(string text, ref int at, char first, char second)
        {
            while (at < text.Length && text[at] != first && text[at] != second)
            {
                at++;
            }
        }
    }
}
