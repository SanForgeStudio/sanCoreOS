/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;

namespace sanCore.web
{
    public enum PageFont
    {
        Sans,
        Bold,
        Mono,
    }

    public enum Display
    {
        Inline,
        Block,
        Flex, // children next to each other
        None,
    }

    public enum Align
    {
        Left,
        Center,
        Right,
    }

    /// <summary>How an element looks. Copied from the element around it, and then changed by its tag and the CSS.</summary>
    public struct PageStyle
    {
        private const int SmallestText = 11;
        private const int LargestText = 44;
        private const int MostSpace = 80;
        private const int MediumText = 16;

        private static readonly Color linkColor = Color.FromArgb(20, 70, 190);

        // These carry over to everything inside an element
        public Color Color;
        public Color Behind; // the background this is drawn on
        public int Size;
        public bool IsBold;
        public bool IsMono;
        public bool IsUnderlined;
        public bool KeepsSpaces;
        public bool IsUpperCase;
        public bool HasNoBullets;
        public Align Align;
        public string Link;
        public Color? TextBackground; // of a part of a line, such as a link that looks like a button

        // These are for the element itself
        public Display Display;
        public Color? Background;
        public int SpaceAround; // above and below
        public int Indent;
        public int Padding;
        public int? Width; // in pixels, or below 0 for a percentage
        public int? Height;

        public static PageStyle Page => new PageStyle { Color = Color.Black, Behind = Color.White, Size = MediumText };

        public readonly PageFont Font => IsMono ? PageFont.Mono : IsBold ? PageFont.Bold : PageFont.Sans;

        /// <summary>The style of an element inside this one.</summary>
        public readonly PageStyle For(HtmlNode node, StyleSheet sheet)
        {
            PageStyle style = this;
            style.Display = Display.Inline;
            style.Background = null;
            style.SpaceAround = 0;
            style.Indent = 0;
            style.Padding = 0;
            style.Width = null;
            style.Height = null;
            style.ApplyTag(node);
            style.ApplyAttributes(node);
            foreach ((string name, string value) in sheet.For(node))
            {
                style.Apply(name, value, Size);
            }

            if (node.Has("hidden"))
            {
                style.Display = Display.None;
            }

            if (style.Background is Color background)
            {
                style.Behind = background;
                style.TextBackground = style.Display == Display.Inline ? background : null;
            }

            style.KeepReadable();
            return style;
        }

        private void ApplyTag(HtmlNode node)
        {
            switch (node.Tag)
            {
                case "h1":
                    Heading(28, 14);
                    break;
                case "h2":
                    Heading(23, 12);
                    break;
                case "h3":
                    Heading(19, 10);
                    break;
                case "h4" or "h5" or "h6":
                    Heading(MediumText, 8);
                    break;
                case "p" or "figure" or "dl" or "fieldset":
                    Display = Display.Block;
                    SpaceAround = 10;
                    break;
                case "ul" or "ol" or "menu":
                    Display = Display.Block;
                    SpaceAround = 6;
                    Indent = 28;
                    HasNoBullets = false;
                    break;
                case "blockquote" or "dd":
                    Display = Display.Block;
                    SpaceAround = 6;
                    Indent = 28;
                    break;
                case "pre":
                    Display = Display.Block;
                    SpaceAround = 10;
                    KeepsSpaces = true;
                    IsMono = true;
                    Size = 14;
                    break;
                case "code" or "tt" or "kbd" or "samp":
                    IsMono = true;
                    Size = Math.Min(Size, 14);
                    break;
                case "b" or "strong" or "th":
                    IsBold = true;
                    break;
                case "small" or "sub" or "sup":
                    Size = Math.Max(SmallestText, Size - 3);
                    break;
                case "u" or "ins":
                    IsUnderlined = true;
                    break;
                case "a" when node.Has("href"):
                    Color = linkColor;
                    IsUnderlined = true;
                    Link = node.Get("href");
                    break;
                case "center":
                    Display = Display.Block;
                    Align = Align.Center;
                    break;
                case "address" or "article" or "aside" or "details" or "div" or "dt" or "figcaption" or "footer" or "form" or "header"
                    or "html" or "legend" or "li" or "main" or "nav" or "section" or "summary" or "table" or "hr" or "caption" or "hgroup" or "search":
                    Display = Display.Block;
                    break;
                case "script" or "style" or "title" or "svg" or "template" or "iframe" or "math" or "head" or "meta" or "link" or "base"
                    or "video" or "audio" or "canvas" or "object" or "embed" or "datalist" or "dialog" or "source" or "track" or "param" or "map":
                    Display = Display.None;
                    break;
            }

            if (node.Tag == "table")
            {
                Align = Align.Left; // old pages center the table, not the text in it
            }
        }

        private void Heading(int size, int space)
        {
            Display = Display.Block;
            Size = size;
            IsBold = true;
            SpaceAround = space;
        }

        /// <summary>The attributes that did this before CSS.</summary>
        private void ApplyAttributes(HtmlNode node)
        {
            foreach (KeyValuePair<string, string> attribute in node.Attributes)
            {
                switch (attribute.Key)
                {
                    case "bgcolor":
                        Background = ParseColor(attribute.Value) ?? Background;
                        break;
                    case "text":
                        Color = ParseColor(attribute.Value) ?? Color;
                        break;
                    case "color" when node.Tag == "font":
                        Color = ParseColor(attribute.Value) ?? Color;
                        break;
                    case "align" when node.Tag != "table" && node.Tag != "img":
                        Align = ParseAlign(attribute.Value) ?? Align;
                        break;
                    case "width" when node.Tag is "table" or "td" or "th" or "img":
                        Width = ParseLength(attribute.Value, Size) ?? Width;
                        break;
                    case "height" when node.Tag == "img":
                        Height = ParseLength(attribute.Value, Size) ?? Height;
                        break;
                }
            }
        }

        private void Apply(string name, string value, int sizeAround)
        {
            switch (name)
            {
                case "color":
                    Color = ParseColor(value) ?? Color;
                    break;
                case "background-color" or "background":
                    ApplyBackground(value);
                    break;
                case "display":
                    Display = value switch
                    {
                        "none" => Display.None,
                        "block" or "grid" or "list-item" or "table" or "flow-root" => Display.Block,
                        "flex" or "inline-flex" => Display.Flex,
                        "inline" or "inline-block" => Display.Inline,
                        _ => Display,
                    };
                    break;
                case "flex-direction" when value.StartsWith("column", StringComparison.Ordinal) && Display == Display.Flex:
                    Display = Display.Block;
                    break;
                case "visibility" when value == "hidden":
                    Display = Display.None;
                    break;
                case "font-weight":
                    IsBold = value is "bold" or "bolder" || (int.TryParse(value, out int weight) && weight >= 600);
                    break;
                case "font-size":
                    Size = Math.Clamp(ParseLength(value, sizeAround) is int size ? size < 0 ? -size * sizeAround / 100 : size : Size, SmallestText, LargestText);
                    break;
                case "font-family":
                    IsMono = value.Contains("mono", StringComparison.OrdinalIgnoreCase) || value.Contains("courier", StringComparison.OrdinalIgnoreCase);
                    break;
                case "text-align":
                    Align = ParseAlign(value) ?? Align;
                    break;
                case "text-decoration" or "text-decoration-line":
                    IsUnderlined = value.Contains("underline");
                    break;
                case "text-transform":
                    IsUpperCase = value == "uppercase";
                    break;
                case "white-space":
                    KeepsSpaces = value.StartsWith("pre", StringComparison.Ordinal);
                    break;
                case "list-style" or "list-style-type":
                    HasNoBullets = value.Contains("none");
                    break;
                case "margin-top" or "margin-bottom" or "margin":
                    SpaceAround = Space(value) ?? SpaceAround;
                    break;
                case "margin-left":
                    Indent = Space(value) ?? Indent;
                    break;
                case "padding" or "padding-left":
                    Padding = Space(value) ?? Padding;
                    break;
                case "width":
                    Width = ParseLength(value, Size) ?? Width;
                    break;
                case "height":
                    Height = ParseLength(value, Size) ?? Height;
                    break;
            }
        }

        private void ApplyBackground(string value)
        {
            foreach (string word in SplitOutsideBrackets(value))
            {
                if (ParseColor(word) is Color found)
                {
                    Background = found;
                    return;
                }
            }

            if (value is "none" or "transparent")
            {
                Background = null;
            }
        }

        private readonly int? Space(string value)
        {
            string first = value.Split(' ')[0];
            return ParseLength(first, Size) is int space and >= 0 ? Math.Min(space, MostSpace) : null;
        }

        /// <summary>Text on a picture that is not shown, or on a color that this browser missed, must stay readable.</summary>
        private void KeepReadable()
        {
            const int LeastDifference = 60;
            if (Math.Abs(Brightness(Color) - Brightness(Behind)) < LeastDifference)
            {
                Color = Brightness(Behind) > 128 ? Color.Black : Color.White;
            }
        }

        private static int Brightness(Color color) => (color.R * 299 + color.G * 587 + color.B * 114) / 1000;

        private static Align? ParseAlign(string value) => value.ToLowerInvariant() switch
        {
            "center" or "middle" => Align.Center,
            "right" or "end" => Align.Right,
            "left" or "start" or "justify" => Align.Left,
            _ => null,
        };

        /// <summary>A length in pixels, a percentage as a number below 0, or null for anything else.</summary>
        private static int? ParseLength(string value, int textSize)
        {
            value = value.Trim().ToLowerInvariant();
            int end = 0;
            while (end < value.Length && (char.IsAsciiDigit(value[end]) || value[end] is '.' or '-'))
            {
                end++;
            }

            if (!double.TryParse(value.AsSpan(0, end), CultureInfo.InvariantCulture, out double number) || Math.Abs(number) > 10000)
            {
                return value switch
                {
                    "small" => 13,
                    "medium" => MediumText,
                    "large" => 18,
                    "x-large" => 24,
                    _ => null,
                };
            }

            return value.Substring(end) switch
            {
                "" or "px" => (int)Math.Max(0, number),
                "%" => number > 0 ? -(int)Math.Max(1, number) : 0,
                "em" => (int)Math.Max(0, number * textSize),
                "rem" => (int)Math.Max(0, number * MediumText),
                "pt" => (int)Math.Max(0, number * 4 / 3),
                _ => null,
            };
        }

        private static Color? ParseColor(string value)
        {
            value = value.Trim().ToLowerInvariant();
            if (value.StartsWith('#'))
            {
                return ParseHex(value.Substring(1));
            }

            if (value.StartsWith("rgb", StringComparison.Ordinal))
            {
                return ParseRgb(value);
            }

            if (value is "" or "transparent" || !char.IsAsciiLetter(value[0]))
            {
                return null;
            }

            Color named = Color.FromName(value);
            return named.IsKnownColor && !named.IsSystemColor ? Color.FromArgb(named.R, named.G, named.B) : null;
        }

        private static Color? ParseHex(string hex)
        {
            if (hex.Length is 3 or 4)
            {
                hex = string.Concat(hex[0], hex[0]) + string.Concat(hex[1], hex[1]) + string.Concat(hex[2], hex[2]);
            }

            if (hex.Length is not (6 or 8) || !int.TryParse(hex.AsSpan(0, 6), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int color))
            {
                return null;
            }

            return Color.FromArgb(color >> 16 & 0xFF, color >> 8 & 0xFF, color & 0xFF);
        }

        private static Color? ParseRgb(string value)
        {
            const double LeastVisible = 0.5;
            string[] numbers = value.Substring(value.IndexOf('(') + 1).TrimEnd(')').Split(new[] { ',', ' ', '/' }, StringSplitOptions.RemoveEmptyEntries);
            if (numbers.Length < 3
                || !double.TryParse(numbers[0], CultureInfo.InvariantCulture, out double red)
                || !double.TryParse(numbers[1], CultureInfo.InvariantCulture, out double green)
                || !double.TryParse(numbers[2], CultureInfo.InvariantCulture, out double blue))
            {
                return null;
            }

            // Nothing is see-through here, so what is mostly invisible is left out
            if (numbers.Length > 3 && double.TryParse(numbers[3].TrimEnd('%'), CultureInfo.InvariantCulture, out double alpha)
                && (numbers[3].EndsWith('%') ? alpha / 100 : alpha) < LeastVisible)
            {
                return null;
            }

            return Color.FromArgb((int)Math.Clamp(red, 0, 255), (int)Math.Clamp(green, 0, 255), (int)Math.Clamp(blue, 0, 255));
        }

        private static IEnumerable<string> SplitOutsideBrackets(string value)
        {
            int depth = 0;
            int start = 0;
            for (int i = 0; i < value.Length; i++)
            {
                depth += value[i] == '(' ? 1 : value[i] == ')' ? -1 : 0;
                if (value[i] == ' ' && depth == 0)
                {
                    yield return value.Substring(start, i - start);
                    start = i + 1;
                }
            }

            yield return value.Substring(start);
        }
    }
}
