/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using sanCore.apps;
using sanCore.core;
using sanCore.gui;
using sanCore.hardware;
using sanCore.lang;

namespace sanCore.ai
{
    /// <summary>
    /// What the assistant can do on this PC. Looking at things and opening apps
    /// happens at once; saving over or deleting a file only after the user says yes.
    /// </summary>
    internal static class AssistantTools
    {
        private const int MostFiles = 40;
        private const int MostText = 3000;
        private const int PreviewLength = 400;
        private const string Refused = "The user said no. Nothing was changed.";

        private static readonly string[] learnWords = { "remember that ", "remember: ", "remember ", "onthoud dat ", "onthoud: ", "onthoud " };
        private static readonly string[] mathWords = { "sqrt", "pow", "round", "floor", "abs", "sin", "cos", "min", "max" };

        public static IEnumerable<string> AppNames => Desktop.AppNames;

        /// <summary>"Remember ..." always works, also when a small model does not think of its tool.</summary>
        public static void LearnFrom(string text, IAssistantView view)
        {
            string start = learnWords.FirstOrDefault(word => text.StartsWith(word, StringComparison.OrdinalIgnoreCase));
            if (start != null && !text.EndsWith('?'))
            {
                Learn(text.Substring(start.Length), view);
            }
        }

        /// <summary>Does what the model asks for. <paramref name="done"/> gets the result, for the model to read.</summary>
        public static void Run(string call, IAssistantView view, Action<string> done)
        {
            Dictionary<string, object> request = Json.ReadObject(call);
            string name = request?.GetValueOrDefault("name") as string ?? "";
            Dictionary<string, object> arguments = request?.GetValueOrDefault("arguments") as Dictionary<string, object> ?? new Dictionary<string, object>();
            string Argument(string key) => (arguments.GetValueOrDefault(key) as string ?? "").Trim();
            try
            {
                switch (name)
                {
                    case "open_app":
                        done(OpenApp(Argument("name"), view));
                        break;
                    case "list_files":
                        view.Note(Argument("folder") == "" ? "Looking at the disks" : "Looking in " + Argument("folder"));
                        done(ListFiles(Argument("folder")));
                        break;
                    case "read_file":
                        view.Note("Reading " + Argument("path"));
                        done(ReadFile(FullPath(Argument("path"))));
                        break;
                    case "write_file":
                        WriteFile(FullPath(Argument("path")), Argument("content"), view, done);
                        break;
                    case "delete_file":
                        DeleteFile(FullPath(Argument("path")), view, done);
                        break;
                    case "write_program":
                        WriteProgram(Argument("name"), Argument("description"), view, done);
                        break;
                    case "calculate":
                        Calculate(Argument("expression"), done);
                        break;
                    case "remember":
                        Learn(Argument("fact"), view);
                        done("Remembered.");
                        break;
                    case "get_status":
                        done(Status());
                        break;
                    default:
                        done($"There is no tool '{name}'. Answer the user without it.");
                        break;
                }
            }
            catch (Exception e)
            {
                done("That did not work: " + e.Message);
            }
        }

        private static void Learn(string fact, IAssistantView view)
        {
            if (Memory.Add(fact))
            {
                view.Note("Remembered: " + fact + (Memory.IsKept ? "" : "\nThis is gone after a restart. To keep it, press Allow saving for a disk in Files."));
            }
        }

        private static string OpenApp(string name, IAssistantView view)
        {
            if (!Desktop.IsOpen)
            {
                return "Apps only open on the desktop. The user is in text mode, and can type gui to go there.";
            }

            if (Desktop.Current.OpenApp(name))
            {
                view.Note("Opened " + name);
                return name + " is open now.";
            }

            ProgramEntry program = ProgramLibrary.List().Find(entry => entry.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (program == null)
            {
                return $"There is no app '{name}'. The apps are: {string.Join(", ", AppNames)}. The programs are: {string.Join(", ", ProgramLibrary.List().Select(entry => entry.Name))}.";
            }

            string folder = program.Path != null ? FileTools.Parent(program.Path) : ProgramLibrary.DefaultFolder;
            ProgramConsole.Start(program.Name, ProgramLibrary.Open(program).Text, folder);
            view.Note("Started " + program.Name);
            return program.Name + " is running now.";
        }

        private static string ListFiles(string folder)
        {
            if (folder is "" or "/")
            {
                return "Disks: " + string.Join(", ", Volumes.All.Where(volume => volume.IsMounted).Select(volume => $"{volume.Path} ({volume.Label})"));
            }

            folder = FullPath(folder.TrimEnd('/'));
            if (!Directory.Exists(folder))
            {
                return "There is no folder " + folder;
            }

            List<string> names = Directory.GetDirectories(folder).Select(path => FileTools.NameOf(path) + "/").ToList();
            names.AddRange(Directory.GetFiles(folder).Select(FileTools.NameOf));
            string more = names.Count > MostFiles ? $" and {names.Count - MostFiles} more" : "";
            return names.Count == 0 ? folder + " is empty." : $"In {folder}: {string.Join(", ", names.Take(MostFiles))}{more}";
        }

        private static string ReadFile(string path)
        {
            string text = TextFile.Load(path).Text;
            return text.Length > MostText ? text.Substring(0, MostText) + "\n(The file goes on, but this is all you can read.)" : text;
        }

        private static void WriteFile(string path, string content, IAssistantView view, Action<string> done)
        {
            string wrong = TextFile.CheckPath(path);
            if (wrong != null)
            {
                done("Not saved: " + wrong);
                return;
            }

            view.Note(content.Length > PreviewLength ? content.Substring(0, PreviewLength) + "..." : content);
            view.Ask(File.Exists(path) ? $"Replace {path} with this text?" : $"Save this text as {path}?", isAllowed =>
            {
                done(isAllowed ? Try(() =>
                {
                    Directory.CreateDirectory(FileTools.Parent(path));
                    TextFile.New("").Save(path, content);
                    return "Saved as " + path;
                }) : Refused);
            });
        }

        private static void DeleteFile(string path, IAssistantView view, Action<string> done)
        {
            string wrong = File.Exists(path) ? TextFile.CheckPath(path) : "There is no file " + path;
            if (wrong != null)
            {
                done("Not deleted: " + wrong);
                return;
            }

            view.Ask($"Move {path} to the Recycle Bin?", isAllowed =>
            {
                done(isAllowed ? Try(() =>
                {
                    RecycleBin.Put(path);
                    return "Moved to the Recycle Bin: " + path;
                }) : Refused);
            });
        }

        private static void WriteProgram(string name, string description, IAssistantView view, Action<string> done)
        {
            view.Note("Writing the program. This can take a few minutes.");
            string request = $"{name}. {description}";
            string exampleName = Prompts.ExampleFor(request);
            string example = exampleName == null ? null : ProgramLibrary.ReadExample(exampleName);
            string title = FileTools.CheckName(name) == null ? name : "New program";
            Assistant.WriteProgram(request, example, writer =>
            {
                if (writer.Mistake == null)
                {
                    ShowProgram(title, writer.Source, view);
                    done("The program is ready for the user to look at, and to start with Run.");
                }
                else if (example != null)
                {
                    // Better a program that works than one that does not
                    ShowProgram(exampleName, example, view);
                    done($"You could not write this program. Instead, the example program '{exampleName}' is open, for the user to change.");
                }
                else
                {
                    ShowProgram(title, writer.Source, view);
                    done("The program is open, but it still has a mistake that the user has to fix: " + writer.Mistake);
                }
            });
        }

        /// <summary>Nothing is saved or started yet; that is up to the user.</summary>
        private static void ShowProgram(string title, string source, IAssistantView view)
        {
            if (Desktop.IsOpen)
            {
                CodeApp.OpenNew(title, source);
                view.Note($"Opened '{title}' in Code. Press Run to try it.");
            }
            else
            {
                view.Note(source);
            }
        }

        private static void Calculate(string expression, Action<string> done)
        {
            // SanScript does the work, with only numbers and these functions allowed
            string rest = expression;
            foreach (string word in mathWords)
            {
                rest = rest.Replace(word, "");
            }

            if (rest == "" || !rest.All(c => char.IsAsciiDigit(c) || "+-*/%(),. ".Contains(c)))
            {
                done("Use only numbers, + - * / % ( ) and " + string.Join(", ", mathWords));
                return;
            }

            Programs.Start($"print({expression})", Storage.Home, new ResultConsole(expression, done));
        }

        private static string Status()
        {
            StringBuilder status = new StringBuilder($"It is {SystemClock.Now:dddd d MMMM yyyy, HH:mm}. ");
            status.Append($"{SystemInfo.FreeMemoryMB} MB of {SystemInfo.TotalMemoryMB} MB memory is free. ");
            status.Append($"Processor: {SystemInfo.CpuName}. Network: {(Network.IsConnected ? "connected" : "not connected")}. ");
            return status.Append(ListFiles("/")).ToString();
        }

        private static string Try(Func<string> action)
        {
            try
            {
                return action();
            }
            catch (Exception e)
            {
                return "That did not work: " + e.Message;
            }
        }

        /// <summary>Models make up folders of other systems, such as /home. Then only the name of the file counts.</summary>
        private static string FullPath(string path)
        {
            bool isReal = path.StartsWith('/') && Volumes.Of(path) != null;
            return isReal ? path : FileTools.Join(Volumes.ForSaving.Path, path.StartsWith('/') ? FileTools.NameOf(path) : path);
        }

        /// <summary>Catches what a calculation prints.</summary>
        private sealed class ResultConsole : IProgramConsole
        {
            private readonly string expression;
            private readonly Action<string> done;
            private string result = "";

            public ResultConsole(string expression, Action<string> done)
            {
                this.expression = expression;
                this.done = done;
            }

            public void Print(string text) => result += text;

            public void Ask(string prompt, Action<string> answer) => answer("");

            public void Ended(ScriptError error)
                => done(error == null ? $"{expression} = {result}" : "That cannot be calculated: " + error.Message);
        }
    }
}
