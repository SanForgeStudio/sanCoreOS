/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;

namespace sanCore.core
{
    /// <summary>The time on the clock. The clock of some PCs runs on world time, so the user can correct it.</summary>
    public static class SystemClock
    {
        private const string CorrectionSetting = "clock correction";
        private const int MostHours = 14;

        public static DateTime Now => DateTime.Now.AddHours(CorrectionHours);

        public static int CorrectionHours
        {
            get => int.TryParse(Settings.Get(CorrectionSetting, "0"), out int hours) ? Math.Clamp(hours, -MostHours, MostHours) : 0;
            set => Settings.Set(CorrectionSetting, Math.Clamp(value, -MostHours, MostHours).ToString());
        }
    }
}
