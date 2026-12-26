/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;
using System.Collections.Generic;
using System.Drawing;
using Cosmos.Kernel.System.Graphics;
using Cosmos.Kernel.System.Input;
using sanCore.lang;

namespace sanCore.gui
{
    /// <summary>
    /// The text editing area of Notepad and Code: cursor, selection, clipboard and
    /// undo. For code it adds line numbers, colors and automatic indenting.
    /// </summary>
    public sealed class TextEditor
    {
        private const int Padding = 8;
        private const int NumberColumns = 5;
        private const int MaxUndo = 100;
        private const string Indent = "    ";

        private static readonly Color selectionColor = Color.FromArgb(92, 40, 48);
        private static readonly Color errorColor = Color.FromArgb(84, 24, 28);
        private static readonly Color keywordColor = Color.FromArgb(240, 120, 140);
        private static readonly Color textColor = Color.FromArgb(150, 208, 130);
        private static readonly Color numberColor = Color.FromArgb(240, 178, 100);
        private static readonly Color builtinColor = Color.FromArgb(110, 200, 226);

        private static readonly int cellWidth = Theme.Mono.GetAdvance('M', Theme.MonoSize);
        private static readonly int cellHeight = Theme.Mono.GetLineHeight(Theme.MonoSize);

        // Shared, so text copied in one window can be pasted in another
        private static string clipboard = "";

        private enum Edit
        {
            None,
            Typing,
            Deleting,
            Other,
        }

        private sealed class Snapshot
        {
            public List<string> Lines;
            public int Line;
            public int Column;
        }

        private readonly Rectangle area;
        private readonly bool isCode;
        private readonly int textLeft;
        private readonly int columns;
        private readonly int rows;
        private readonly List<Snapshot> undo = new List<Snapshot>();

        private List<string> lines;
        private int line;
        private int column;
        private int anchorLine = -1; // where the selection started, or -1
        private int anchorColumn;
        private int topLine;
        private int leftColumn;
        private Edit lastEdit;
        private int lastEditLine;

        public TextEditor(Rectangle area, string text, bool isCode)
        {
            this.area = area;
            this.isCode = isCode;
            lines = new List<string>(text.Split('\n'));
            textLeft = area.X + Padding + (isCode ? NumberColumns * cellWidth : 0);
            columns = (area.Right - Padding - textLeft) / cellWidth;
            rows = (area.Height - 2 * Padding) / cellHeight;
        }

        /// <summary>The size an editor needs for this much text.</summary>
        public static Size SizeFor(int columns, int rows)
            => new Size(columns * cellWidth + 2 * Padding, rows * cellHeight + 2 * Padding);

        public Action Changed { get; set; }

        /// <summary>The line to mark as wrong, counted from 1, or 0 for none.</summary>
        public int ErrorLine { get; set; }

        public string GetText(string lineEnding) => string.Join(lineEnding, lines);

        /// <summary>Puts the cursor on a line, counted from 1.</summary>
        public void GoToLine(int number)
        {
            anchorLine = -1;
            MoveTo(number - 1, 0);
            KeepCursorVisible();
        }

        public void Scrolled(int amount) => topLine = Math.Clamp(topLine + amount * 3, 0, Math.Max(0, lines.Count - rows));

        public void Clicked(int x, int y)
        {
            if (area.Contains(x, y))
            {
                anchorLine = -1;
                lastEdit = Edit.None;
                MoveTo(topLine + Math.Max(0, y - area.Y - Padding) / cellHeight, leftColumn + Math.Max(0, x - textLeft + cellWidth / 2) / cellWidth);
                KeepCursorVisible();
            }
        }

        public void KeyPressed(KeyEvent key)
        {
            // AltGr counts as Control and Alt together, and types characters such as [ and {
            if (key.Modifiers.HasFlag(ConsoleModifiers.Control) && !key.Modifiers.HasFlag(ConsoleModifiers.Alt))
            {
                ControlKey(key.Key);
            }
            else if (!MoveKey(key))
            {
                EditKey(key);
            }

            KeepCursorVisible();
        }

        public void Draw(Canvas canvas, bool focused)
        {
            Theme.Fill(canvas, Theme.Background, area);
            for (int row = 0; row < rows && topLine + row < lines.Count; row++)
            {
                int index = topLine + row;
                int y = area.Y + Padding + row * cellHeight;
                if (index + 1 == ErrorLine)
                {
                    Theme.Fill(canvas, errorColor, new Rectangle(area.X, y, area.Width, cellHeight));
                }

                DrawSelection(canvas, index, y);

                // A tab from another editor takes one cell, so the cursor stays where the text is
                string text = lines[index].Replace('\t', ' ');
                if (isCode)
                {
                    canvas.DrawString((index + 1).ToString().PadLeft(NumberColumns - 1), Theme.Mono, Theme.MonoSize, Theme.Muted, area.X + Padding, y);
                    DrawCode(canvas, text, y);
                }
                else
                {
                    DrawPart(canvas, text, 0, text.Length, Theme.Text, y);
                }
            }

            int cursorRow = line - topLine;
            if (focused && cursorRow >= 0 && cursorRow < rows && column >= leftColumn && column <= leftColumn + columns)
            {
                Theme.Fill(canvas, Theme.AccentHover, new Rectangle(textLeft + (column - leftColumn) * cellWidth, area.Y + Padding + cursorRow * cellHeight, 2, cellHeight));
            }
        }

        // ---- Keys ----

        private void ControlKey(Key key)
        {
            switch (key)
            {
                case Key.A:
                    anchorLine = 0;
                    anchorColumn = 0;
                    line = lines.Count - 1;
                    column = lines[line].Length;
                    break;
                case Key.C:
                    Copy();
                    break;
                case Key.X:
                    if (Copy())
                    {
                        Remember(Edit.Other);
                        DeleteSelection();
                    }

                    break;
                case Key.V:
                    if (clipboard != "")
                    {
                        Remember(Edit.Other);
                        DeleteSelection();
                        Insert(clipboard);
                    }

                    break;
                case Key.Z:
                    Undo();
                    break;
            }
        }

        private bool MoveKey(KeyEvent key)
        {
            int newLine = line;
            int newColumn = column;
            switch (key.Key)
            {
                case Key.LeftArrow when column > 0:
                    newColumn--;
                    break;
                case Key.LeftArrow when line > 0:
                    newLine--;
                    newColumn = lines[newLine].Length;
                    break;
                case Key.RightArrow when column < lines[line].Length:
                    newColumn++;
                    break;
                case Key.RightArrow when line < lines.Count - 1:
                    newLine++;
                    newColumn = 0;
                    break;
                case Key.LeftArrow:
                case Key.RightArrow:
                    break;
                case Key.UpArrow:
                    newLine--;
                    break;
                case Key.DownArrow:
                    newLine++;
                    break;
                case Key.PageUp:
                    newLine -= rows;
                    break;
                case Key.PageDown:
                    newLine += rows;
                    break;
                case Key.Home:
                    newColumn = 0;
                    break;
                case Key.End:
                    newColumn = lines[line].Length;
                    break;
                default:
                    return false;
            }

            if (!key.Modifiers.HasFlag(ConsoleModifiers.Shift))
            {
                anchorLine = -1;
            }
            else if (anchorLine < 0)
            {
                anchorLine = line;
                anchorColumn = column;
            }

            lastEdit = Edit.None;
            MoveTo(newLine, newColumn);
            return true;
        }

        private void EditKey(KeyEvent key)
        {
            switch (key.Key)
            {
                case Key.Enter:
                case Key.NumEnter:
                    Remember(Edit.Other);
                    DeleteSelection();
                    Insert("\n" + (isCode ? IndentAfter(lines[line].Substring(0, column)) : ""));
                    break;
                case Key.Backspace:
                    if (HasSelection)
                    {
                        Remember(Edit.Other);
                        DeleteSelection();
                    }
                    else if (line > 0 || column > 0)
                    {
                        Remember(Edit.Deleting);
                        SelectBack();
                        DeleteSelection();
                    }

                    break;
                case Key.Delete:
                    if (HasSelection || line < lines.Count - 1 || column < lines[line].Length)
                    {
                        Remember(Edit.Other);
                        if (!HasSelection)
                        {
                            bool atEnd = column == lines[line].Length;
                            anchorLine = atEnd ? line + 1 : line;
                            anchorColumn = atEnd ? 0 : column + 1;
                        }

                        DeleteSelection();
                    }

                    break;
                case Key.Tab:
                    Remember(Edit.Typing);
                    DeleteSelection();
                    Insert(Indent);
                    break;
                default:
                    if (key.KeyChar >= ' ')
                    {
                        Remember(HasSelection ? Edit.Other : Edit.Typing);
                        DeleteSelection();
                        Insert(key.KeyChar.ToString());
                        if (isCode)
                        {
                            PullBackBlockEnd();
                        }
                    }

                    break;
            }
        }

        // ---- Changing the text ----

        private void Insert(string text)
        {
            string[] parts = text.Split('\n');
            string rest = lines[line].Substring(column);
            lines[line] = lines[line].Substring(0, column) + parts[0];
            if (parts.Length > 1)
            {
                lines.InsertRange(line + 1, parts.AsSpan(1).ToArray());
            }

            line += parts.Length - 1;
            column = lines[line].Length;
            lines[line] += rest;
            HasChanged();
        }

        private void SelectBack()
        {
            anchorLine = line;
            anchorColumn = column;
            if (column == 0)
            {
                line--;
                column = lines[line].Length;
                return;
            }

            // In code, Backspace in the indentation goes back a whole step
            bool inIndent = isCode && string.IsNullOrWhiteSpace(lines[line].Substring(0, column));
            column = inIndent ? (column - 1) / Indent.Length * Indent.Length : column - 1;
        }

        private bool HasSelection => anchorLine >= 0 && (anchorLine != line || anchorColumn != column);

        private (int Line, int Column, int EndLine, int EndColumn) Selection()
        {
            bool forward = anchorLine < line || (anchorLine == line && anchorColumn <= column);
            return forward ? (anchorLine, anchorColumn, line, column) : (line, column, anchorLine, anchorColumn);
        }

        private bool Copy()
        {
            if (!HasSelection)
            {
                return false;
            }

            (int first, int from, int last, int to) = Selection();
            if (first == last)
            {
                clipboard = lines[first].Substring(from, to - from);
                return true;
            }

            List<string> parts = lines.GetRange(first, last - first + 1);
            parts[0] = parts[0].Substring(from);
            parts[parts.Count - 1] = parts[parts.Count - 1].Substring(0, to);
            clipboard = string.Join("\n", parts);
            return true;
        }

        private void DeleteSelection()
        {
            if (HasSelection)
            {
                (int first, int from, int last, int to) = Selection();
                lines[first] = lines[first].Substring(0, from) + lines[last].Substring(to);
                lines.RemoveRange(first + 1, last - first);
                line = first;
                column = from;
                HasChanged();
            }

            anchorLine = -1;
        }

        private static string IndentAfter(string text)
        {
            string content = text.TrimStart(' ');
            string indent = text.Substring(0, text.Length - content.Length);
            string word = content.Split(' ')[0];
            return word is "if" or "else" or "while" or "for" or "func" ? indent + Indent : indent;
        }

        /// <summary>Typing 'end' or 'else' moves the line one step back, under the word that opened the block.</summary>
        private void PullBackBlockEnd()
        {
            string word = lines[line].TrimStart(' ');
            int indent = lines[line].Length - word.Length;
            if (word is "end" or "else" && column == lines[line].Length && line > 0 && indent >= Indent.Length)
            {
                string above = lines[line - 1];
                if (indent == IndentAfter(above).Length)
                {
                    lines[line] = lines[line].Substring(Indent.Length);
                    column -= Indent.Length;
                }
            }
        }

        private void HasChanged()
        {
            ErrorLine = 0;
            Changed?.Invoke();
        }

        /// <summary>Keeps the text as it is now for Ctrl+Z. Typing along on one line counts as one change.</summary>
        private void Remember(Edit edit)
        {
            bool same = edit != Edit.Other && edit == lastEdit && line == lastEditLine;
            lastEdit = edit;
            lastEditLine = line;
            if (same)
            {
                return;
            }

            undo.Add(new Snapshot { Lines = new List<string>(lines), Line = line, Column = column });
            if (undo.Count > MaxUndo)
            {
                undo.RemoveAt(0);
            }
        }

        private void Undo()
        {
            if (undo.Count == 0)
            {
                return;
            }

            Snapshot last = undo[undo.Count - 1];
            undo.RemoveAt(undo.Count - 1);
            lines = last.Lines;
            line = last.Line;
            column = last.Column;
            anchorLine = -1;
            lastEdit = Edit.None;
            HasChanged();
        }

        private void MoveTo(int newLine, int newColumn)
        {
            line = Math.Clamp(newLine, 0, lines.Count - 1);
            column = Math.Clamp(newColumn, 0, lines[line].Length);
        }

        private void KeepCursorVisible()
        {
            topLine = Math.Clamp(topLine, Math.Max(0, line - rows + 1), line);
            leftColumn = Math.Clamp(leftColumn, Math.Max(0, column - columns + 1), column);
        }

        // ---- Drawing ----

        private void DrawSelection(Canvas canvas, int index, int y)
        {
            if (!HasSelection)
            {
                return;
            }

            (int first, int from, int last, int to) = Selection();
            if (index < first || index > last)
            {
                return;
            }

            // One cell past the end shows that the line break is selected too
            int start = Math.Clamp((index == first ? from : 0) - leftColumn, 0, columns);
            int end = Math.Clamp((index == last ? to : lines[index].Length + 1) - leftColumn, 0, columns);
            Theme.Fill(canvas, selectionColor, new Rectangle(textLeft + start * cellWidth, y, (end - start) * cellWidth, cellHeight));
        }

        private void DrawCode(Canvas canvas, string text, int y)
        {
            foreach (Token token in Lexer.Read(text, true))
            {
                Color color = token.Kind switch
                {
                    TokenKind.Keyword => keywordColor,
                    TokenKind.Text => textColor,
                    TokenKind.Number => numberColor,
                    TokenKind.Comment => Theme.Muted,
                    TokenKind.Name when Builtins.All.ContainsKey(token.Text) => builtinColor,
                    _ => Theme.Text,
                };
                DrawPart(canvas, text, token.Start, token.Length, color, y);
            }
        }

        private void DrawPart(Canvas canvas, string text, int start, int length, Color color, int y)
        {
            int from = Math.Max(start, leftColumn);
            int to = Math.Min(start + length, leftColumn + columns);
            if (from < to)
            {
                canvas.DrawString(text.Substring(from, to - from), Theme.Mono, Theme.MonoSize, color, textLeft + (from - leftColumn) * cellWidth, y);
            }
        }
    }
}
