/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using sanCore.core;

namespace sanCore.ai
{
    /// <summary>
    /// What the assistant has learned: a list of facts in ai/memory.txt, one per
    /// line. It is read from every disk, and saved on a disk where saving is allowed.
    /// </summary>
    public static class Memory
    {
        private const string FolderName = "ai";
        private const string FileName = "memory.txt";
        private const int MaxFacts = 500;
        private const int MaxFactLength = 300;
        private const int ShortestWord = 3;
        private const int WordStart = 5; // so that "game" also finds "games"

        private static readonly List<string> facts = new List<string>();
        private static readonly HashSet<string> readFrom = new HashSet<string>();

        public static IReadOnlyList<string> Facts => facts;

        /// <summary>Whether what is learned stays after a restart.</summary>
        public static bool IsKept => Volumes.ForSaving.Partition != null;

        /// <summary>Reads the facts on disks that were not read before.</summary>
        public static void Load()
        {
            foreach (Volume volume in Volumes.All)
            {
                string path = PathOn(volume);
                if (!volume.IsMounted || !readFrom.Add(volume.Path) || !File.Exists(path))
                {
                    continue;
                }

                foreach (string line in TextFile.Load(path).Text.Split('\n'))
                {
                    AddToList(line);
                }
            }
        }

        /// <summary>Learns a fact. Returns false when it was known already.</summary>
        public static bool Add(string fact)
        {
            if (!AddToList(fact))
            {
                return false;
            }

            Save();
            return true;
        }

        public static void RemoveAt(int index)
        {
            facts.RemoveAt(index);
            Save();
        }

        /// <summary>The facts that share the most words with a text.</summary>
        public static List<string> Find(string text, int most)
        {
            HashSet<string> wanted = WordsOf(text);
            return facts
                .Select(fact => (Fact: fact, Score: WordsOf(fact).Count(wanted.Contains)))
                .Where(found => found.Score > 0)
                .OrderByDescending(found => found.Score)
                .Take(most)
                .Select(found => found.Fact)
                .ToList();
        }

        private static bool AddToList(string fact)
        {
            fact = string.Join(' ', fact.Split((char[])null, StringSplitOptions.RemoveEmptyEntries));
            if (fact == "" || facts.Exists(known => known.Equals(fact, StringComparison.OrdinalIgnoreCase)))
            {
                return false;
            }

            if (facts.Count >= MaxFacts)
            {
                facts.RemoveAt(0);
            }

            facts.Add(fact.Length > MaxFactLength ? fact.Substring(0, MaxFactLength) : fact);
            return true;
        }

        private static void Save()
        {
            string path = PathOn(Volumes.ForSaving);
            Directory.CreateDirectory(FileTools.Parent(path));
            File.WriteAllText(path, string.Join("\n", facts) + "\n");
        }

        private static string PathOn(Volume volume) => volume.Path + "/" + FolderName + "/" + FileName;

        private static HashSet<string> WordsOf(string text)
        {
            HashSet<string> words = new HashSet<string>();
            string plain = new string(text.ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) ? c : ' ').ToArray());
            foreach (string word in plain.Split(' '))
            {
                if (word.Length >= ShortestWord)
                {
                    words.Add(word.Length > WordStart ? word.Substring(0, WordStart) : word);
                }
            }

            return words;
        }
    }
}
