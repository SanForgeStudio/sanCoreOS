/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;
using System.IO;
using sanCore.core;

namespace sanCore.commands
{
    public static class FileCommands
    {
        public static void List(string path)
        {
            string folder = path == "" ? Directory.GetCurrentDirectory() : path;
            foreach (string directory in Directory.GetDirectories(folder))
            {
                Term.ForegroundColor = ConsoleColor.Cyan;
                Term.WriteLine(FileTools.NameOf(directory) + "/");
            }

            Term.ResetColor();
            foreach (string file in Directory.GetFiles(folder))
            {
                Term.WriteLine(FileTools.NameOf(file) + "  " + new FileInfo(file).Length + " bytes");
            }
        }

        public static void Show(string path)
        {
            if (path == "")
            {
                Kernel.error("No path in argument. Usage: cat 'path'");
                return;
            }

            Term.WriteLine(File.ReadAllText(path));
        }

        public static void ListDisks()
        {
            foreach (Volume volume in Volumes.All)
            {
                string state = !volume.IsMounted ? "not readable, sanCore needs FAT"
                    : volume.CanWrite ? "saving allowed"
                    : "read-only, allow saving in the Files app";
                Term.WriteLine($"{volume.Path}  {volume.Label}  ({state})");
            }
        }

        public static void Get(string address)
        {
            if (address == "")
            {
                Kernel.error("No address in argument. Usage: get 'address'");
                return;
            }

            string folder = Directory.GetCurrentDirectory();
            ITermOutput output = Term.Output;
            Term.WriteLine("Downloading...");
            Network.Fetch(
                address,
                download =>
                {
                    try
                    {
                        string path = FileTools.FreePath(folder, download.FileName);
                        File.WriteAllBytes(path, download.Data);
                        output.Write($"Saved {path}, {download.Data.Length} bytes\n", ConsoleColor.Green);
                    }
                    catch (Exception e)
                    {
                        output.Write("Could not save: " + e.Message + "\n", ConsoleColor.Red);
                    }
                },
                reason => output.Write("Download failed: " + reason + "\n", ConsoleColor.Red));
        }
    }
}
