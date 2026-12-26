/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using Cosmos.Kernel.System.Graphics;
using Cosmos.Kernel.System.Input;
using sanCore.core;
using sanCore.gui;
using sanCore.security;

namespace sanCore.apps
{
    /// <summary>Looks inside any file: its bytes, what kind of file it really is, and its hashes. It never changes the file.</summary>
    public sealed class HexApp : Window
    {
        private const int Rows = 20;
        private const int RowCharacters = 78;
        private const int Padding = 10;
        private const int FactHeight = 24;
        private const int HashCount = 4;
        private const int KindBytes = 16;

        private static readonly int cellWidth = Theme.Mono.GetAdvance('M', Theme.MonoSize);
        private static readonly int cellHeight = Theme.Mono.GetLineHeight(Theme.MonoSize);

        private readonly string path;
        private readonly long length;
        private readonly string kind;
        private readonly byte[] page = new byte[Rows * FileInspector.BytesPerRow];
        private int pageLength;
        private long top; // the first row in view
        private List<(string Name, string Value)> hashes;
        private string problem;

        private HexApp(string path) : base("Inspect " + Theme.Fit(FileTools.NameOf(path), Theme.Bold, Theme.Normal, 400), RowCharacters * cellWidth + 2 * Padding, Rows * cellHeight + (HashCount + 2) * FactHeight + 3 * Padding)
        {
            this.path = path;
            length = new FileInfo(path).Length;
            ReadPage();
            kind = FileInspector.KindOf(page.AsSpan(0, Math.Min(pageLength, KindBytes)));
            Background.RunSteps(FileInspector.Hash(path, found => hashes = found), error =>
            {
                problem = error?.Message;
                NeedsRedraw = true;
            });
        }

        private long LastTop => Math.Max(0, (length + FileInspector.BytesPerRow - 1) / FileInspector.BytesPerRow - Rows);

        public static void OpenFile(string path)
        {
            try
            {
                Desktop.Current.Open(new HexApp(path));
            }
            catch (Exception e)
            {
                Desktop.Current.ShowToast(e.Message);
            }
        }

        public override void Scrolled(int lines) => GoTo(top + lines * 3);

        public override void KeyPressed(KeyEvent key)
        {
            switch (key.Key)
            {
                case Key.DownArrow:
                    GoTo(top + 1);
                    break;
                case Key.UpArrow:
                    GoTo(top - 1);
                    break;
                case Key.PageDown:
                    GoTo(top + Rows);
                    break;
                case Key.PageUp:
                    GoTo(top - Rows);
                    break;
                case Key.Home:
                    GoTo(0);
                    break;
                case Key.End:
                    GoTo(LastTop);
                    break;
            }
        }

        protected override void Draw(Canvas canvas)
        {
            canvas.Clear(Theme.Panel);
            Theme.Fill(canvas, Theme.Background, new Rectangle(0, 0, Width, Rows * cellHeight + 2 * Padding));
            for (int row = 0; row * FileInspector.BytesPerRow < pageLength; row++)
            {
                int start = row * FileInspector.BytesPerRow;
                ReadOnlySpan<byte> bytes = page.AsSpan(start, Math.Min(FileInspector.BytesPerRow, pageLength - start));
                string text = FileInspector.HexRow((top + row) * FileInspector.BytesPerRow, bytes);
                canvas.DrawString(text, Theme.Mono, Theme.MonoSize, Theme.Text, Padding, Padding + row * cellHeight);
            }

            DrawFact(canvas, 0, "Size", length + " bytes");
            DrawFact(canvas, 1, "Looks like", kind);
            for (int i = 0; i < HashCount; i++)
            {
                (string name, string value) = hashes != null ? hashes[i] : (i == 0 ? "Hashes" : "", i == 0 ? problem ?? "Working..." : "");
                DrawFact(canvas, i + 2, name, value);
            }
        }

        private void DrawFact(Canvas canvas, int row, string label, string value)
        {
            const int ValueLeft = 110;
            int y = Rows * cellHeight + 2 * Padding + 6 + row * FactHeight;
            canvas.DrawString(label, Theme.Sans, Theme.Small, Theme.Muted, Padding, y);
            canvas.DrawString(Theme.Fit(value, Theme.Mono, 12, Width - ValueLeft - Padding), Theme.Mono, 12, Theme.Text, ValueLeft, y);
        }

        private void GoTo(long row)
        {
            top = Math.Clamp(row, 0, LastTop);
            ReadPage();
            NeedsRedraw = true;
        }

        private void ReadPage()
        {
            using FileStream file = new FileStream(path, FileMode.Open, FileAccess.Read);
            file.Position = top * FileInspector.BytesPerRow;
            pageLength = 0;
            int read;
            while (pageLength < page.Length && (read = file.Read(page, pageLength, page.Length - pageLength)) > 0)
            {
                pageLength += read;
            }
        }
    }
}
