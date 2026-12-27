/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using Cosmos.Kernel.System.Graphics;
using Cosmos.Kernel.System.Network;
using sanCore.ai;
using sanCore.core;
using sanCore.gui;
using sanCore.hardware;

namespace sanCore.apps
{
    public enum SettingsPage
    {
        System,
        Devices,
        Network,
        Personalisation,
        Apps,
        Time,
        Privacy,
    }

    /// <summary>All settings, on the same kind of pages as on Windows. A page is a list of cards.</summary>
    public sealed class SettingsApp : Window
    {
        private const int MenuWidth = 210;
        private const int MenuRow = 40;
        private const int TitleHeightOnPage = 56;
        private const int CardHeight = 62;
        private const int CardGap = 6;
        private const int Margin = 16;
        private const int ButtonHeight = 30;
        private const int KeepModeSeconds = 15;
        private const int MostModes = 6;

        private static readonly (string Name, SettingsPage Page)[] pages =
        {
            ("System", SettingsPage.System),
            ("Devices", SettingsPage.Devices),
            ("Network and internet", SettingsPage.Network),
            ("Personalisation", SettingsPage.Personalisation),
            ("Apps", SettingsPage.Apps),
            ("Time", SettingsPage.Time),
            ("Privacy and security", SettingsPage.Privacy),
        };

        private sealed class Card
        {
            public string Title;
            public string Details;
            public readonly List<(string Label, bool IsMain, Action Run)> Choices = new List<(string, bool, Action)>();
        }

        private readonly List<Card> cards = new List<Card>();
        private SettingsPage page;
        private int scroll;
        private string confirming; // the id of the app the user is about to remove
        private Mode? modeBefore; // set while the user decides whether to keep a new screen size
        private long modeDeadline;

        public SettingsApp() : base("Settings", 820, 560)
        {
            Show(SettingsPage.System);
        }

        private int VisibleCards => (Surface.Height - TitleHeightOnPage) / (CardHeight + CardGap);

        public static SettingsApp OnPage(SettingsPage page)
        {
            SettingsApp app = new SettingsApp();
            app.Show(page);
            return app;
        }

        public override void Tick()
        {
            if (modeBefore != null && Environment.TickCount64 > modeDeadline)
            {
                RestoreMode();
            }

            Rebuild();
        }

        public override bool AllowClose()
        {
            RestoreMode();
            return true;
        }

        public override void Scrolled(int lines)
        {
            scroll = Math.Clamp(scroll + lines, 0, Math.Max(0, cards.Count - VisibleCards));
            Rebuild();
        }

        protected override void Draw(Canvas canvas)
        {
            canvas.Clear(Theme.Background);
            Theme.Fill(canvas, Theme.Panel, new Rectangle(0, 0, MenuWidth, Surface.Height));
            string title = Array.Find(pages, entry => entry.Page == page).Name;
            canvas.DrawString(title, Theme.Bold, Theme.Large, Theme.Text, MenuWidth + Margin, 14);
            for (int i = 0; i < VisibleCards && scroll + i < cards.Count; i++)
            {
                Card card = cards[scroll + i];
                Rectangle area = CardArea(i);
                Theme.FillRounded(canvas, Theme.Panel, area, 6);
                int width = TextWidth(card);
                canvas.DrawString(Theme.Fit(card.Title, Theme.Sans, Theme.Normal, width), Theme.Sans, Theme.Normal, Theme.Text, area.X + 16, area.Y + 11);
                canvas.DrawString(Theme.Fit(card.Details, Theme.Sans, 12, width), Theme.Sans, 12, Theme.Muted, area.X + 16, area.Y + 33);
            }

            if (cards.Count > VisibleCards)
            {
                int track = Surface.Height - TitleHeightOnPage - 8;
                int thumb = track * VisibleCards / cards.Count;
                int top = TitleHeightOnPage + (track - thumb) * scroll / (cards.Count - VisibleCards);
                Theme.Fill(canvas, Theme.Border, new Rectangle(Width - 8, top, 4, thumb));
            }
        }

        private void Show(SettingsPage wanted)
        {
            page = wanted;
            scroll = 0;
            confirming = null;
            Rebuild();
        }

        private void Rebuild()
        {
            cards.Clear();
            switch (page)
            {
                case SettingsPage.System:
                    AddSystem();
                    break;
                case SettingsPage.Devices:
                    AddDevices();
                    break;
                case SettingsPage.Network:
                    AddNetwork();
                    break;
                case SettingsPage.Personalisation:
                    AddPersonalisation();
                    break;
                case SettingsPage.Apps:
                    AddApps();
                    break;
                case SettingsPage.Time:
                    AddTime();
                    break;
                case SettingsPage.Privacy:
                    AddPrivacy();
                    break;
            }

            if (!Settings.IsKept && page is SettingsPage.Personalisation or SettingsPage.Time)
            {
                Add("These choices are gone after a restart", "To keep them, allow saving on a disk under Privacy and security.", ("Go there", false, () => Show(SettingsPage.Privacy)));
            }

            scroll = Math.Clamp(scroll, 0, Math.Max(0, cards.Count - VisibleCards));
            PlaceButtons();
        }

        // ---- The pages ----

        private void AddSystem()
        {
            Mode mode = Canvas.GetFullScreen().Mode;
            Add("Graphics", Graphics.HasDriver
                ? Graphics.DriverName + (Graphics.HasCursor ? ". The graphics card draws the mouse pointer." : ".")
                : "Basic display driver. sanCore has no driver for this graphics card, so the PC itself draws the picture.");

            List<Mode> modes = Graphics.Modes;
            if (modeBefore != null)
            {
                long seconds = Math.Max(0, (modeDeadline - Environment.TickCount64) / 1000);
                Add("Keep this screen size?", $"It goes back by itself in {seconds} seconds.", ("Keep", true, KeepMode), ("Go back", false, RestoreMode));
            }
            else if (modes.Count > 1)
            {
                Add("Screen size", $"{mode.Width} x {mode.Height}. Choose another size below.");
                foreach (Mode choice in Pick(modes, mode))
                {
                    bool isCurrent = choice.Width == mode.Width && choice.Height == mode.Height;
                    Add($"{choice.Width} x {choice.Height}", isCurrent ? "In use now" : "", (isCurrent ? "In use" : "Use this", isCurrent, () => TryMode(choice)));
                }
            }
            else
            {
                Add("Screen size", $"{mode.Width} x {mode.Height}. The PC chose this size when it started, and this driver cannot change it.");
            }

            Add("Processor", SystemInfo.CpuName);
            Add("Memory", $"{SystemInfo.FreeMemoryMB} MB free of {SystemInfo.TotalMemoryMB} MB");
            Add("sanCore " + Kernel.Version, "Running for " + Kernel.GetUptime(), ("About", false, () => Desktop.Current.OpenApp("About sanCore")));
        }

        private void AddDevices()
        {
            List<DeviceEntry> devices = DeviceCatalog.Scan();
            Add("All devices", $"{devices.Count} found, {devices.Count(device => device.IsWorking)} working", ("Open Devices", true, () => Desktop.Current.OpenApp("Devices")));
            foreach (DeviceEntry device in devices.Where(device => device.IsUsb))
            {
                Add(device.Name, "USB, " + device.Status);
            }
        }

        private void AddNetwork()
        {
            IPConfig config = Network.Config;
            Add(Network.Status, Network.HasAdapter ? NetworkManager.Primary.Name : "Use a cable and an Intel network card. Wi-Fi does not work yet.", ("Open Internet", true, () => Desktop.Current.OpenApp(AppList.Internet)));
            Add("Address of this PC", config?.Address.ToString() ?? "None");
            Add("Router", config?.DefaultGateway.ToString() ?? "None");
            Add("DNS server", DnsConfig.Nameservers.Count > 0 ? DnsConfig.Nameservers[0].ToString() : "None");
        }

        private void AddPersonalisation()
        {
            AddChoice("Color", "For title bars and main buttons", Look.Accents.Select(accent => accent.Name), Look.AccentName, Look.AccentSetting);
            AddChoice("Wallpaper", "The background of the desktop", Look.Wallpapers.Select(wallpaper => wallpaper.Name), Look.WallpaperName, Look.WallpaperSetting);
            AddSwitch("Logo on the wallpaper", "The sanCore logo in the middle", Look.HasLogo, shown => Settings.Set(Look.LogoSetting, shown));
            foreach (AppEntry app in AppList.All)
            {
                AddSwitch(app.Name + " on the desktop", app.Installed == null ? "Part of sanCore" : "Installed app", AppList.IsOnDesktop(app.Key), shown => AppList.SetOnDesktop(app.Key, shown));
            }
        }

        private void AddApps()
        {
            AppSources sources = InstallerApp.Sources;
            Add("Where to get apps", sources switch
            {
                AppSources.Anywhere => "Anywhere",
                AppSources.StoreOnly => "The App Store only",
                _ => "Anywhere, with a warning when an app is not from the App Store",
            }, ("Anywhere", sources == AppSources.Anywhere, () => InstallerApp.Sources = AppSources.Anywhere),
                ("Warn me", sources == AppSources.AnywhereWithWarning, () => InstallerApp.Sources = AppSources.AnywhereWithWarning),
                ("Store only", sources == AppSources.StoreOnly, () => InstallerApp.Sources = AppSources.StoreOnly));
            Add("Get more apps", "Or open a " + AppPackage.Extension + " file in Files", ("App Store", true, () => Desktop.Current.OpenApp(AppList.Store)));
            foreach (InstalledApp app in InstalledApps.All)
            {
                bool isSure = confirming == app.Info.Id;
                Add(app.Info.Name, $"Version {app.Info.Version}, by {app.Info.Publisher}, on {app.Volume.Label}",
                    ("Open", false, () => AppList.Start(app)),
                    (isSure ? "Sure?" : "Uninstall", isSure, () => Uninstall(app)));
            }
        }

        private void AddTime()
        {
            Add(SystemClock.Now.ToString("dddd d MMMM yyyy, " + Look.TimeFormat, CultureInfo.InvariantCulture), "From the clock of this PC");
            int correction = SystemClock.CorrectionHours;
            Add("Correction", correction == 0 ? "None. Use this when the time is some hours off." : $"{correction:+0;-0} hours",
                ("- 1 hour", false, () => SystemClock.CorrectionHours = correction - 1),
                ("+ 1 hour", false, () => SystemClock.CorrectionHours = correction + 1));
            AddSwitch("24-hour clock", "16:30 instead of 4:30 PM", Settings.IsOn(Look.LongClockSetting, true), on => Settings.Set(Look.LongClockSetting, on));
        }

        private void AddPrivacy()
        {
            foreach (Volume volume in Volumes.All.Where(volume => volume.Partition != null))
            {
                string space = Volumes.Space(volume) is (ulong free, ulong total) ? $", {free} MB free of {total} MB" : "";
                if (!volume.IsMounted)
                {
                    Add($"{volume.Label} ({volume.Path})", "Not a FAT disk, so sanCore cannot open it");
                    continue;
                }

                bool isAlways = Volumes.IsAlwaysWritable(volume);
                string state = isAlways ? "Saving is allowed, also after a restart" : volume.CanWrite ? "Saving is allowed until the restart" : "Read-only";
                Add($"{volume.Label} ({volume.Path})", state + space,
                    ("Read-only", !volume.CanWrite, () => AllowSaving(volume, false, false)),
                    ("Until restart", volume.CanWrite && !isAlways, () => AllowSaving(volume, true, false)),
                    ("Always", isAlways, () => AllowSaving(volume, true, true)));
            }

            Add("Pulling out a USB stick", "Set it to Read-only first. Then everything is written, and nothing gets damaged.");
            Add("What the Assistant remembers", $"{Memory.Facts.Count} things. It all stays on this PC.", ("Open", false, () => Desktop.Current.OpenApp("Assistant")));
            Add("Apps", "An app only reaches its own window and the files in its own folder.");
        }

        // ---- What the buttons do ----

        private void Uninstall(InstalledApp app)
        {
            if (confirming != app.Info.Id)
            {
                confirming = app.Info.Id;
                return;
            }

            confirming = null;
            InstalledApps.Remove(app);
            Desktop.Current.ShowToast(app.Info.Name + " is in the Recycle Bin now, with what it saved");
        }

        private static void AllowSaving(Volume volume, bool allow, bool always)
        {
            if (Background.IsBusy)
            {
                throw new InvalidOperationException("Wait until the current copy or download is done");
            }

            if (volume.CanWrite && !always && Volumes.IsAlwaysWritable(volume))
            {
                Volumes.SetAlwaysWritable(volume, false);
            }

            if (volume.CanWrite != allow && !Volumes.SetWritable(volume, allow))
            {
                throw new InvalidOperationException("This disk does not accept changes");
            }

            if (always)
            {
                Volumes.SetAlwaysWritable(volume, true);
            }
        }

        private void TryMode(Mode mode)
        {
            Mode before = Canvas.GetFullScreen().Mode;
            Desktop.Current.SetMode(mode);
            modeBefore = before;
            modeDeadline = Environment.TickCount64 + KeepModeSeconds * 1000;
            scroll = 0;
        }

        private void KeepMode() => modeBefore = null;

        private void RestoreMode()
        {
            if (modeBefore is Mode before)
            {
                modeBefore = null;
                Desktop.Current.SetMode(before);
            }
        }

        /// <summary>A handful of sizes from a list that can be long, always with the one in use.</summary>
        private static IEnumerable<Mode> Pick(List<Mode> modes, Mode current)
        {
            List<Mode> picked = modes.Count <= MostModes
                ? modes
                : Enumerable.Range(0, MostModes).Select(i => modes[i * (modes.Count - 1) / (MostModes - 1)]).ToList();
            return picked.Append(current).DistinctBy(mode => (mode.Width, mode.Height)).OrderBy(mode => mode.Width * mode.Height);
        }

        // ---- Cards ----

        private void Add(string title, string details, params (string Label, bool IsMain, Action Run)[] choices)
        {
            Card card = new Card { Title = title, Details = details };
            card.Choices.AddRange(choices);
            cards.Add(card);
        }

        private void AddSwitch(string title, string details, bool isOn, Action<bool> set)
            => Add(title, details, (isOn ? "On" : "Off", isOn, () => set(!isOn)));

        private void AddChoice(string title, string details, IEnumerable<string> names, string current, string setting)
            => Add(title, details, names.Select(name => (name, name == current, (Action)(() => Settings.Set(setting, name)))).ToArray());

        private Rectangle CardArea(int row) => new Rectangle(
            MenuWidth + Margin,
            TitleHeightOnPage + row * (CardHeight + CardGap),
            Width - MenuWidth - 2 * Margin,
            CardHeight);

        private int TextWidth(Card card)
        {
            int width = Width - MenuWidth - 2 * Margin - 32;
            foreach ((string label, _, _) in card.Choices)
            {
                width -= ButtonWidth(label) + CardGap;
            }

            return width;
        }

        private static int ButtonWidth(string label) => Theme.Sans.MeasureString(label, Theme.Small) + 20;

        private void PlaceButtons()
        {
            Buttons.Clear();
            for (int i = 0; i < pages.Length; i++)
            {
                (string name, SettingsPage target) = pages[i];
                AddButton(name, new Rectangle(8, 12 + i * (MenuRow + 4), MenuWidth - 16, MenuRow), target == page, () => Show(target));
            }

            for (int i = 0; i < VisibleCards && scroll + i < cards.Count; i++)
            {
                Rectangle area = CardArea(i);
                int right = area.Right - 12;
                for (int j = cards[scroll + i].Choices.Count - 1; j >= 0; j--)
                {
                    (string label, bool isMain, Action run) = cards[scroll + i].Choices[j];
                    int width = ButtonWidth(label);
                    AddButton(label, new Rectangle(right - width, area.Y + (CardHeight - ButtonHeight) / 2, width, ButtonHeight), isMain, run);
                    right -= width + CardGap;
                }
            }

            NeedsRedraw = true;
        }

        private void AddButton(string label, Rectangle area, bool isMain, Action run) => Buttons.Add(new Button
        {
            Label = label,
            Area = area,
            TextSize = Theme.Small,
            Color = isMain ? Theme.Accent : Theme.Raised,
            HoverColor = isMain ? Theme.AccentHover : Theme.Hover,
            OnClick = () => Choose(run),
        });

        private void Choose(Action run)
        {
            try
            {
                run();
            }
            catch (Exception e)
            {
                Desktop.Current.ShowToast(e.Message);
            }

            Rebuild();
        }
    }
}
