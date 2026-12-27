/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using Cosmos.Kernel.System.Graphics;
using sanCore.core;
using sanCore.gui;

namespace sanCore.apps
{
    /// <summary>Where the user allows apps to come from. The same choice as on Windows.</summary>
    public enum AppSources
    {
        Anywhere,
        AnywhereWithWarning,
        StoreOnly,
    }

    /// <summary>Asks before an app is installed: what it is, who made it, and where it goes.</summary>
    public sealed class InstallerApp : Window
    {
        private const string SourcesSetting = "app sources";
        private const int Left = 24;
        private const int DiskTop = 216;
        private const int DiskHeight = 34;
        private const int MostDisks = 3;

        private readonly AppPackage package;
        private readonly InstalledApp old;
        private readonly List<Volume> disks;
        private readonly Button installButton;
        private readonly Button shortcutButton;
        private readonly string warning;
        private Volume disk;
        private bool wantsShortcut = true;
        private bool hasWarned;

        private InstallerApp(AppPackage package, bool isFromStore) : base("Install app", 560, 440)
        {
            this.package = package;
            old = InstalledApps.Find(package.Info.Id);
            disks = Volumes.All.Where(volume => volume.CanWrite).Take(MostDisks).ToList();
            disk = old?.Volume ?? Volumes.ForSaving;
            warning = isFromStore || Sources == AppSources.Anywhere
                ? null
                : "This app does not come from the App Store. Install it only if you trust who made it.";
            for (int i = 0; i < disks.Count && old == null; i++)
            {
                Volume choice = disks[i];
                Buttons.Add(new Button { Label = choice.Label, Area = new Rectangle(Left, DiskTop + 26 + i * (DiskHeight + 6), 260, DiskHeight), OnClick = () => disk = choice });
            }

            shortcutButton = new Button { Area = new Rectangle(300, DiskTop + 26, 236, DiskHeight), OnClick = () => wantsShortcut = !wantsShortcut };
            Buttons.Add(shortcutButton);
            installButton = new Button { Area = new Rectangle(Width - 304, Surface.Height - 52, 160, 36), Color = Theme.Accent, HoverColor = Theme.AccentHover, OnClick = Install };
            Buttons.Add(installButton);
            Buttons.Add(new Button { Label = "Cancel", Area = new Rectangle(Width - 134, Surface.Height - 52, 110, 36), OnClick = () => Desktop.Current.Close(this) });
        }

        public static AppSources Sources
        {
            get => Settings.Get(SourcesSetting, "") switch
            {
                "anywhere" => AppSources.Anywhere,
                "store" => AppSources.StoreOnly,
                _ => AppSources.AnywhereWithWarning,
            };
            set => Settings.Set(SourcesSetting, value switch
            {
                AppSources.Anywhere => "anywhere",
                AppSources.StoreOnly => "store",
                _ => "warn",
            });
        }

        /// <summary>Opens a .sanapp file, from any place, and asks whether to install it.</summary>
        public static void OpenFile(string path)
        {
            try
            {
                OpenData(File.ReadAllBytes(path));
            }
            catch (Exception e)
            {
                Desktop.Current.ShowToast(e.Message);
            }
        }

        public static void OpenData(byte[] data)
        {
            AppPackage package = AppPackage.Read(data);
            if (Sources == AppSources.StoreOnly)
            {
                throw new IOException("Settings only allows apps from the App Store");
            }

            Desktop.Current.Open(new InstallerApp(package, false));
        }

        public static void OpenFromStore(AppPackage package) => Desktop.Current.Open(new InstallerApp(package, true));

        protected override void Draw(Canvas canvas)
        {
            canvas.Clear(Theme.Panel);
            AppInfo info = package.Info;
            Icon.For(info).Draw(canvas, Left, 24, 64);
            canvas.DrawString(Theme.Fit(info.Name, Theme.Bold, Theme.Large, Width - 130), Theme.Bold, Theme.Large, Theme.Text, 108, 24);
            string maker = $"Version {info.Version}, by {info.Publisher}, {Math.Max(1, package.Size / 1024)} KB";
            canvas.DrawString(Theme.Fit(maker, Theme.Sans, Theme.Small, Width - 130), Theme.Sans, Theme.Small, Theme.Muted, 108, 58);
            canvas.DrawString(Theme.Fit(info.Description, Theme.Sans, Theme.Normal, Width - 2 * Left), Theme.Sans, Theme.Normal, Theme.Text, Left, 108);
            canvas.DrawString("It can use its own window and the files in its own folder, and nothing else.", Theme.Sans, Theme.Small, Theme.Muted, Left, 140);
            if (warning != null)
            {
                canvas.DrawString(Theme.Fit(warning, Theme.Sans, Theme.Small, Width - 2 * Left), Theme.Sans, Theme.Small, CodeApp.ErrorColor, Left, 166);
            }

            if (old != null)
            {
                canvas.DrawString($"Version {old.Info.Version} is installed on {old.Volume.Label}. What it saved stays.", Theme.Sans, Theme.Normal, Theme.Text, Left, DiskTop);
            }
            else
            {
                canvas.DrawString("Install on", Theme.Bold, Theme.Normal, Theme.Text, Left, DiskTop);
                for (int i = 0; i < disks.Count; i++)
                {
                    Buttons[i].Color = disks[i] == disk ? Theme.Accent : Theme.Raised;
                    Buttons[i].HoverColor = disks[i] == disk ? Theme.AccentHover : Theme.Hover;
                }

                if (disk?.Partition == null)
                {
                    canvas.DrawString("Memory is empty after a restart. To keep apps, press 'Allow saving' for a disk in Files.", Theme.Sans, 12, Theme.Muted, Left, Surface.Height - 80);
                }
            }

            shortcutButton.Hidden = old != null;
            shortcutButton.Label = wantsShortcut ? "On the desktop: yes" : "On the desktop: no";
            installButton.Label = hasWarned ? "Install anyway" : old == null ? "Install" : info.CompareVersion(old.Info.Version) > 0 ? "Update" : "Install again";
        }

        private void Install()
        {
            if (warning != null && !hasWarned)
            {
                hasWarned = true;
                return;
            }

            try
            {
                InstalledApp app = InstalledApps.Install(package, disk);
                if (old == null)
                {
                    AppList.SetOnDesktop(app.Info.Id, wantsShortcut);
                }

                Desktop.Current.Close(this);
                Desktop.Current.ShowToast(app.Info.Name + " is installed. You can find it in the start menu.");
            }
            catch (Exception e)
            {
                Desktop.Current.ShowToast("Not installed: " + e.Message);
            }
        }
    }
}
