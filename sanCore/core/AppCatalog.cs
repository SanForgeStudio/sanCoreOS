/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Org.BouncyCastle.Crypto.Digests;

namespace sanCore.core
{
    public sealed class CatalogApp
    {
        public AppInfo Info;
        public string File;
        public string Sha256;
        public bool IsBuiltIn;
    }

    /// <summary>
    /// The apps in the App Store. Some come with sanCore, so the store works
    /// without internet; the rest are on GitHub. A package only installs when its
    /// SHA-256 is the one in the catalog.
    /// </summary>
    public static class AppCatalog
    {
        private const string OnlineStore = "https://raw.githubusercontent.com/SanForgeStudio/sanCoreOS/main/store/";
        private const string ResourcePrefix = "store/";
        private const string CatalogName = "catalog.txt";
        private const string EntrySeparator = "---";

        private static List<CatalogApp> apps;

        /// <summary>Goes up when the online catalog came in.</summary>
        public static int Version { get; private set; }

        public static string Status { get; private set; } = "";

        public static IReadOnlyList<CatalogApp> All => apps ??= Parse(Encoding.UTF8.GetString(ReadResource(CatalogName)), true);

        /// <summary>Looks online for new apps and versions.</summary>
        public static void Refresh()
        {
            Status = "Looking for new apps...";
            Version++;
            Network.Fetch(OnlineStore + CatalogName, download =>
            {
                try
                {
                    Merge(Parse(Encoding.UTF8.GetString(download.Data), false));
                    Status = "Up to date";
                }
                catch (IOException e)
                {
                    Status = "The online store could not be read: " + e.Message;
                }

                Version++;
            }, reason =>
            {
                Status = "Only the apps that come with sanCore. Online store: " + reason;
                Version++;
            });
        }

        /// <summary>Gets the package of an app; exactly one of the callbacks runs, on the main thread.</summary>
        public static void Get(CatalogApp app, Action<AppPackage> done, Action<string> failed)
        {
            if (app.IsBuiltIn)
            {
                Open(app, ReadResource(app.File), done, failed);
            }
            else
            {
                Network.Fetch(OnlineStore + "packages/" + app.File, download => Open(app, download.Data, done, failed), failed);
            }
        }

        private static void Open(CatalogApp app, byte[] data, Action<AppPackage> done, Action<string> failed)
        {
            AppPackage package;
            try
            {
                if (Hash(data) != app.Sha256)
                {
                    throw new IOException("This is not the file the store promised, so it was not installed");
                }

                package = AppPackage.Read(data);
                if (package.Info.Id != app.Info.Id)
                {
                    throw new IOException("This is another app than the store promised, so it was not installed");
                }
            }
            catch (IOException e)
            {
                failed(e.Message);
                return;
            }

            done(package);
        }

        private static void Merge(List<CatalogApp> online)
        {
            List<CatalogApp> merged = new List<CatalogApp>(All);
            foreach (CatalogApp app in online)
            {
                int index = merged.FindIndex(known => known.Info.Id == app.Info.Id);
                if (index < 0)
                {
                    merged.Add(app);
                }
                else if (app.Info.CompareVersion(merged[index].Info.Version) > 0)
                {
                    merged[index] = app;
                }
            }

            apps = merged;
        }

        private static List<CatalogApp> Parse(string text, bool isBuiltIn)
        {
            List<CatalogApp> found = new List<CatalogApp>();
            foreach (string entry in text.Replace("\r\n", "\n").Split("\n" + EntrySeparator + "\n"))
            {
                Dictionary<string, string> values = KeyValues.Parse(entry);
                if (values.Count == 0)
                {
                    continue;
                }

                string file = values.GetValueOrDefault("file", "");
                if (FileTools.CheckName(file) != null)
                {
                    throw new IOException("The catalog names a file that is not allowed");
                }

                found.Add(new CatalogApp { Info = AppInfo.Parse(entry), File = file, Sha256 = values.GetValueOrDefault("sha256", ""), IsBuiltIn = isBuiltIn });
            }

            return found;
        }

        private static string Hash(byte[] data)
        {
            Sha256Digest digest = new Sha256Digest();
            digest.BlockUpdate(data, 0, data.Length);
            byte[] hash = new byte[digest.GetDigestSize()];
            digest.DoFinal(hash, 0);
            return Convert.ToHexString(hash).ToLowerInvariant();
        }

        private static byte[] ReadResource(string name)
        {
            using Stream stream = typeof(AppCatalog).Assembly.GetManifestResourceStream(ResourcePrefix + name);
            using MemoryStream data = new MemoryStream();
            stream.CopyTo(data);
            return data.ToArray();
        }
    }
}
