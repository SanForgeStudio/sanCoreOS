/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;
using Cosmos.Kernel.System.Graphics;
using Cosmos.Kernel.System.Input;
using sanCore.core;
using sanCore.gui;

namespace sanCore.apps
{
    public sealed class NotepadApp : Window
    {
        private const int ToolbarHeight = 44;
        private const int Columns = 80;
        private const int Rows = 24;
        private const int Padding = 8;
        private const int MaxFileBytes = 512 * 1024;

        private static readonly int cellWidth = Theme.Mono.GetAdvance('M', Theme.MonoSize);
        private static readonly int cellHeight = Theme.Mono.GetLineHeight(Theme.MonoSize);

        private readonly List<string> lines;
        private readonly TextField pathField;
        private readonly string lineEnding;
        private readonly bool hasBom;

        private string openedPath;
        private int line;
        private int column;
        private int topLine;
        private int leftColumn;
        private bool changed;
        private bool confirmClose;
        private bool confirmOverwrite;

        public NotepadApp() : this(null, "", false)
        {
        }

        private NotepadApp(string path, string text, bool bom)
            : base("Notepad", Columns * cellWidth + 2 * Padding, ToolbarHeight + Rows * cellHeight + 2 * Padding)
        {
            openedPath = path;
            hasBom = bom;
            lineEnding = text.Contains("\r\n") ? "\r\n" : "\n";
            lines = new List<string>(text.Replace("\r\n", "\n").Split('\n'));

            pathField = new TextField
            {
                Text = path ?? FileTools.FreePath(Storage.Home, "note.txt"),
                Area = new Rectangle(8, 7, Width - 104, ToolbarHeight - 14),
                OnEnter = Save,
            };
            Fields.Add(pathField);
            Buttons.Add(new Button
            {
                Label = "Save",
                Color = Theme.Accent,
                HoverColor = Theme.AccentHover,
                Area = new Rectangle(Width - 88, 7, 80, ToolbarHeight - 14),
                OnClick = Save,
            });
        }

        /// <summary>Opens a text file in a new window, or says why it cannot.</summary>
        public static void OpenFile(string path)
        {
            try
            {
                if (new FileInfo(path).Length > MaxFileBytes)
                {
                    Desktop.Current.ShowToast("Too large for Notepad (over 512 KB)");
                    return;
                }

                // Only text that survives a round trip opens, so saving can never damage a file
                byte[] data = File.ReadAllBytes(path);
                bool bom = data.Length >= 3 && data[0] == 0xEF && data[1] == 0xBB && data[2] == 0xBF;
                string text = new UTF8Encoding(false, true).GetString(data, bom ? 3 : 0, data.Length - (bom ? 3 : 0));
                if (text.Contains('\0'))
                {
                    Desktop.Current.ShowToast("This is not a text file");
                    return;
                }

                Desktop.Current.Open(new NotepadApp(path, text, bom));
            }
            catch (ArgumentException)
            {
                Desktop.Current.ShowToast("This is not a text file");
            }
            catch (Exception e)
            {
                Desktop.Current.ShowToast(e.Message);
            }
        }

        public override bool AllowClose()
        {
            if (!changed || confirmClose)
            {
                return true;
            }

            confirmClose = true;
            Desktop.Current.ShowToast("Not saved yet. Close again to throw the changes away.");
            return false;
        }

        public override void Scrolled(int amount)
        {
            topLine = Math.Clamp(topLine + amount * 3, 0, Math.Max(0, lines.Count - Rows));
            NeedsRedraw = true;
        }

        public override void KeyPressed(KeyEvent key)
        {
            NeedsRedraw = true;
            string current = lines[line];

            if (key.Modifiers.HasFlag(ConsoleModifiers.Control) && !key.Modifiers.HasFlag(ConsoleModifiers.Alt))
            {
                if (key.Key == Key.S)
                {
                    Save();
                }

                return;
            }

            switch (key.Key)
            {
                case Key.LeftArrow:
                    if (column > 0)
                    {
                        column--;
                    }
                    else if (line > 0)
                    {
                        line--;
                        column = lines[line].Length;
                    }

                    break;
                case Key.RightArrow:
                    if (column < current.Length)
                    {
                        column++;
                    }
                    else if (line < lines.Count - 1)
                    {
                        line++;
                        column = 0;
                    }

                    break;
                case Key.UpArrow:
                    MoveTo(line - 1, column);
                    break;
                case Key.DownArrow:
                    MoveTo(line + 1, column);
                    break;
                case Key.PageUp:
                    MoveTo(line - Rows, column);
                    break;
                case Key.PageDown:
                    MoveTo(line + Rows, column);
                    break;
                case Key.Home:
                    column = 0;
                    break;
                case Key.End:
                    column = current.Length;
                    break;
                case Key.Enter:
                case Key.NumEnter:
                    lines[line] = current.Substring(0, column);
                    lines.Insert(++line, current.Substring(column));
                    column = 0;
                    Changed();
                    break;
                case Key.Backspace:
                    if (column > 0)
                    {
                        lines[line] = current.Remove(--column, 1);
                        Changed();
                    }
                    else if (line > 0)
                    {
                        column = lines[line - 1].Length;
                        lines[line - 1] += current;
                        lines.RemoveAt(line--);
                        Changed();
                    }

                    break;
                case Key.Delete:
                    if (column < current.Length)
                    {
                        lines[line] = current.Remove(column, 1);
                        Changed();
                    }
                    else if (line < lines.Count - 1)
                    {
                        lines[line] += lines[line + 1];
                        lines.RemoveAt(line + 1);
                        Changed();
                    }

                    break;
                case Key.Tab:
                    Insert("    ");
                    break;
                default:
                    if (key.KeyChar >= ' ')
                    {
                        Insert(key.KeyChar.ToString());
                    }

                    break;
            }

            KeepCursorVisible();
        }

        protected override void Clicked(int x, int y)
        {
            if (y >= ToolbarHeight + Padding)
            {
                MoveTo(topLine + (y - ToolbarHeight - Padding) / cellHeight, leftColumn + Math.Max(0, x - Padding + cellWidth / 2) / cellWidth);
                KeepCursorVisible();
            }
        }

        protected override void Draw(Canvas canvas)
        {
            canvas.Clear(Theme.Panel);
            Theme.Fill(canvas, Theme.Background, new Rectangle(0, ToolbarHeight, Width, Surface.Height - ToolbarHeight));

            for (int row = 0; row < Rows && topLine + row < lines.Count; row++)
            {
                // A tab from another editor takes one cell, so the cursor stays where the text is
                string text = lines[topLine + row].Replace('\t', ' ');
                if (text.Length > leftColumn)
                {
                    string part = text.Substring(leftColumn, Math.Min(Columns, text.Length - leftColumn));
                    canvas.DrawString(part, Theme.Mono, Theme.MonoSize, Theme.Text, Padding, ToolbarHeight + Padding + row * cellHeight);
                }
            }

            int cursorRow = line - topLine;
            if (Typing == null && cursorRow >= 0 && cursorRow < Rows)
            {
                Theme.Fill(canvas, Theme.AccentHover, new Rectangle(Padding + (column - leftColumn) * cellWidth, ToolbarHeight + Padding + cursorRow * cellHeight, 2, cellHeight));
            }
        }

        private void Insert(string text)
        {
            lines[line] = lines[line].Insert(column, text);
            column += text.Length;
            Changed();
        }

        private void Changed()
        {
            changed = true;
            confirmClose = false;
        }

        private void MoveTo(int newLine, int newColumn)
        {
            line = Math.Clamp(newLine, 0, lines.Count - 1);
            column = Math.Clamp(newColumn, 0, lines[line].Length);
        }

        private void KeepCursorVisible()
        {
            topLine = Math.Clamp(topLine, Math.Max(0, line - Rows + 1), line);
            leftColumn = Math.Clamp(leftColumn, Math.Max(0, column - Columns + 1), column);
        }

        private void Save()
        {
            string path = pathField.Text.Trim();
            string wrong = FileTools.CheckName(FileTools.NameOf(path));
            if (wrong != null || !path.StartsWith('/'))
            {
                Desktop.Current.ShowToast(wrong ?? "Type a full path, such as " + Storage.Home + "/note.txt");
                return;
            }

            if (Volumes.Of(path) is not { CanWrite: true })
            {
                Desktop.Current.ShowToast("That place is read-only. Press 'Allow saving' in Files first.");
                return;
            }

            if (path != openedPath && File.Exists(path) && !confirmOverwrite)
            {
                confirmOverwrite = true;
                Desktop.Current.ShowToast(FileTools.NameOf(path) + " already exists. Save again to replace it.");
                return;
            }

            try
            {
                File.WriteAllText(path, string.Join(lineEnding, lines), new UTF8Encoding(hasBom));
                openedPath = path;
                changed = false;
                confirmOverwrite = false;
                Typing = null;
                Desktop.Current.ShowToast("Saved " + path);
            }
            catch (Exception e)
            {
                Desktop.Current.ShowToast("Not saved: " + e.Message);
            }
        }
    }
}
