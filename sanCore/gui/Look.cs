/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;
using System.Drawing;
using sanCore.core;

namespace sanCore.gui
{
    /// <summary>The choices on the Personalisation page: colors, wallpaper and clock.</summary>
    public static class Look
    {
        public const string AccentSetting = "accent";
        public const string WallpaperSetting = "wallpaper";
        public const string LogoSetting = "wallpaper logo";
        public const string LongClockSetting = "clock 24 hours";

        public static readonly (string Name, Color Color)[] Accents =
        {
            ("Red", Color.FromArgb(200, 36, 44)),
            ("Orange", Color.FromArgb(196, 92, 20)),
            ("Green", Color.FromArgb(36, 128, 72)),
            ("Teal", Color.FromArgb(20, 122, 134)),
            ("Blue", Color.FromArgb(36, 96, 200)),
            ("Purple", Color.FromArgb(122, 66, 180)),
        };

        /// <summary>A wallpaper is a dark color at the top that glows towards this color at the bottom.</summary>
        public static readonly (string Name, Color Glow)[] Wallpapers =
        {
            ("Ember", Color.FromArgb(60, 18, 25)),
            ("Ocean", Color.FromArgb(14, 46, 78)),
            ("Forest", Color.FromArgb(16, 58, 38)),
            ("Violet", Color.FromArgb(50, 26, 76)),
            ("Night", Color.FromArgb(24, 24, 30)),
        };

        public static string AccentName => Settings.Get(AccentSetting, Accents[0].Name);

        public static string WallpaperName => Settings.Get(WallpaperSetting, Wallpapers[0].Name);

        public static Color Glow => Array.Find(Wallpapers, wallpaper => wallpaper.Name == WallpaperName) is { Name: not null } found ? found.Glow : Wallpapers[0].Glow;

        public static bool HasLogo => Settings.IsOn(LogoSetting, true);

        public static string TimeFormat => Settings.IsOn(LongClockSetting, true) ? "HH:mm" : "h:mm tt";

        public static void Apply()
        {
            foreach ((string name, Color color) in Accents)
            {
                if (name == AccentName)
                {
                    Theme.SetAccent(color);
                }
            }
        }
    }
}
