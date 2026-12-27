/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using sanCore.apps;
using sanCore.core;

namespace sanCore.gui
{
    /// <summary>An app the way the desktop and the start menu see it.</summary>
    public sealed class AppEntry
    {
        /// <summary>What the settings call it: the name, or the id of an installed app.</summary>
        public string Key;
        public string Name;
        public Icon Icon;
        public Action Open;
        public InstalledApp Installed; // null for an app that belongs to sanCore
    }

    /// <summary>All apps: those of sanCore itself and those the user installed.</summary>
    public static class AppList
    {
        public const string RecycleBin = "Recycle Bin";
        public const string Files = "Files";
        public const string Internet = "Internet";
        public const string Settings = "Settings";
        public const string Store = "App Store";

        private const string DesktopSetting = "desktop icons";
        private const string DesktopDefault = Files + "|" + RecycleBin + "|" + Internet + "|" + Store + "|" + Settings + "|Assistant|Code";

        private static readonly AppEntry[] ownApps =
        {
            Own(Files, new Icon(IconShape.Folder), () => new FilesApp()),
            Own(Internet, new Icon(IconShape.Globe), () => new BrowserApp()),
            Own(Store, new Icon(IconShape.Bag), () => new StoreApp()),
            Own(Settings, new Icon("⚙", Color.FromArgb(90, 98, 112)), () => new SettingsApp()),
            Own("Assistant", new Icon("✦", Color.FromArgb(130, 80, 180)), () => new AssistantApp()),
            Own("Notepad", new Icon("✎", Color.FromArgb(60, 100, 190)), () => new NotepadApp()),
            Own("Code", new Icon("<>", Color.FromArgb(40, 130, 150)), () => new CodeApp()),
            Own("My apps", new Icon("▦", Color.FromArgb(200, 110, 40)), () => new MyAppsApp()),
            Own("Calculator", new Icon("±", Color.FromArgb(60, 140, 80)), () => new CalculatorApp()),
            Own("Clock", new Icon("◷", Color.FromArgb(196, 60, 72)), () => new ClockApp()),
            Own("Security", new Icon(IconShape.Lock), () => new SecurityApp()),
            Own("Devices", new Icon("⌨", Color.FromArgb(90, 98, 112)), () => new DevicesApp()),
            Own("Terminal", new Icon(">_", Color.FromArgb(50, 50, 60)), () => new TerminalApp()),
            Own(RecycleBin, new Icon(IconShape.Bin), () => new RecycleBinApp()),
            Own("About sanCore", new Icon("i", Color.FromArgb(60, 100, 190)), () => new AboutApp()),
        };

        public static IReadOnlyList<AppEntry> OwnApps => ownApps;

        public static IEnumerable<AppEntry> All => ownApps.Concat(InstalledApps.All.Select(ForInstalled));

        public static AppEntry Find(string name)
            => All.FirstOrDefault(app => app.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

        /// <summary>The apps with an icon on the desktop, in their order.</summary>
        public static List<AppEntry> OnDesktop()
        {
            List<AppEntry> all = All.ToList();
            return core.Settings.GetList(DesktopSetting, DesktopDefault)
                .Select(key => all.Find(app => app.Key == key))
                .Where(app => app != null)
                .ToList();
        }

        public static bool IsOnDesktop(string key) => core.Settings.GetList(DesktopSetting, DesktopDefault).Contains(key);

        public static void SetOnDesktop(string key, bool shown)
        {
            List<string> keys = core.Settings.GetList(DesktopSetting, DesktopDefault);
            keys.Remove(key);
            if (shown)
            {
                keys.Add(key);
            }

            core.Settings.SetList(DesktopSetting, keys);
        }

        public static void Start(InstalledApp app)
        {
            try
            {
                ProgramConsole.Start(app.Info.Name, TextFile.Load(app.MainPath).Text, app.Folder);
            }
            catch (Exception e)
            {
                Desktop.Current.ShowToast(app.Info.Name + " could not start: " + e.Message);
            }
        }

        private static AppEntry ForInstalled(InstalledApp app) => new AppEntry
        {
            Key = app.Info.Id,
            Name = app.Info.Name,
            Icon = Icon.For(app.Info),
            Open = () => Start(app),
            Installed = app,
        };

        private static AppEntry Own(string name, Icon icon, Func<Window> create)
            => new AppEntry { Key = name, Name = name, Icon = icon, Open = () => Desktop.Current.Open(create()) };
    }
}
