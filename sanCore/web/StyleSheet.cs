/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace sanCore.web
{
    /// <summary>
    /// The CSS rules of a page. It knows selectors made of tags, classes and ids,
    /// such as "nav a.active"; rules with anything else are left out.
    /// </summary>
    public sealed class StyleSheet
    {
        private const int MostRules = 20000;
        private const int MostNested = 8;

        private sealed class Part
        {
            public string Tag;
            public string Id;
            public readonly List<string> Classes = new List<string>();
        }

        private sealed class Rule
        {
            public Part[] Parts; // the last one is the element itself, the others are around it
            public int Weight;
            public int Order;
            public List<(string Name, string Value)> Values;
        }

        private readonly Dictionary<string, List<Rule>> rules = new Dictionary<string, List<Rule>>();
        private readonly Dictionary<string, string> variables = new Dictionary<string, string>();
        private readonly int pageWidth;
        private int count;

        public StyleSheet(int pageWidth)
        {
            this.pageWidth = pageWidth;
        }

        public void Add(string css) => ReadRules(WithoutComments(css), 0);

        /// <summary>The values for an element, the ones that win last. Its own style attribute comes after all rules.</summary>
        public List<(string Name, string Value)> For(HtmlNode node)
        {
            List<Rule> found = new List<Rule>();
            Collect(node.Tag, node, found);
            string id = node.Get("id");
            if (id != "")
            {
                Collect("#" + id, node, found);
            }

            foreach (string name in ClassesOf(node))
            {
                Collect("." + name, node, found);
            }

            found.Sort((a, b) => a.Weight != b.Weight ? a.Weight.CompareTo(b.Weight) : a.Order.CompareTo(b.Order));
            List<(string, string)> values = new List<(string, string)>();
            foreach (Rule rule in found)
            {
                foreach ((string name, string value) in rule.Values)
                {
                    values.Add((name, Resolve(value, 0)));
                }
            }

            string own = node.Get("style");
            if (own != "")
            {
                foreach ((string name, string value) in ReadValues(own))
                {
                    values.Add((name, Resolve(value, 0)));
                }
            }

            return values;
        }

        private void Collect(string key, HtmlNode node, List<Rule> found)
        {
            if (!rules.TryGetValue(key, out List<Rule> candidates))
            {
                return;
            }

            foreach (Rule rule in candidates)
            {
                if (Matches(rule, node))
                {
                    found.Add(rule);
                }
            }
        }

        private static bool Matches(Rule rule, HtmlNode node)
        {
            int part = rule.Parts.Length - 1;
            if (!Matches(rule.Parts[part], node))
            {
                return false;
            }

            part--;
            for (HtmlNode around = node.Parent; around != null && part >= 0; around = around.Parent)
            {
                if (Matches(rule.Parts[part], around))
                {
                    part--;
                }
            }

            return part < 0;
        }

        private static bool Matches(Part part, HtmlNode node)
        {
            if ((part.Tag != null && part.Tag != node.Tag) || (part.Id != null && part.Id != node.Get("id")))
            {
                return false;
            }

            if (part.Classes.Count == 0)
            {
                return true;
            }

            string[] classes = ClassesOf(node);
            foreach (string name in part.Classes)
            {
                if (Array.IndexOf(classes, name) < 0)
                {
                    return false;
                }
            }

            return true;
        }

        private static string[] ClassesOf(HtmlNode node)
        {
            string names = node.Get("class");
            return names == "" ? Array.Empty<string>() : names.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
        }

        private void ReadRules(string css, int nested)
        {
            int place = 0;
            while (place < css.Length && count < MostRules)
            {
                int open = css.IndexOf('{', place);
                if (open < 0)
                {
                    return;
                }

                string head = css.Substring(place, open - place);
                int statement = head.LastIndexOf(';'); // an @import or @charset before the rule
                head = head.Substring(statement + 1).Trim();
                int close = EndOfBlock(css, open);
                string body = css.Substring(open + 1, close - open - 1);
                place = close + 1;
                if (!head.StartsWith('@'))
                {
                    AddRule(head, body);
                }
                else if (nested < MostNested && head.StartsWith("@media", StringComparison.OrdinalIgnoreCase) && IsForThisScreen(head.ToLowerInvariant()))
                {
                    ReadRules(body, nested + 1);
                }
            }
        }

        private void AddRule(string selectors, string body)
        {
            List<(string Name, string Value)> values = null;
            foreach (string selector in selectors.Split(','))
            {
                string trimmed = selector.Trim();
                if (trimmed is ":root" or "html" or "body" or ":root body")
                {
                    foreach ((string name, string value) in values ??= ReadValues(body))
                    {
                        if (name.StartsWith("--", StringComparison.Ordinal))
                        {
                            variables[name] = value;
                        }
                    }

                    trimmed = "html";
                }

                Part[] parts = ReadSelector(trimmed, out int weight);
                if (parts == null)
                {
                    continue;
                }

                values ??= ReadValues(body);
                Part last = parts[parts.Length - 1];
                string key = last.Id != null ? "#" + last.Id : last.Classes.Count > 0 ? "." + last.Classes[0] : last.Tag;
                if (!rules.TryGetValue(key, out List<Rule> list))
                {
                    rules[key] = list = new List<Rule>();
                }

                list.Add(new Rule { Parts = parts, Weight = weight, Order = count++, Values = values });
            }
        }

        private static Part[] ReadSelector(string selector, out int weight)
        {
            weight = 0;
            if (selector == "" || selector.AsSpan().IndexOfAny(":[+~*()\\") >= 0)
            {
                return null;
            }

            string[] words = selector.Replace(">", " ").Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
            if (words.Length == 0)
            {
                return null;
            }

            Part[] parts = new Part[words.Length];
            for (int i = 0; i < words.Length; i++)
            {
                parts[i] = ReadPart(words[i], ref weight);
            }

            return parts;
        }

        private static Part ReadPart(string word, ref int weight)
        {
            const int IdWeight = 10000;
            const int ClassWeight = 100;
            Part part = new Part();
            int start = 0;
            while (start < word.Length)
            {
                int end = word.AsSpan(start + 1).IndexOfAny('.', '#');
                end = end < 0 ? word.Length : start + 1 + end;
                string piece = word.Substring(start, end - start);
                start = end;
                if (piece[0] == '#')
                {
                    part.Id = piece.Substring(1);
                    weight += IdWeight;
                }
                else if (piece[0] == '.')
                {
                    part.Classes.Add(piece.Substring(1));
                    weight += ClassWeight;
                }
                else
                {
                    part.Tag = piece.ToLowerInvariant();
                    weight++;
                }
            }

            return part;
        }

        private static List<(string Name, string Value)> ReadValues(string body)
        {
            List<(string, string)> values = new List<(string, string)>();
            foreach (string line in body.Split(';'))
            {
                int colon = line.IndexOf(':');
                if (colon > 0)
                {
                    string value = line.Substring(colon + 1).Replace("!important", "").Trim();
                    values.Add((line.Substring(0, colon).Trim().ToLowerInvariant(), value));
                }
            }

            return values;
        }

        /// <summary>Fills in var(--name) and var(--name, otherwise).</summary>
        private string Resolve(string value, int nested)
        {
            int start = value.IndexOf("var(", StringComparison.Ordinal);
            if (start < 0 || nested > MostNested)
            {
                return value;
            }

            int depth = 0;
            int end = start + 3;
            for (; end < value.Length; end++)
            {
                depth += value[end] == '(' ? 1 : value[end] == ')' ? -1 : 0;
                if (depth == 0)
                {
                    break;
                }
            }

            string inside = value.Substring(start + 4, Math.Max(0, Math.Min(end, value.Length) - start - 4));
            int comma = inside.IndexOf(',');
            string name = (comma < 0 ? inside : inside.Substring(0, comma)).Trim();
            string otherwise = comma < 0 ? "" : inside.Substring(comma + 1).Trim();
            string rest = end + 1 < value.Length ? value.Substring(end + 1) : "";
            return Resolve(value.Substring(0, start) + variables.GetValueOrDefault(name, otherwise) + rest, nested + 1);
        }

        private bool IsForThisScreen(string condition)
        {
            if (condition.Contains("print") || condition.Contains("prefers") || condition.Contains("not ") || condition.Contains("orientation: portrait"))
            {
                return false;
            }

            return (NumberAfter(condition, "min-width") ?? 0) <= pageWidth && (NumberAfter(condition, "max-width") ?? int.MaxValue) >= pageWidth;
        }

        private static double? NumberAfter(string condition, string name)
        {
            const int PixelsPerEm = 16;
            int start = condition.IndexOf(name, StringComparison.Ordinal);
            if (start < 0)
            {
                return null;
            }

            start += name.Length;
            while (start < condition.Length && condition[start] is ':' or ' ')
            {
                start++;
            }

            int end = start;
            while (end < condition.Length && (char.IsAsciiDigit(condition[end]) || condition[end] == '.'))
            {
                end++;
            }

            if (!double.TryParse(condition.AsSpan(start, end - start), CultureInfo.InvariantCulture, out double number))
            {
                return null;
            }

            return condition.AsSpan(end).StartsWith("em") || condition.AsSpan(end).StartsWith("rem") ? number * PixelsPerEm : number;
        }

        private static int EndOfBlock(string css, int open)
        {
            int depth = 0;
            for (int i = open; i < css.Length; i++)
            {
                depth += css[i] == '{' ? 1 : css[i] == '}' ? -1 : 0;
                if (depth == 0)
                {
                    return i;
                }
            }

            return css.Length;
        }

        private static string WithoutComments(string css)
        {
            StringBuilder text = new StringBuilder(css.Length);
            int place = 0;
            while (true)
            {
                int start = css.IndexOf("/*", place, StringComparison.Ordinal);
                if (start < 0)
                {
                    return text.Append(css, place, css.Length - place).ToString();
                }

                text.Append(css, place, start - place);
                int end = css.IndexOf("*/", start + 2, StringComparison.Ordinal);
                if (end < 0)
                {
                    return text.ToString();
                }

                place = end + 2;
            }
        }
    }
}
