/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System.Collections.Generic;

namespace sanCore.security
{
    /// <summary>
    /// Scanning somebody else's systems without permission is against the law in
    /// many countries, so each target is confirmed once before the first scan.
    /// </summary>
    public static class Permission
    {
        public const string LocalNetwork = "this network";

        private static readonly HashSet<string> confirmed = new HashSet<string>();

        public static bool IsConfirmed(string target) => confirmed.Contains(target.ToLowerInvariant());

        public static void Confirm(string target) => confirmed.Add(target.ToLowerInvariant());

        public static string Question(string target) => $"Do you own {target}, or have permission to test it?";
    }
}
