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

namespace sanCore.apps
{
    /// <summary>The file manager. Click selects, clicking the selected item again opens it.</summary>
    public sealed class FilesApp : Window
    {
        private const int SidebarWidth = 190;
        private const int VolumeHeight = 50;
        private const int ToolbarHeight = 44;
        private const int PathHeight = 30;
        private const int FooterHeight = 44;
        private const int RowHeight = 28;

        private sealed class Item
        {
            public string Path;
            public string Name;
            public bool IsFolder;
            public long Size;
        }

        // Shared, so a file copied in one window can be pasted in another
        private static string clipboard;

        private readonly List<Item> items = new List<Item>();
        private readonly TextField nameField;
        private readonly Button saveButton;

        private string folder;
        private string problem;
        private Item selected;
        private int scroll;
        private Action<string> onName;
        private bool confirmWrite;

        public FilesApp() : base("Files", 780, 480)
        {
            int x = SidebarWidth + 8;
            AddTool("Up", 50, ref x, () => Go(IsVolumeRoot ? folder : FileTools.Parent(folder)));
            AddTool("Open", 60, ref x, OpenSelected);
            AddTool("New folder", 100, ref x, () => AskName("", CreateFolder));
            AddTool("Rename", 78, ref x, StartRename);
            AddTool("Copy", 60, ref x, CopySelected);
            AddTool("Paste", 62, ref x, Paste);
            AddTool("Delete", 84, ref x, DeleteSelected);

            saveButton = new Button
            {
                Area = new Rectangle(Width - 158, Surface.Height - FooterHeight + 7, 150, FooterHeight - 14),
                OnClick = ToggleSaving,
            };
            Buttons.Add(saveButton);

            nameField = new TextField
            {
                Hidden = true,
                Hint = "Name",
                Area = new Rectangle(SidebarWidth + 8, Surface.Height - FooterHeight + 7, 400, FooterHeight - 14),
                OnEnter = SubmitName,
            };
            nameField.OnEscape = () => nameField.Hidden = true;
            Fields.Add(nameField);

            Volumes.Refresh();
            Go(Volumes.All.Count > 0 ? Volumes.All[0].Path : "/");
        }

        private Volume Volume => Volumes.Of(folder);
        private bool IsVolumeRoot => Volume == null || Volume.Path == folder;
        private int ListTop => ToolbarHeight + PathHeight;
        private int VisibleRows => (Surface.Height - ListTop - FooterHeight) / RowHeight;

        public override void Tick()
        {
            if (Volume == null && Volumes.All.Count > 0)
            {
                // The stick this window was showing was pulled out
                Go(Volumes.All[0].Path);
            }

            NeedsRedraw = true;
        }

        public override void Scrolled(int lines)
        {
            scroll = Math.Clamp(scroll + lines * 3, 0, Math.Max(0, items.Count - VisibleRows));
            NeedsRedraw = true;
        }

        public override void KeyPressed(KeyEvent key)
        {
            NeedsRedraw = true;
            switch (key.Key)
            {
                case Key.DownArrow:
                    Select(items.IndexOf(selected) + 1);
                    break;
                case Key.UpArrow:
                    Select(items.IndexOf(selected) - 1);
                    break;
                case Key.Enter:
                    OpenSelected();
                    break;
                case Key.Backspace:
                    if (!IsVolumeRoot)
                    {
                        Go(FileTools.Parent(folder));
                    }

                    break;
                case Key.Delete:
                    DeleteSelected();
                    break;
                case Key.F5:
                    Go(folder);
                    break;
            }
        }

        public override IReadOnlyList<MenuItem> RightClicked(int x, int y)
        {
            int row = (y - ListTop) / RowHeight;
            if (x < SidebarWidth || y < ListTop || row >= VisibleRows)
            {
                return null;
            }

            NeedsRedraw = true;
            selected = scroll + row < items.Count ? items[scroll + row] : null;
            if (selected == null)
            {
                return new[]
                {
                    new MenuItem("New folder", () => AskName("", CreateFolder)),
                    new MenuItem("Paste", () => Try(Paste)),
                    new MenuItem("Refresh", () => Go(folder)),
                };
            }

            List<MenuItem> choices = new List<MenuItem> { new MenuItem("Open", () => Try(OpenSelected)) };
            if (!selected.IsFolder)
            {
                string path = selected.Path;
                choices.Add(new MenuItem("Open in Notepad", () => NotepadApp.OpenFile(path)));
            }

            choices.Add(new MenuItem("Copy", CopySelected));
            choices.Add(new MenuItem("Rename", () => Try(StartRename)));
            choices.Add(new MenuItem("Delete", () => Try(DeleteSelected)));
            return choices;
        }

        protected override void Clicked(int x, int y)
        {
            if (x < SidebarWidth)
            {
                int index = (y - 8) / VolumeHeight;
                if (y >= 8 && index < Volumes.All.Count)
                {
                    Go(Volumes.All[index].Path);
                }

                return;
            }

            int row = (y - ListTop) / RowHeight;
            if (y < ListTop || row >= VisibleRows || scroll + row >= items.Count)
            {
                selected = null;
                return;
            }

            Item item = items[scroll + row];
            if (item == selected)
            {
                OpenSelected();
            }
            else
            {
                selected = item;
            }
        }

        protected override void Draw(Canvas canvas)
        {
            canvas.Clear(Theme.Panel);
            DrawVolumes(canvas);

            Rectangle path = new Rectangle(SidebarWidth, ToolbarHeight, Width - SidebarWidth, PathHeight);
            Theme.TextLeft(canvas, Theme.Fit(folder, Theme.Bold, Theme.Normal, path.Width - 24), Theme.Bold, Theme.Normal, Theme.Text, path.X + 12, path);

            Rectangle list = new Rectangle(SidebarWidth, ListTop, Width - SidebarWidth, Surface.Height - ListTop - FooterHeight);
            Theme.Fill(canvas, Theme.Background, list);
            if (problem != null || items.Count == 0)
            {
                Theme.TextCentered(canvas, Theme.Fit(problem ?? "This folder is empty", Theme.Sans, Theme.Normal, list.Width - 20), Theme.Sans, Theme.Normal, Theme.Muted, list);
            }

            for (int i = 0; i < VisibleRows && scroll + i < items.Count; i++)
            {
                DrawItem(canvas, items[scroll + i], new Rectangle(list.X, list.Y + i * RowHeight, list.Width, RowHeight));
            }

            DrawFooter(canvas);
        }

        private void DrawVolumes(Canvas canvas)
        {
            for (int i = 0; i < Volumes.All.Count; i++)
            {
                Volume volume = Volumes.All[i];
                Rectangle area = new Rectangle(6, 8 + i * VolumeHeight, SidebarWidth - 12, VolumeHeight - 4);
                Theme.Fill(canvas, volume == Volume ? Theme.Accent : Theme.Raised, area);
                canvas.DrawString(Theme.Fit(volume.Label, Theme.Sans, Theme.Small, area.Width - 20), Theme.Sans, Theme.Small, Theme.Text, area.X + 10, area.Y + 6);
                canvas.DrawString(volume.Path, Theme.Sans, 12, volume == Volume ? Theme.Text : Theme.Muted, area.X + 10, area.Y + 25);
            }
        }

        private void DrawItem(Canvas canvas, Item item, Rectangle row)
        {
            if (item == selected)
            {
                Theme.Fill(canvas, Theme.Hover, row);
            }

            int x = row.X + 14;
            int y = row.Y + 7;
            if (item.IsFolder)
            {
                Theme.Fill(canvas, Color.FromArgb(222, 176, 76), new Rectangle(x, y, 8, 3));
                Theme.Fill(canvas, Color.FromArgb(222, 176, 76), new Rectangle(x, y + 3, 18, 11));
            }
            else
            {
                Theme.Fill(canvas, Theme.Muted, new Rectangle(x + 3, y - 1, 12, 16));
            }

            Theme.TextLeft(canvas, Theme.Fit(item.Name, Theme.Sans, Theme.Normal, row.Width - 160), Theme.Sans, Theme.Normal, Theme.Text, x + 28, row);
            if (!item.IsFolder)
            {
                string size = Describe(item.Size);
                Theme.TextLeft(canvas, size, Theme.Sans, Theme.Small, Theme.Muted, row.Right - 14 - Theme.Sans.MeasureString(size, Theme.Small), row);
            }
        }

        private void DrawFooter(Canvas canvas)
        {
            Volume volume = Volume;
            saveButton.Hidden = volume == null || volume.Partition == null || !volume.IsMounted;
            saveButton.Color = confirmWrite ? Theme.Accent : Theme.Raised;
            saveButton.Label = confirmWrite ? "Yes, allow it" : volume is { CanWrite: true } ? "Finish saving" : "Allow saving";

            if (volume == null || !nameField.Hidden)
            {
                return;
            }

            string text = "";
            if (confirmWrite)
            {
                text = volume.Partition.Host.Name.StartsWith("usb")
                    ? "Let sanCore change files on this USB stick?"
                    : "This is a disk inside the PC. Let sanCore change it?";
            }
            else if (Volumes.Space(volume) is (ulong free, ulong total))
            {
                text = $"{free} MB free of {total} MB" + (volume.CanWrite ? "" : ", read-only");
            }

            Rectangle footer = new Rectangle(SidebarWidth, Surface.Height - FooterHeight, Width - SidebarWidth, FooterHeight);
            Theme.TextLeft(canvas, text, Theme.Sans, Theme.Small, Theme.Muted, footer.X + 12, footer);
        }

        private Button AddTool(string label, int width, ref int x, Action click)
        {
            Button button = new Button
            {
                Label = label,
                TextSize = Theme.Small,
                Area = new Rectangle(x, 7, width, ToolbarHeight - 14),
                OnClick = () => Try(click),
            };
            Buttons.Add(button);
            x += width + 6;
            return button;
        }

        /// <summary>File work fails for ordinary reasons, such as a full disk. Say so and carry on.</summary>
        private void Try(Action action)
        {
            try
            {
                action();
            }
            catch (Exception e)
            {
                Desktop.Current.ShowToast(e.Message);
            }
        }

        private void Go(string path)
        {
            folder = path;
            items.Clear();
            selected = null;
            scroll = 0;
            problem = null;
            confirmWrite = false;
            nameField.Hidden = true;
            Typing = null;
            NeedsRedraw = true;

            if (Volume is { IsMounted: false })
            {
                problem = "sanCore can only open FAT disks for now, not NTFS or exFAT";
                return;
            }

            try
            {
                foreach (string directory in Directory.GetDirectories(path))
                {
                    if (RecycleBin.IsBin(directory))
                    {
                        continue; // it has an app of its own
                    }

                    items.Add(new Item { Path = directory, Name = FileTools.NameOf(directory), IsFolder = true });
                }

                foreach (string file in Directory.GetFiles(path))
                {
                    items.Add(new Item { Path = file, Name = FileTools.NameOf(file), Size = new FileInfo(file).Length });
                }

                items.Sort((a, b) => a.IsFolder != b.IsFolder
                    ? (a.IsFolder ? -1 : 1)
                    : string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
            }
            catch (Exception e)
            {
                problem = e.Message;
            }
        }

        private void Select(int index)
        {
            if (items.Count == 0)
            {
                return;
            }

            index = Math.Clamp(index, 0, items.Count - 1);
            selected = items[index];
            scroll = Math.Clamp(scroll, index - VisibleRows + 1, index);
            scroll = Math.Max(0, scroll);
        }

        private void OpenSelected()
        {
            if (selected == null)
            {
                return;
            }

            if (selected.IsFolder)
            {
                Go(selected.Path);
            }
            else
            {
                OpenFile(selected.Path);
            }
        }

        private static void OpenFile(string path)
        {
            if (AppPackage.IsPackage(path))
            {
                InstallerApp.OpenFile(path);
            }
            else if (ProgramLibrary.IsProgram(path))
            {
                CodeApp.OpenFile(path);
            }
            else if (WindowsRun.IsWindowsProgram(path))
            {
                WindowsRun.OpenFile(path);
            }
            else if (BrowserApp.CanShow(path))
            {
                BrowserApp.OpenFile(path);
            }
            else
            {
                NotepadApp.OpenFile(path);
            }
        }

        private bool CanChange()
        {
            if (Volume is { CanWrite: true })
            {
                return true;
            }

            Desktop.Current.ShowToast("Read-only. Press 'Allow saving' first.");
            return false;
        }

        private void AskName(string current, Action<string> action)
        {
            if (!CanChange())
            {
                return;
            }

            onName = action;
            nameField.Text = current;
            nameField.Hidden = false;
            Typing = nameField;
        }

        private void SubmitName()
        {
            string name = nameField.Text.Trim();
            string wrong = FileTools.CheckName(name);
            if (wrong != null)
            {
                Desktop.Current.ShowToast(wrong);
                return;
            }

            Try(() =>
            {
                onName(name);
                Go(folder);
            });
        }

        private void CreateFolder(string name)
        {
            string path = FileTools.Join(folder, name);
            if (FileTools.Exists(path))
            {
                throw new IOException(name + " already exists");
            }

            Directory.CreateDirectory(path);
        }

        private void StartRename()
        {
            Item item = selected;
            if (item == null)
            {
                return;
            }

            AskName(item.Name, name =>
            {
                string target = FileTools.Join(folder, name);
                if (item.IsFolder)
                {
                    Directory.Move(item.Path, target);
                }
                else
                {
                    File.Move(item.Path, target);
                }
            });
        }

        private void CopySelected()
        {
            if (selected != null)
            {
                clipboard = selected.Path;
                Desktop.Current.ShowToast("Copied " + selected.Name + ". Open a folder and press Paste.");
            }
        }

        private void Paste()
        {
            if (clipboard == null || !CanChange())
            {
                return;
            }

            string target = FileTools.FreePath(folder, FileTools.NameOf(clipboard));
            string destination = folder;
            Desktop.Current.ShowToast("Copying " + FileTools.NameOf(clipboard) + "...");
            Background.RunSteps(FileTools.Copy(clipboard, target), error =>
            {
                Desktop.Current.ShowToast(error == null ? "Copied to " + target : "Copy failed: " + error.Message);
                if (folder == destination)
                {
                    Go(folder);
                }
            });
        }

        private void DeleteSelected()
        {
            if (selected == null || !CanChange())
            {
                return;
            }

            RecycleBin.Put(selected.Path);
            ProgramLibrary.NoteSaved(); // it can be an app
            Go(folder);
        }

        private void ToggleSaving()
        {
            Volume volume = Volume;
            if (Background.IsBusy)
            {
                Desktop.Current.ShowToast("Wait until the current copy or download is done");
                return;
            }

            if (volume.CanWrite)
            {
                bool closed = Volumes.SetWritable(volume, false);
                Desktop.Current.ShowToast(closed ? "Everything is saved. You can pull it out." : "The disk could not be reopened");
            }
            else if (!confirmWrite)
            {
                confirmWrite = true;
                return;
            }
            else if (!Volumes.SetWritable(volume, true))
            {
                Desktop.Current.ShowToast("This disk does not accept changes");
            }

            Go(folder);
        }

        private static string Describe(long bytes) => bytes switch
        {
            < 1024 => bytes + " B",
            < 1024 * 1024 => bytes / 1024 + " KB",
            _ => bytes / (1024 * 1024) + " MB",
        };
    }
}
