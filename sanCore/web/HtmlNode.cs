/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;
using System.Collections.Generic;
using System.Text;

namespace sanCore.web
{
    /// <summary>One element of a page, or a piece of text between elements.</summary>
    public sealed class HtmlNode
    {
        private static readonly Dictionary<string, string> noAttributes = new Dictionary<string, string>();

        public HtmlNode(string tag)
        {
            Tag = tag;
        }

        /// <summary>The name in lower case, or "" for text.</summary>
        public string Tag { get; }
        public string Text { get; init; } = "";
        public HtmlNode Parent { get; private set; }
        public List<HtmlNode> Children { get; } = new List<HtmlNode>();
        public Dictionary<string, string> Attributes { get; init; } = noAttributes;
        public bool IsText => Tag == "";

        public string Get(string attribute) => Attributes.GetValueOrDefault(attribute, "");

        public bool Has(string attribute) => Attributes.ContainsKey(attribute);

        public void Add(HtmlNode child)
        {
            child.Parent = this;
            Children.Add(child);
        }

        public HtmlNode Ancestor(string tag)
        {
            HtmlNode node = Parent;
            while (node != null && node.Tag != tag)
            {
                node = node.Parent;
            }

            return node;
        }

        /// <summary>Everything inside this element, in the order of the page.</summary>
        public IEnumerable<HtmlNode> Descendants()
        {
            Stack<HtmlNode> waiting = new Stack<HtmlNode>();
            waiting.Push(this);
            while (waiting.Count > 0)
            {
                HtmlNode node = waiting.Pop();
                if (node != this)
                {
                    yield return node;
                }

                for (int i = node.Children.Count - 1; i >= 0; i--)
                {
                    waiting.Push(node.Children[i]);
                }
            }
        }

        public HtmlNode Find(string tag)
        {
            foreach (HtmlNode node in Descendants())
            {
                if (node.Tag == tag)
                {
                    return node;
                }
            }

            return null;
        }

        /// <summary>All text inside, with every run of spaces and line ends as one space.</summary>
        public string InnerText()
        {
            StringBuilder text = new StringBuilder();
            foreach (HtmlNode node in Descendants())
            {
                if (node.Parent.Tag is not ("svg" or "script" or "style" or "math"))
                {
                    text.Append(node.Text);
                }
            }

            return string.Join(' ', text.ToString().Split((char[])null, StringSplitOptions.RemoveEmptyEntries));
        }
    }
}
