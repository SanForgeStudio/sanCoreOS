/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;
using System.Collections.Generic;
using System.Drawing;
using Cosmos.Kernel.System.Graphics.Fonts;

namespace sanCore.web
{
    /// <summary>One thing to draw: a colored area, a piece of text, a picture or a form control.</summary>
    public sealed class PageItem
    {
        public Rectangle Area;
        public Color Color;
        public Color Behind;
        public Color? Background; // behind a piece of text
        public string Text;
        public TrueTypeFont Font;
        public int Size;
        public bool IsUnderlined;
        public string Link;
        public PageImage Image;
        public FormControl Control;
    }

    /// <summary>
    /// Gives everything on a page a place. It works from top to bottom: blocks go under each other,
    /// text flows in lines, and tables and rows share the width.
    /// </summary>
    public sealed class PageLayout
    {
        private const int SideMargin = 16;
        private const int CellPadding = 5;
        private const int ColumnGap = 12;
        private const int NarrowestColumn = 24;
        private const int DefaultImageSize = 24;
        private const int LineGap = 3;
        private const int DeepestNesting = 60;

        private readonly StyleSheet sheet;
        private readonly Func<HtmlNode, PageImage> imageFor;
        private readonly Func<HtmlNode, FormControl> controlFor;
        private readonly Dictionary<HtmlNode, PageStyle> styles = new Dictionary<HtmlNode, PageStyle>();
        private readonly Dictionary<HtmlNode, (int Least, int Best)> widths = new Dictionary<HtmlNode, (int, int)>();
        private int nesting;

        // The line of text that is being filled
        private readonly List<PageItem> line = new List<PageItem>();
        private int lineLeft;
        private int lineWidth;
        private int lineX;
        private int lineTop;
        private int lineHeight;
        private bool spaceWaits;
        private Align lineAlign;

        private PageLayout(StyleSheet sheet, Func<HtmlNode, PageImage> imageFor, Func<HtmlNode, FormControl> controlFor)
        {
            this.sheet = sheet;
            this.imageFor = imageFor;
            this.controlFor = controlFor;
        }

        public List<PageItem> Items { get; } = new List<PageItem>();
        public Dictionary<string, int> Places { get; } = new Dictionary<string, int>(); // of what a link with # points to
        public int Height { get; private set; }
        public Color Background { get; private set; }

        public static PageLayout Make(HtmlNode root, int width, StyleSheet sheet, Func<HtmlNode, PageImage> imageFor, Func<HtmlNode, FormControl> controlFor)
        {
            PageLayout layout = new PageLayout(sheet, imageFor, controlFor);
            PageStyle style = PageStyle.Page.For(root, sheet);
            style.Width = null;
            style.Display = Display.Block;
            layout.styles[root] = style;
            layout.Background = style.Behind;
            layout.StartLines(SideMargin, width - 2 * SideMargin, SideMargin, style);
            layout.Children(root, style);
            layout.EndLine();
            layout.Height = layout.lineTop + SideMargin;
            return layout;
        }

        private PageStyle StyleOf(HtmlNode node)
        {
            if (!styles.TryGetValue(node, out PageStyle style))
            {
                styles[node] = style = StyleOf(node.Parent).For(node, sheet);
            }

            return style;
        }

        private void Children(HtmlNode node, PageStyle style)
        {
            foreach (HtmlNode child in node.Children)
            {
                Place(child, style);
            }
        }

        private void Place(HtmlNode node, PageStyle around)
        {
            if (node.IsText)
            {
                PlaceText(node.Text, around);
                return;
            }

            PageStyle style = StyleOf(node);
            if (style.Display == Display.None || nesting >= DeepestNesting)
            {
                return;
            }

            nesting++;
            NotePlace(node);
            switch (node.Tag)
            {
                case "br":
                    BreakLine(style);
                    break;
                case "img":
                    PlaceImage(node, style);
                    break;
                case "button" when controlFor(node) is not { Form: not null }:
                    Children(node, style); // only a script could do something with it
                    break;
                case "input" or "select" or "textarea" or "button":
                    PlaceControl(node, style);
                    break;
                case "hr":
                    EndLine();
                    AddBox(new Rectangle(lineLeft, lineTop + 8, lineWidth, 1), Color.FromArgb(150, 150, 150));
                    lineTop += 17;
                    break;
                default:
                    if (style.Display == Display.Inline)
                    {
                        Children(node, style);
                    }
                    else
                    {
                        PlaceBlock(node, style);
                    }

                    break;
            }

            nesting--;
        }

        private void NotePlace(HtmlNode node)
        {
            string name = node.Get("id");
            if (name == "" && node.Tag == "a")
            {
                name = node.Get("name");
            }

            if (name != "")
            {
                Places.TryAdd(name, lineTop);
            }
        }

        private void PlaceBlock(HtmlNode node, PageStyle style)
        {
            EndLine();
            (int left, int width, Align align) = (lineLeft, lineWidth, lineAlign);
            lineTop += style.SpaceAround;
            int top = lineTop;
            int inset = Math.Min(style.Indent, width / 4);
            int available = width - inset;
            int inner = style.Width is int wanted && node.Tag != "table" ? Fit(InPixels(wanted, available), available) : available;
            int blockLeft = left + inset;
            int boxPlace = Items.Count;
            int padding = Math.Min(style.Padding, inner / 6);

            StartLines(blockLeft + padding, inner - 2 * padding, top + padding, style);
            if (node.Tag == "li")
            {
                PlaceBullet(node, style);
            }

            if (node.Tag == "table")
            {
                PlaceTable(node, style);
            }
            else if (style.Display == Display.Flex)
            {
                PlaceRow(CellsOf(node), style, ColumnGap, true);
            }
            else
            {
                Children(node, style);
            }

            EndLine();
            if (style.Background is Color color)
            {
                Items.Insert(boxPlace, new PageItem { Area = new Rectangle(blockLeft, top, inner, Math.Max(0, lineTop + padding - top)), Color = color });
            }

            StartLines(left, width, lineTop + padding + style.SpaceAround, style);
            lineAlign = align;
        }

        private void PlaceBullet(HtmlNode node, PageStyle style)
        {
            const int BulletSpace = 8;
            if (style.HasNoBullets || node.Parent.Tag is not ("ul" or "ol" or "menu"))
            {
                return;
            }

            string bullet = "•";
            if (node.Parent.Tag == "ol")
            {
                int number = int.TryParse(node.Parent.Get("start"), out int start) ? start : 1;
                foreach (HtmlNode other in node.Parent.Children)
                {
                    if (other == node)
                    {
                        break;
                    }

                    number += other.Tag == "li" ? 1 : 0;
                }

                bullet = (int.TryParse(node.Get("value"), out int own) ? own : number) + ".";
            }

            TrueTypeFont font = PageFonts.For(PageFont.Sans);
            int width = font.MeasureString(bullet, style.Size);
            Items.Add(new PageItem
            {
                Area = new Rectangle(lineLeft - width - BulletSpace, lineTop, width, font.GetLineHeight(style.Size)),
                Text = bullet,
                Font = font,
                Size = style.Size,
                Color = style.Color,
            });
        }

        // Lines of text

        private void StartLines(int left, int width, int top, PageStyle style)
        {
            lineLeft = left;
            lineWidth = Math.Max(NarrowestColumn, width);
            lineTop = top;
            lineX = 0;
            lineHeight = 0;
            spaceWaits = false;
            lineAlign = style.Align;
        }

        private void PlaceText(string text, PageStyle style)
        {
            if (style.IsUpperCase)
            {
                text = text.ToUpperInvariant();
            }

            if (style.KeepsSpaces)
            {
                PlaceExactText(text, style);
                return;
            }

            int start = 0;
            while (start < text.Length)
            {
                if (IsSpace(text[start]))
                {
                    spaceWaits = true;
                    start++;
                    continue;
                }

                int end = start;
                while (end < text.Length && !IsSpace(text[end]))
                {
                    end++;
                }

                PlaceWord(text.Substring(start, end - start), style);
                start = end;
            }
        }

        private void PlaceExactText(string text, PageStyle style)
        {
            const string Tab = "    ";
            string[] lines = text.Replace("\r", "").Replace("\t", Tab).Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                if (i > 0)
                {
                    BreakLine(style);
                }

                if (lines[i] != "")
                {
                    PlacePieces(lines[i], style);
                }
            }
        }

        private void PlaceWord(string word, PageStyle style)
        {
            TrueTypeFont font = PageFonts.For(style.Font);
            int space = spaceWaits && lineX > 0 ? font.MeasureString(" ", style.Size) : 0;
            int width = font.MeasureString(word, style.Size);
            if (lineX > 0 && lineX + space + width > lineWidth)
            {
                EndLine();
                space = 0;
            }

            spaceWaits = false;
            if (space > 0)
            {
                PageItem last = line[line.Count - 1];
                bool isSame = last.Text != null && LooksLike(last, font, style);
                if (isSame)
                {
                    // One longer piece draws faster, and keeps the line under a link whole
                    last.Text += " ";
                    last.Area.Width += space;
                }

                lineX += space;
            }

            while (width > lineWidth && word.Length > 1)
            {
                // A word longer than the line, such as a web address
                int length = word.Length;
                while (length > 1 && font.MeasureString(word.Substring(0, length), style.Size) > lineWidth)
                {
                    length = length * 3 / 4;
                }

                PlacePieces(word.Substring(0, length), style);
                EndLine();
                word = word.Substring(length);
                width = font.MeasureString(word, style.Size);
            }

            PlacePieces(word, style);
        }

        private void PlacePieces(string text, PageStyle style)
        {
            foreach ((string piece, TrueTypeFont font) in PageFonts.Split(text, PageFonts.For(style.Font)))
            {
                int width = font.MeasureString(piece, style.Size);
                PageItem last = line.Count > 0 ? line[line.Count - 1] : null;
                if (last?.Text != null && last.Area.Right == lineX && LooksLike(last, font, style))
                {
                    last.Text += piece;
                    last.Area.Width += width;
                    lineX += width;
                    continue;
                }

                PlaceItem(new PageItem
                {
                    Text = piece,
                    Font = font,
                    Size = style.Size,
                    Color = style.Color,
                    Behind = style.Behind,
                    Background = style.TextBackground,
                    IsUnderlined = style.IsUnderlined,
                    Link = style.Link,
                }, width, font.GetLineHeight(style.Size));
            }
        }

        private static bool LooksLike(PageItem item, TrueTypeFont font, PageStyle style)
            => item.Font == font && item.Size == style.Size && item.Link == style.Link && item.Color == style.Color
                && item.IsUnderlined == style.IsUnderlined && item.Background == style.TextBackground;

        /// <summary>Adds something to the end of the line; where it ends up vertically follows in <see cref="EndLine"/>.</summary>
        private void PlaceItem(PageItem item, int width, int height)
        {
            item.Area = new Rectangle(lineX, 0, width, height);
            line.Add(item);
            lineX += width;
            lineHeight = Math.Max(lineHeight, height);
        }

        private void PlaceWhole(PageItem item, int width, int height)
        {
            const int Space = 4;
            int space = spaceWaits && lineX > 0 ? Space : 0;
            if (lineX > 0 && lineX + space + width > lineWidth)
            {
                EndLine();
                space = 0;
            }

            spaceWaits = false;
            lineX += space;
            PlaceItem(item, width, height);
        }

        private void BreakLine(PageStyle style)
        {
            if (line.Count == 0)
            {
                lineTop += PageFonts.For(style.Font).GetLineHeight(style.Size);
            }

            EndLine();
        }

        private void EndLine()
        {
            int shift = lineAlign switch
            {
                Align.Center => Math.Max(0, (lineWidth - lineX) / 2),
                Align.Right => Math.Max(0, lineWidth - lineX),
                _ => 0,
            };
            foreach (PageItem item in line)
            {
                item.Area.X += lineLeft + shift;
                item.Area.Y = lineTop + lineHeight - item.Area.Height; // on the bottom of the line
                Items.Add(item);
            }

            line.Clear();
            lineTop += lineHeight + (lineHeight > 0 ? LineGap : 0);
            lineX = 0;
            lineHeight = 0;
            spaceWaits = false;
        }

        // Pictures and controls

        private void PlaceImage(HtmlNode node, PageStyle style)
        {
            PageImage image = imageFor(node);
            (int width, int height) = SizeOf(image, style, lineWidth);
            if (width <= 1 || height <= 1)
            {
                return; // these count visitors
            }

            string alt = node.Get("alt");
            if (image == null && alt != "")
            {
                PlaceText(alt, style);
                return;
            }

            if (image != null || style.Width != null)
            {
                PlaceWhole(new PageItem { Image = image, Link = style.Link, Behind = style.Behind, Color = Color.FromArgb(200, 200, 205) }, width, height);
            }
        }

        private static (int Width, int Height) SizeOf(PageImage image, PageStyle style, int widest)
        {
            int ownWidth = image?.Width ?? DefaultImageSize;
            int ownHeight = image?.Height ?? DefaultImageSize;
            int width = style.Width is int givenWidth ? InPixels(givenWidth, widest) : 0;
            int height = style.Height is int givenHeight and > 0 ? givenHeight : 0;
            if (width == 0)
            {
                width = height == 0 ? ownWidth : (int)((long)ownWidth * height / ownHeight);
            }

            if (height == 0)
            {
                height = (int)((long)ownHeight * width / ownWidth);
            }

            if (width > widest)
            {
                height = (int)((long)height * widest / width);
                width = widest;
            }

            return (width, height);
        }

        private void PlaceControl(HtmlNode node, PageStyle style)
        {
            FormControl control = controlFor(node);
            if (control == null || control.Kind == ControlKind.Hidden)
            {
                return;
            }

            (int width, int height) = SizeOf(control);
            PlaceWhole(new PageItem { Control = control, Behind = style.Behind }, Math.Min(width, lineWidth), height);
        }

        private static (int Width, int Height) SizeOf(FormControl control)
        {
            const int Height = 30;
            const int CharacterWidth = 9;
            const int Padding = 28;
            const int BoxSize = 20;
            const int WidestList = 300;
            TrueTypeFont font = PageFonts.For(PageFont.Sans);
            switch (control.Kind)
            {
                case ControlKind.CheckBox or ControlKind.Radio:
                    return (BoxSize, BoxSize);
                case ControlKind.Button:
                    return (font.MeasureString(control.Label, gui.Theme.Normal) + Padding, Height);
                case ControlKind.Select:
                    int widest = 0;
                    foreach ((string label, _) in control.Choices)
                    {
                        widest = Math.Max(widest, font.MeasureString(label, gui.Theme.Normal));
                    }

                    return (Math.Min(widest, WidestList) + 2 * Padding, Height);
                default:
                    return (control.Characters * CharacterWidth + Padding, Height);
            }
        }

        // Tables and rows

        private void PlaceTable(HtmlNode table, PageStyle style)
        {
            List<HtmlNode> captions = new List<HtmlNode>();
            List<List<HtmlNode>> rows = new List<List<HtmlNode>>();
            CollectRows(table, rows, captions);
            foreach (HtmlNode caption in captions)
            {
                Place(caption, style);
            }

            EndLine();
            int columns = 0;
            foreach (List<HtmlNode> row in rows)
            {
                int count = 0;
                foreach (HtmlNode cell in row)
                {
                    count += SpanOf(cell);
                }

                columns = Math.Max(columns, count);
            }

            if (columns == 0)
            {
                return;
            }

            int available = style.Width is int wanted ? Fit(InPixels(wanted, lineWidth), lineWidth) : lineWidth;
            int[] shared = Share(rows, columns, available, style.Width != null);
            foreach (List<HtmlNode> row in rows)
            {
                if (row.Count > 0)
                {
                    PlaceCells(row, shared, 0, style, CellPadding);
                }
            }
        }

        private void CollectRows(HtmlNode node, List<List<HtmlNode>> rows, List<HtmlNode> captions)
        {
            foreach (HtmlNode child in node.Children)
            {
                if (child.Tag == "caption")
                {
                    captions.Add(child);
                }
                else if (child.Tag == "tr" && StyleOf(child).Display != Display.None)
                {
                    rows.Add(child.Children.FindAll(cell => cell.Tag is "td" or "th" && StyleOf(cell).Display != Display.None));
                }
                else if (child.Tag is "thead" or "tbody" or "tfoot" && StyleOf(child).Display != Display.None)
                {
                    CollectRows(child, rows, captions);
                }
            }
        }

        private List<HtmlNode> CellsOf(HtmlNode node)
            => node.Children.FindAll(child => child.IsText ? !string.IsNullOrWhiteSpace(child.Text) : StyleOf(child).Display != Display.None);

        /// <summary>Puts parts next to each other, and goes on below when they do not fit.</summary>
        private void PlaceRow(List<HtmlNode> cells, PageStyle style, int gap, bool canWrap)
        {
            int first = 0;
            while (first < cells.Count)
            {
                int least = 0;
                int count = 0;
                while (first + count < cells.Count)
                {
                    int needed = WidthsOf(cells[first + count]).Least + gap;
                    if (canWrap && count > 0 && least + needed > lineWidth)
                    {
                        break;
                    }

                    least += needed;
                    count++;
                }

                List<HtmlNode> row = cells.GetRange(first, count);
                int[] shared = Share(new List<List<HtmlNode>> { row }, count, lineWidth - gap * (count - 1), false);
                PlaceCells(row, shared, gap, style, 0);
                first += count;
            }
        }

        private void PlaceCells(List<HtmlNode> cells, int[] columns, int gap, PageStyle around, int padding)
        {
            (int left, int width, int top, Align align) = (lineLeft, lineWidth, lineTop, lineAlign);
            int column = 0;
            int x = left;
            int bottom = top;
            List<(int Place, Rectangle Area, Color Color)> boxes = new List<(int, Rectangle, Color)>();
            foreach (HtmlNode cell in cells)
            {
                int cellWidth = 0;
                for (int i = 0; i < SpanOf(cell) && column < columns.Length; i++)
                {
                    cellWidth += columns[column++];
                }

                PageStyle style = cell.IsText ? around : StyleOf(cell);
                int inset = Math.Min(padding, cellWidth / 6);
                if (!cell.IsText && style.Background is Color color)
                {
                    boxes.Add((Items.Count, new Rectangle(x, top, cellWidth, 0), color));
                }

                StartLines(x + inset, cellWidth - 2 * inset, top + inset, style);
                if (cell.Tag is "td" or "th")
                {
                    NotePlace(cell);
                    nesting++;
                    if (nesting < DeepestNesting)
                    {
                        Children(cell, style);
                    }

                    nesting--;
                }
                else
                {
                    Place(cell, around);
                }

                EndLine();
                bottom = Math.Max(bottom, lineTop + inset);
                x += cellWidth + gap;
            }

            for (int i = boxes.Count - 1; i >= 0; i--)
            {
                (int place, Rectangle area, Color color) = boxes[i];
                area.Height = bottom - top;
                Items.Insert(place, new PageItem { Area = area, Color = color });
            }

            StartLines(left, width, bottom, around);
            lineAlign = align;
        }

        /// <summary>
        /// Divides the width over the columns. Every column gets what its longest word needs,
        /// and the rest goes to the columns that have the most to show.
        /// </summary>
        private int[] Share(List<List<HtmlNode>> rows, int columns, int available, bool fill)
        {
            int[] least = new int[columns];
            int[] best = new int[columns];
            foreach (List<HtmlNode> row in rows)
            {
                int column = 0;
                foreach (HtmlNode cell in row)
                {
                    int span = Math.Min(SpanOf(cell), columns - column);
                    if (span == 1)
                    {
                        (int cellLeast, int cellBest) = WidthsOf(cell);
                        if (!cell.IsText && StyleOf(cell).Width is int given && InPixels(given, available) > 0)
                        {
                            cellBest = Math.Max(cellLeast, InPixels(given, available));
                        }

                        least[column] = Math.Max(least[column], cellLeast);
                        best[column] = Math.Max(best[column], cellBest);
                    }

                    column += span;
                }
            }

            int leastTotal = Sum(least);
            int bestTotal = Sum(best);
            int[] shared = new int[columns];
            for (int i = 0; i < columns; i++)
            {
                if (bestTotal <= available)
                {
                    shared[i] = fill && bestTotal > 0 ? (int)((long)best[i] * available / bestTotal) : best[i];
                }
                else if (leastTotal >= available)
                {
                    shared[i] = Math.Max(1, (int)((long)least[i] * available / Math.Max(1, leastTotal)));
                }
                else
                {
                    shared[i] = least[i] + (int)((long)(best[i] - least[i]) * (available - leastTotal) / (bestTotal - leastTotal));
                }
            }

            return shared;
        }

        /// <summary>The width of the longest word, and the width when nothing has to go to a next line.</summary>
        private (int Least, int Best) WidthsOf(HtmlNode node)
        {
            if (widths.TryGetValue(node, out (int Least, int Best) known))
            {
                return known;
            }

            int least = 0;
            int best = 0;
            int current = 0;
            Measure(node, node.IsText ? StyleOf(node.Parent) : StyleOf(node), ref least, ref best, ref current);
            best = Math.Max(best, current);
            int extra = 2 * CellPadding + 2;
            return widths[node] = (Math.Max(NarrowestColumn, least + extra), Math.Max(NarrowestColumn, best + extra));
        }

        private void Measure(HtmlNode node, PageStyle style, ref int least, ref int best, ref int current)
        {
            if (node.IsText)
            {
                MeasureText(node.Text, style, ref least, ref current);
                return;
            }

            if (style.Display == Display.None)
            {
                return;
            }

            if (node.Tag == "img")
            {
                int width = SizeOf(imageFor(node), style, lineWidth).Width;
                least = Math.Max(least, Math.Min(width, lineWidth / 2));
                current += width;
                return;
            }

            if (controlFor(node) is FormControl control && (control.Kind != ControlKind.Button || control.Form != null))
            {
                int width = control.Kind == ControlKind.Hidden ? 0 : SizeOf(control).Width;
                least = Math.Max(least, Math.Min(width, lineWidth / 2));
                current += width;
                return;
            }

            int leastAround = least;
            least = 0;
            bool isBlock = style.Display != Display.Inline || node.Tag == "br";
            bool isRow = node.Tag == "tr" || style.Display == Display.Flex;
            if (isBlock)
            {
                best = Math.Max(best, current);
                current = 0;
            }

            int inRow = 0;
            foreach (HtmlNode child in node.Children)
            {
                Measure(child, child.IsText ? style : StyleOf(child), ref least, ref best, ref current);
                if (isRow && !child.IsText)
                {
                    best = Math.Max(best, current);
                    inRow += WidthsOf(child).Best;
                    current = 0;
                }
            }

            current = Math.Max(current, inRow);
            if (isBlock)
            {
                int inset = style.Indent + 2 * style.Padding;
                best = Math.Max(best, current + inset);
                least += inset;
                current = 0;
            }

            least = Math.Max(least, leastAround);
        }

        private static void MeasureText(string text, PageStyle style, ref int least, ref int current)
        {
            TrueTypeFont font = PageFonts.For(style.Font);
            int space = font.MeasureString(" ", style.Size);
            foreach (string word in text.Split((char[])null, StringSplitOptions.RemoveEmptyEntries))
            {
                int width = font.MeasureString(word, style.Size);
                least = Math.Max(least, width);
                current += width + space;
            }
        }

        private void AddBox(Rectangle area, Color color) => Items.Add(new PageItem { Area = area, Color = color });

        private static int SpanOf(HtmlNode cell) => int.TryParse(cell.Get("colspan"), out int span) ? Math.Clamp(span, 1, 100) : 1;

        private static int Fit(int wanted, int available) => Math.Min(available, Math.Max(NarrowestColumn, wanted));

        private static int InPixels(int length, int around) => length < 0 ? (int)((long)-length * around / 100) : length;

        private static int Sum(int[] numbers)
        {
            int sum = 0;
            foreach (int number in numbers)
            {
                sum += number;
            }

            return sum;
        }

        private static bool IsSpace(char c) => c is ' ' or '\t' or '\n' or '\r' or '\f';
    }
}
