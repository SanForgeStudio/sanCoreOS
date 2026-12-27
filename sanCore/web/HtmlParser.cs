/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;
using System.Collections.Generic;
using System.Net;

namespace sanCore.web
{
    /// <summary>Turns the text of a page into elements. Like every browser, it never refuses a page with mistakes.</summary>
    public sealed class HtmlParser
    {
        private const int MostNodes = 60000;
        private const int DeepestLevel = 150;

        private static readonly HashSet<string> emptyTags = new HashSet<string>
        {
            "area", "base", "br", "col", "embed", "hr", "img", "input", "link", "meta", "param", "source", "track", "wbr",
        };

        /// <summary>What is inside these is not a part of the page itself, or only text.</summary>
        private static readonly HashSet<string> rawTags = new HashSet<string>
        {
            "script", "style", "textarea", "title", "svg", "template", "iframe", "math",
        };

        private static readonly HashSet<string> paragraphEnders = new HashSet<string>
        {
            "address", "article", "aside", "blockquote", "center", "details", "div", "dl", "fieldset", "figure", "footer", "form",
            "h1", "h2", "h3", "h4", "h5", "h6", "header", "hr", "main", "nav", "ol", "p", "pre", "section", "table", "ul",
        };

        /// <summary>Which open elements a new one closes, and which element stops the search for them.</summary>
        private static readonly Dictionary<string, (string[] Closes, string[] StopAt)> closers = new Dictionary<string, (string[], string[])>
        {
            ["li"] = (new[] { "li" }, new[] { "ul", "ol", "menu" }),
            ["dt"] = (new[] { "dt", "dd" }, new[] { "dl" }),
            ["dd"] = (new[] { "dt", "dd" }, new[] { "dl" }),
            ["option"] = (new[] { "option" }, new[] { "select" }),
            ["td"] = (new[] { "td", "th" }, new[] { "tr", "table" }),
            ["th"] = (new[] { "td", "th" }, new[] { "tr", "table" }),
            ["tr"] = (new[] { "tr" }, new[] { "table" }),
            ["tbody"] = (new[] { "thead", "tbody", "tfoot" }, new[] { "table" }),
            ["thead"] = (new[] { "thead", "tbody", "tfoot" }, new[] { "table" }),
            ["tfoot"] = (new[] { "thead", "tbody", "tfoot" }, new[] { "table" }),
        };

        private readonly string html;
        private readonly HtmlNode root = new HtmlNode("html") { Attributes = new Dictionary<string, string>() };
        private HtmlNode current;
        private int place;
        private int count;
        private int level;

        private HtmlParser(string html)
        {
            this.html = html;
            current = root;
        }

        public static HtmlNode Parse(string html)
        {
            HtmlParser parser = new HtmlParser(html);
            parser.ReadAll();
            return parser.root;
        }

        private void ReadAll()
        {
            while (place < html.Length && count < MostNodes)
            {
                int tag = html.IndexOf('<', place);
                if (tag < 0)
                {
                    tag = html.Length;
                }

                AddText(html.Substring(place, tag - place));
                place = tag;
                if (place < html.Length)
                {
                    ReadTag();
                }
            }
        }

        private void ReadTag()
        {
            char next = place + 1 < html.Length ? html[place + 1] : ' ';
            if (string.CompareOrdinal(html, place, "<!--", 0, 4) == 0)
            {
                SkipPast("-->", 4);
            }
            else if (next is '!' or '?')
            {
                SkipPast(">", 1);
            }
            else if (next == '/')
            {
                place += 2;
                string name = ReadName();
                SkipPast(">", 0);
                Close(name);
            }
            else if (char.IsAsciiLetter(next))
            {
                place++;
                Open(ReadName());
            }
            else
            {
                AddText("<"); // a loose "<", as in "1 < 2"
                place++;
            }
        }

        private void Open(string name)
        {
            Dictionary<string, string> attributes = ReadAttributes(out bool isClosed);
            if (name is "html" or "body" or "head")
            {
                // One root is enough, but its colors count
                foreach (KeyValuePair<string, string> attribute in attributes)
                {
                    root.Attributes.TryAdd(attribute.Key, attribute.Value);
                }

                return;
            }

            if (paragraphEnders.Contains(name))
            {
                CloseNearest(new[] { "p" }, new[] { "td", "th", "li", "table", "button" });
            }

            if (closers.TryGetValue(name, out (string[] Closes, string[] StopAt) rule))
            {
                CloseNearest(rule.Closes, rule.StopAt);
            }

            HtmlNode node = new HtmlNode(name) { Attributes = attributes };
            current.Add(node);
            count++;
            if (rawTags.Contains(name) && !isClosed)
            {
                int end = html.IndexOf("</" + name, place, StringComparison.OrdinalIgnoreCase);
                end = end < 0 ? html.Length : end;
                string text = html.Substring(place, end - place);
                node.Add(new HtmlNode("") { Text = name is "textarea" or "title" ? WebUtility.HtmlDecode(text) : text });
                place = end;
                SkipPast(">", 0);
            }
            else if (!emptyTags.Contains(name) && !isClosed && level < DeepestLevel)
            {
                current = node;
                level++;
            }
        }

        private void Close(string name)
        {
            HtmlNode node = current;
            int up = 1;
            while (node != root && node.Tag != name)
            {
                // A stray </div> in a table cell must not close the table around it
                if (node.Tag == "table" && name != "table")
                {
                    return;
                }

                node = node.Parent;
                up++;
            }

            if (node != root)
            {
                current = node.Parent;
                level -= up;
            }
        }

        private void CloseNearest(string[] tags, string[] stopAt)
        {
            for (HtmlNode node = current; node != root; node = node.Parent)
            {
                if (Array.IndexOf(tags, node.Tag) >= 0)
                {
                    Close(node.Tag);
                    return;
                }

                if (Array.IndexOf(stopAt, node.Tag) >= 0)
                {
                    return;
                }
            }
        }

        private void AddText(string text)
        {
            if (text != "")
            {
                current.Add(new HtmlNode("") { Text = WebUtility.HtmlDecode(text) });
                count++;
            }
        }

        private string ReadName()
        {
            int start = place;
            while (place < html.Length && !char.IsWhiteSpace(html[place]) && html[place] is not ('>' or '/'))
            {
                place++;
            }

            return html.Substring(start, place - start).ToLowerInvariant();
        }

        private Dictionary<string, string> ReadAttributes(out bool isClosed)
        {
            Dictionary<string, string> attributes = new Dictionary<string, string>();
            isClosed = false;
            while (place < html.Length && html[place] != '>')
            {
                if (char.IsWhiteSpace(html[place]) || html[place] == '/')
                {
                    isClosed = html[place] == '/';
                    place++;
                    continue;
                }

                isClosed = false;
                int start = place;
                while (place < html.Length && !char.IsWhiteSpace(html[place]) && html[place] is not ('=' or '>' or '/'))
                {
                    place++;
                }

                string name = html.Substring(start, place - start).ToLowerInvariant();
                SkipSpaces();
                string value = "";
                if (place < html.Length && html[place] == '=')
                {
                    place++;
                    SkipSpaces();
                    value = ReadValue();
                }

                attributes.TryAdd(name, value);
            }

            place = Math.Min(place + 1, html.Length);
            return attributes;
        }

        private string ReadValue()
        {
            if (place >= html.Length)
            {
                return "";
            }

            int start = place;
            char quote = html[place];
            if (quote is '"' or '\'')
            {
                start++;
                int end = html.IndexOf(quote, start);
                end = end < 0 ? html.Length : end;
                place = end + 1;
                return WebUtility.HtmlDecode(html.Substring(start, end - start));
            }

            while (place < html.Length && !char.IsWhiteSpace(html[place]) && html[place] != '>')
            {
                place++;
            }

            return WebUtility.HtmlDecode(html.Substring(start, place - start));
        }

        private void SkipSpaces()
        {
            while (place < html.Length && char.IsWhiteSpace(html[place]))
            {
                place++;
            }
        }

        private void SkipPast(string text, int from)
        {
            int found = place + from <= html.Length ? html.IndexOf(text, place + from, StringComparison.Ordinal) : -1;
            place = found < 0 ? html.Length : found + text.Length;
        }
    }
}
