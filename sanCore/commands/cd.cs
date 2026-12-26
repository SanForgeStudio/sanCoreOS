/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System.IO;
using sanCore.core;

namespace sanCore.commands
{
    class cd
    {
        /// <summary>Changes directory. No path goes home; relative paths and ".." work.</summary>
        public static void changedir(string targetDir)
        {
            if (targetDir == "")
            {
                targetDir = Storage.IsReady ? Storage.Home : "/";
            }

            if (Directory.Exists(targetDir))
            {
                Directory.SetCurrentDirectory(targetDir);
            }
            else
            {
                Kernel.error(targetDir + " doesn't exist");
            }
        }
    }
}
