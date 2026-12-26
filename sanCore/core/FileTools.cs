/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;
using System.Collections.Generic;
using System.IO;

namespace sanCore.core
{
    public static class FileTools
    {
        private const int CopyBlockSize = 64 * 1024;
        private const string ForbiddenCharacters = "\\/:*?\"<>|";

        /// <summary>Joins a folder and a name with '/', also for the root.</summary>
        public static string Join(string folder, string name) => folder == "/" ? "/" + name : folder + "/" + name;

        public static string Parent(string path)
        {
            int slash = path.LastIndexOf('/');
            return slash <= 0 ? "/" : path.Substring(0, slash);
        }

        public static string NameOf(string path) => path.Substring(path.LastIndexOf('/') + 1);

        /// <summary>Why a name cannot be used on a FAT disk, or null when it can.</summary>
        public static string CheckName(string name)
        {
            if (string.IsNullOrWhiteSpace(name) || name == "." || name == "..")
            {
                return "Type a name first";
            }

            if (name.EndsWith('.') || name.EndsWith(' ') || name.StartsWith(' '))
            {
                return "A name cannot start with a space or end with a space or a dot";
            }

            foreach (char c in name)
            {
                if (c < ' ' || ForbiddenCharacters.Contains(c))
                {
                    return "A name cannot contain " + ForbiddenCharacters;
                }
            }

            return null;
        }

        public static bool Exists(string path) => File.Exists(path) || Directory.Exists(path);

        /// <summary>A path in the folder that is not taken yet: "a.txt", then "a (2).txt", and so on.</summary>
        public static string FreePath(string folder, string name)
        {
            string path = Join(folder, name);
            int dot = name.LastIndexOf('.');
            string stem = dot > 0 ? name.Substring(0, dot) : name;
            string extension = dot > 0 ? name.Substring(dot) : "";
            for (int number = 2; Exists(path); number++)
            {
                path = Join(folder, stem + " (" + number + ")" + extension);
            }

            return path;
        }

        /// <summary>Copies a file or a whole folder, pausing after every block so it can run in the background.</summary>
        public static IEnumerator<bool> Copy(string source, string target)
        {
            if (!Directory.Exists(source))
            {
                return CopyFile(source, target);
            }

            if (target == source || target.StartsWith(source + "/", StringComparison.Ordinal))
            {
                throw new IOException("A folder cannot be copied into itself");
            }

            return CopyFolder(source, target);
        }

        private static IEnumerator<bool> CopyFolder(string source, string target)
        {
            Directory.CreateDirectory(target);
            foreach (string file in Directory.GetFiles(source))
            {
                IEnumerator<bool> copy = CopyFile(file, Join(target, NameOf(file)));
                while (copy.MoveNext())
                {
                    yield return true;
                }
            }

            foreach (string folder in Directory.GetDirectories(source))
            {
                IEnumerator<bool> copy = CopyFolder(folder, Join(target, NameOf(folder)));
                while (copy.MoveNext())
                {
                    yield return true;
                }
            }
        }

        private static IEnumerator<bool> CopyFile(string source, string target)
        {
            bool created = false;
            bool complete = false;
            try
            {
                using (FileStream input = new FileStream(source, FileMode.Open, FileAccess.Read))
                using (FileStream output = new FileStream(target, FileMode.CreateNew, FileAccess.Write))
                {
                    created = true;
                    byte[] block = new byte[CopyBlockSize];
                    int read;
                    while ((read = input.Read(block, 0, block.Length)) > 0)
                    {
                        output.Write(block, 0, read);
                        yield return true;
                    }
                }

                complete = true;
            }
            finally
            {
                // Half a file is worse than none
                if (created && !complete)
                {
                    File.Delete(target);
                }
            }
        }
    }
}
