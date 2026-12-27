/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace sanCore.core
{
    public sealed class InstalledApp
    {
        public AppInfo Info;
        public string Folder;
        public Volume Volume;

        public string MainPath => FileTools.Join(Folder, Info.Main);
    }

    /// <summary>
    /// Apps that were installed from a package. Each has a folder of its own in
    /// 'apps' on a disk, and that folder is all an app can reach.
    /// </summary>
    public static class InstalledApps
    {
        private static List<InstalledApp> apps;
        private static int seenVersion = -1;
        private static int seenVolumes = -1;

        public static IReadOnlyList<InstalledApp> All
        {
            get
            {
                if (seenVersion != ProgramLibrary.Version || seenVolumes != Volumes.Version)
                {
                    seenVersion = ProgramLibrary.Version;
                    seenVolumes = Volumes.Version;
                    apps = Search();
                }

                return apps;
            }
        }

        public static InstalledApp Find(string id)
        {
            foreach (InstalledApp app in All)
            {
                if (app.Info.Id.Equals(id, StringComparison.OrdinalIgnoreCase))
                {
                    return app;
                }
            }

            return null;
        }

        /// <summary>Installs an app, or replaces the version that is there. What the app saved itself stays.</summary>
        public static InstalledApp Install(AppPackage package, Volume volume)
        {
            InstalledApp old = Find(package.Info.Id);
            if (old != null && !old.Volume.CanWrite)
            {
                throw new IOException($"{old.Info.Name} is on a disk that is read-only. Press 'Allow saving' in Files first");
            }

            if (old == null && !volume.CanWrite)
            {
                throw new IOException("This disk is read-only. Press 'Allow saving' in Files first");
            }

            string folder = old?.Folder ?? NewFolder(package.Info.Name, volume);
            Directory.CreateDirectory(folder);
            try
            {
                foreach (KeyValuePair<string, byte[]> file in package.Files)
                {
                    // app.txt goes last: until it is there, the folder is not an app
                    if (!file.Key.Equals(AppInfo.FileName, StringComparison.OrdinalIgnoreCase))
                    {
                        File.WriteAllBytes(FileTools.Join(folder, file.Key), file.Value);
                    }
                }

                File.WriteAllText(FileTools.Join(folder, AppInfo.FileName), package.Info.Write(), new UTF8Encoding(false));
            }
            catch
            {
                if (old == null)
                {
                    Directory.Delete(folder, true);
                }

                throw;
            }

            ProgramLibrary.NoteSaved();
            return Find(package.Info.Id) ?? throw new IOException("The app could not be read back after installing");
        }

        /// <summary>Moves an app and what it saved to the recycle bin.</summary>
        public static void Remove(InstalledApp app)
        {
            RecycleBin.Put(app.Folder);
            ProgramLibrary.NoteSaved();
        }

        private static string NewFolder(string name, Volume volume)
        {
            string parent = FileTools.Join(volume.Path, ProgramLibrary.FolderName);
            Directory.CreateDirectory(parent);
            return FileTools.FreePath(parent, name);
        }

        private static List<InstalledApp> Search()
        {
            List<InstalledApp> found = new List<InstalledApp>();
            foreach (Volume volume in Volumes.All)
            {
                string parent = FileTools.Join(volume.Path, ProgramLibrary.FolderName);
                if (!volume.IsMounted || !Directory.Exists(parent))
                {
                    continue;
                }

                foreach (string folder in Directory.GetDirectories(parent))
                {
                    string infoPath = FileTools.Join(folder, AppInfo.FileName);
                    try
                    {
                        if (File.Exists(infoPath))
                        {
                            found.Add(new InstalledApp { Info = AppInfo.Parse(TextFile.Load(infoPath).Text), Folder = folder, Volume = volume });
                        }
                    }
                    catch (IOException)
                    {
                        // A damaged app is left out; the others still work
                    }
                }
            }

            found.Sort((a, b) => string.Compare(a.Info.Name, b.Info.Name, StringComparison.OrdinalIgnoreCase));
            return found;
        }
    }
}
