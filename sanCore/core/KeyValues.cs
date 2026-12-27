/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;
using System.Collections.Generic;
using System.Text;

namespace sanCore.core
{
    /// <summary>The simplest settings text there is: one "name: value" per line. Lines that start with # are remarks.</summary>
    public static class KeyValues
    {
        public static Dictionary<string, string> Parse(string text)
        {
            Dictionary<string, string> values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string line in text.Split('\n'))
            {
                int colon = line.IndexOf(':');
                if (colon > 0 && !line.StartsWith('#'))
                {
                    values[line.Substring(0, colon).Trim()] = line.Substring(colon + 1).Trim();
                }
            }

            return values;
        }

        public static string Write(IEnumerable<KeyValuePair<string, string>> values)
        {
            StringBuilder text = new StringBuilder();
            foreach (KeyValuePair<string, string> pair in values)
            {
                text.Append(pair.Key).Append(": ").Append(pair.Value.Replace('\n', ' ').Replace('\r', ' ')).Append('\n');
            }

            return text.ToString();
        }
    }
}
