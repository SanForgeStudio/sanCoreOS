/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;
using System.Collections.Generic;
using System.Drawing;
using Cosmos.Kernel.System.Graphics;
using Cosmos.Kernel.System.Input;
using sanCore.core;
using sanCore.gui;

namespace sanCore.apps
{
    /// <summary>What was deleted, to put back or to delete for good.</summary>
    public sealed class RecycleBinApp : Window
    {
        private const int ToolbarHeight = 46;
        private const int RowHeight = 44;
        private const int VisibleRows = 9;

        private readonly Button restoreButton;
        private readonly Button deleteButton;
        private readonly Button emptyButton;
        private List<DeletedItem> items = new List<DeletedItem>();
        private int selected;
        private int scroll;
        private int seenVersion = -1;
        private int seenVolumes = -1;
        private bool confirmDelete;
        private bool confirmEmpty;

        public RecycleBinApp() : base("Recycle Bin", 640, ToolbarHeight + VisibleRows * RowHeight)
        {
            restoreButton = AddButton(8, 100, Restore);
            deleteButton = AddButton(116, 130, Delete);
            emptyButton = AddButton(Width - 158, 150, Empty);
            restoreButton.Label = "Restore";
            restoreButton.Color = Theme.Accent;
            restoreButton.HoverColor = Theme.AccentHover;
            Refresh();
        }

        /// <summary>Opens the bin with only the last confirmation left to give.</summary>
        public static RecycleBinApp AskToEmpty()
        {
            RecycleBinApp app = new RecycleBinApp();
            app.confirmEmpty = app.items.Count > 0;
            return app;
        }

        public override void Tick()
        {
            if (seenVersion != RecycleBin.Version || seenVolumes != Volumes.Version)
            {
                Refresh();
            }
        }

        public override void Scrolled(int lines)
        {
            scroll = Math.Clamp(scroll + lines, 0, Math.Max(0, items.Count - VisibleRows));
            NeedsRedraw = true;
        }

        public override void KeyPressed(KeyEvent key)
        {
            switch (key.Key)
            {
                case Key.DownArrow:
                    Select(selected + 1);
                    break;
                case Key.UpArrow:
                    Select(selected - 1);
                    break;
                case Key.Enter:
                    Restore();
                    break;
                case Key.Delete:
                    Delete();
                    break;
            }
        }

        public override IReadOnlyList<MenuItem> RightClicked(int x, int y)
        {
            Clicked(x, y);
            return items.Count == 0 ? null : new[] { new MenuItem("Restore", Restore), new MenuItem("Delete for good", Delete) };
        }

        protected override void Clicked(int x, int y)
        {
            if (y >= ToolbarHeight)
            {
                Select(Math.Min(scroll + (y - ToolbarHeight) / RowHeight, items.Count - 1));
            }
        }

        protected override void Draw(Canvas canvas)
        {
            canvas.Clear(Theme.Panel);
            Rectangle list = new Rectangle(0, ToolbarHeight, Width, Surface.Height - ToolbarHeight);
            Theme.Fill(canvas, Theme.Background, list);
            restoreButton.Hidden = items.Count == 0;
            deleteButton.Hidden = items.Count == 0;
            emptyButton.Hidden = items.Count == 0;
            Mark(deleteButton, confirmDelete, "Delete for good");
            Mark(emptyButton, confirmEmpty, "Empty Recycle Bin");
            if (items.Count == 0)
            {
                Theme.TextCentered(canvas, "The Recycle Bin is empty", Theme.Sans, Theme.Normal, Theme.Muted, list);
            }

            for (int row = 0; row < VisibleRows && scroll + row < items.Count; row++)
            {
                DeletedItem item = items[scroll + row];
                Rectangle area = new Rectangle(0, ToolbarHeight + row * RowHeight, Width, RowHeight);
                if (scroll + row == selected)
                {
                    Theme.Fill(canvas, Theme.Hover, area);
                }

                string kind = item.IsFolder ? "Folder, deleted " : "Deleted ";
                string details = $"{kind}{item.When:yyyy-MM-dd HH:mm}, from {FileTools.Parent(item.OriginalPath)}";
                canvas.DrawString(Theme.Fit(item.Name, Theme.Sans, Theme.Normal, Width - 32), Theme.Sans, Theme.Normal, Theme.Text, 16, area.Y + 4);
                canvas.DrawString(Theme.Fit(details, Theme.Sans, 12, Width - 32), Theme.Sans, 12, Theme.Muted, 16, area.Y + 24);
            }
        }

        private static void Mark(Button button, bool isConfirming, string label)
        {
            button.Label = isConfirming ? "Sure?" : label;
            button.Color = isConfirming ? Theme.Accent : Theme.Raised;
            button.HoverColor = isConfirming ? Theme.AccentHover : Theme.Hover;
        }

        private Button AddButton(int x, int width, Action click)
        {
            Button button = new Button { Area = new Rectangle(x, 8, width, ToolbarHeight - 16), OnClick = click };
            Buttons.Add(button);
            return button;
        }

        private void Restore() => Try(() =>
        {
            string path = RecycleBin.Restore(items[selected]);
            ProgramLibrary.NoteSaved();
            Desktop.Current.ShowToast("Back at " + path);
        });

        private void Delete()
        {
            if (!confirmDelete)
            {
                confirmDelete = true;
                NeedsRedraw = true;
                return;
            }

            Try(() => RecycleBin.Delete(items[selected]));
        }

        private void Empty()
        {
            if (!confirmEmpty)
            {
                confirmEmpty = true;
                NeedsRedraw = true;
                return;
            }

            Try(() =>
            {
                foreach (DeletedItem item in items)
                {
                    RecycleBin.Delete(item);
                }
            });
        }

        private void Try(Action action)
        {
            if (items.Count == 0)
            {
                return;
            }

            try
            {
                action();
            }
            catch (Exception e)
            {
                Desktop.Current.ShowToast(e.Message);
            }

            Refresh();
        }

        private void Select(int index)
        {
            confirmDelete = false;
            confirmEmpty = false;
            selected = Math.Clamp(index, 0, Math.Max(0, items.Count - 1));
            scroll = Math.Clamp(scroll, Math.Max(0, selected - VisibleRows + 1), selected);
            NeedsRedraw = true;
        }

        private void Refresh()
        {
            seenVersion = RecycleBin.Version;
            seenVolumes = Volumes.Version;
            items = RecycleBin.List();
            Select(selected);
        }
    }
}
